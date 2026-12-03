using System.Globalization;

namespace SignalFilters
{
    /// <summary>
    /// FIR design by the window method: a windowed ideal (sinc) response, linear phase, an odd
    /// number of taps. Each edge is where the response is −6 dB (half the amplitude).
    /// </summary>
    public static class FirDesign
    {
        /// <summary>Taps of an FIR filter, symmetric, odd in number.</summary>
        /// <exception cref="ArgumentOutOfRangeException">the transition is too narrow for <see cref="FilterSpec.MaxFirTaps"/> taps</exception>
        public static double[] Taps(FilterSpec spec, double fs)
        {
            int n = spec.Order > 0 ? spec.Order + 1 : AutoTaps(spec, fs);
            double[] w = Window(spec.Window, n, spec.KaiserBeta);
            switch (spec.Band)
            {
                case FilterBand.LowPass:
                    return LowPass(spec.HighHz / fs, w);
                case FilterBand.HighPass:
                    {
                        double[] h = LowPass(spec.LowHz / fs, w);
                        for (int i = 0; i < n; ++i) { h[i] = -h[i]; }
                        h[n / 2] += 1;
                        return h;
                    }
                default:
                    {
                        double[] hi = LowPass(spec.HighHz / fs, w), lo = LowPass(spec.LowHz / fs, w);
                        var h = new double[n];
                        for (int i = 0; i < n; ++i) { h[i] = hi[i] - lo[i]; }
                        // Unit gain at the centre of the band.
                        double centre = Math.PI * (spec.LowHz + spec.HighHz) / fs, gain = 0;
                        for (int i = 0; i < n; ++i) { gain += h[i] * Math.Cos(centre * (i - n / 2)); }
                        for (int i = 0; i < n; ++i) { h[i] /= gain; }
                        return h;
                    }
            }
        }

        /// <summary>
        /// Taps chosen from the narrowest transition: the distance of each edge from 0, from
        /// half the sampling rate and (band-pass) from the other edge.
        /// </summary>
        public static int AutoTaps(FilterSpec spec, double fs)
        {
            double nyquist = fs / 2;
            var edges = new List<double>();
            if (spec.Band != FilterBand.LowPass) { edges.Add(spec.LowHz); }
            if (spec.Band != FilterBand.HighPass) { edges.Add(spec.HighHz); }
            double df = edges.Min(e => Math.Min(e, nyquist - e));
            if (spec.Band == FilterBand.BandPass) { df = Math.Min(df, spec.HighHz - spec.LowHz); }
            double factor = spec.Window switch
            {
                FirWindow.Hamming => 3.3,
                FirWindow.Blackman => 5.5,
                // Kaiser's formula: N − 1 = (A − 7.95) / (14.36·Δf/fs), A the attenuation in dB.
                _ => (spec.KaiserBeta / 0.1102 + 8.7 - 7.95) / 14.36,
            };
            double taps = Math.Ceiling(factor * fs / df);
            if (taps > FilterSpec.MaxFirTaps)
            {
                throw new ArgumentOutOfRangeException(nameof(spec), string.Format(CultureInfo.InvariantCulture,
                    "An FIR {0} needs about {1:0} taps at {2:0} Hz sampling, more than {3}: use an IIR filter.",
                    spec.BandText, taps, fs, FilterSpec.MaxFirTaps));
            }
            int n = Math.Max(3, (int)taps);
            return n % 2 == 0 ? n + 1 : n;
        }

        /// <summary>Window of n samples.</summary>
        public static double[] Window(FirWindow window, int n, double kaiserBeta = 8.6)
        {
            var w = new double[n];
            if (n == 1) { w[0] = 1; return w; }
            double i0Beta = BesselI0(kaiserBeta);
            for (int i = 0; i < n; ++i)
            {
                double phase = 2 * Math.PI * i / (n - 1);
                w[i] = window switch
                {
                    FirWindow.Hamming => 0.54 - 0.46 * Math.Cos(phase),
                    FirWindow.Blackman => 0.42 - 0.5 * Math.Cos(phase) + 0.08 * Math.Cos(2 * phase),
                    _ => BesselI0(kaiserBeta * Math.Sqrt(Math.Max(0, 1 - Math.Pow(2.0 * i / (n - 1) - 1, 2)))) / i0Beta,
                };
            }
            return w;
        }

        /// <summary>Windowed sinc low-pass with cutoff f (cycles per sample), unit gain at DC.</summary>
        private static double[] LowPass(double f, double[] w)
        {
            int n = w.Length, m = n / 2;
            var h = new double[n];
            double sum = 0;
            for (int i = 0; i < n; ++i)
            {
                double t = i - m;
                double sinc = t == 0 ? 2 * f : Math.Sin(2 * Math.PI * f * t) / (Math.PI * t);
                h[i] = sinc * w[i];
                sum += h[i];
            }
            for (int i = 0; i < n; ++i) { h[i] /= sum; }
            return h;
        }

        /// <summary>Modified Bessel function of the first kind, order 0 (power series).</summary>
        private static double BesselI0(double x)
        {
            double sum = 1, term = 1, q = x * x / 4;
            for (int k = 1; k < 500; ++k)
            {
                term *= q / (k * (double)k);
                sum += term;
                if (term < 1e-17 * sum) { break; }
            }
            return sum;
        }
    }
}
