namespace SpikeClustering
{
    /// <summary>
    /// Principal component analysis of row vectors: the directions of largest variance.
    /// </summary>
    public sealed class Pca
    {
        /// <summary>Mean of the rows.</summary>
        public double[] Mean { get; }

        /// <summary>Components, unit vectors, by decreasing variance.</summary>
        public double[][] Components { get; }

        /// <summary>Variance along each component.</summary>
        public double[] Variances { get; }

        /// <summary>Part of the total variance each component explains.</summary>
        public double[] Explained { get; }

        private Pca(double[] mean, double[][] components, double[] variances, double total)
        {
            Mean = mean;
            Components = components;
            Variances = variances;
            Explained = variances.Select(v => total > 0 ? v / total : 0).ToArray();
        }

        /// <summary>Fit to rows of equal length.</summary>
        /// <param name="rows">data, at least one row</param>
        /// <param name="count">components to keep</param>
        public static Pca Fit(IReadOnlyList<double[]> rows, int count)
        {
            if (rows.Count == 0) { throw new ArgumentException("No data.", nameof(rows)); }
            int d = rows[0].Length;
            count = Math.Clamp(count, 1, d);
            var mean = new double[d];
            foreach (double[] r in rows) { for (int j = 0; j < d; ++j) { mean[j] += r[j]; } }
            for (int j = 0; j < d; ++j) { mean[j] /= rows.Count; }

            var cov = new double[d, d];
            var c = new double[d];
            foreach (double[] r in rows)
            {
                for (int j = 0; j < d; ++j) { c[j] = r[j] - mean[j]; }
                for (int i = 0; i < d; ++i)
                {
                    double ci = c[i];
                    for (int j = i; j < d; ++j) { cov[i, j] += ci * c[j]; }
                }
            }
            double norm = 1.0 / Math.Max(1, rows.Count - 1);
            double total = 0;
            for (int i = 0; i < d; ++i)
            {
                for (int j = i; j < d; ++j) { cov[i, j] *= norm; cov[j, i] = cov[i, j]; }
                total += cov[i, i];
            }

            var (values, vectors) = SymmetricEigen(cov);
            int[] order = Enumerable.Range(0, d).OrderByDescending(i => values[i]).Take(count).ToArray();
            var comps = order.Select(k =>
            {
                var v = new double[d];
                for (int i = 0; i < d; ++i) { v[i] = vectors[i, k]; }
                // Sign: the largest element positive, so results do not flip between runs.
                int big = 0;
                for (int i = 1; i < d; ++i) { if (Math.Abs(v[i]) > Math.Abs(v[big])) { big = i; } }
                if (v[big] < 0) { for (int i = 0; i < d; ++i) { v[i] = -v[i]; } }
                return v;
            }).ToArray();
            return new Pca(mean, comps, order.Select(k => Math.Max(0, values[k])).ToArray(), total);
        }

        /// <summary>Coordinates of a row along the components.</summary>
        public double[] Project(double[] row)
        {
            var y = new double[Components.Length];
            for (int k = 0; k < y.Length; ++k)
            {
                double s = 0;
                double[] v = Components[k];
                for (int j = 0; j < row.Length; ++j) { s += (row[j] - Mean[j]) * v[j]; }
                y[k] = s;
            }
            return y;
        }

        /// <summary>Eigenvalues and eigenvectors (columns) of a symmetric matrix, cyclic Jacobi.</summary>
        internal static (double[] Values, double[,] Vectors) SymmetricEigen(double[,] matrix)
        {
            int n = matrix.GetLength(0);
            var a = (double[,])matrix.Clone();
            var v = new double[n, n];
            for (int i = 0; i < n; ++i) { v[i, i] = 1; }
            for (int sweep = 0; sweep < 100; ++sweep)
            {
                double off = 0, diag = 0;
                for (int i = 0; i < n; ++i)
                {
                    diag += a[i, i] * a[i, i];
                    for (int j = i + 1; j < n; ++j) { off += a[i, j] * a[i, j]; }
                }
                if (off <= 1e-24 * Math.Max(diag, 1e-300)) { break; }
                for (int p = 0; p < n; ++p)
                {
                    for (int q = p + 1; q < n; ++q)
                    {
                        double apq = a[p, q];
                        if (Math.Abs(apq) < 1e-300) { continue; }
                        double theta = (a[q, q] - a[p, p]) / (2 * apq);
                        double t = Math.Sign(theta) / (Math.Abs(theta) + Math.Sqrt(theta * theta + 1));
                        if (theta == 0) { t = 1; }
                        double cs = 1 / Math.Sqrt(t * t + 1), sn = t * cs;
                        for (int k = 0; k < n; ++k)
                        {
                            double akp = a[k, p], akq = a[k, q];
                            a[k, p] = cs * akp - sn * akq;
                            a[k, q] = sn * akp + cs * akq;
                        }
                        for (int k = 0; k < n; ++k)
                        {
                            double apk = a[p, k], aqk = a[q, k];
                            a[p, k] = cs * apk - sn * aqk;
                            a[q, k] = sn * apk + cs * aqk;
                        }
                        for (int k = 0; k < n; ++k)
                        {
                            double vkp = v[k, p], vkq = v[k, q];
                            v[k, p] = cs * vkp - sn * vkq;
                            v[k, q] = sn * vkp + cs * vkq;
                        }
                    }
                }
            }
            var values = new double[n];
            for (int i = 0; i < n; ++i) { values[i] = a[i, i]; }
            return (values, v);
        }
    }
}
