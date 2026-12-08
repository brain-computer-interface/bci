using System.Globalization;
using NeuroInterfaces;
using SignalFilters;

namespace SpikeDetectorEmphasizer
{
    /// <summary>
    /// Emphasizer detection on a stream. As <see cref="EmphasizerDetection"/>, sample by sample
    /// as they come, with what a live detector cannot have replaced by what it has:
    /// <list type="bullet">
    /// <item>the filter runs forward only (<see cref="FilterPhase.Causal"/>); an FIR filter's
    /// delay is taken off the peaks; without a filter the mean of the samples so far is
    /// removed;</item>
    /// <item>the mean and median thresholds are as offline: they read only the samples before
    /// the crossing;</item>
    /// <item>the block median, and the noise level of each k of the MTEO, are those of the last
    /// whole block of <see cref="SpikeDetectorEmphasizer.BlockSamples"/> (until then of the
    /// samples so far, once there are <see cref="StartWindows"/> windows of them), taken from
    /// every <see cref="EmphasizerDetection.MteoLevelStride"/>-th sample;</item>
    /// <item>a spike is reported when its peak search is over: at most
    /// <see cref="DelaySamples"/> after its peak.</item>
    /// </list>
    /// Rail samples are held at the last valid one before filtering, not marked.
    /// </summary>
    public sealed class OnlineEmphasizerDetector : IOnlineSpikeDetector
    {
        /// <summary>Windows of samples before the first block-wide level.</summary>
        public const int StartWindows = 20;

        private const int Stride = EmphasizerDetection.MteoLevelStride;

        private readonly EmphasizerSettings _s;
        private readonly Channel[] _channels;
        private readonly double _low, _high;
        private readonly int _filterDelay, _reach, _medianLevels;
        private readonly int[] _ks;
        private readonly double[][] _windows;

        /// <summary>A detector for a stream.</summary>
        /// <param name="settings">settings; its filter is run causally</param>
        /// <param name="format">the stream</param>
        public OnlineEmphasizerDetector(EmphasizerSettings settings, StreamFormat format)
        {
            if (settings.SamplingRate != format.SamplingRate) { throw new ArgumentException("The settings are for another sampling rate."); }
            FilterSpec? causal = settings.Filter is { } f ? f with { Phase = FilterPhase.Causal } : null;
            _s = settings with { Filter = causal };
            if (_s.Method == ThresholdMethod.Median)
            {
                for (long p = 1; p < _s.ThresholdSamples; p *= 5) { ++_medianLevels; }
                long pow = 1;
                for (int k = 0; k < _medianLevels; ++k) { pow *= 5; }
                if (pow != _s.ThresholdSamples) { throw new ArgumentException("The median spans a power of 5 samples."); }
            }
            _ks = _s.Operator == EmphasizerOperator.MTEO ? EmphasizerDetection.MteoK(_s.SamplingRate) : Array.Empty<int>();
            _windows = _ks.Select(k => Enumerable.Range(0, 4 * k + 1).Select(j => 0.54 - 0.46 * Math.Cos(Math.PI * j / (2 * k))).ToArray()).ToArray();
            _reach = EmphasizerDetection.Reach(_s.Operator, _s.SamplingRate);
            SignalFilter? filter = causal?.Design(format.SamplingRate);
            _channels = Enumerable.Range(0, format.Channels).Select(_ => new Channel(filter?.CreateStream(), _ks.Length, _medianLevels, _s.ThresholdSamples)).ToArray();
            _filterDelay = _channels.Length > 0 && _channels[0].Filter is { } stream ? stream.DelaySamples : 0;
            _low = format.ToAnalog(format.MinDigit);
            _high = format.ToAnalog(format.MaxDigit);
        }

        /// <summary>Settings, with the filter as it runs.</summary>
        public EmphasizerSettings Settings => _s;

        /// <inheritdoc />
        public string MethodName => "Emphasizer";

        /// <inheritdoc />
        public string Description => string.Format(CultureInfo.InvariantCulture,
            "Emphasizer online: {0}, threshold {1} x {2} of |psi|{3}, window {4} samples ({5} before the peak), refractory {6} samples, {7}",
            _s.Operator, _s.Multiplier, _s.Method,
            _s.Method == ThresholdMethod.Block ? " of the last block" : $" over {_s.ThresholdSamples} samples",
            _s.WindowSamples, _s.PreSamples, _s.RefractorySamples, _s.Filter?.ToString() ?? "no filter");

        /// <inheritdoc />
        /// <remarks>
        /// The crossing is known once the emphasizer has the samples after it (its reach), the
        /// peak once the window after the crossing is in; the peak lies at most the pre-peak
        /// part of the window before the crossing.
        /// </remarks>
        public int DelaySamples => _s.PreSamples + Math.Max(Math.Max(1, _s.PostSamples), _reach + 1) + _filterDelay;

        /// <inheritdoc />
        public void Process(double[][] chunk, int count, List<OnlineSpike> found)
        {
            if (chunk.Length < _channels.Length) { throw new ArgumentException("A chunk for every channel is needed.", nameof(chunk)); }
            if (_channels.Length <= 4)
            {
                for (int ch = 0; ch < _channels.Length; ++ch) { Run(ch, chunk[ch], count); }
            }
            else
            {
                Parallel.For(0, _channels.Length, ch => Run(ch, chunk[ch], count));
            }
            for (int ch = 0; ch < _channels.Length; ++ch)
            {
                foreach (long p in _channels[ch].Found) { found.Add(new OnlineSpike(ch, p)); }
                _channels[ch].Found.Clear();
            }
        }

        private void Run(int ch, double[] samples, int count)
        {
            Channel c = _channels[ch];
            int margin = count + _s.PreSamples + _s.PostSamples + 3 * _reach + 64;
            c.X.Reserve(margin);
            c.Psi.Reserve(margin + _s.ThresholdSamples);
            c.Stat.Reserve(margin + _s.ThresholdSamples);
            foreach (SampleRing t in c.Teo) { t.Reserve(margin); }
            if (c.Buffer.Length < count) { c.Buffer = new double[count]; }

            // The samples, filtered.
            Span<double> x = c.Buffer.AsSpan(0, count);
            samples.AsSpan(0, count).CopyTo(x);
            for (int i = 0; i < count; ++i)
            {
                if (x[i] <= _low || x[i] >= _high) { x[i] = c.LastValid; } else { c.LastValid = x[i]; }
            }
            if (c.Filter != null) { c.Filter.Process(x, x); }
            for (int i = 0; i < count; ++i)
            {
                double v = x[i];
                if (c.Filter == null)
                {
                    // Without a filter, the offset: the mean so far.
                    c.Sum += v;
                    v -= c.Sum / (c.X.End + 1);
                }
                c.X.Add(v);
            }

            // ψ and the statistic of every sample whose neighbours have come.
            while (c.Psi.End + _reach < c.X.End) { Emphasize(c, c.Psi.End); }

            Detect(c);
        }

        private void Emphasize(Channel c, long n)
        {
            SampleRing x = c.X;
            double psi;
            switch (_s.Operator)
            {
                case EmphasizerOperator.MTEO:
                    psi = 0;
                    for (int q = 0; q < _ks.Length; ++q)
                    {
                        int k = _ks[q];
                        SampleRing teo = c.Teo[q];
                        while (teo.End <= n + 2 * k)
                        {
                            long m = teo.End;
                            teo.Add(m >= k ? x[m] * x[m] - x[m - k] * x[m + k] : 0);
                        }
                        if (n < _reach) { continue; }
                        double[] w = _windows[q];
                        double smooth = 0;
                        long b = n - 2 * k;
                        for (int j = 0; j < w.Length; ++j) { smooth += w[j] * teo[b + j]; }
                        if (n % Stride == 0) { Gather(c.KLevels[q], Math.Abs(smooth), c); }
                        if (c.KLevels[q].Value > 0) { psi = Math.Max(psi, smooth / c.KLevels[q].Value); }
                    }
                    break;
                case EmphasizerOperator.NEO:
                    psi = n == 0 ? 0 : Math.Abs(x[n] * x[n] - x[n - 1] * x[n + 1]);
                    break;
                case EmphasizerOperator.ASO:
                    psi = n == 0 ? 0 : Math.Abs(x[n] * (x[n] - x[n - 1]));
                    break;
                default:
                    double d = n == 0 ? 0 : x[n] - x[n - 1];
                    psi = d * d;
                    break;
            }

            // The statistic of n reads ψ before n only.
            int N = _s.ThresholdSamples;
            double stat;
            switch (_s.Method)
            {
                case ThresholdMethod.Mean:
                    stat = n >= N ? c.Sum2 / N : double.NaN;
                    c.Sum2 += psi;
                    if (n >= N) { c.Sum2 -= c.Psi[n - N]; }
                    break;
                case ThresholdMethod.Median:
                    stat = n >= N ? c.Medians[^1][n - N] : double.NaN;
                    break;
                default:
                    stat = c.Block.Value;
                    break;
            }
            c.Psi.Add(psi);
            c.Stat.Add(stat);

            if (_s.Method == ThresholdMethod.Median)
            {
                // Median of medians, one value of each level per sample: level k at j covers ψ[j..j+5^k).
                long span = 1;
                for (int k = 0; k < _medianLevels; ++k)
                {
                    SampleRing below = k == 0 ? c.Psi : c.Medians[k - 1];
                    long j = n - (5 * span - 1);
                    if (j >= 0)
                    {
                        c.Medians[k].Add(EmphasizerDetection.Median5(below[j], below[j + span], below[j + 2 * span], below[j + 3 * span], below[j + 4 * span]));
                    }
                    span *= 5;
                }
            }
            else if (_s.Method == ThresholdMethod.Block && n % Stride == 0)
            {
                Gather(c.Block, psi, c);
            }
        }

        /// <summary>
        /// Gather a value for a level: the median of a whole block (then gather anew); before
        /// the first block, of the values so far, once there are enough, again each time they
        /// have grown by an eighth.
        /// </summary>
        private void Gather(LevelState l, double value, Channel c)
        {
            l.Values.Add((float)value);
            int full = Math.Max(1, SpikeDetectorEmphasizer.BlockSamples / Stride);
            int n = l.Values.Count;
            if (n < full && (l.Whole || n < Math.Max(Math.Max(1, StartWindows * _s.WindowSamples / Stride), l.Next))) { return; }
            if (c.Scratch.Length < n) { c.Scratch = new double[full]; }
            for (int i = 0; i < n; ++i) { c.Scratch[i] = l.Values[i]; }
            l.Value = EmphasizerDetection.Select(c.Scratch.AsSpan(0, n), n / 2);
            l.Next = n + Math.Max(1, n / 8);
            if (n >= full) { l.Whole = true; l.Values.Clear(); }
        }

        /// <summary>A noise level and the values it is taken from.</summary>
        private sealed class LevelState
        {
            public readonly List<float> Values = new();
            public double Value = double.NaN;
            public bool Whole;
            public int Next;
        }

        /// <summary>Crossings, peaks and the spikes' ends as far as ψ and the samples have come.</summary>
        private void Detect(Channel c)
        {
            double p = _s.Multiplier;
            int post = Math.Max(1, _s.PostSamples);
            while (true)
            {
                switch (c.Mode)
                {
                    case Mode.Search:
                        if (c.Cursor < c.NextAllowed) { c.Cursor = c.NextAllowed; }
                        if (c.Cursor >= c.Psi.End) { return; }
                        double thr = p * c.Stat[c.Cursor];
                        if (thr > 0 && c.Psi[c.Cursor] > thr) { c.Mode = Mode.Peak; c.Crossing = c.Cursor; }
                        else { ++c.Cursor; }
                        break;

                    case Mode.Peak:
                        long to = c.Crossing + post;
                        if (c.X.End < to) { return; }
                        long first = Math.Max(Math.Max(0, c.Crossing - _s.PreSamples), c.NextAllowed);
                        int length = (int)(to - first);
                        if (c.Window.Length < length) { c.Window = new double[length]; }
                        for (int i = 0; i < length; ++i) { c.Window[i] = c.X[first + i]; }
                        long peak = first + EmphasizerDetection.LeadingPeak(c.Window, 0, length, EmphasizerDetection.DetectionPhaseShare);
                        if (peak - _filterDelay >= 0) { c.Found.Add(peak - _filterDelay); }
                        c.NextAllowed = Math.Max(peak + Math.Max(1, _s.RefractorySamples), c.Crossing + 1);
                        c.Cursor = c.NextAllowed;
                        c.Mode = Mode.Extend;
                        break;

                    default:
                        // The spike lasts while |ψ| stays above the threshold.
                        if (c.Cursor >= c.Psi.End) { return; }
                        if (p * c.Stat[c.Cursor] < c.Psi[c.Cursor]) { ++c.Cursor; }
                        else { c.NextAllowed = c.Cursor; c.Mode = Mode.Search; }
                        break;
                }
            }
        }

        private enum Mode { Search, Peak, Extend }

        private sealed class Channel
        {
            public readonly FilterStream? Filter;
            public readonly SampleRing X = new(256), Psi = new(256), Stat = new(256);
            public readonly SampleRing[] Teo, Medians;
            public readonly LevelState[] KLevels;
            public readonly LevelState Block = new();
            public readonly List<long> Found = new();
            public double[] Buffer = Array.Empty<double>(), Window = Array.Empty<double>(), Scratch = Array.Empty<double>();
            public double LastValid, Sum, Sum2;
            public Mode Mode;
            public long Cursor, NextAllowed, Crossing;

            public Channel(FilterStream? filter, int ks, int medianLevels, int thresholdSamples)
            {
                Filter = filter;
                Teo = Enumerable.Range(0, ks).Select(_ => new SampleRing(256)).ToArray();
                KLevels = Enumerable.Range(0, ks).Select(_ => new LevelState()).ToArray();
                Medians = Enumerable.Range(0, medianLevels).Select(_ => new SampleRing(thresholdSamples + 64)).ToArray();
            }
        }
    }
}
