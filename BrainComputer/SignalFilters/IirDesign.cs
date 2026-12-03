using System.Numerics;

namespace SignalFilters
{
    /// <summary>
    /// One second-order section, direct form II transposed:
    /// y = b0·x + z1; z1 ← b1·x − a1·y + z2; z2 ← b2·x − a2·y (a first-order one has b2 = a2 = 0).
    /// </summary>
    public readonly record struct Biquad(double B0, double B1, double B2, double A1, double A2)
    {
        /// <summary>Gain for a constant input; infinite if the section blocks nothing at DC and has a pole at 1.</summary>
        public double DcGain => (B0 + B1 + B2) / (1 + A1 + A2);

        /// <summary>Response at a normalized angular frequency ω (rad/sample).</summary>
        public Complex Response(double omega)
        {
            Complex z1 = Complex.FromPolarCoordinates(1, -omega), z2 = z1 * z1;
            return (B0 + B1 * z1 + B2 * z2) / (1 + A1 * z1 + A2 * z2);
        }
    }

    /// <summary>
    /// IIR design as scipy.signal does it: analog low-pass prototype (zeros, poles, gain),
    /// transformed to the band with prewarped edges, bilinear transform, second-order sections.
    /// </summary>
    public static class IirDesign
    {
        /// <summary>Sections of an IIR filter.</summary>
        public static Biquad[] Sections(FilterSpec spec, double fs)
        {
            var (z, p, k) = spec.Family == FilterFamily.Bessel ? BesselPrototype(spec.Order) : ButterworthPrototype(spec.Order);
            double Warp(double hz) => 2 * fs * Math.Tan(Math.PI * hz / fs);
            switch (spec.Band)
            {
                case FilterBand.LowPass:
                    (z, p, k) = LowPassToLowPass(z, p, k, Warp(spec.HighHz));
                    break;
                case FilterBand.HighPass:
                    (z, p, k) = LowPassToHighPass(z, p, k, Warp(spec.LowHz));
                    break;
                default:
                    double w1 = Warp(spec.LowHz), w2 = Warp(spec.HighHz);
                    (z, p, k) = LowPassToBandPass(z, p, k, Math.Sqrt(w1 * w2), w2 - w1);
                    break;
            }
            (z, p, k) = Bilinear(z, p, k, fs);
            return ToSections(z, p, k);
        }

        /// <summary>Butterworth prototype: poles on the unit circle in the left half plane, −3 dB at 1 rad/s.</summary>
        public static (List<Complex> Z, List<Complex> P, double K) ButterworthPrototype(int n)
        {
            var p = new List<Complex>();
            for (int i = 0; i < n; ++i)
            {
                p.Add(Complex.Exp(Complex.ImaginaryOne * Math.PI * (2 * i + n + 1) / (2 * n)));
            }
            return (new List<Complex>(), p, 1);
        }

        /// <summary>
        /// Bessel prototype: roots of the reverse Bessel polynomial, scaled so that the
        /// magnitude is −3 dB at 1 rad/s (scipy's norm='mag'); unit gain at DC.
        /// </summary>
        public static (List<Complex> Z, List<Complex> P, double K) BesselPrototype(int n)
        {
            // θ_n(s) = Σ a_k s^k, a_k = (2n − k)! / (2^(n − k) k! (n − k)!); a_n = 1.
            var a = new double[n + 1];
            for (int i = 0; i <= n; ++i)
            {
                a[i] = Factorial(2 * n - i) / (Math.Pow(2, n - i) * Factorial(i) * Factorial(n - i));
            }
            List<Complex> roots = PolynomialRoots(a);

            // |H(jw)|² = a0² / |θ(jw)|² falls monotonically: find where it is ½.
            double Mag2(double w)
            {
                Complex s = new(0, w), v = Complex.Zero;
                for (int i = n; i >= 0; --i) { v = v * s + a[i]; }
                return a[0] * a[0] / (v.Real * v.Real + v.Imaginary * v.Imaginary);
            }
            double lo = 0, hi = 1;
            while (Mag2(hi) > 0.5) { hi *= 2; }
            for (int it = 0; it < 200; ++it)
            {
                double mid = (lo + hi) / 2;
                if (Mag2(mid) > 0.5) { lo = mid; } else { hi = mid; }
            }
            double wc = (lo + hi) / 2;

            var p = roots.Select(r => r / wc).ToList();
            Complex prod = Complex.One;
            foreach (Complex r in p) { prod *= -r; }
            return (new List<Complex>(), p, prod.Real);
        }

        /// <summary>Low-pass prototype to a low-pass with cutoff ω₀ (rad/s).</summary>
        public static (List<Complex>, List<Complex>, double) LowPassToLowPass(List<Complex> z, List<Complex> p, double k, double wo)
        {
            int degree = p.Count - z.Count;
            return (z.Select(v => v * wo).ToList(), p.Select(v => v * wo).ToList(), k * Math.Pow(wo, degree));
        }

        /// <summary>Low-pass prototype to a high-pass with cutoff ω₀ (rad/s).</summary>
        public static (List<Complex>, List<Complex>, double) LowPassToHighPass(List<Complex> z, List<Complex> p, double k, double wo)
        {
            int degree = p.Count - z.Count;
            var zh = z.Select(v => wo / v).ToList();
            zh.AddRange(Enumerable.Repeat(Complex.Zero, degree));
            Complex num = Complex.One, den = Complex.One;
            foreach (Complex v in z) { num *= -v; }
            foreach (Complex v in p) { den *= -v; }
            return (zh, p.Select(v => wo / v).ToList(), k * (num / den).Real);
        }

        /// <summary>Low-pass prototype to a band-pass centred at ω₀ with bandwidth bw (rad/s).</summary>
        public static (List<Complex>, List<Complex>, double) LowPassToBandPass(List<Complex> z, List<Complex> p, double k, double wo, double bw)
        {
            int degree = p.Count - z.Count;
            List<Complex> Split(List<Complex> v)
            {
                var half = v.Select(x => x * bw / 2).ToList();
                var r = half.Select(x => x + Complex.Sqrt(x * x - wo * wo)).ToList();
                r.AddRange(half.Select(x => x - Complex.Sqrt(x * x - wo * wo)));
                return r;
            }
            var zb = Split(z);
            zb.AddRange(Enumerable.Repeat(Complex.Zero, degree));
            return (zb, Split(p), k * Math.Pow(bw, degree));
        }

        /// <summary>Bilinear transform with s = 2·fs·(z − 1)/(z + 1).</summary>
        public static (List<Complex>, List<Complex>, double) Bilinear(List<Complex> z, List<Complex> p, double k, double fs)
        {
            double fs2 = 2 * fs;
            int degree = p.Count - z.Count;
            var zz = z.Select(v => (fs2 + v) / (fs2 - v)).ToList();
            zz.AddRange(Enumerable.Repeat(new Complex(-1, 0), degree));
            Complex num = Complex.One, den = Complex.One;
            foreach (Complex v in z) { num *= fs2 - v; }
            foreach (Complex v in p) { den *= fs2 - v; }
            return (zz, p.Select(v => (fs2 + v) / (fs2 - v)).ToList(), k * (num / den).Real);
        }

        /// <summary>
        /// Group digital zeros and poles into second-order sections with real coefficients:
        /// conjugate pairs together, real ones two by two (one left over makes a first-order
        /// section). The gain goes into the first section.
        /// </summary>
        public static Biquad[] ToSections(List<Complex> z, List<Complex> p, double k)
        {
            if (z.Count != p.Count) { throw new ArgumentException("A digital filter here has as many zeros as poles."); }
            List<(double C1, double C2, bool Second)> zs = Quadratics(z), ps = Quadratics(p);
            // A first-order zero factor goes with the first-order pole factor.
            int zFirst = zs.FindIndex(q => !q.Second), pFirst = ps.FindIndex(q => !q.Second);
            if (zFirst >= 0 && pFirst >= 0) { (zs[zFirst], zs[^1]) = (zs[^1], zs[zFirst]); (ps[pFirst], ps[^1]) = (ps[^1], ps[pFirst]); }

            var sections = new Biquad[ps.Count];
            for (int i = 0; i < ps.Count; ++i)
            {
                var (b1, b2, _) = zs[i];
                var (a1, a2, _) = ps[i];
                double g = i == 0 ? k : 1;
                sections[i] = new Biquad(g, g * b1, g * b2, a1, a2);
            }
            return sections;
        }

        /// <summary>
        /// Factors 1 + c1·z⁻¹ + c2·z⁻² of the roots: conjugate pairs, then real roots two by two
        /// (one left over gives 1 + c1·z⁻¹, Second false).
        /// </summary>
        private static List<(double C1, double C2, bool Second)> Quadratics(List<Complex> roots)
        {
            var result = new List<(double, double, bool)>();
            var complex = new List<Complex>();
            var real = new List<double>();
            foreach (Complex r in roots)
            {
                if (Math.Abs(r.Imaginary) <= 1e-10 * Math.Max(1, r.Magnitude)) { real.Add(r.Real); }
                else if (r.Imaginary > 0) { complex.Add(r); }
            }
            // Pairs nearest the unit circle last: they have the highest gain.
            foreach (Complex r in complex.OrderBy(c => c.Magnitude))
            {
                result.Add((-2 * r.Real, r.Real * r.Real + r.Imaginary * r.Imaginary, true));
            }
            real.Sort();
            for (int i = 0; i + 1 < real.Count; i += 2)
            {
                result.Add((-(real[i] + real[i + 1]), real[i] * real[i + 1], true));
            }
            if (real.Count % 2 == 1) { result.Add((-real[^1], 0, false)); }
            int expected = (roots.Count + 1) / 2;
            if (result.Count != expected) { throw new InvalidOperationException("Roots do not come in conjugate pairs."); }
            return result;
        }

        /// <summary>Roots of a polynomial Σ c_k s^k with c_n = 1 (Durand–Kerner).</summary>
        private static List<Complex> PolynomialRoots(double[] c)
        {
            int n = c.Length - 1;
            var roots = new Complex[n];
            var seed = new Complex(0.4, 0.9);
            for (int i = 0; i < n; ++i) { roots[i] = Complex.Pow(seed, i); }
            Complex Eval(Complex s)
            {
                Complex v = Complex.Zero;
                for (int i = n; i >= 0; --i) { v = v * s + c[i]; }
                return v;
            }
            for (int it = 0; it < 1000; ++it)
            {
                double change = 0;
                for (int i = 0; i < n; ++i)
                {
                    Complex den = Complex.One;
                    for (int j = 0; j < n; ++j) { if (j != i) { den *= roots[i] - roots[j]; } }
                    Complex step = Eval(roots[i]) / den;
                    roots[i] -= step;
                    change = Math.Max(change, step.Magnitude);
                }
                if (change < 1e-15) { break; }
            }
            // Clean conjugate pairs: real roots exactly real, pairs exactly conjugate.
            var result = new List<Complex>();
            var used = new bool[n];
            for (int i = 0; i < n; ++i)
            {
                if (used[i]) { continue; }
                used[i] = true;
                if (Math.Abs(roots[i].Imaginary) < 1e-9) { result.Add(new Complex(roots[i].Real, 0)); continue; }
                int mate = Enumerable.Range(0, n).Where(j => !used[j])
                    .OrderBy(j => (roots[j] - Complex.Conjugate(roots[i])).Magnitude).First();
                used[mate] = true;
                Complex mean = (roots[i] + Complex.Conjugate(roots[mate])) / 2;
                result.Add(mean);
                result.Add(Complex.Conjugate(mean));
            }
            return result;
        }

        private static double Factorial(int n)
        {
            double f = 1;
            for (int i = 2; i <= n; ++i) { f *= i; }
            return f;
        }
    }
}
