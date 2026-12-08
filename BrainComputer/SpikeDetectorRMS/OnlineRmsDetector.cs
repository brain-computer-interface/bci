using System.Globalization;
using NeuroInterfaces;
using SignalFilters;

namespace SpikeDetectorRMS
{
    /// <summary>
    /// RMS threshold detection on a stream. As <see cref="RmsDetection"/>, but live:
    /// <list type="bullet">
    /// <item>the filter runs forward only (<see cref="FilterPhase.Causal"/>): a zero-phase one
    /// needs samples that have not come yet; an FIR filter's delay is taken off the peaks;</item>
    /// <item>the threshold is k times the RMS of the last whole block (around its mean), not of
    /// the block the spike lies in; until the first block is whole, of all the samples so far,
    /// once there are <see cref="StartWindows"/> windows of them;</item>
    /// <item>a spike is reported when its peak search (the post-peak part of the window from
    /// the crossing) is over: at most <see cref="DelaySamples"/> after its peak.</item>
    /// </list>
    /// Rail samples (dropouts, clipping) are held at the last valid one before filtering.
    /// </summary>
    public sealed class OnlineRmsDetector : IOnlineSpikeDetector
    {
        /// <summary>Windows of samples before the first threshold.</summary>
        public const int StartWindows = 20;

        private readonly RmsSettings _s;
        private readonly Channel[] _channels;
        private readonly double _low, _high;
        private readonly int _filterDelay;
        private double[] _buffer = Array.Empty<double>();
        private long _position;

        /// <summary>A detector for a stream.</summary>
        /// <param name="settings">settings; its filter is run causally</param>
        /// <param name="format">the stream</param>
        public OnlineRmsDetector(RmsSettings settings, StreamFormat format)
        {
            if (settings.SamplingRate != format.SamplingRate) { throw new ArgumentException("The settings are for another sampling rate."); }
            FilterSpec? causal = settings.Filter is { } f ? f with { Phase = FilterPhase.Causal } : null;
            _s = settings with { Filter = causal };
            SignalFilter? filter = causal?.Design(format.SamplingRate);
            _channels = Enumerable.Range(0, format.Channels).Select(_ => new Channel(filter?.CreateStream())).ToArray();
            _filterDelay = _channels.Length > 0 && _channels[0].Filter is { } stream ? stream.DelaySamples : 0;
            _low = format.ToAnalog(format.MinDigit);
            _high = format.ToAnalog(format.MaxDigit);
        }

        /// <summary>Settings, with the filter as it runs.</summary>
        public RmsSettings Settings => _s;

        /// <inheritdoc />
        public string MethodName => "RMS";

        /// <inheritdoc />
        public string Description => string.Format(CultureInfo.InvariantCulture,
            "RMS online: threshold {0} x RMS of the last block of {1} windows, window {2} samples ({3} before the peak), {4}",
            _s.Threshold, _s.BlockWindows, _s.WindowSamples, _s.PreSamples, _s.Filter?.ToString() ?? "no filter");

        /// <inheritdoc />
        public int DelaySamples => Math.Max(1, _s.PostSamples) + _filterDelay;

        /// <summary>The threshold each channel has now, µV; NaN before its first.</summary>
        public double ThresholdOf(int ch) => _channels[ch].Rms > 0 ? _s.Threshold * _channels[ch].Rms : double.NaN;

        /// <inheritdoc />
        public void Process(double[][] chunk, int count, List<OnlineSpike> found)
        {
            if (chunk.Length < _channels.Length) { throw new ArgumentException("A chunk for every channel is needed.", nameof(chunk)); }
            if (_buffer.Length < count) { _buffer = new double[count]; }
            int post = Math.Max(1, _s.PostSamples);
            int window = _s.WindowSamples;
            int block = Math.Max(window, _s.BlockSamples);
            int start = window * StartWindows;
            for (int ch = 0; ch < _channels.Length; ++ch)
            {
                Channel c = _channels[ch];
                Span<double> x = _buffer.AsSpan(0, count);
                chunk[ch].AsSpan(0, count).CopyTo(x);
                if (c.Filter != null)
                {
                    for (int i = 0; i < count; ++i)
                    {
                        if (x[i] <= _low || x[i] >= _high) { x[i] = c.LastValid; } else { c.LastValid = x[i]; }
                    }
                    c.Filter.Process(x, x);
                }
                for (int i = 0; i < count; ++i)
                {
                    long t = _position + i;
                    double v = x[i];
                    // Peak search of a spike under way.
                    if (c.SearchEnd > t)
                    {
                        double d = Math.Abs(v - c.Mean);
                        if (d > c.Best) { c.Best = d; c.BestAt = t; }
                        if (t + 1 == c.SearchEnd) { Report(c, ch, found); }
                    }
                    else if (c.Rms > 0 && t >= c.NextAllowed && Math.Abs(v - c.Mean) > _s.Threshold * c.Rms)
                    {
                        c.Best = Math.Abs(v - c.Mean);
                        c.BestAt = t;
                        c.SearchEnd = t + post;
                        if (post == 1) { Report(c, ch, found); }
                    }

                    // Level of the block, and of everything until the first block is whole.
                    c.Sum += v;
                    c.Squares += v * v;
                    ++c.Count;
                    if (c.Count == block || (!c.HasBlock && c.Count >= start && c.Count % window == 0))
                    {
                        double mean = c.Sum / c.Count;
                        c.Mean = mean;
                        c.Rms = Math.Sqrt(Math.Max(0, c.Squares / c.Count - mean * mean));
                        if (c.Count == block) { c.HasBlock = true; c.Sum = c.Squares = 0; c.Count = 0; }
                    }
                }
            }
            _position += count;
        }

        private void Report(Channel c, int ch, List<OnlineSpike> found)
        {
            long peak = c.BestAt - _filterDelay;
            if (peak >= 0) { found.Add(new OnlineSpike(ch, peak)); }
            c.NextAllowed = c.BestAt + _s.WindowSamples;
            c.SearchEnd = long.MinValue;
        }

        private sealed class Channel(FilterStream? filter)
        {
            public readonly FilterStream? Filter = filter;
            public double LastValid, Mean, Rms, Sum, Squares, Best;
            public long Count, BestAt, NextAllowed, SearchEnd = long.MinValue;
            public bool HasBlock;
        }
    }
}
