using System.Globalization;

namespace SpikeDetectorRMS
{
    /// <summary>
    /// Spike times as CSV: one line per spike, <c>channel,row,col,sample,time_s</c>.
    /// Lines starting with '#' are comments.
    /// </summary>
    public static class SpikeCsv
    {
        /// <summary>CSV header line.</summary>
        public const string Header = "channel,row,col,sample,time_s";

        /// <summary>
        /// Write spikes.
        /// </summary>
        /// <param name="writer">target</param>
        /// <param name="comment">comment line written first (without '#'), or null</param>
        /// <param name="cols">electrode columns of the chip (C)</param>
        /// <param name="samplingRate">sampling rate, Hz</param>
        /// <param name="channels">channel of each spike</param>
        /// <param name="peaks">peak sample of each spike</param>
        public static void Write(TextWriter writer, string? comment, int cols, double samplingRate, int[] channels, long[] peaks)
        {
            if (channels.Length != peaks.Length) { throw new ArgumentException("Channels and peaks differ in length."); }
            if (cols <= 0) { throw new ArgumentOutOfRangeException(nameof(cols)); }
            var ci = CultureInfo.InvariantCulture;
            if (!string.IsNullOrEmpty(comment)) { writer.WriteLine("# " + comment); }
            writer.WriteLine(Header);
            for (int i = 0; i < peaks.Length; ++i)
            {
                int ch = channels[i];
                double t = samplingRate > 0 ? peaks[i] / samplingRate : double.NaN;
                writer.WriteLine(string.Format(ci, "{0},{1},{2},{3},{4:0.######}", ch, ch / cols, ch % cols, peaks[i], t));
            }
        }

        /// <summary>
        /// Read spikes written by <see cref="Write"/>.
        /// </summary>
        /// <param name="reader">source</param>
        /// <returns>channel and peak sample of each spike</returns>
        public static (int[] Channels, long[] Peaks) Read(TextReader reader)
        {
            var ci = CultureInfo.InvariantCulture;
            var channels = new List<int>();
            var peaks = new List<long>();
            string? line;
            int lineNo = 0;
            while ((line = reader.ReadLine()) != null)
            {
                ++lineNo;
                line = line.Trim();
                if (line.Length == 0 || line.StartsWith('#') || line == Header) { continue; }
                string[] parts = line.Split(',');
                if (parts.Length < 4
                    || !int.TryParse(parts[0], NumberStyles.Integer, ci, out int ch)
                    || !long.TryParse(parts[3], NumberStyles.Integer, ci, out long peak))
                {
                    throw new FormatException($"Line {lineNo}: expected \"{Header}\", got \"{line}\".");
                }
                channels.Add(ch);
                peaks.Add(peak);
            }
            return (channels.ToArray(), peaks.ToArray());
        }
    }
}
