namespace SpikeClustering
{
    /// <summary>
    /// Wavelet features of spikes as in Wave_clus (Quiroga, Nadasdy, Ben-Shaul 2004): a
    /// multilevel Haar decomposition of each waveform, then the coefficients whose distribution
    /// over the spikes departs most from a normal one (Lilliefors / Kolmogorov–Smirnov), since
    /// a coefficient that separates neurons has a multimodal distribution.
    /// </summary>
    public static class HaarWavelet
    {
        /// <summary>
        /// Haar decomposition: [approximation of the last level, details of the last level, …,
        /// details of the first level]. An odd sample at the end of a level is dropped.
        /// </summary>
        public static double[] Decompose(ReadOnlySpan<double> x, int levels)
        {
            var details = new List<double[]>();
            double[] a = x.ToArray();
            const double r = 0.70710678118654752; // 1/√2: orthonormal
            for (int level = 0; level < levels && a.Length >= 2; ++level)
            {
                int half = a.Length / 2;
                var next = new double[half];
                var d = new double[half];
                for (int i = 0; i < half; ++i)
                {
                    next[i] = (a[2 * i] + a[2 * i + 1]) * r;
                    d[i] = (a[2 * i] - a[2 * i + 1]) * r;
                }
                details.Add(d);
                a = next;
            }
            var result = new List<double>(a);
            for (int i = details.Count - 1; i >= 0; --i) { result.AddRange(details[i]); }
            return result.ToArray();
        }

        /// <summary>
        /// Indexes of the coefficients least like a normal distribution over the rows, by
        /// decreasing Lilliefors statistic; outliers beyond 3 standard deviations are left out
        /// of each test, as in Wave_clus.
        /// </summary>
        public static int[] SelectCoefficients(IReadOnlyList<double[]> rows, int count)
        {
            int d = rows[0].Length;
            var score = new double[d];
            var column = new List<double>(rows.Count);
            for (int j = 0; j < d; ++j)
            {
                column.Clear();
                foreach (double[] r in rows) { column.Add(r[j]); }
                score[j] = Lilliefors(column);
            }
            return Enumerable.Range(0, d).OrderByDescending(j => score[j]).Take(Math.Clamp(count, 1, d)).ToArray();
        }

        /// <summary>
        /// Kolmogorov–Smirnov distance of values within mean ± 3 SD from the normal
        /// distribution with their own mean and SD; 0 for constant values.
        /// </summary>
        public static double Lilliefors(List<double> values)
        {
            (double mean, double sd) = MeanSd(values);
            if (!(sd > 0)) { return 0; }
            var kept = values.Where(v => Math.Abs(v - mean) <= 3 * sd).ToList();
            (mean, sd) = MeanSd(kept);
            if (kept.Count < 2 || !(sd > 0)) { return 0; }
            kept.Sort();
            double n = kept.Count, dmax = 0;
            for (int i = 0; i < kept.Count; ++i)
            {
                double f = NormalCdf((kept[i] - mean) / sd);
                dmax = Math.Max(dmax, Math.Max((i + 1) / n - f, f - i / n));
            }
            return dmax;
        }

        private static (double Mean, double Sd) MeanSd(List<double> v)
        {
            if (v.Count == 0) { return (0, 0); }
            double m = v.Average();
            double s = 0;
            foreach (double x in v) { s += (x - m) * (x - m); }
            return (m, Math.Sqrt(s / Math.Max(1, v.Count - 1)));
        }

        /// <summary>Standard normal CDF (Abramowitz–Stegun 7.1.26 erf, error below 1.5e-7).</summary>
        internal static double NormalCdf(double z)
        {
            double x = Math.Abs(z) / Math.Sqrt(2);
            double t = 1 / (1 + 0.3275911 * x);
            double erf = 1 - (((((1.061405429 * t - 1.453152027) * t) + 1.421413741) * t - 0.284496736) * t + 0.254829592) * t * Math.Exp(-x * x);
            return z >= 0 ? 0.5 * (1 + erf) : 0.5 * (1 - erf);
        }
    }
}
