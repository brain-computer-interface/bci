using NeuroInterfaces;
using SignalFilters;

namespace SpikeDetectorEmphasizer
{
    /// <summary>
    /// Result of an Emphasizer detection run.
    /// </summary>
    public sealed class EmphasizerResult
    {
        /// <summary>Settings the run used; null for no result.</summary>
        public EmphasizerSettings? Settings { get; init; }

        /// <summary>Processed channels (chip channels ch = r·C + c).</summary>
        public int[] Channels { get; init; } = Array.Empty<int>();

        /// <summary>Channel of each spike; spikes are grouped by channel, in time order within a channel.</summary>
        public int[] ChannelIdx { get; init; } = Array.Empty<int>();

        /// <summary>Peak position of each spike, samples.</summary>
        public long[] PeakTimes { get; init; } = Array.Empty<long>();

        /// <summary>Raw waveform of each spike: WindowSamples samples starting PreSamples before the peak.</summary>
        public List<ushort[]> Spikes { get; init; } = new();
    }

    /// <summary>
    /// Spike detector: high-pass filter, emphasizer (NEO, ASO or ED) and a threshold at a
    /// multiple of the mean or the median approximation of the emphasized signal
    /// (Oprea, Zhang, Constandinou 2022, doi 10.1101/2022.06.23.497414).
    /// </summary>
    public class SpikeDetectorEmphasizer : IDetectedSpikes, ISignalFilter, IOnlineDetection
    {
        /// <summary>
        /// Default emphasizer. The paper found ED the most accurate, but on simulated recordings
        /// (DeviceSimulator, 20 kHz, white noise) ED with the median p 200 found nothing, while
        /// the MTEO with the block median p 12 found 76% of the spikes at 99% precision.
        /// </summary>
        public const EmphasizerOperator DefaultOperator = EmphasizerOperator.MTEO;

        /// <summary>
        /// Default threshold statistic: the median over the whole block, a steady noise level
        /// (see <see cref="DefaultMultiplier(EmphasizerOperator, ThresholdMethod)"/>).
        /// </summary>
        public const ThresholdMethod DefaultMethod = ThresholdMethod.Block;

        /// <summary>
        /// Default high-pass cutoff, Hz. The paper takes its two-pole filter from Navajas et al. 2014
        /// (J Neurosci Methods 230:51), who found detection better the lower the cutoff (100..900 Hz
        /// tried; 100 Hz best for a causal Bessel, 200 Hz for a Butterworth): a causal filter
        /// distorts the spike, the more so the higher the cutoff. On simulated recordings
        /// (DeviceSimulator) F1 was 91% at 100 Hz and 86% at 300 Hz; at 300 Hz the peak of |x|
        /// jumped to the filter's rebound for 44% of the spikes.
        /// </summary>
        public const double DefaultCutoffHz = 100;

        /// <summary>Default spike window, ms.</summary>
        public const double DefaultWindowMs = 3;

        /// <summary>
        /// Default refractory period, ms. The paper's 1 ms let the causal high-pass's rebound after
        /// a narrow monophasic spike be detected again, about 1.1 ms after it.
        /// </summary>
        public const double DefaultRefractoryMs = 1.5;

        /// <summary>Default pre/post peak relation: 1 ms before and 2 ms after the peak in a 3 ms window.</summary>
        public const double DefaultPrePostRatio = 0.5;

        /// <summary>Samples read per channel at a time.</summary>
        public const int BlockSamples = 1 << 16;

        /// <summary>
        /// Default span of the threshold statistic, ms: the paper's 16 samples (mean) and
        /// 25 samples (median) at 7 kHz.
        /// </summary>
        public static double DefaultThresholdMs(ThresholdMethod method) => method == ThresholdMethod.Mean ? 16 / 7.0 : 25 / 7.0;

        /// <summary>
        /// Default threshold multiplier; it depends on the data and has to be tuned.
        /// </summary>
        /// <remarks>
        /// Mean: every sample of a spike's rise that enters the window raises the threshold
        /// by p/N times its |ψ|, so with p well above N the threshold outruns a gradual rise
        /// and the spike is missed. 20 is near the paper's best A+ED multipliers (Fig. 2a,
        /// N = 16); on white noise ED gives about 2 false detections per 10 000 samples.
        /// Median: the median of medians of |ψ| often lies far below the true median, so it
        /// needs a much larger multiplier; with 200, ED gives about 0.1 false detections per
        /// 10 000 samples of white noise.
        /// </remarks>
        public static double DefaultMultiplier(ThresholdMethod method) => method == ThresholdMethod.Mean ? 20 : 200;

        /// <summary>
        /// Default threshold multiplier for an emphasizer and a threshold statistic.
        /// </summary>
        /// <remarks>
        /// <para>The MTEO is smoothed and divided by its noise level, so its spread is far
        /// smaller than that of the other emphasizers: 12 with the median. With the mean the
        /// smoothing spreads a spike into the window before it and raises the threshold, so the
        /// mean suits the MTEO poorly; low values flood real recordings.</para>
        /// <para>Block: the median over the whole block is a steady noise level, so p is small.
        /// Measured on a 3Brain MEA at 7.7 kHz (high-pass 151 Hz): NEO 20, MTEO 12 give a few
        /// noise detections per channel in 5 s and miss almost none of the spikes clearly above
        /// the noise on an active channel; ED and ASO flood at 20 and miss many at 40, so 30.
        /// Franke et al.'s 3.5 × median for the MTEO floods such a recording.</para>
        /// </remarks>
        public static double DefaultMultiplier(EmphasizerOperator op, ThresholdMethod method) => (op, method) switch
        {
            (_, ThresholdMethod.Block) => op switch { EmphasizerOperator.NEO => 20, EmphasizerOperator.MTEO => 12, _ => 30 },
            (EmphasizerOperator.MTEO, ThresholdMethod.Mean) => 8,
            (EmphasizerOperator.MTEO, _) => 12,
            _ => DefaultMultiplier(method),
        };

        private Control? _control;
        private EmphasizerSettings? _applied;
        private SignalFilter? _appliedFilter;

        #region IDetectedSpikes

        /// <inheritdoc />
        public string MethodName => "Emphasizer";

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
            Tuple.Create("Emphasizer", typeof(EmphasizerOperator)),
            Tuple.Create("Threshold", typeof(ThresholdMethod)),
            Tuple.Create("Multiplier", typeof(double)),
            Tuple.Create("Threshold window, ms", typeof(double)),
            Tuple.Create("High-pass, Hz", typeof(double)),
            Tuple.Create("Window size, ms", typeof(double)),
            Tuple.Create("Refractory, ms", typeof(double)),
        };

        /// <summary>Emphasizer.</summary>
        public EmphasizerOperator Operator { get; set; } = DefaultOperator;

        /// <summary>Threshold statistic.</summary>
        public ThresholdMethod Method { get; set; } = DefaultMethod;

        /// <summary>Threshold multiplier p.</summary>
        public double Multiplier { get; set; } = DefaultMultiplier(DefaultOperator, DefaultMethod);

        /// <summary>Span of the threshold statistic, ms.</summary>
        public double ThresholdMs { get; set; } = DefaultThresholdMs(DefaultMethod);

        /// <summary>High-pass applied when <see cref="HighPassEnabled"/>.</summary>
        /// <remarks>
        /// Default: second-order Butterworth, zero-phase (run forward and backward), which Navajas
        /// et al. recommend against the causal filter's distortion. On simulated recordings with
        /// a 40 µV LFP, F1 was 94% against 91–92% for the same filter run causally.
        /// </remarks>
        public FilterSpec HighPass { get; set; } = FilterSpec.HighPass(DefaultCutoffHz, phase: FilterPhase.ZeroPhase);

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
            get => _control ??= new ControlsUI.SpikeDetectionView(new SpikeDetectorEmphasizerControl(this));
            set => throw new NotSupportedException();
        }

        /// <inheritdoc />
        public event IDetectedSpikes.OnDetectedSpikesEventHandler? OnDetectedSpikes;

        #endregion

        /// <summary>Settings of the spikes shown now; null while there are none.</summary>
        public EmphasizerSettings? AppliedSettings => _applied;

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
            Apply(new EmphasizerResult());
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
        public EmphasizerSettings CurrentSettings(IBrainRawData raw)
        {
            return EmphasizerSettings.FromUserUnits(Operator, Method, Multiplier, ThresholdMs, 0,
                WindowMs, RefractoryMs, PeekRelation, raw.SamplingRate, HighPassEnabled ? HighPass : null);
        }

        /// <inheritdoc />
        public IOnlineSpikeDetector CreateOnline(StreamFormat format) =>
            new OnlineEmphasizerDetector(EmphasizerSettings.FromUserUnits(Operator, Method, Multiplier, ThresholdMs, 0,
                WindowMs, RefractoryMs, PeekRelation, format.SamplingRate, HighPassEnabled ? HighPass : null), format);

        /// <summary>
        /// Store a detection result in this detector and raise <see cref="OnDetectedSpikes"/>.
        /// </summary>
        public void Apply(EmphasizerResult result)
        {
            IBrainRawData? raw = BrainRawData;
            SamplingRate = raw?.SamplingRate ?? 0;
            MinDigitValue = raw?.MinDigitValue ?? 0;
            MaxDigitValue = raw?.MaxDigitValue ?? 0;
            MinAnalogValue = raw?.MinAnalogValue ?? 0;
            MaxAnalogValue = raw?.MaxAnalogValue ?? 0;

            _applied = result.Settings;
            _appliedFilter = _applied is { Filter: { } spec, SamplingRate: > 0 } a ? spec.Design(a.SamplingRate) : null;
            Channels = result.Channels;
            ChannelIdx = result.ChannelIdx;
            PeakTimes = result.PeakTimes;
            Spikes = result.Spikes;
            SpikeSize = result.Settings?.WindowSamples ?? 0;
            OnDetectedSpikes?.Invoke(this);
        }

        /// <summary>
        /// Detect spikes. Reads the recording block by block, every channel per block, so it
        /// can run on a recording of any length; safe to call from a background thread.
        /// </summary>
        /// <param name="raw">recording</param>
        /// <param name="settings">detection settings</param>
        /// <param name="channels">chip channels to process; empty or null means all</param>
        /// <param name="progress">progress, 0..100</param>
        /// <param name="cancel">cancellation</param>
        /// <returns>detected spikes; channels that were not recorded are left out</returns>
        public static EmphasizerResult Detect(IBrainRawData raw, EmphasizerSettings settings, int[]? channels, IProgress<int>? progress, CancellationToken cancel)
        {
            long total = raw.SamplesCnt;
            int[] chs = channels is { Length: > 0 }
                ? channels.Distinct().Order().ToArray()
                : Enumerable.Range(0, (int)(raw.R * raw.C)).ToArray();

            int n = chs.Length;
            int window = settings.WindowSamples;
            int pre = settings.PreSamples;
            int post = settings.PostSamples;
            // Before a block: the filter settles, then the statistic fills (+ the samples before n
            // the emphasizer reads). After it: the peak search of a spike starting at its end
            // (+ the samples after n the emphasizer reads, e.g. x[n+1] of the NEO).
            int reach = EmphasizerDetection.Reach(settings.Operator, settings.SamplingRate);
            SignalFilter? filter = settings.Filter?.Design(settings.SamplingRate);
            int lead = (filter?.LeadSamples ?? 0) + settings.ThresholdSamples + reach;
            int trail = Math.Max(post, reach) + 1 + (filter?.TrailSamples ?? 0);

            var read = new bool[n];
            var recorded = new bool[n];
            var nextAllowed = new long[n];
            var peaks = new List<long>[n];
            var waves = new List<ushort[]>[n];
            double low = raw.ToAnalog(raw.MinDigitValue), high = raw.ToAnalog(raw.MaxDigitValue);
            for (int k = 0; k < n; ++k)
            {
                recorded[k] = true;
                peaks[k] = new List<long>();
                waves[k] = new List<ushort[]>();
            }

            long blocks = (total + BlockSamples - 1) / BlockSamples;
            long doneChannels = 0;
            int lastPercent = -1;
            var options = new ParallelOptions { CancellationToken = cancel };
            for (long blockStart = 0; blockStart < total; blockStart += BlockSamples)
            {
                long blockEnd = Math.Min(total, blockStart + BlockSamples);
                long spanStart = Math.Max(0, blockStart - lead);
                long spanEnd = Math.Min(total, blockEnd + trail);
                int spanLength = (int)(spanEnd - spanStart);

                // Channels are independent: each thread takes channels with its own buffers;
                // a channel's state (nextAllowed, peaks, waves) is touched only by the thread
                // processing it, and blocks run one after another.
                Parallel.For(0, n, options, () => new DetectionBuffers(), (k, _, buffers) =>
                {
                    if (recorded[k])
                    {
                        ProcessChannel(k, buffers);
                    }
                    long done = Interlocked.Increment(ref doneChannels);
                    int percent = (int)(100 * done / (blocks * n));
                    int seen = Volatile.Read(ref lastPercent);
                    if (percent > seen && Interlocked.CompareExchange(ref lastPercent, percent, seen) == seen)
                    {
                        progress?.Report(percent);
                    }
                    return buffers;
                }, _ => { });

                void ProcessChannel(int k, DetectionBuffers buffers)
                {
                    double[]? values = raw.GetValue(chs[k], (int)spanStart, spanLength);
                    if (values == null)
                    {
                        // Not recorded (or out of range): skip the channel from now on.
                        recorded[k] = false;
                        return;
                    }
                    read[k] = true;

                    buffers.Ensure(spanLength);
                    Span<double> x = values;
                    Span<bool> invalid = buffers.Invalid.AsSpan(0, spanLength);
                    bool anyInvalid = RailSamples.Replace(x, low, high, invalid);
                    EmphasizerDetection.Prepare(x, filter);

                    List<long> found = buffers.Found;
                    found.Clear();
                    EmphasizerDetection.Detect(x, anyInvalid ? invalid : default, spanStart, blockStart, blockEnd,
                        settings, ref nextAllowed[k], found, buffers);
                    if (found.Count == 0) { return; }

                    // One raw read covers every spike window of this block; a peak may lie up
                    // to PreSamples before the block's first crossing.
                    long rawStart = Math.Max(0, blockStart - 2 * pre);
                    long rawEnd = Math.Min(total, spanEnd + post);
                    ushort[]? rawBlock = raw.GetRaw(chs[k], (int)rawStart, (int)(rawEnd - rawStart));
                    foreach (long p in found)
                    {
                        long start = p - pre;
                        // A spike whose window does not fit in the recording is dropped.
                        if (rawBlock == null || start < rawStart || start + window > rawEnd) { continue; }
                        var wave = new ushort[window];
                        Array.Copy(rawBlock, start - rawStart, wave, 0, window);
                        peaks[k].Add(p);
                        waves[k].Add(wave);
                    }
                }
            }

            var outChannels = new List<int>();
            var outIdx = new List<int>();
            var outPeaks = new List<long>();
            var outWaves = new List<ushort[]>();
            for (int k = 0; k < n; ++k)
            {
                // A channel is kept if at least its first block was read.
                if (!read[k]) { continue; }
                outChannels.Add(chs[k]);
                outIdx.AddRange(Enumerable.Repeat(chs[k], peaks[k].Count));
                outPeaks.AddRange(peaks[k]);
                outWaves.AddRange(waves[k]);
            }

            return new EmphasizerResult
            {
                Settings = settings,
                Channels = outChannels.ToArray(),
                ChannelIdx = outIdx.ToArray(),
                PeakTimes = outPeaks.ToArray(),
                Spikes = outWaves,
            };
        }

        /// <summary>
        /// Result from known spike times (e.g. loaded from a file): waveforms are cut from the
        /// recording; spikes on channels that were not recorded or whose window does not fit
        /// in the recording are dropped.
        /// </summary>
        public static EmphasizerResult FromSpikeTimes(IBrainRawData raw, EmphasizerSettings settings, int[] channels, long[] peaks)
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
            return new EmphasizerResult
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
