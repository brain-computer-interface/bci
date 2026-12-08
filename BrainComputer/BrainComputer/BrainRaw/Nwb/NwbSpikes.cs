using System.Text;
using HDF.PInvoke;

namespace BrainComputer.BrainRaw.Nwb
{
    /// <summary>Spikes of one detector, as saved in or read from an NWB file.</summary>
    /// <param name="Method">detector (its method name), to give the spikes back to it</param>
    /// <param name="Description">method and parameters</param>
    /// <param name="Channels">grid channel of each spike (ch = r·C + c)</param>
    /// <param name="Peaks">peak sample of each spike</param>
    /// <param name="Processed">grid channels the detector processed</param>
    /// <param name="Clusters">cluster of each spike, -1 for none; null when not classified</param>
    /// <param name="ClusterNames">name of each cluster, or null</param>
    internal sealed record NwbDetections(string Method, string Description, int[] Channels, long[] Peaks, int[] Processed,
        int[]? Clusters = null, string[]? ClusterNames = null);

    /// <summary>A unit of the NWB units table: the spikes of one cluster on one electrode.</summary>
    internal sealed record NwbUnit(string Detector, int Cluster, string ClusterName, int Channel, double[] SpikeTimes);

    /// <summary>
    /// Detections and units in NWB:
    /// <list type="bullet">
    /// <item><c>/processing/ecephys/spikes_&lt;detector&gt;</c>: a DynamicTable with a row per spike
    /// (electrode, peak_sample, peak_time, cluster when classified);</item>
    /// <item><c>/units</c>: a unit per cluster per electrode, with its spike times in seconds.</item>
    /// </list>
    /// </summary>
    internal static class NwbSpikes
    {
        public const string ModulePath = "/processing/ecephys";
        public const string UnitsPath = "/units";

        /// <summary>Table name of a detector: letters, digits and '_' only.</summary>
        internal static string TableName(string method)
        {
            var sb = new StringBuilder("spikes_");
            foreach (char c in method.Trim()) { sb.Append(char.IsAsciiLetterOrDigit(c) ? c : '_'); }
            return sb.ToString();
        }

        /// <summary>Writes the detections and units; <paramref name="rowOf"/> gives the electrodes table row of a grid channel.</summary>
        public static void Write(long file, IReadOnlyList<NwbDetections> detections, IReadOnlyDictionary<int, int> rowOf, double rate)
        {
            var written = detections.Where(d => d.Peaks.Length > 0).ToList();
            if (written.Count == 0) { return; }
            foreach (NwbDetections d in written)
            {
                if (d.Channels.Length != d.Peaks.Length || (d.Clusters != null && d.Clusters.Length != d.Peaks.Length))
                {
                    throw new ArgumentException($"{d.Method}: channels, peaks and clusters differ in length.");
                }
                if (d.Channels.FirstOrDefault(ch => !rowOf.ContainsKey(ch), -1) is int missing and >= 0)
                {
                    throw new InvalidDataException($"{d.Method}: a spike on channel {missing}, which the recording does not have.");
                }
            }

            long module = H5io.CreateGroup(file, ModulePath);
            try
            {
                H5io.Attribute(module, "description", "spikes detected in the recording");
                NwbExport.Typed(module, "ProcessingModule");
            }
            finally
            {
                H5G.close(module);
            }

            var names = new HashSet<string>();
            foreach (NwbDetections d in written)
            {
                string name = TableName(d.Method);
                for (int k = 2; !names.Add(name); ++k) { name = TableName(d.Method) + "_" + k; }
                WriteTable(file, ModulePath + "/" + name, d, rowOf, rate);
            }

            var units = Units(written, rate);
            if (units.Count > 0) { WriteUnits(file, units, rowOf); }
        }

        private static void WriteTable(long file, string path, NwbDetections d, IReadOnlyDictionary<int, int> rowOf, double rate)
        {
            int n = d.Peaks.Length;
            var columns = new List<string> { "electrodes", "peak_sample", "peak_time" };
            if (d.Clusters != null) { columns.Add("cluster"); }
            long table = H5io.CreateGroup(file, path);
            try
            {
                H5io.Attribute(table, "colnames", columns.ToArray(), true);
                H5io.Attribute(table, "description", string.IsNullOrWhiteSpace(d.Description) ? d.Method : d.Description);
                H5io.Attribute(table, "bci_method", d.Method);
                if (d.Processed.Length > 0) { H5io.Attribute(table, "bci_processed_channels", d.Processed); }
                NwbExport.Typed(table, "DynamicTable", "hdmf-common");
                NwbExport.Ids(table, n);
                NwbExport.Region(file, table, "electrodes", d.Channels.Select(ch => (long)rowOf[ch]).ToArray(),
                    "electrode of each spike");
                NwbExport.Column(H5io.Numbers(table, "peak_sample", H5T.NATIVE_INT64, d.Peaks, keepOpen: true),
                    "sample of the spike's peak, from the start of the recording");
                NwbExport.Column(H5io.Numbers(table, "peak_time", H5T.NATIVE_DOUBLE, d.Peaks.Select(p => p / rate).ToArray(), keepOpen: true),
                    "time of the spike's peak, s");
                if (d.Clusters != null)
                {
                    NwbExport.Column(H5io.Numbers(table, "cluster", H5T.NATIVE_INT32, d.Clusters, keepOpen: true),
                        "cluster of the spike (a unit in /units with its electrode), -1 for none");
                }
            }
            finally
            {
                H5G.close(table);
            }
        }

        /// <summary>The units: a cluster on an electrode, of each classified detector, in order.</summary>
        internal static List<NwbUnit> Units(IEnumerable<NwbDetections> detections, double rate)
        {
            var units = new List<NwbUnit>();
            foreach (NwbDetections d in detections.Where(d => d.Clusters != null))
            {
                var groups = Enumerable.Range(0, d.Peaks.Length)
                    .Where(i => d.Clusters![i] >= 0)
                    .GroupBy(i => (Channel: d.Channels[i], Cluster: d.Clusters![i]))
                    .OrderBy(g => g.Key.Channel).ThenBy(g => g.Key.Cluster);
                foreach (var g in groups)
                {
                    int c = g.Key.Cluster;
                    string name = d.ClusterNames != null && c < d.ClusterNames.Length ? d.ClusterNames[c] : $"Cluster {c + 1}";
                    double[] times = g.Select(i => d.Peaks[i] / rate).Order().ToArray();
                    units.Add(new NwbUnit(d.Method, c, name, g.Key.Channel, times));
                }
            }
            return units;
        }

        private static void WriteUnits(long file, List<NwbUnit> units, IReadOnlyDictionary<int, int> rowOf)
        {
            int u = units.Count;
            long table = H5io.CreateGroup(file, UnitsPath);
            try
            {
                H5io.Attribute(table, "colnames", new[] { "spike_times", "electrodes", "detector", "cluster", "cluster_name" }, true);
                H5io.Attribute(table, "description", "units: the spikes of one cluster on one electrode");
                NwbExport.Typed(table, "Units");
                NwbExport.Ids(table, u);

                NwbExport.Column(H5io.Numbers(table, "spike_times", H5T.NATIVE_DOUBLE, units.SelectMany(x => x.SpikeTimes).ToArray(),
                    keepOpen: true), "the spike times for each unit in seconds");
                long end = 0;
                Index(file, table, UnitsPath, "spike_times", units.Select(x => (ulong)(end += x.SpikeTimes.Length)).ToArray());

                NwbExport.Region(file, table, "electrodes", units.Select(x => (long)rowOf[x.Channel]).ToArray(),
                    "electrode of each unit");
                Index(file, table, UnitsPath, "electrodes", Enumerable.Range(1, u).Select(i => (ulong)i).ToArray());

                NwbExport.Column(H5io.Text(table, "detector", units.Select(x => x.Detector).ToArray(), true, keepOpen: true),
                    "detector whose spikes the unit has");
                NwbExport.Column(H5io.Numbers(table, "cluster", H5T.NATIVE_INT32, units.Select(x => x.Cluster).ToArray(), keepOpen: true),
                    "cluster of the unit on its electrode, from 0");
                NwbExport.Column(H5io.Text(table, "cluster_name", units.Select(x => x.ClusterName).ToArray(), true, keepOpen: true),
                    "name of the cluster");
            }
            finally
            {
                H5G.close(table);
            }
        }

        /// <summary>VectorIndex <c>&lt;column&gt;_index</c>: the end of each row in the column.</summary>
        internal static void Index(long file, long table, string tablePath, string column, ulong[] ends)
        {
            long dset = H5io.Numbers(table, column + "_index", H5T.NATIVE_UINT64, ends, keepOpen: true);
            try
            {
                H5io.Attribute(dset, "description", $"Index for VectorData '{column}'");
                NwbExport.Typed(dset, "VectorIndex", "hdmf-common");
                H5io.ReferenceAttribute(file, dset, "target", tablePath + "/" + column);
            }
            finally
            {
                H5D.close(dset);
            }
        }

        // ---- reading ----

        /// <summary>The detection tables of the file.</summary>
        public static List<NwbDetections> ReadDetections(long file, IReadOnlyList<int> channelOfRow, double rate)
        {
            var result = new List<NwbDetections>();
            foreach (string name in H5io.Children(file, ModulePath))
            {
                string path = ModulePath + "/" + name;
                if (H5io.TextAttribute(file, path, "neurodata_type") != "DynamicTable") { continue; }
                long[]? rows = H5io.IntegerDataset(file, path + "/electrodes");
                long[]? peaks = H5io.IntegerDataset(file, path + "/peak_sample");
                if (rows == null || peaks == null || rows.Length != peaks.Length) { continue; }
                if (rows.Any(r => r < 0 || r >= channelOfRow.Count || channelOfRow[(int)r] < 0)) { continue; }
                long[]? clusters = H5io.IntegerDataset(file, path + "/cluster");
                double[]? processed = H5io.NumberAttributes(file, path, "bci_processed_channels");
                result.Add(new NwbDetections(
                    H5io.TextAttribute(file, path, "bci_method") ?? name,
                    H5io.TextAttribute(file, path, "description") ?? "",
                    rows.Select(r => channelOfRow[(int)r]).ToArray(),
                    peaks,
                    processed?.Select(v => (int)v).ToArray() ?? Array.Empty<int>(),
                    clusters != null && clusters.Length == peaks.Length ? clusters.Select(c => (int)c).ToArray() : null));
            }
            return result;
        }

        /// <summary>The units table, or an empty list.</summary>
        public static List<NwbUnit> ReadUnits(long file, IReadOnlyList<int> channelOfRow)
        {
            var units = new List<NwbUnit>();
            double[]? times = H5io.NumberDataset(file, UnitsPath + "/spike_times");
            long[]? ends = H5io.IntegerDataset(file, UnitsPath + "/spike_times_index");
            if (times == null || ends == null) { return units; }
            long[]? electrodes = H5io.IntegerDataset(file, UnitsPath + "/electrodes");
            long[]? electrodeEnds = H5io.IntegerDataset(file, UnitsPath + "/electrodes_index");
            string[]? detectors = H5io.TextDataset(file, UnitsPath + "/detector");
            long[]? clusters = H5io.IntegerDataset(file, UnitsPath + "/cluster");
            string[]? names = H5io.TextDataset(file, UnitsPath + "/cluster_name");
            long start = 0;
            for (int u = 0; u < ends.Length; ++u)
            {
                int channel = -1;
                if (electrodes != null)
                {
                    // The first electrode of the unit.
                    long first = electrodeEnds == null ? u : u == 0 ? 0 : electrodeEnds[u - 1];
                    if (first < electrodes.Length && electrodes[first] >= 0 && electrodes[first] < channelOfRow.Count)
                    {
                        channel = channelOfRow[(int)electrodes[first]];
                    }
                }
                units.Add(new NwbUnit(detectors?.ElementAtOrDefault(u) ?? "", (int)(clusters?.ElementAtOrDefault(u) ?? -1),
                    names?.ElementAtOrDefault(u) ?? "", channel, times[(int)start..(int)ends[u]]));
                start = ends[u];
            }
            return units;
        }
    }
}
