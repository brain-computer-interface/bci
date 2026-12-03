namespace SpikeClustering
{
    /// <summary>
    /// Agreement of found groups with true ones (e.g. the simulator's neuron kinds): groups
    /// paired one to one so that the most spikes match.
    /// </summary>
    /// <param name="Spikes">spikes compared (both labels known)</param>
    /// <param name="Matched">spikes whose group is paired with their true one</param>
    /// <param name="AdjustedRand">adjusted Rand index: 1 identical, about 0 for chance</param>
    /// <param name="Table">spikes per (true group, found group)</param>
    /// <param name="Pairing">true group paired with each found group, -1 for none</param>
    public sealed record ClusterAgreement(int Spikes, int Matched, double AdjustedRand, int[,] Table, int[] Pairing)
    {
        /// <summary>Part of the spikes in the group paired with their true one.</summary>
        public double Accuracy => Spikes == 0 ? double.NaN : (double)Matched / Spikes;

        /// <summary>Compare; spikes with a negative label on either side are left out.</summary>
        public static ClusterAgreement Compare(IReadOnlyList<int> found, IReadOnlyList<int> truth)
        {
            if (found.Count != truth.Count) { throw new ArgumentException("Label lists differ in length."); }
            int kf = 0, kt = 0, n = 0;
            for (int i = 0; i < found.Count; ++i)
            {
                if (found[i] < 0 || truth[i] < 0) { continue; }
                kf = Math.Max(kf, found[i] + 1);
                kt = Math.Max(kt, truth[i] + 1);
                ++n;
            }
            var table = new int[kt, kf];
            for (int i = 0; i < found.Count; ++i)
            {
                if (found[i] >= 0 && truth[i] >= 0) { ++table[truth[i], found[i]]; }
            }
            int[] pairing = BestPairing(table, kt, kf, out int matched);
            return new ClusterAgreement(n, matched, Ari(table, kt, kf, n), table, pairing);
        }

        /// <summary>One-to-one pairing of found groups with true ones with the most spikes in common.</summary>
        private static int[] BestPairing(int[,] table, int kt, int kf, out int matched)
        {
            var best = Enumerable.Repeat(-1, kf).ToArray();
            int bestSum = -1;
            var cur = Enumerable.Repeat(-1, kf).ToArray();
            var used = new bool[kt];
            void Search(int f, int sum)
            {
                if (f == kf)
                {
                    if (sum > bestSum) { bestSum = sum; Array.Copy(cur, best, kf); }
                    return;
                }
                cur[f] = -1;
                Search(f + 1, sum);
                for (int t = 0; t < kt; ++t)
                {
                    if (used[t]) { continue; }
                    used[t] = true;
                    cur[f] = t;
                    Search(f + 1, sum + table[t, f]);
                    used[t] = false;
                }
                cur[f] = -1;
            }
            if (kf <= 8 && kt <= 8) { Search(0, 0); }
            else
            {
                // Greedy for many groups: the largest cell first.
                var cells = new List<(int T, int F, int N)>();
                for (int t = 0; t < kt; ++t) { for (int f = 0; f < kf; ++f) { cells.Add((t, f, table[t, f])); } }
                var usedF = new bool[kf];
                bestSum = 0;
                foreach (var (t, f, c) in cells.OrderByDescending(c => c.N))
                {
                    if (used[t] || usedF[f]) { continue; }
                    used[t] = usedF[f] = true;
                    best[f] = t;
                    bestSum += c;
                }
            }
            matched = Math.Max(0, bestSum);
            return best;
        }

        private static double Ari(int[,] table, int kt, int kf, int n)
        {
            static double C2(double x) => x * (x - 1) / 2;
            double index = 0, a = 0, b = 0;
            for (int t = 0; t < kt; ++t)
            {
                double row = 0;
                for (int f = 0; f < kf; ++f) { index += C2(table[t, f]); row += table[t, f]; }
                a += C2(row);
            }
            for (int f = 0; f < kf; ++f)
            {
                double col = 0;
                for (int t = 0; t < kt; ++t) { col += table[t, f]; }
                b += C2(col);
            }
            double expected = n < 2 ? 0 : a * b / C2(n);
            double max = (a + b) / 2;
            return max - expected == 0 ? 1 : (index - expected) / (max - expected);
        }
    }
}
