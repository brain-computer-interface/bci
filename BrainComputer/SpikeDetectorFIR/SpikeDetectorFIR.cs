using NeuroInterfaces;
using SignalFilters;
using SpikeDetectorEmphasizer;

namespace SpikeDetectorFIR
{
    /// <summary>
    /// Result of a FIR detection run.
    /// </summary>
    public sealed class FirResult
    {
        /// <summary>Settings the run used; null for no result.</summary>
        public FirSettings? Settings { get; init; }

        /// <summary>Processed channels (chip channels ch = r·C + c).</summary>
        public int[] Channels { get; init; } = Array.Empty<int>();

        /// <summary>Channel of each spike; spikes are grouped by channel, in time order within a channel.</summary>
        public int[] ChannelIdx { get; init; } = Array.Empty<int>();

        /// <summary>Peak position of each spike, samples.</summary>
        public long[] PeakTimes { get; init; } = Array.Empty<long>();

        /// <summary>Raw waveform of each spike: WindowSamples samples starting PreSamples before the peak.</summary>
        public List<ushort[]> Spikes { get; init; } = new();

        /// <summary>Template and filter of each processed channel.</summary>
        public Dictionary<int, FirModel> Models { get; init; } = new();
    }

    /// <summary>
    /// Spike detector with an optimal linear (FIR) filter learned for each channel
    /// (Franke et al. 2010, doi 10.1007/s10827-009-0163-5); see <see cref="FirDetection"/>.
    /// </summary>
    public class SpikeDetectorFIR : IDetectedSpikes, ISignalFilter, IOnlineDetection
    {
        /// <summary>Default template length, ms: the paper's 47 samples at 32 kHz.</summary>
        public const double DefaultTemplateMs = 1.5;

        /// <summary>
        /// Default training length, s. The paper takes 30 s; 10 s gives a neuron firing at
        /// 1 Hz ten spikes and keeps the training of 4096 channels short.
        /// </summary>
        public const double DefaultTrainingS = 10;

        /// <summary>Default number of template re-estimations from the filter's spikes.</summary>
        public const int DefaultRefinements = 2;

        /// <summary>
        /// Default threshold of the training MTEO, × its median: about 1.4 noise events per
        /// 10 000 samples of high-passed noise, while spikes of 6 σ pass (the paper's 3.5 lets
        /// through about 1 per 100 samples, which its clustering then sets apart).
        /// </summary>
        public const double DefaultMteoMultiplier = 8;

        /// <summary>Default lowest SNR_m of a template (the paper's 0.65).</summary>
        public const double DefaultMinSnr = 0.65;

        /// <summary>Default fixed threshold, when one is chosen instead of the optimal one.</summary>
        public const double DefaultFixedThreshold = 0.5;

        /// <summary>Default high-pass cutoff, Hz (the paper band-passes at 300 Hz – 5 kHz).</summary>
        public const double DefaultCutoffHz = 300;

        /// <summary>Default spike window, ms.</summary>
        public const double DefaultWindowMs = 3;

        /// <summary>Default refractory period, ms: as the Emphasizer's (see its DefaultRefractoryMs).</summary>
        public const double DefaultRefractoryMs = 1.5;

        /// <summary>Default pre/post peak relation: 1 ms before and 2 ms after the peak in a 3 ms window.</summary>
        public const double DefaultPrePostRatio = 0.5;

        /// <summary>Samples read per channel at a time.</summary>
        public const int BlockSamples = 1 << 16;

        private Control? _control;
        private FirSettings? _applied;
        private SignalFilter? _appliedFilter;

        #region IDetectedSpikes

        /// <inheritdoc />
        public string MethodName => "FIR";

        /// <inheritdoc />
        /// <remarks>Setting it, even to the same object (a reopened file), removes detected spikes.</remarks>
        public IBrainRawData? BrainRawData
        {
            get => _rawData;
            set
            {
                _rawData = value;
                ++Generation;
                RecordingChanged?.Invoke(this, EventArgs.Empty);
                Clear();
            }
        }
        private IBrainRawData? _rawData;

        /// <summary>
        /// Incremented whenever <see cref="BrainRawData"/> is set: a result computed for an
        /// older generation belongs to another recording.
        /// </summary>
        public int Generation { get; private set; }

        /// <summary>
        /// Raised when <see cref="BrainRawData"/> is set, before the spikes are removed.
        /// </summary>
        public event EventHandler? RecordingChanged;

        /// <inheritdoc />
        public List<Tuple<string, Type>> Parameters { get; set; } = new()
        {
            Tuple.Create("Template, ms", typeof(double)),
            Tuple.Create("Training, s", typeof(double)),
            Tuple.Create("Refinements", typeof(int)),
            Tuple.Create("Training threshold", typeof(double)),
            Tuple.Create("Min SNR", typeof(double)),
            Tuple.Create("Fixed threshold", typeof(double)),
            Tuple.Create("High-pass, Hz", typeof(double)),
            Tuple.Create("Window size, ms", typeof(double)),
            Tuple.Create("Refractory, ms", typeof(double)),
        };

        /// <summary>Template length, ms.</summary>
        public double TemplateMs { get; set; } = DefaultTemplateMs;

        /// <summary>Training length, s.</summary>
        public double TrainingS { get; set; } = DefaultTrainingS;

        /// <summary>Template re-estimations.</summary>
        public int Refinements { get; set; } = DefaultRefinements;

        /// <summary>Threshold of the training MTEO, × its median.</summary>
        public double MteoMultiplier { get; set; } = DefaultMteoMultiplier;

        /// <summary>Lowest SNR_m of a template.</summary>
        public double MinSnr { get; set; } = DefaultMinSnr;

        /// <summary>Whether <see cref="FixedThreshold"/> is used instead of the optimal threshold of each channel.</summary>
        public bool FixedThresholdEnabled { get; set; }

        /// <summary>Threshold on the filter output (1 = the template's response).</summary>
        public double FixedThreshold { get; set; } = DefaultFixedThreshold;

        /// <summary>High-pass applied when <see cref="HighPassEnabled"/>.</summary>
        public FilterSpec HighPass { get; set; } = FilterSpec.HighPass(DefaultCutoffHz);

        /// <summary>High-pass cutoff, Hz.</summary>
        public double CutoffHz
        {
            get => HighPass.LowHz;
            set => HighPass = HighPass with { LowHz = value };
        }

        /// <summary>Whether the signal is high-pass filtered; without, only its offset is removed.</summary>
        public bool HighPassEnabled { get; set; } = true;

        /// <summary>Spike window, ms.</summary>
        public double WindowMs { get; set; } = DefaultWindowMs;

        /// <summary>Refractory period after a peak, ms.</summary>
        public double RefractoryMs { get; set; } = DefaultRefractoryMs;

        /// <inheritdoc />
        public ushort MinDigitValue { get; set; }

        /// <inheritdoc />
        public ushort MaxDigitValue { get; set; }

        /// <inheritdoc />
        public double MinAnalogValue { get; set; }

        /// <inheritdoc />
        public double MaxAnalogValue { get; set; }

        /// <inheritdoc />
        public double SamplingRate { get; set; }

        /// <inheritdoc />
        public int[] ChannelIdx { get; set; } = Array.Empty<int>();

        /// <inheritdoc />
        public int[] Channels { get; set; } = Array.Empty<int>();

        /// <inheritdoc />
        public double PeekRelation { get; set; } = DefaultPrePostRatio;

        /// <inheritdoc />
        public long[] PeakTimes { get; set; } = Array.Empty<long>();

        /// <inheritdoc />
        public int SpikeSize { get; set; }

        /// <inheritdoc />
        public List<ushort[]> Spikes { get; set; } = new();

        /// <inheritdoc />
        public ISpikesClustered? SpikesClustered { get; set; }

        /// <inheritdoc />
        public ISpikesTrains? SpikesTrains { get; set; }

        /// <inheritdoc />
        public Control Control
        {
            // Created on first use, on the UI thread: plugins are instantiated while loading.
            get => _control ??= new ControlsUI.SpikeDetectionView(new SpikeDetectorFIRControl(this));
            set => throw new NotSupportedException();
        }

        /// <inheritdoc />
        public event IDetectedSpikes.OnDetectedSpikesEventHandler? OnDetectedSpikes;

        #endregion

        /// <summary>Settings of the spikes shown now; null while there are none.</summary>
        public FirSettings? AppliedSettings => _applied;

        /// <summary>Template and filter of each channel of the last detection; empty for loaded spikes.</summary>
        public IReadOnlyDictionary<int, FirModel> Models { get; private set; } = new Dictionary<int, FirModel>();

        #region ISignalFilter
        /// <inheritdoc />
        public string FilterName => _appliedFilter?.Name ?? "";

        /// <inheritdoc />
        public double[]? GetFiltered(IBrainRawData raw, int ch, long start, int count)
        {
            return _appliedFilter is { } f ? RecordingFilter.Filtered(raw, ch, start, count, f) : null;
        }
        #endregion

        /// <summary>
        /// Remove detected spikes.
        /// </summary>
        public void Clear()
        {
            Apply(new FirResult());
        }

        /// <summary>
        /// Detect spikes in <see cref="BrainRawData"/> with the current parameters.
        /// </summary>
        public void Calculate()
        {
            IBrainRawData raw = BrainRawData ?? throw new InvalidOperationException("No recording is open.");
            Apply(Detect(raw, CurrentSettings(raw), Channels, null, CancellationToken.None));
        }

        /// <summary>
        /// Settings from the current parameters for a recording.
        /// </summary>
        public FirSettings CurrentSettings(IBrainRawData raw)
        {
            return FirSettings.FromUserUnits(TemplateMs, TrainingS, Refinements, MteoMultiplier, MinSnr, FixedThresholdEnabled ? FixedThreshold : 0,
                0, WindowMs, RefractoryMs, PeekRelation, raw.SamplingRate, HighPassEnabled ? HighPass : null);
        }

        /// <inheritdoc />
        /// <exception cref="ArgumentException">the stream has more than <see cref="OnlineFirDetector.MaxChannels"/> channels</exception>
        public IOnlineSpikeDetector CreateOnline(StreamFormat format) =>
            new OnlineFirDetector(FirSettings.FromUserUnits(TemplateMs, TrainingS, Refinements, MteoMultiplier, MinSnr, FixedThresholdEnabled ? FixedThreshold : 0,
                0, WindowMs, RefractoryMs, PeekRelation, format.SamplingRate, HighPassEnabled ? HighPass : null), format);

        /// <summary>
        /// Store a detection result in this detector and raise <see cref="OnDetectedSpikes"/>.
        /// </summary>
        public void Apply(FirResult result)
        {
            IBrainRawData? raw = BrainRawData;
            SamplingRate = raw?.SamplingRate ?? 0;
            MinDigitValue = raw?.MinDigitValue ?? 0;
            MaxDigitValue = raw?.MaxDigitValue ?? 0;
            MinAnalogValue = raw?.MinAnalogValue ?? 0;
            MaxAnalogValue = raw?.MaxAnalogValue ?? 0;

            _applied = result.Settings;
            _appliedFilter = _applied is { Filter: { } spec, SamplingRate: > 0 } a ? spec.Design(a.SamplingRate) : null;
            Models = result.Models;
            Channels = result.Channels;
            ChannelIdx = result.ChannelIdx;
            PeakTimes = result.PeakTimes;
            Spikes = result.Spikes;
            SpikeSize = result.Settings?.WindowSamples ?? 0;
            OnDetectedSpikes?.Invoke(this);
        }

        /// <summary>
        /// Prepared samples of a channel: rail samples replaced (and marked), then filtered, or
        /// with no filter their mean removed.
        /// </summary>
        private static double[]? Read(IBrainRawData raw, int ch, long start, int count, SignalFilter? filter, double low, double high, out bool[] invalid, out bool anyInvalid)
        {
            invalid = Array.Empty<bool>();
            anyInvalid = false;
            double[]? x = raw.GetValue(ch, (int)start, count);
            if (x == null) { return null; }
            invalid = new bool[x.Length];
            anyInvalid = RailSamples.Replace(x, low, high, invalid);
            EmphasizerDetection.Prepare(x, filter);
            return x;
        }

        /// <summary>
        /// Detect spikes: first learn the filter of every channel from its first
        /// <see cref="FirSettings.TrainingSamples"/>, then filter the recording block by
        /// block, every channel per block. Safe to call from a background thread.
        /// </summary>
        /// <param name="raw">recording</param>
        /// <param name="settings">detection settings</param>
        /// <param name="channels">chip channels to process; empty or null means all</param>
        /// <param name="progress">progress, 0..100</param>
        /// <param name="cancel">cancellation</param>
        /// <returns>detected spikes; channels that were not recorded are left out</returns>
        public static FirResult Detect(IBrainRawData raw, FirSettings settings, int[]? channels, IProgress<int>? progress, CancellationToken cancel)
        {
            long total = raw.SamplesCnt;
            int[] chs = channels is { Length: > 0 }
                ? channels.Distinct().Order().ToArray()
                : Enumerable.Range(0, (int)(raw.R * raw.C)).ToArray();
            int n = chs.Length;
            int tf = settings.TemplateSamples;
            int window = settings.WindowSamples;
            int pre = settings.PreSamples;
            int post = settings.PostSamples;
            double low = raw.ToAnalog(raw.MinDigitValue), high = raw.ToAnalog(raw.MaxDigitValue);
            var options = new ParallelOptions { CancellationToken = cancel };
            SignalFilter? filter = settings.Filter?.Design(settings.SamplingRate);

            // Progress: training takes the first 30 %, as it reads and processes the most per sample.
            int lastPercent = -1;
            void Report(double fraction)
            {
                int percent = (int)(100 * fraction);
                int seen = Volatile.Read(ref lastPercent);
                if (percent > seen && Interlocked.CompareExchange(ref lastPercent, percent, seen) == seen) { progress?.Report(percent); }
            }

            // Training, per channel.
            var models = new FirModel?[n];
            int trainLength = (int)Math.Min(total, settings.TrainingSamples);
            long trained = 0;
            Parallel.For(0, n, options, k =>
            {
                double[]? x = Read(raw, chs[k], 0, trainLength, filter, low, high, out bool[] invalid, out bool anyInvalid);
                if (x != null)
                {
                    models[k] = FirDetection.Train(x, anyInvalid ? invalid : default, settings);
                }
                Report(0.3 * Interlocked.Increment(ref trained) / n);
            });

            // Detection, block by block.
            int lead = (filter?.LeadSamples ?? 0) + 2 * tf + 1;
            int trail = 2 * tf + 1 + (filter?.TrailSamples ?? 0);
            var nextAllowed = new long[n];
            var peaks = new List<long>[n];
            var waves = new List<ushort[]>[n];
            for (int k = 0; k < n; ++k)
            {
                peaks[k] = new List<long>();
                waves[k] = new List<ushort[]>();
            }
            int[] active = Enumerable.Range(0, n).Where(k => models[k] is { Usable: true }).ToArray();
            long blocks = (total + BlockSamples - 1) / BlockSamples;
            long done = 0;
            for (long blockStart = 0; blockStart < total; blockStart += BlockSamples)
            {
                long blockEnd = Math.Min(total, blockStart + BlockSamples);
                long spanStart = Math.Max(0, blockStart - lead);
                long spanEnd = Math.Min(total, blockEnd + trail);
                int spanLength = (int)(spanEnd - spanStart);

                // Channels are independent: a channel's state is touched only by the thread
                // processing it, and blocks run one after another.
                Parallel.For(0, active.Length, options, () => (Found: new List<long>(), Y: new double[spanLength]), (a, _, buffers) =>
                {
                    int k = active[a];
                    FirModel model = models[k]!;
                    List<long> found = buffers.Found;
                    double[]? x = Read(raw, chs[k], spanStart, spanLength, filter, low, high, out bool[] invalid, out bool anyInvalid);
                    if (x != null)
                    {
                        if (buffers.Y.Length < spanLength) { buffers.Y = new double[spanLength]; }
                        Span<double> y = buffers.Y.AsSpan(0, spanLength);
                        FirDetection.Apply(x, model.Filter, y);
                        int[] bad = FirDetection.InvalidPrefix(anyInvalid ? invalid : default, spanLength);
                        found.Clear();
                        FirDetection.DetectStarts(y, spanLength - tf + 1, bad, spanStart, blockStart, blockEnd,
                            model.Threshold, tf, settings.RefractorySamples, ref nextAllowed[k], found);
                        if (found.Count > 0) { CutWaves(chs[k], found, model.PeakIndex, peaks[k], waves[k]); }
                    }
                    Report(0.3 + 0.7 * Interlocked.Increment(ref done) / Math.Max(1, blocks * active.Length));
                    return buffers;
                }, _ => { });

                void CutWaves(int ch, List<long> starts, int peakIndex, List<long> outPeaks, List<ushort[]> outWaves)
                {
                    // One raw read covers every spike window of this block.
                    long first = starts[0] + peakIndex - pre, last = starts[^1] + peakIndex - pre + window;
                    long rawStart = Math.Max(0, first), rawEnd = Math.Min(total, last);
                    if (rawEnd <= rawStart) { return; }
                    ushort[]? rawBlock = raw.GetRaw(ch, (int)rawStart, (int)(rawEnd - rawStart));
                    if (rawBlock == null) { return; }
                    foreach (long t in starts)
                    {
                        long p = t + peakIndex;
                        long start = p - pre;
                        // A spike whose window does not fit in the recording is dropped.
                        if (start < rawStart || start + window > rawEnd) { continue; }
                        var wave = new ushort[window];
                        Array.Copy(rawBlock, start - rawStart, wave, 0, window);
                        outPeaks.Add(p);
                        outWaves.Add(wave);
                    }
                }
            }
            if (active.Length == 0) { Report(1); }

            var outChannels = new List<int>();
            var outIdx = new List<int>();
            var outPeaks = new List<long>();
            var outWaves = new List<ushort[]>();
            var outModels = new Dictionary<int, FirModel>();
            for (int k = 0; k < n; ++k)
            {
                // A channel is kept if it was recorded.
                if (models[k] == null) { continue; }
                outChannels.Add(chs[k]);
                outModels[chs[k]] = models[k]!;
                outIdx.AddRange(Enumerable.Repeat(chs[k], peaks[k].Count));
                outPeaks.AddRange(peaks[k]);
                outWaves.AddRange(waves[k]);
            }

            return new FirResult
            {
                Settings = settings,
                Channels = outChannels.ToArray(),
                ChannelIdx = outIdx.ToArray(),
                PeakTimes = outPeaks.ToArray(),
                Spikes = outWaves,
                Models = outModels,
            };
        }

        /// <summary>
        /// Result from known spike times (e.g. loaded from a file): waveforms are cut from the
        /// recording; spikes on channels that were not recorded or whose window does not fit
        /// in the recording are dropped.
        /// </summary>
        public static FirResult FromSpikeTimes(IBrainRawData raw, FirSettings settings, int[] channels, long[] peaks)
        {
            if (channels.Length != peaks.Length) { throw new ArgumentException("Channels and peaks differ in length."); }
            int window = settings.WindowSamples;
            var order = Enumerable.Range(0, peaks.Length).OrderBy(i => channels[i]).ThenBy(i => peaks[i]);
            var outChannels = new SortedSet<int>();
            var outIdx = new List<int>();
            var outPeaks = new List<long>();
            var outWaves = new List<ushort[]>();
            foreach (int i in order)
            {
                long start = peaks[i] - settings.PreSamples;
                if (start < 0 || start + window > raw.SamplesCnt) { continue; }
                ushort[]? wave = raw.GetRaw(channels[i], (int)start, window);
                if (wave == null) { continue; }
                outChannels.Add(channels[i]);
                outIdx.Add(channels[i]);
                outPeaks.Add(peaks[i]);
                outWaves.Add(wave);
            }
            return new FirResult
            {
                Settings = settings,
                Channels = outChannels.ToArray(),
                ChannelIdx = outIdx.ToArray(),
                PeakTimes = outPeaks.ToArray(),
                Spikes = outWaves,
            };
        }
    }
}
