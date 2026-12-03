namespace SpikeClustering
{
    /// <summary>Result of k-means.</summary>
    /// <param name="Labels">cluster of each point, 0..K−1, numbered by decreasing size</param>
    /// <param name="Centers">cluster centres</param>
    /// <param name="Inertia">sum of squared distances to the centres</param>
    public sealed record KMeansResult(int[] Labels, double[][] Centers, double Inertia)
    {
        /// <summary>Number of clusters.</summary>
        public int K => Centers.Length;
    }

    /// <summary>
    /// k-means (Lloyd) with k-means++ starts; the number of clusters can be chosen by the mean
    /// silhouette.
    /// </summary>
    public static class KMeans
    {
        /// <summary>Best of several runs.</summary>
        /// <param name="points">points of equal dimension</param>
        /// <param name="k">clusters; at most the number of points</param>
        /// <param name="seed">random seed: equal inputs give equal results</param>
        /// <param name="restarts">runs from different starts; the one with the least inertia is kept</param>
        public static KMeansResult Fit(IReadOnlyList<double[]> points, int k, int seed = 1, int restarts = 10)
        {
            int n = points.Count;
            if (n == 0) { throw new ArgumentException("No points.", nameof(points)); }
            k = Math.Clamp(k, 1, n);
            var rnd = new Random(seed);
            KMeansResult? best = null;
            for (int r = 0; r < restarts; ++r)
            {
                KMeansResult run = Run(points, k, rnd);
                if (best == null || run.Inertia < best.Inertia) { best = run; }
            }
            return Renumber(best!);
        }

        /// <summary>
        /// A number of clusters 2..<paramref name="maxK"/> by the mean silhouette, or 1 when none
        /// reaches <paramref name="minSilhouette"/> (no clear groups). The silhouette favours
        /// fewer clusters when two are close, so the largest number whose silhouette is within
        /// <paramref name="tolerance"/> of the best is taken. Clusters of fewer than
        /// <paramref name="minShare"/> of the points (outliers) are dissolved into the others.
        /// </summary>
        /// <param name="sample">at most this many points are used to score (silhouette is quadratic)</param>
        public static (KMeansResult Result, double Silhouette) FitAuto(IReadOnlyList<double[]> points, int maxK, double minSilhouette,
            int seed = 1, int sample = 2000, double tolerance = 0.9, double minShare = 0.02)
        {
            int n = points.Count;
            IReadOnlyList<double[]> scored = points;
            int[] idx = Enumerable.Range(0, n).ToArray();
            if (n > sample)
            {
                var rnd = new Random(seed + 7);
                idx = idx.OrderBy(_ => rnd.Next()).Take(sample).ToArray();
                scored = idx.Select(i => points[i]).ToArray();
            }
            var fits = new List<(KMeansResult Fit, double Score)>();
            for (int k = 2; k <= Math.Min(maxK, n - 1); ++k)
            {
                KMeansResult fit = DissolveSmall(points, Fit(points, k, seed), minShare);
                if (fit.K < 2 || fits.Any(f => f.Fit.K == fit.K)) { continue; }
                fits.Add((fit, Silhouette(scored, idx.Select(i => fit.Labels[i]).ToArray(), fit.K)));
            }
            double bestScore = fits.Count == 0 ? double.NaN : fits.Max(f => f.Score);
            if (fits.Count == 0 || !(bestScore >= minSilhouette))
            {
                return (Fit(points, 1, seed, 1), bestScore);
            }
            var chosen = fits.Where(f => f.Score >= tolerance * bestScore).MaxBy(f => f.Fit.K);
            return (chosen.Fit, chosen.Score);
        }

        /// <summary>
        /// Clusters of fewer than <paramref name="minShare"/> of the points (at least 3) are
        /// removed and their points go to the nearest remaining centre.
        /// </summary>
        public static KMeansResult DissolveSmall(IReadOnlyList<double[]> points, KMeansResult r, double minShare)
        {
            int n = points.Count;
            int min = Math.Max(3, (int)Math.Ceiling(minShare * n));
            var sizes = new int[r.K];
            foreach (int l in r.Labels) { ++sizes[l]; }
            int[] keep = Enumerable.Range(0, r.K).Where(c => sizes[c] >= min).ToArray();
            if (keep.Length == r.K || keep.Length == 0) { return r; }
            double[][] centers = keep.Select(c => r.Centers[c]).ToArray();
            var labels = new int[n];
            double inertia = 0;
            for (int i = 0; i < n; ++i)
            {
                labels[i] = Nearest(points[i], centers);
                inertia += Distance2(points[i], centers[labels[i]]);
            }
            return Renumber(new KMeansResult(labels, centers, inertia));
        }

        /// <summary>Mean silhouette: per point (b − a) / max(a, b), a the mean distance within its cluster, b to the nearest other.</summary>
        public static double Silhouette(IReadOnlyList<double[]> points, int[] labels, int k)
        {
            int n = points.Count;
            if (k < 2 || n < 2) { return double.NaN; }
            var sizes = new int[k];
            foreach (int l in labels) { ++sizes[l]; }
            double total = 0;
            var sum = new double[k];
            for (int i = 0; i < n; ++i)
            {
                Array.Clear(sum);
                for (int j = 0; j < n; ++j)
                {
                    if (j != i) { sum[labels[j]] += Math.Sqrt(Distance2(points[i], points[j])); }
                }
                int own = labels[i];
                if (sizes[own] <= 1) { continue; } // silhouette 0 for a singleton
                double a = sum[own] / (sizes[own] - 1);
                double b = double.PositiveInfinity;
                for (int c = 0; c < k; ++c)
                {
                    if (c != own && sizes[c] > 0) { b = Math.Min(b, sum[c] / sizes[c]); }
                }
                double m = Math.Max(a, b);
                if (m > 0 && !double.IsInfinity(b)) { total += (b - a) / m; }
            }
            return total / n;
        }

        /// <summary>Squared Euclidean distance.</summary>
        public static double Distance2(double[] a, double[] b)
        {
            double s = 0;
            for (int i = 0; i < a.Length; ++i) { double d = a[i] - b[i]; s += d * d; }
            return s;
        }

        /// <summary>Index of the nearest centre.</summary>
        public static int Nearest(double[] p, double[][] centers)
        {
            int best = 0;
            double bd = double.PositiveInfinity;
            for (int c = 0; c < centers.Length; ++c)
            {
                double d = Distance2(p, centers[c]);
                if (d < bd) { bd = d; best = c; }
            }
            return best;
        }

        private static KMeansResult Run(IReadOnlyList<double[]> points, int k, Random rnd)
        {
            int n = points.Count, dim = points[0].Length;
            // k-means++: each next centre drawn with probability ∝ squared distance to the nearest chosen one.
            var centers = new double[k][];
            centers[0] = (double[])points[rnd.Next(n)].Clone();
            var d2 = new double[n];
            for (int i = 0; i < n; ++i) { d2[i] = Distance2(points[i], centers[0]); }
            for (int c = 1; c < k; ++c)
            {
                double total = d2.Sum();
                int pick = rnd.Next(n);
                if (total > 0)
                {
                    double r = rnd.NextDouble() * total;
                    for (int i = 0; i < n; ++i) { r -= d2[i]; if (r <= 0) { pick = i; break; } }
                }
                centers[c] = (double[])points[pick].Clone();
                for (int i = 0; i < n; ++i) { d2[i] = Math.Min(d2[i], Distance2(points[i], centers[c])); }
            }

            var labels = new int[n];
            for (int it = 0; it < 300; ++it)
            {
                bool changed = it == 0;
                for (int i = 0; i < n; ++i)
                {
                    int l = Nearest(points[i], centers);
                    if (l != labels[i]) { labels[i] = l; changed = true; }
                }
                if (!changed) { break; }
                var sums = new double[k][];
                var counts = new int[k];
                for (int c = 0; c < k; ++c) { sums[c] = new double[dim]; }
                for (int i = 0; i < n; ++i)
                {
                    double[] p = points[i];
                    double[] s = sums[labels[i]];
                    for (int j = 0; j < dim; ++j) { s[j] += p[j]; }
                    ++counts[labels[i]];
                }
                for (int c = 0; c < k; ++c)
                {
                    if (counts[c] == 0)
                    {
                        // An empty cluster restarts at the point farthest from its centre.
                        int far = 0;
                        double fd = -1;
                        for (int i = 0; i < n; ++i)
                        {
                            double d = Distance2(points[i], centers[labels[i]]);
                            if (d > fd) { fd = d; far = i; }
                        }
                        centers[c] = (double[])points[far].Clone();
                        continue;
                    }
                    for (int j = 0; j < dim; ++j) { centers[c][j] = sums[c][j] / counts[c]; }
                }
            }
            double inertia = 0;
            for (int i = 0; i < n; ++i) { inertia += Distance2(points[i], centers[labels[i]]); }
            return new KMeansResult(labels, centers, inertia);
        }

        /// <summary>Clusters numbered by decreasing size (ties by first point).</summary>
        private static KMeansResult Renumber(KMeansResult r)
        {
            var sizes = new int[r.K];
            foreach (int l in r.Labels) { ++sizes[l]; }
            int[] order = Enumerable.Range(0, r.K).OrderByDescending(c => sizes[c]).ThenBy(c => Array.IndexOf(r.Labels, c)).ToArray();
            var map = new int[r.K];
            for (int i = 0; i < order.Length; ++i) { map[order[i]] = i; }
            return new KMeansResult(r.Labels.Select(l => map[l]).ToArray(), order.Select(c => r.Centers[c]).ToArray(), r.Inertia);
        }
    }
}
