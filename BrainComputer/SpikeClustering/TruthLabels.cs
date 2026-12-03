namespace SpikeClustering
{
    /// <summary>True labels of classified spikes, from a list of true spikes (e.g. a simulator's ground truth).</summary>
    public static class TruthLabels
    {
        /// <summary>
        /// The label of the true spike nearest to each spike on its channel, within a tolerance;
        /// -1 where there is none.
        /// </summary>
        /// <param name="channels">channel of each spike</param>
        /// <param name="peaks">peak of each spike</param>
        /// <param name="truthChannels">channel of each true spike</param>
        /// <param name="truthPeaks">peak of each true spike</param>
        /// <param name="truthLabels">label of each true spike</param>
        /// <param name="tolerance">largest peak distance, samples</param>
        public static int[] Match(int[] channels, long[] peaks, int[] truthChannels, long[] truthPeaks, int[] truthLabels, long tolerance)
        {
            var byChannel = Enumerable.Range(0, truthPeaks.Length).GroupBy(i => truthChannels[i])
                .ToDictionary(g => g.Key, g => g.OrderBy(i => truthPeaks[i]).ToArray());
            var result = new int[peaks.Length];
            for (int s = 0; s < peaks.Length; ++s)
            {
                result[s] = -1;
                if (!byChannel.TryGetValue(channels[s], out int[]? idx)) { continue; }
                int lo = 0, hi = idx.Length;
                while (lo < hi)
                {
                    int mid = (lo + hi) / 2;
                    if (truthPeaks[idx[mid]] < peaks[s]) { lo = mid + 1; } else { hi = mid; }
                }
                long best = long.MaxValue;
                foreach (int j in new[] { lo - 1, lo })
                {
                    if (j < 0 || j >= idx.Length) { continue; }
                    long d = Math.Abs(truthPeaks[idx[j]] - peaks[s]);
                    if (d <= tolerance && d < best) { best = d; result[s] = truthLabels[idx[j]]; }
                }
            }
            return result;
        }
    }
}
