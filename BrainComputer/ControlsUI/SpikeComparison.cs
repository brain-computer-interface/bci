using System.Globalization;
using System.Text;

namespace ControlsUI
{
    /// <summary>
    /// Detected spikes compared with the true ones (e.g. a simulator's ground truth): a detection
    /// on the spike's channel within the tolerance of its peak finds it; each detection finds at
    /// most one spike.
    /// </summary>
    public sealed class SpikeComparison
    {
        /// <summary>Counts of one channel.</summary>
        /// <param name="Channel">channel</param>
        /// <param name="Truth">true spikes</param>
        /// <param name="Found">true spikes that were detected</param>
        /// <param name="Detected">detections</param>
        public sealed record Channel(int Ch, int Truth, int Found, int Detected)
        {
            /// <summary>True spikes not detected.</summary>
            public int Missed => Truth - Found;

            /// <summary>Detections that are no true spike.</summary>
            public int False => Detected - Found;
        }

        private SpikeComparison(long tolerance, Channel[] channels, double meanOffset, double meanAbsOffset)
        {
            Tolerance = tolerance;
            Channels = channels;
            Truth = channels.Sum(c => c.Truth);
            Found = channels.Sum(c => c.Found);
            Detected = channels.Sum(c => c.Detected);
            MeanOffset = meanOffset;
            MeanAbsOffset = meanAbsOffset;
        }

        /// <summary>Tolerance, samples.</summary>
        public long Tolerance { get; }

        /// <summary>Every channel with a true spike or a detection, by channel.</summary>
        public Channel[] Channels { get; }

        /// <summary>True spikes.</summary>
        public int Truth { get; }

        /// <summary>True spikes that were detected.</summary>
        public int Found { get; }

        /// <summary>Detections.</summary>
        public int Detected { get; }

        /// <summary>True spikes not detected.</summary>
        public int Missed => Truth - Found;

        /// <summary>Detections that are no true spike.</summary>
        public int False => Detected - Found;

        /// <summary>Share of true spikes detected; NaN without true spikes.</summary>
        public double Recall => Truth == 0 ? double.NaN : (double)Found / Truth;

        /// <summary>Share of detections that are true spikes; NaN without detections.</summary>
        public double Precision => Detected == 0 ? double.NaN : (double)Found / Detected;

        /// <summary>Harmonic mean of recall and precision; NaN if either is.</summary>
        public double F1 => Truth + Detected == 0 ? double.NaN : 2.0 * Found / (Truth + Detected);

        /// <summary>Mean of detected peak − true peak over found spikes, samples; NaN if none.</summary>
        public double MeanOffset { get; }

        /// <summary>Mean |detected peak − true peak| over found spikes, samples; NaN if none.</summary>
        public double MeanAbsOffset { get; }

        /// <summary>
        /// Compare.
        /// </summary>
        /// <param name="truthChannels">channel of each true spike</param>
        /// <param name="truthPeaks">peak sample of each true spike</param>
        /// <param name="channels">channel of each detection</param>
        /// <param name="peaks">peak sample of each detection</param>
        /// <param name="tolerance">largest |detected − true| peak, samples</param>
        /// <param name="only">channels to compare (the ones the detector processed); null for all</param>
        public static SpikeComparison Compare(int[] truthChannels, long[] truthPeaks, int[] channels, long[] peaks,
            long tolerance, IReadOnlyCollection<int>? only = null)
        {
            if (truthChannels.Length != truthPeaks.Length) { throw new ArgumentException("True channels and peaks differ in length."); }
            if (channels.Length != peaks.Length) { throw new ArgumentException("Channels and peaks differ in length."); }
            if (tolerance < 0) { throw new ArgumentOutOfRangeException(nameof(tolerance)); }

            HashSet<int>? keep = only == null ? null : new HashSet<int>(only);
            Dictionary<int, List<long>> truth = ByChannel(truthChannels, truthPeaks, keep);
            Dictionary<int, List<long>> detected = ByChannel(channels, peaks, keep);

            var result = new List<Channel>();
            long offsets = 0, absOffsets = 0;
            foreach (int ch in truth.Keys.Union(detected.Keys).OrderBy(c => c))
            {
                List<long> t = truth.GetValueOrDefault(ch) ?? new List<long>();
                List<long> d = detected.GetValueOrDefault(ch) ?? new List<long>();
                // Both sorted: the earliest pair within the tolerance matches. In one dimension with a
                // symmetric tolerance this finds the largest number of pairs.
                int i = 0, j = 0, found = 0;
                while (i < t.Count && j < d.Count)
                {
                    long diff = d[j] - t[i];
                    if (Math.Abs(diff) <= tolerance)
                    {
                        ++found;
                        offsets += diff;
                        absOffsets += Math.Abs(diff);
                        ++i;
                        ++j;
                    }
                    else if (diff < 0) { ++j; }
                    else { ++i; }
                }
                result.Add(new Channel(ch, t.Count, found, d.Count));
            }

            int total = result.Sum(c => c.Found);
            return new SpikeComparison(tolerance, result.ToArray(),
                total == 0 ? double.NaN : (double)offsets / total,
                total == 0 ? double.NaN : (double)absOffsets / total);
        }

        private static Dictionary<int, List<long>> ByChannel(int[] channels, long[] peaks, HashSet<int>? keep)
        {
            var map = new Dictionary<int, List<long>>();
            for (int i = 0; i < channels.Length; ++i)
            {
                if (keep != null && !keep.Contains(channels[i])) { continue; }
                if (!map.TryGetValue(channels[i], out var list)) { map[channels[i]] = list = new List<long>(); }
                list.Add(peaks[i]);
            }
            foreach (var list in map.Values) { list.Sort(); }
            return map;
        }

        /// <summary>
        /// Report: the totals, then the channels with the most errors first.
        /// </summary>
        /// <param name="samplingRate">sampling rate, Hz, for times in ms</param>
        /// <param name="cols">electrode columns (C), for rows and columns of channels</param>
        public string Report(double samplingRate, int cols)
        {
            var ci = CultureInfo.CurrentCulture;
            double ms = samplingRate > 0 ? 1000 / samplingRate : double.NaN;
            cols = Math.Max(1, cols);
            var sb = new StringBuilder();
            sb.AppendLine(string.Format(ci, "Tolerance: {0} samples ({1:0.###} ms)", Tolerance, Tolerance * ms));
            sb.AppendLine(string.Format(ci, "True spikes: {0}   detected: {1}", Truth, Detected));
            sb.AppendLine(string.Format(ci, "Found: {0}   missed: {1}   false: {2}", Found, Missed, False));
            sb.AppendLine(string.Format(ci, "Recall: {0}   precision: {1}   F1: {2}", Percent(Recall), Percent(Precision), Percent(F1)));
            sb.AppendLine(double.IsNaN(MeanOffset) ? "Peak offset: -" : string.Format(ci,
                "Peak offset, detected − true: mean {0:0.##} samples ({1:0.###} ms), mean |offset| {2:0.##} samples ({3:0.###} ms)",
                MeanOffset, MeanOffset * ms, MeanAbsOffset, MeanAbsOffset * ms));
            sb.AppendLine();
            const string row = "{0,7} {1,4} {2,3} {3,7} {4,6} {5,6} {6,6} {7,7} {8,9}";
            sb.AppendLine(string.Format(ci, row, "Channel", "R", "C", "true", "found", "missed", "false", "recall", "precision"));
            foreach (Channel c in Channels.OrderByDescending(c => c.Missed + c.False).ThenBy(c => c.Ch))
            {
                sb.AppendLine(string.Format(ci, row,
                    c.Ch, c.Ch / cols, c.Ch % cols, c.Truth, c.Found, c.Missed, c.False,
                    Percent(c.Truth == 0 ? double.NaN : (double)c.Found / c.Truth),
                    Percent(c.Detected == 0 ? double.NaN : (double)c.Found / c.Detected)));
            }
            return sb.ToString();
        }

        private static string Percent(double v) =>
            double.IsNaN(v) ? "-" : (100 * v).ToString("0.0", CultureInfo.CurrentCulture) + "%";
    }
}
