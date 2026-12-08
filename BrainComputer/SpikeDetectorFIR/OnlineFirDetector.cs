using System.Globalization;
using NeuroInterfaces;
using SignalFilters;
using SpikeDetectorEmphasizer;

namespace SpikeDetectorFIR
{
    /// <summary>
    /// FIR detection on a stream (<see cref="FirDetection"/>), for a few channels: each
    /// channel's filter is learned from its first <see cref="FirSettings.TrainingSamples"/>
    /// (no spike is reported before; the read that completes them takes the training's time),
    /// then run on every sample after them as it comes. As offline but:
    /// <list type="bullet">
    /// <item>the high-pass runs forward only (<see cref="FilterPhase.Causal"/>), in training as
    /// after; an FIR filter's delay is taken off the peaks; without a filter the mean of the
    /// samples so far is removed;</item>
    /// <item>a spike is reported when the filter output's run above the threshold, at most a
    /// template long, is over: at most <see cref="DelaySamples"/> after its peak;</item>
    /// <item>rail samples are held at the last valid one before filtering, not marked.</item>
    /// </list>
    /// </summary>
    public sealed class OnlineFirDetector : IOnlineSpikeDetector
    {
        /// <summary>
        /// Most channels a stream may have: each learns a filter of its own and runs it on
        /// every sample, which live keeps up for a few channels only.
        /// </summary>
        public const int MaxChannels = 8;

        private readonly FirSettings _s;
        private readonly Channel[] _channels;
        private readonly double _low, _high;
        private readonly int _filterDelay;

        /// <summary>A detector for a stream.</summary>
        /// <param name="settings">settings; its filter is run causally</param>
        /// <param name="format">the stream</param>
        /// <exception cref="ArgumentException">the stream has more than <see cref="MaxChannels"/> channels, or another sampling rate</exception>
        public OnlineFirDetector(FirSettings settings, StreamFormat format)
        {
            if (format.Channels > MaxChannels)
            {
                throw new ArgumentException($"FIR detection runs live on at most {MaxChannels} channels (it learns and runs a filter for each); "
                    + $"this stream has {format.Channels}. Use the RMS or Emphasizer detector for it.");
            }
            if (settings.SamplingRate != format.SamplingRate) { throw new ArgumentException("The settings are for another sampling rate."); }
            FilterSpec? causal = settings.Filter is { } f ? f with { Phase = FilterPhase.Causal } : null;
            _s = settings with { Filter = causal };
            SignalFilter? filter = causal?.Design(format.SamplingRate);
            _channels = Enumerable.Range(0, format.Channels).Select(_ => new Channel(filter?.CreateStream(), _s.TrainingSamples)).ToArray();
            _filterDelay = _channels.Length > 0 && _channels[0].Filter is { } stream ? stream.DelaySamples : 0;
            _low = format.ToAnalog(format.MinDigit);
            _high = format.ToAnalog(format.MaxDigit);
        }

        /// <summary>Settings, with the filter as it runs.</summary>
        public FirSettings Settings => _s;

        /// <summary>Each channel's template and filter; null until its training is over.</summary>
        public IReadOnlyList<FirModel?> Models => _channels.Select(c => c.Model).ToArray();

        /// <inheritdoc />
        public string MethodName => "FIR";

        /// <inheritdoc />
        public string Description => string.Format(CultureInfo.InvariantCulture,
            "FIR online: template {0} samples learned from the first {1} samples of each channel, {2}, window {3} samples ({4} before the peak), refractory {5} samples, {6}",
            _s.TemplateSamples, _s.TrainingSamples, _s.AutoThreshold ? "optimal threshold" : $"threshold {_s.FixedThreshold}",
            _s.WindowSamples, _s.PreSamples, _s.RefractorySamples, _s.Filter?.ToString() ?? "no filter");

        /// <inheritdoc />
        /// <remarks>The output at t needs the template's samples from t; the run above the threshold lasts a template at most.</remarks>
        public int DelaySamples => 2 * _s.TemplateSamples + _filterDelay;

        /// <inheritdoc />
        public void Process(double[][] chunk, int count, List<OnlineSpike> found)
        {
            if (chunk.Length < _channels.Length) { throw new ArgumentException("A chunk for every channel is needed.", nameof(chunk)); }
            Parallel.For(0, _channels.Length, ch => Run(_channels[ch], chunk[ch], count));
            for (int ch = 0; ch < _channels.Length; ++ch)
            {
                foreach (long p in _channels[ch].Found) { found.Add(new OnlineSpike(ch, p)); }
                _channels[ch].Found.Clear();
            }
        }

        private void Run(Channel c, double[] samples, int count)
        {
            int tf = _s.TemplateSamples;
            c.X.Reserve(count + 3 * tf + 64);
            c.Y.Reserve(count + 3 * tf + 64);
            if (c.Buffer.Length < count) { c.Buffer = new double[count]; }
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
                    c.Sum += v;
                    v -= c.Sum / (c.X.End + 1);
                }
                if (c.Training != null) { c.Training[c.X.End] = v; }
                c.X.Add(v);
                if (c.Training != null && c.X.End == c.Training.Length)
                {
                    c.Model = FirDetection.Train(c.Training, default, _s);
                    c.Training = null;
                    // The output from the last training sample on, so the first crossing after it is seen.
                    c.Cursor = Math.Max(0, c.X.End - 1);
                    c.Y.Skip(c.Cursor);
                }
            }
            if (c.Model is not { Usable: true } model) { return; }

            double[] f = model.Filter;
            while (c.Y.End + tf <= c.X.End)
            {
                long t = c.Y.End;
                double y = 0;
                for (int j = 0; j < tf; ++j) { y += f[j] * c.X[t + j]; }
                c.Y.Add(y);
            }
            Detect(c, model);
        }

        private void Detect(Channel c, FirModel model)
        {
            int tf = _s.TemplateSamples;
            double thr = model.Threshold;
            long start = c.Y.Start;
            while (true)
            {
                if (!c.InRun)
                {
                    if (c.Cursor < c.NextAllowed) { c.Cursor = c.NextAllowed; }
                    if (c.Cursor >= c.Y.End) { return; }
                    long i = c.Cursor;
                    bool crossing = c.Y[i] > thr && (i == start || c.Y[i - 1] <= thr);
                    if (crossing && i > start) { c.InRun = true; c.Crossing = i; c.Peak = i; c.Scan = i + 1; }
                    else { ++c.Cursor; }
                    continue;
                }
                // The largest output while it stays above, a template long at most.
                while (c.Scan < c.Crossing + tf)
                {
                    if (c.Scan >= c.Y.End) { return; }
                    double v = c.Y[c.Scan];
                    if (v <= thr) { break; }
                    if (v > c.Y[c.Peak]) { c.Peak = c.Scan; }
                    ++c.Scan;
                }
                long peak = c.Peak + model.PeakIndex - _filterDelay;
                if (peak >= 0) { c.Found.Add(peak); }
                c.NextAllowed = Math.Max(c.Peak + Math.Max(1, _s.RefractorySamples), c.Crossing + 1);
                c.Cursor = c.NextAllowed;
                c.InRun = false;
            }
        }

        /// <summary>Output of the filter: y[t] from <see cref="Start"/> on.</summary>
        private sealed class Output
        {
            private readonly SampleRing _ring = new(256);

            public long Start { get; private set; }
            public long End => Start + _ring.End;
            public double this[long t] => _ring[t - Start];
            public void Add(double v) => _ring.Add(v);
            public void Reserve(int capacity) => _ring.Reserve(capacity);

            /// <summary>Begin at <paramref name="t"/> (before any output).</summary>
            public void Skip(long t) => Start = t;
        }

        private sealed class Channel(FilterStream? filter, int training)
        {
            public readonly FilterStream? Filter = filter;
            public readonly SampleRing X = new(256);
            public readonly Output Y = new();
            public readonly List<long> Found = new();
            public double[]? Training = new double[training];
            public double[] Buffer = Array.Empty<double>();
            public FirModel? Model;
            public double LastValid, Sum;
            public bool InRun;
            public long Cursor, NextAllowed, Crossing, Peak, Scan;
        }
    }
}
