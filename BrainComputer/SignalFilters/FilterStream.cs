namespace SignalFilters
{
    /// <summary>
    /// Causal filtering of a live stream, chunk by chunk: the output equals a causal
    /// <see cref="SignalFilter.Apply"/> of everything seen so far. Not thread-safe: one per channel.
    /// An FIR stream is delayed by <see cref="DelaySamples"/>; long kernels go through the FFT
    /// with the chunk as the block, so larger chunks are cheaper per sample.
    /// </summary>
    public sealed class FilterStream
    {
        private readonly Biquad[]? _sections;
        private readonly double[] _z1 = Array.Empty<double>(), _z2 = Array.Empty<double>();
        private readonly Convolution? _convolution;
        private double[] _history = Array.Empty<double>();
        private double[] _buffer = Array.Empty<double>();
        private bool _started;

        internal FilterStream(Biquad[] sections)
        {
            _sections = sections;
            _z1 = new double[sections.Length];
            _z2 = new double[sections.Length];
        }

        internal FilterStream(Convolution convolution)
        {
            _convolution = convolution;
            _history = new double[convolution.Length - 1];
        }

        /// <summary>Delay of the output, samples: (taps − 1) / 2 for FIR, 0 for IIR.</summary>
        public int DelaySamples => _convolution == null ? 0 : (_convolution.Length - 1) / 2;

        /// <summary>
        /// Filter the next chunk; <paramref name="y"/> may be <paramref name="x"/>. The first
        /// sample ever seen is taken as the level before the stream, as in <see cref="SignalFilter.Apply"/>.
        /// </summary>
        public void Process(ReadOnlySpan<double> x, Span<double> y)
        {
            if (y.Length < x.Length) { throw new ArgumentException("Output too short.", nameof(y)); }
            if (x.Length == 0) { return; }
            if (!_started) { Start(x[0]); }

            if (_sections != null)
            {
                for (int s = 0; s < _sections.Length; ++s)
                {
                    Biquad q = _sections[s];
                    double z1 = _z1[s], z2 = _z2[s];
                    ReadOnlySpan<double> src = s == 0 ? x : y;
                    for (int i = 0; i < x.Length; ++i)
                    {
                        double v = src[i];
                        double o = q.B0 * v + z1;
                        z1 = q.B1 * v - q.A1 * o + z2;
                        z2 = q.B2 * v - q.A2 * o;
                        y[i] = o;
                    }
                    _z1[s] = z1;
                    _z2[s] = z2;
                }
                return;
            }

            int h = _history.Length;
            int total = h + x.Length;
            if (_buffer.Length < total) { _buffer = new double[total]; }
            _history.CopyTo(_buffer, 0);
            x.CopyTo(_buffer.AsSpan(h));
            // The last taps − 1 inputs are the next chunk's history.
            _buffer.AsSpan(total - h, h).CopyTo(_history);
            _convolution!.Valid(_buffer.AsSpan(0, total), y[..x.Length]);
        }

        /// <summary>Forget the past: the next sample starts the stream again.</summary>
        public void Reset() => _started = false;

        private void Start(double level)
        {
            _started = true;
            if (_sections != null)
            {
                double u = level;
                for (int s = 0; s < _sections.Length; ++s)
                {
                    (_z1[s], _z2[s]) = SignalFilter.SteadyState(_sections[s], u);
                    u *= _sections[s].DcGain;
                }
            }
            else
            {
                Array.Fill(_history, level);
            }
        }
    }
}
