namespace CultureTraining
{
    /// <summary>A test's p-values.</summary>
    /// <param name="Greater">one-sided: the first sample is larger</param>
    /// <param name="TwoSided">either way</param>
    /// <param name="Exact">whether by enumeration (else the normal approximation)</param>
    public readonly record struct TestResult(double Greater, double TwoSided, bool Exact);

    /// <summary>
    /// Rank tests for few cultures, where a t-test's normality cannot be trusted: exact by
    /// enumerating every arrangement for small samples, ties included.
    /// </summary>
    public static class RankTests
    {
        /// <summary>Largest sample (pairs, or both samples together) tested exactly.</summary>
        public const int ExactLimit = 20;

        /// <summary>
        /// Wilcoxon signed-rank test of pairs (a[i], b[i]), e.g. the same culture with and
        /// without something. Pairs with no difference are left out; NaN pairs too.
        /// </summary>
        public static TestResult SignedRank(IReadOnlyList<double> a, IReadOnlyList<double> b)
        {
            if (a.Count != b.Count) { throw new ArgumentException("The samples must be paired."); }
            double[] d = a.Zip(b, (x, y) => x - y).Where(x => !double.IsNaN(x) && x != 0).ToArray();
            int n = d.Length;
            if (n == 0) { return new TestResult(1, 1, true); }
            double[] rank = Ranks(d.Select(Math.Abs).ToArray());
            double w = Enumerable.Range(0, n).Where(i => d[i] > 0).Sum(i => rank[i]);
            double total = rank.Sum();
            if (n <= ExactLimit)
            {
                // Every sign pattern is equally likely under no difference.
                long greater = 0, extreme = 0, count = 1L << n;
                double centre = total / 2, dev = Math.Abs(w - centre) - 1e-9;
                for (long mask = 0; mask < count; ++mask)
                {
                    double s = 0;
                    for (int i = 0; i < n; ++i) { if ((mask >> i & 1) != 0) { s += rank[i]; } }
                    if (s >= w - 1e-9) { ++greater; }
                    if (Math.Abs(s - centre) >= dev) { ++extreme; }
                }
                return new TestResult((double)greater / count, (double)extreme / count, true);
            }
            double mean = total / 2, sd = Math.Sqrt(rank.Sum(r => r * r) / 4);
            return Normal(w, mean, sd);
        }

        /// <summary>Mann–Whitney (Wilcoxon rank-sum) test of two independent samples. NaN values are left out.</summary>
        public static TestResult RankSum(IReadOnlyList<double> a, IReadOnlyList<double> b)
        {
            double[] x = a.Where(v => !double.IsNaN(v)).ToArray(), y = b.Where(v => !double.IsNaN(v)).ToArray();
            int n = x.Length, m = y.Length;
            if (n == 0 || m == 0) { return new TestResult(1, 1, true); }
            double[] rank = Ranks(x.Concat(y).ToArray());
            double w = rank.Take(n).Sum();
            double centre = n * (n + m + 1) / 2.0;
            if (n + m <= ExactLimit)
            {
                // Every choice of n of the pooled ranks for the first sample is equally likely.
                long greater = 0, extreme = 0, count = 0;
                double dev = Math.Abs(w - centre) - 1e-9;
                int all = n + m;
                for (long mask = 0; mask < 1L << all; ++mask)
                {
                    if (System.Numerics.BitOperations.PopCount((ulong)mask) != n) { continue; }
                    double s = 0;
                    for (int i = 0; i < all; ++i) { if ((mask >> i & 1) != 0) { s += rank[i]; } }
                    ++count;
                    if (s >= w - 1e-9) { ++greater; }
                    if (Math.Abs(s - centre) >= dev) { ++extreme; }
                }
                return new TestResult((double)greater / count, (double)extreme / count, true);
            }
            double meanRank = (n + m + 1) / 2.0;
            double variance = (double)n * m / ((n + m) * (n + m - 1.0)) * rank.Sum(r => (r - meanRank) * (r - meanRank));
            return Normal(w, centre, Math.Sqrt(variance));
        }

        /// <summary>Ranks from 1, ties sharing their mean rank.</summary>
        public static double[] Ranks(double[] values)
        {
            int[] order = Enumerable.Range(0, values.Length).OrderBy(i => values[i]).ToArray();
            double[] rank = new double[values.Length];
            for (int start = 0; start < order.Length;)
            {
                int end = start;
                while (end + 1 < order.Length && values[order[end + 1]] == values[order[start]]) { ++end; }
                double r = (start + end) / 2.0 + 1;
                for (int k = start; k <= end; ++k) { rank[order[k]] = r; }
                start = end + 1;
            }
            return rank;
        }

        private static TestResult Normal(double w, double mean, double sd)
        {
            if (sd <= 0) { return new TestResult(1, 1, false); }
            double z = (w - mean) / sd;
            return new TestResult(UpperTail(z), Math.Min(1, 2 * UpperTail(Math.Abs(z))), false);
        }

        /// <summary>P(Z ≥ z) for a standard normal Z.</summary>
        internal static double UpperTail(double z) => 0.5 * Erfc(z / Math.Sqrt(2));

        // Numerical Recipes' erfc, relative error below 1.2e-7.
        private static double Erfc(double x)
        {
            double z = Math.Abs(x), t = 1 / (1 + 0.5 * z);
            double r = t * Math.Exp(-z * z - 1.26551223 + t * (1.00002368 + t * (0.37409196 + t * (0.09678418 + t * (-0.18628806
                + t * (0.27886807 + t * (-1.13520398 + t * (1.48851587 + t * (-0.82215223 + t * 0.17087277)))))))));
            return x >= 0 ? r : 2 - r;
        }
    }
}
