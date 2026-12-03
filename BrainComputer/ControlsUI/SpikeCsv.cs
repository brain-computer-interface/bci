using System.Globalization;

namespace ControlsUI
{
    /// <summary>Spikes read from a spike file.</summary>
    /// <param name="Channels">channel of each spike</param>
    /// <param name="Peaks">peak sample of each spike</param>
    /// <param name="Units">neuron of each spike on its electrode; null if the file has none</param>
    /// <param name="Kinds">kind of neuron of each spike (-1 unknown); null if the file has none</param>
    public sealed record SpikeTable(int[] Channels, long[] Peaks, int[]? Units, int[]? Kinds);

    /// <summary>
    /// Spike times as CSV: one line per spike, <c>channel,row,col,sample,time_s</c>, optionally
    /// followed by <c>unit,kind</c> (a simulator's ground truth). Lines starting with '#' are
    /// comments.
    /// </summary>
    public static class SpikeCsv
    {
        /// <summary>CSV header line.</summary>
        public const string Header = "channel,row,col,sample,time_s";

        /// <summary>CSV header line with the neuron and its kind.</summary>
        public const string LabeledHeader = Header + ",unit,kind";

        /// <summary>
        /// Write spikes.
        /// </summary>
        /// <param name="writer">target</param>
        /// <param name="comment">comment line written first (without '#'), or null</param>
        /// <param name="cols">electrode columns of the chip (C)</param>
        /// <param name="samplingRate">sampling rate, Hz</param>
        /// <param name="channels">channel of each spike</param>
        /// <param name="peaks">peak sample of each spike</param>
        /// <param name="units">neuron of each spike on its electrode, or null</param>
        /// <param name="kinds">kind of neuron of each spike, or null; written only with <paramref name="units"/></param>
        public static void Write(TextWriter writer, string? comment, int cols, double samplingRate, int[] channels, long[] peaks,
            int[]? units = null, int[]? kinds = null)
        {
            if (channels.Length != peaks.Length) { throw new ArgumentException("Channels and peaks differ in length."); }
            if (units != null && units.Length != peaks.Length) { throw new ArgumentException("Units and peaks differ in length."); }
            if (kinds != null && kinds.Length != peaks.Length) { throw new ArgumentException("Kinds and peaks differ in length."); }
            if (cols <= 0) { throw new ArgumentOutOfRangeException(nameof(cols)); }
            var ci = CultureInfo.InvariantCulture;
            if (!string.IsNullOrEmpty(comment)) { writer.WriteLine("# " + comment); }
            writer.WriteLine(units != null ? LabeledHeader : Header);
            for (int i = 0; i < peaks.Length; ++i)
            {
                int ch = channels[i];
                double t = samplingRate > 0 ? peaks[i] / samplingRate : double.NaN;
                string line = string.Format(ci, "{0},{1},{2},{3},{4:0.######}", ch, ch / cols, ch % cols, peaks[i], t);
                if (units != null) { line += string.Format(ci, ",{0},{1}", units[i], kinds?[i] ?? -1); }
                writer.WriteLine(line);
            }
        }

        /// <summary>
        /// Read spikes written by <see cref="Write"/>.
        /// </summary>
        /// <param name="reader">source</param>
        /// <returns>channel and peak sample of each spike</returns>
        public static (int[] Channels, long[] Peaks) Read(TextReader reader)
        {
            SpikeTable t = ReadTable(reader);
            return (t.Channels, t.Peaks);
        }

        /// <summary>
        /// Read spikes written by <see cref="Write"/>, with their neurons and kinds if the file has them.
        /// </summary>
        public static SpikeTable ReadTable(TextReader reader)
        {
            var ci = CultureInfo.InvariantCulture;
            var channels = new List<int>();
            var peaks = new List<long>();
            var units = new List<int>();
            var kinds = new List<int>();
            bool labeled = true;
            string? line;
            int lineNo = 0;
            while ((line = reader.ReadLine()) != null)
            {
                ++lineNo;
                line = line.Trim();
                if (line.Length == 0 || line.StartsWith('#') || line.StartsWith("channel,", StringComparison.Ordinal)) { continue; }
                string[] parts = line.Split(',');
                if (parts.Length < 4
                    || !int.TryParse(parts[0], NumberStyles.Integer, ci, out int ch)
                    || !long.TryParse(parts[3], NumberStyles.Integer, ci, out long peak))
                {
                    throw new FormatException($"Line {lineNo}: expected \"{Header}\", got \"{line}\".");
                }
                channels.Add(ch);
                peaks.Add(peak);
                if (labeled && parts.Length >= 7
                    && int.TryParse(parts[5], NumberStyles.Integer, ci, out int unit)
                    && int.TryParse(parts[6], NumberStyles.Integer, ci, out int kind))
                {
                    units.Add(unit);
                    kinds.Add(kind);
                }
                else
                {
                    labeled = false;
                }
            }
            labeled &= units.Count == peaks.Count && peaks.Count > 0;
            return new SpikeTable(channels.ToArray(), peaks.ToArray(),
                labeled ? units.ToArray() : null, labeled ? kinds.ToArray() : null);
        }
    }
}
