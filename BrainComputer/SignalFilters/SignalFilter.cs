using System.Numerics;

namespace SignalFilters
{
    /// <summary>
    /// A filter designed for a sampling rate (<see cref="FilterSpec.Design"/>). Immutable and
    /// thread-safe: filter a span with <see cref="Apply"/>, a live stream with
    /// <see cref="CreateStream"/>.
    /// </summary>
    public sealed class SignalFilter
    {
        /// <summary>A transient smaller than this part of a step is taken as settled.</summary>
        public const double SettleTolerance = 1e-10;

        private readonly Biquad[] _sections = Array.Empty<Biquad>();
        private readonly double[] _taps = Array.Empty<double>();
        private readonly Convolution? _convolution;
        private readonly int _settle;

        internal SignalFilter(FilterSpec spec, double samplingRate, Biquad[] sections)
        {
            Spec = spec;
            SamplingRate = samplingRate;
            _sections = sections;
            _settle = SettlingSamples(sections);
        }

        internal SignalFilter(FilterSpec spec, double samplingRate, double[] taps)
        {
            Spec = spec;
            SamplingRate = samplingRate;
            _taps = taps;
            _convolution = new Convolution(taps);
            _settle = taps.Length - 1;
        }

        /// <summary>What the filter is.</summary>
        public FilterSpec Spec { get; }

        /// <summary>Sampling rate, Hz.</summary>
        public double SamplingRate { get; }

        /// <summary>E.g. "high-pass 100 Hz (Butterworth, order 2)".</summary>
        public string Name => Spec.ToString();

        /// <summary>Second-order sections of an IIR filter; empty for FIR.</summary>
        public IReadOnlyList<Biquad> Sections => _sections;

        /// <summary>Taps of an FIR filter; empty for IIR.</summary>
        public IReadOnlyList<double> Taps => _taps;

        /// <summary>
        /// Samples before a span that <see cref="Apply"/> needs for its output there to be as if
        /// the whole recording had been filtered: an IIR filter settles, an FIR one fills its taps.
        /// </summary>
        public int LeadSamples => Spec.Phase == FilterPhase.ZeroPhase && !Spec.IsIir ? _settle / 2 : _settle;

        /// <summary>Samples after a span that <see cref="Apply"/> needs: none for a causal filter.</summary>
        public int TrailSamples => Spec.Phase == FilterPhase.ZeroPhase ? (Spec.IsIir ? _settle : _settle / 2) : 0;

        /// <summary>
        /// Delay of the output, samples: (taps − 1) / 2 for a causal FIR filter, 0 otherwise
        /// (a causal IIR filter has no constant delay).
        /// </summary>
        public int DelaySamples => !Spec.IsIir && Spec.Phase == FilterPhase.Causal ? _taps.Length / 2 : 0;

        /// <summary>
        /// Filter a span; <paramref name="y"/> may be <paramref name="x"/>. Before the span the
        /// signal is taken as constant at x[0], after it at its last sample, so a DC offset
        /// gives no transient; read <see cref="LeadSamples"/> and <see cref="TrailSamples"/>
        /// more to make the edges exact.
        /// </summary>
        public void Apply(ReadOnlySpan<double> x, Span<double> y)
        {
            if (y.Length < x.Length) { throw new ArgumentException("Output too short.", nameof(y)); }
            if (x.Length == 0) { return; }
            if (Spec.IsIir)
            {
                y = y[..x.Length];
                RunSections(_sections, x, y);
                if (Spec.Phase == FilterPhase.ZeroPhase)
                {
                    y.Reverse();
                    RunSections(_sections, y, y);
                    y.Reverse();
                }
                return;
            }

            int n = _taps.Length;
            int before = Spec.Phase == FilterPhase.ZeroPhase ? n / 2 : n - 1;
            int after = n - 1 - before;
            var padded = new double[x.Length + n - 1];
            padded.AsSpan(0, before).Fill(x[0]);
            x.CopyTo(padded.AsSpan(before));
            padded.AsSpan(before + x.Length, after).Fill(x[^1]);
            _convolution!.Valid(padded, y[..x.Length]);
        }

        /// <summary>Filtered copy of a span.</summary>
        public double[] Apply(ReadOnlySpan<double> x)
        {
            var y = new double[x.Length];
            Apply(x, y);
            return y;
        }

        /// <summary>A causal filter for a live stream, starting with no history.</summary>
        public FilterStream CreateStream() => Spec.IsIir ? new FilterStream(_sections) : new FilterStream(_convolution!);

        /// <summary>
        /// Response of <see cref="Apply"/> at a frequency: a causal filter's own, |H|² for a
        /// zero-phase IIR filter, a causal FIR one advanced by its delay for zero-phase FIR.
        /// </summary>
        public Complex Response(double hz)
        {
            double omega = 2 * Math.PI * hz / SamplingRate;
            Complex h;
            if (Spec.IsIir)
            {
                h = Complex.One;
                foreach (Biquad s in _sections) { h *= s.Response(omega); }
                if (Spec.Phase == FilterPhase.ZeroPhase) { h = h * Complex.Conjugate(h); }
                return h;
            }
            h = Complex.Zero;
            int m = _taps.Length / 2;
            int shift = Spec.Phase == FilterPhase.ZeroPhase ? m : 0;
            for (int k = 0; k < _taps.Length; ++k)
            {
                h += _taps[k] * Complex.FromPolarCoordinates(1, -omega * (k - shift));
            }
            return h;
        }

        /// <summary>|<see cref="Response"/>|.</summary>
        public double Magnitude(double hz) => Response(hz).Magnitude;

        /// <inheritdoc />
        public override string ToString() => Name;

        /// <summary>
        /// Run sections in cascade, each starting in the steady state for a constant input x[0].
        /// </summary>
        internal static void RunSections(Biquad[] sections, ReadOnlySpan<double> x, Span<double> y)
        {
            double u = x[0];
            bool first = true;
            foreach (Biquad s in sections)
            {
                var (z1, z2) = SteadyState(s, u);
                u *= s.DcGain;
                ReadOnlySpan<double> src = first ? x : y;
                first = false;
                double b0 = s.B0, b1 = s.B1, b2 = s.B2, a1 = s.A1, a2 = s.A2;
                for (int i = 0; i < src.Length; ++i)
                {
                    double v = src[i];
                    double o = b0 * v + z1;
                    z1 = b1 * v - a1 * o + z2;
                    z2 = b2 * v - a2 * o;
                    y[i] = o;
                }
            }
        }

        /// <summary>State (z1, z2) of a section that has seen a constant input u for ever.</summary>
        internal static (double Z1, double Z2) SteadyState(Biquad s, double u)
        {
            double y = s.DcGain * u;
            return ((s.B1 + s.B2) * u - (s.A1 + s.A2) * y, s.B2 * u - s.A2 * y);
        }

        /// <summary>Samples for the slowest pole to decay below <see cref="SettleTolerance"/>.</summary>
        private static int SettlingSamples(Biquad[] sections)
        {
            double r = 0;
            foreach (Biquad s in sections)
            {
                double disc = s.A1 * s.A1 - 4 * s.A2;
                if (disc < 0) { r = Math.Max(r, Math.Sqrt(s.A2)); }
                else
                {
                    double sq = Math.Sqrt(disc);
                    r = Math.Max(r, Math.Max(Math.Abs((-s.A1 + sq) / 2), Math.Abs((-s.A1 - sq) / 2)));
                }
            }
            if (r <= 0) { return 1; }
            if (r >= 1) { throw new InvalidOperationException("The filter is unstable."); }
            return (int)Math.Ceiling(Math.Log(SettleTolerance) / Math.Log(r));
        }
    }
}
