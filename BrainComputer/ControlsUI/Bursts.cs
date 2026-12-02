namespace ControlsUI
{
    /// <summary>
    /// A network burst: an interval in which many electrodes spike together.
    /// </summary>
    /// <param name="Start">first sample</param>
    /// <param name="End">sample after the last one</param>
    /// <param name="Channels">electrodes with at least one spike in the burst</param>
    /// <param name="Spikes">spikes in the burst</param>
    public readonly record struct Burst(long Start, long End, int Channels, int Spikes);

    /// <summary>
    /// Network burst detection and burst latency maps from detected spikes.
    /// </summary>
    /// <remarks>
    /// The recording is cut into bins; a bin's activity is the number of distinct electrodes
    /// that spike in it. A burst is a run of bins whose activity reaches the high threshold,
    /// extended on both sides while it stays at or above half of it (hysteresis: the electrodes
    /// where the wave starts fire before the population crosses the high threshold).
    /// Bursts closer than one bin are merged.
    /// </remarks>
    public static class Bursts
    {
        /// <summary>Default bin, ms.</summary>
        public const double DefaultBinMs = 10;

        /// <summary>
        /// Find bursts.
        /// </summary>
        /// <param name="channelIdx">channel of each spike</param>
        /// <param name="peaks">peak sample of each spike</param>
        /// <param name="channelCount">number of processed electrodes (the percentage is of these)</param>
        /// <param name="totalSamples">recording length, samples</param>
        /// <param name="samplingRate">sampling rate, Hz</param>
        /// <param name="minPercent">minimal share of electrodes spiking in one bin, %</param>
        /// <param name="binMs">bin, ms</param>
        /// <returns>bursts in time order</returns>
        public static List<Burst> Detect(int[] channelIdx, long[] peaks, int channelCount, long totalSamples,
            double samplingRate, double minPercent, double binMs = DefaultBinMs)
        {
            if (channelIdx.Length != peaks.Length) { throw new ArgumentException("Channels and peaks differ in length."); }
            var result = new List<Burst>();
            if (channelCount <= 0 || totalSamples <= 0 || !(samplingRate > 0) || peaks.Length == 0) { return result; }

            long bin = Math.Max(1, (long)Math.Round(binMs * samplingRate / 1000));
            int bins = (int)Math.Min(int.MaxValue, (totalSamples + bin - 1) / bin);
            int high = Math.Max(1, (int)Math.Ceiling(channelCount * minPercent / 100));
            int low = Math.Max(1, high / 2);

            // Distinct electrodes per bin.
            var activity = new int[bins];
            var lastBin = new Dictionary<int, int>();
            int[] byTime = Enumerable.Range(0, peaks.Length).OrderBy(i => peaks[i]).ToArray();
            foreach (int i in byTime)
            {
                if (peaks[i] < 0 || peaks[i] >= totalSamples) { continue; }
                int b = (int)(peaks[i] / bin);
                if (lastBin.TryGetValue(channelIdx[i], out int seen) && seen == b) { continue; }
                lastBin[channelIdx[i]] = b;
                ++activity[b];
            }

            var runs = new List<(int First, int Last)>();
            for (int b = 0; b < bins; ++b)
            {
                if (activity[b] < high) { continue; }
                int first = b, last = b;
                while (last + 1 < bins && activity[last + 1] >= low) { ++last; }
                while (first - 1 >= 0 && activity[first - 1] >= low) { --first; }
                if (runs.Count > 0 && first <= runs[^1].Last + 2)
                {
                    runs[^1] = (runs[^1].First, Math.Max(runs[^1].Last, last));
                }
                else
                {
                    runs.Add((first, last));
                }
                b = last;
            }

            // Runs and spikes are both in time order: one pass over the spikes.
            int k = 0;
            var chs = new HashSet<int>();
            foreach (var (first, last) in runs)
            {
                long start = first * bin;
                long end = Math.Min(totalSamples, (last + 1) * bin);
                while (k < byTime.Length && peaks[byTime[k]] < start) { ++k; }
                chs.Clear();
                int spikes = 0;
                for (; k < byTime.Length && peaks[byTime[k]] < end; ++k)
                {
                    chs.Add(channelIdx[byTime[k]]);
                    ++spikes;
                }
                result.Add(new Burst(start, end, chs.Count, spikes));
            }
            return result;
        }

        /// <summary>
        /// Latency of each electrode in a burst: time of its first spike in [start, end) after the
        /// burst's earliest spike, ms.
        /// </summary>
        /// <param name="channelIdx">channel of each spike</param>
        /// <param name="peaks">peak sample of each spike</param>
        /// <param name="rows">electrode rows (R)</param>
        /// <param name="cols">electrode columns (C)</param>
        /// <param name="start">burst start, samples</param>
        /// <param name="end">burst end, samples</param>
        /// <param name="samplingRate">sampling rate, Hz</param>
        /// <returns>rows × cols map; NaN where the electrode did not spike in the burst</returns>
        public static double[,] Latency(int[] channelIdx, long[] peaks, int rows, int cols, long start, long end, double samplingRate)
        {
            var first = new long[rows * cols];
            Array.Fill(first, long.MaxValue);
            long earliest = long.MaxValue;
            for (int i = 0; i < peaks.Length && i < channelIdx.Length; ++i)
            {
                int ch = channelIdx[i];
                if (peaks[i] < start || peaks[i] >= end || ch < 0 || ch >= first.Length) { continue; }
                first[ch] = Math.Min(first[ch], peaks[i]);
                earliest = Math.Min(earliest, peaks[i]);
            }

            var map = new double[rows, cols];
            for (int ch = 0; ch < first.Length; ++ch)
            {
                map[ch / cols, ch % cols] = first[ch] == long.MaxValue || !(samplingRate > 0)
                    ? double.NaN
                    : (first[ch] - earliest) * 1000.0 / samplingRate;
            }
            return map;
        }
    }
}
