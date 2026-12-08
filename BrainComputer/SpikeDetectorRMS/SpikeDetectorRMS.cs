using NeuroInterfaces;
using SignalFilters;

namespace SpikeDetectorRMS
{
    /// <summary>
    /// Result of an RMS detection run.
    /// </summary>
    public sealed class RmsResult
    {
        /// <summary>Settings the run used.</summary>
        public RmsSettings Settings { get; init; }

        /// <summary>Processed channels (chip channels ch = r·C + c).</summary>
        public int[] Channels { get; init; } = Array.Empty<int>();

        /// <summary>Median block RMS of each processed channel, parallel to <see cref="Channels"/>.</summary>
        public double[] ChannelRms { get; init; } = Array.Empty<double>();

        /// <summary>Channel of each spike; spikes are grouped by channel, in time order within a channel.</summary>
        public int[] ChannelIdx { get; init; } = Array.Empty<int>();

        /// <summary>Peak position of each spike, samples.</summary>
        public long[] PeakTimes { get; init; } = Array.Empty<long>();

        /// <summary>Raw waveform of each spike: <see cref="RmsSettings.WindowSamples"/> samples starting PreSamples before the peak.</summary>
        public List<ushort[]> Spikes { get; init; } = new();

        /// <summary>Mean and RMS of every block of each processed channel; empty for loaded spike times.</summary>
        public Dictionary<int, SignalLevel[]> Levels { get; init; } = new();
    }

    /// <summary>
    /// Spike detector: threshold at k·RMS of the (high-pass filtered) signal, RMS estimated per block.
    /// </summary>
    public class SpikeDetectorRMS : IDetectedSpikes, ISignalLevels, ISignalFilter, IOnlineDetection
    {
        private Dictionary<int, SignalLevel[]> _levels = new();

        /// <inheritdoc />
        public double LevelsThreshold { get; private set; }

        /// <inheritdoc />
        public IReadOnlyList<SignalLevel> GetLevels(int ch)
        {
            return _levels.TryGetValue(ch, out var levels) ? levels : Array.Empty<SignalLevel>();
        }

        /// <summary>Default threshold, multiples of RMS.</summary>
        public const double DefaultThreshold = 5;

        /// <summary>Default spike window, ms.</summary>
        public const double DefaultWindowMs = 3;

        /// <summary>Default block size, windows.</summary>
        public const int DefaultBlockWindows = 1000;

        /// <summary>Default pre/post peak relation: 1 ms before and 2 ms after the peak in a 3 ms window.</summary>
        public const double DefaultPrePostRatio = 0.5;

        /// <summary>
        /// Default high-pass cutoff, Hz. Without a high-pass a slow LFP raises the block RMS: on
        /// simulated recordings an LFP of 40 µV halved the spikes found, 100 µV left 1%. Lower than
        /// the other detectors' 300 Hz, which cuts into the spike: there F1 was 82% at 300 Hz and
        /// 90% at 100 Hz, with the peak within a sample of the true one.
        /// </summary>
        public const double DefaultCutoffHz = 100;

        private RmsSettings? _applied;
        private SignalFilter? _appliedFilter;

        private Control? _control;

        /// <summary>
        /// Constructor
        /// </summary>
        public SpikeDetectorRMS()
        {
        }

        #region IDetectedSpikes

        /// <inheritdoc />
        public string MethodName => "RMS";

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
            Tuple.Create("Threshold, RMS", typeof(double)),
            Tuple.Create("Window size, ms", typeof(double)),
            Tuple.Create("Block size, windows", typeof(int)),
            Tuple.Create("High-pass, Hz", typeof(double)),
        };

        /// <summary>Threshold, multiples of RMS.</summary>
        public double Threshold { get; set; } = DefaultThreshold;

        /// <summary>Spike window, ms.</summary>
        public double WindowMs { get; set; } = DefaultWindowMs;

        /// <summary>Block over which RMS is estimated, windows.</summary>
        public int BlockWindows { get; set; } = DefaultBlockWindows;

        /// <summary>High-pass applied before detection when <see cref="HighPassEnabled"/>.</summary>
        /// <remarks>
        /// Default: second-order Butterworth, zero-phase (run forward and backward). On simulated
        /// recordings with a 40 µV LFP, F1 was 96% against 90% for the same filter run causally,
        /// whose phase shift moves and flattens the spike.
        /// </remarks>
        public FilterSpec HighPass { get; set; } = FilterSpec.HighPass(DefaultCutoffHz, phase: FilterPhase.ZeroPhase);

        /// <summary>High-pass cutoff, Hz.</summary>
        public double CutoffHz
        {
            get => HighPass.LowHz;
            set => HighPass = HighPass with { LowHz = value };
        }

        /// <summary>Whether the signal is high-pass filtered before detection.</summary>
        public bool HighPassEnabled { get; set; } = true;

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

        /// <summary>Median block RMS of each channel in <see cref="Channels"/> after detection.</summary>
        public double[] ChannelRms { get; private set; } = Array.Empty<double>();

        /// <inheritdoc />
        public double PeekRelation { get; set; } = DefaultPrePostRatio;

        /// <inheritdoc />
        public long[] PeakTimes { get; set; } = Array.Empty<long>();

        /// <inheritdoc />
        public int SpikeSize { get; set; }

        /// <summary>Samples of each spike before its peak.</summary>
        public int PreSamples { get; private set; }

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
            get => _control ??= new ControlsUI.SpikeDetectionView(new SpikeDetectorRMSControl(this));
            set => throw new NotSupportedException();
        }

        /// <inheritdoc />
        public event IDetectedSpikes.OnDetectedSpikesEventHandler? OnDetectedSpikes;

        #endregion

        /// <summary>
        /// Remove detected spikes.
        /// </summary>
        public void Clear()
        {
            Apply(new RmsResult());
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
        public RmsSettings CurrentSettings(IBrainRawData raw)
        {
            return RmsSettings.FromUserUnits(Threshold, WindowMs, BlockWindows, PeekRelation, raw.SamplingRate,
                filter: HighPassEnabled ? HighPass : null);
        }

        /// <inheritdoc />
        /// <remarks>The parameters of the window; the high-pass runs forward only (<see cref="OnlineRmsDetector"/>).</remarks>
        public IOnlineSpikeDetector CreateOnline(StreamFormat format) =>
            new OnlineRmsDetector(RmsSettings.FromUserUnits(Threshold, WindowMs, BlockWindows, PeekRelation, format.SamplingRate,
                filter: HighPassEnabled ? HighPass : null), format);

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
        /// Store a detection result in this detector and raise <see cref="OnDetectedSpikes"/>.
        /// </summary>
        public void Apply(RmsResult result)
        {
            IBrainRawData? raw = BrainRawData;
            SamplingRate = raw?.SamplingRate ?? 0;
            MinDigitValue = raw?.MinDigitValue ?? 0;
            MaxDigitValue = raw?.MaxDigitValue ?? 0;
            MinAnalogValue = raw?.MinAnalogValue ?? 0;
            MaxAnalogValue = raw?.MaxAnalogValue ?? 0;

            Channels = result.Channels;
            ChannelRms = result.ChannelRms;
            ChannelIdx = result.ChannelIdx;
            PeakTimes = result.PeakTimes;
            Spikes = result.Spikes;
            _levels = result.Levels;
            _applied = result.Channels.Length > 0 ? result.Settings : null;
            _appliedFilter = _applied is { Filter: { } spec, SamplingRate: > 0 } a ? spec.Design(a.SamplingRate) : null;
            LevelsThreshold = result.Settings.Threshold;
            SpikeSize = result.Settings.WindowSamples;
            PreSamples = result.Settings.PreSamples;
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
        public static RmsResult Detect(IBrainRawData raw, RmsSettings settings, int[]? channels, IProgress<int>? progress, CancellationToken cancel)
        {
            long total = raw.SamplesCnt;
            int[] chs = channels is { Length: > 0 }
                ? channels.Distinct().Order().ToArray()
                : Enumerable.Range(0, (int)(raw.R * raw.C)).ToArray();

            int n = chs.Length;
            int window = settings.WindowSamples;
            int pre = settings.PreSamples;
            int post = settings.PostSamples;
            int blockSamples = Math.Max(window, settings.BlockSamples);
            // With a filter, each block is read with samples around it for the filter to be exact there.
            SignalFilter? filter = settings.Filter?.Design(settings.SamplingRate);
            int settle = filter?.LeadSamples ?? 0;
            int trail = filter?.TrailSamples ?? 0;
            double low = raw.ToAnalog(raw.MinDigitValue), high = raw.ToAnalog(raw.MaxDigitValue);

            var recorded = new bool[n];
            var nextAllowed = new long[n];
            var peaks = new List<long>[n];
            var waves = new List<ushort[]>[n];
            var levels = new List<SignalLevel>[n];
            for (int k = 0; k < n; ++k)
            {
                recorded[k] = true;
                peaks[k] = new List<long>();
                waves[k] = new List<ushort[]>();
                levels[k] = new List<SignalLevel>();
            }

            var found = new List<long>();
            int lastPercent = -1;
            for (long blockStart = 0; blockStart < total; blockStart += blockSamples)
            {
                int cnt = (int)Math.Min(blockSamples, total - blockStart);
                // Look-ahead into the next block, so a spike starting at the block's end keeps its real peak.
                int ahead = (int)Math.Min(post, total - blockStart - cnt);
                for (int k = 0; k < n; ++k)
                {
                    cancel.ThrowIfCancellationRequested();
                    if (!recorded[k]) { continue; }

                    long spanStart = Math.Max(0, blockStart - settle);
                    long spanEnd = Math.Min(total, blockStart + cnt + ahead + trail);
                    double[]? values = raw.GetValue(chs[k], (int)spanStart, (int)(spanEnd - spanStart));
                    if (values == null)
                    {
                        // Not recorded (or out of range): skip the channel from now on.
                        recorded[k] = false;
                        continue;
                    }
                    if (filter != null)
                    {
                        // Rail samples (dropouts, clipping) would make the filter ring: hold the last valid one.
                        RailSamples.Replace(values, low, high);
                        filter.Apply(values, values);
                    }
                    ReadOnlySpan<double> block = values.AsSpan((int)(blockStart - spanStart), cnt + ahead);

                    found.Clear();
                    double rms = RmsDetection.Detect(block, cnt, blockStart, settings, ref nextAllowed[k], found, out double mean);
                    levels[k].Add(new SignalLevel(blockStart, blockStart + cnt, mean, rms));
                    if (found.Count == 0) { continue; }

                    // One raw read covers every spike window of this block.
                    long rawStart = Math.Max(0, blockStart - pre);
                    // Peaks lie before blockStart + cnt + ahead; their windows end at most post samples later.
                    long rawEnd = Math.Min(total, blockStart + cnt + ahead + post);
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

                int percent = (int)(100 * (blockStart + cnt) / total);
                if (percent != lastPercent)
                {
                    lastPercent = percent;
                    progress?.Report(percent);
                }
            }

            var outChannels = new List<int>();
            var outRms = new List<double>();
            var outIdx = new List<int>();
            var outPeaks = new List<long>();
            var outWaves = new List<ushort[]>();
            var outLevels = new Dictionary<int, SignalLevel[]>();
            for (int k = 0; k < n; ++k)
            {
                // A channel is kept if at least its first block was read.
                if (levels[k].Count == 0) { continue; }
                outChannels.Add(chs[k]);
                outRms.Add(Median(levels[k].Select(l => l.Rms).ToList()));
                outLevels[chs[k]] = levels[k].ToArray();
                outIdx.AddRange(Enumerable.Repeat(chs[k], peaks[k].Count));
                outPeaks.AddRange(peaks[k]);
                outWaves.AddRange(waves[k]);
            }

            return new RmsResult
            {
                Settings = settings,
                Channels = outChannels.ToArray(),
                ChannelRms = outRms.ToArray(),
                ChannelIdx = outIdx.ToArray(),
                PeakTimes = outPeaks.ToArray(),
                Spikes = outWaves,
                Levels = outLevels,
            };
        }

        /// <summary>
        /// Result from known spike times (e.g. loaded from a file): waveforms are cut from the
        /// recording; spikes on channels that were not recorded or whose window does not fit
        /// in the recording are dropped. RMS is unknown (NaN).
        /// </summary>
        public static RmsResult FromSpikeTimes(IBrainRawData raw, RmsSettings settings, int[] channels, long[] peaks)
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
            return new RmsResult
            {
                Settings = settings,
                Channels = outChannels.ToArray(),
                ChannelRms = Enumerable.Repeat(double.NaN, outChannels.Count).ToArray(),
                ChannelIdx = outIdx.ToArray(),
                PeakTimes = outPeaks.ToArray(),
                Spikes = outWaves,
            };
        }

        private static double Median(List<double> values)
        {
            var sorted = values.Order().ToArray();
            int m = sorted.Length / 2;
            return sorted.Length % 2 == 1 ? sorted[m] : (sorted[m - 1] + sorted[m]) / 2;
        }
    }
}
