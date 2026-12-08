using HDF.PInvoke;
using NeuroInterfaces;

namespace BrainComputer.BrainRaw.Nwb
{
    /// <summary>Neurons reconstructed from the spikes of one detector, as saved in or read from an NWB file.</summary>
    /// <param name="Detector">detector whose spikes they were reconstructed from</param>
    /// <param name="Description">how they were reconstructed</param>
    /// <param name="Neurons">the neurons, in electrode units</param>
    internal sealed record NwbMorphology(string Detector, string Description, IReadOnlyList<ReconstructedNeuron> Neurons);

    /// <summary>
    /// Morphology and simulation truth in NWB, under <c>/analysis</c>, in electrode units
    /// (electrode r, c at row r, column c):
    /// <list type="bullet">
    /// <item><c>morphology_&lt;detector&gt;</c>: a row per reconstructed neuron: soma, amplitude,
    /// axon electrodes and the electrode each was reached from, velocity, axon length;</item>
    /// <item><c>simulation_true_spikes</c>: the spikes a simulated recording truly contains;</item>
    /// <item><c>simulation_true_neurons</c>: its neurons as placed: soma, axon and dendrite
    /// trees as points with their parents and path from the soma.</item>
    /// </list>
    /// </summary>
    internal static class NwbAnalysis
    {
        public const string AnalysisPath = "/analysis";
        public const string TrueSpikesPath = AnalysisPath + "/simulation_true_spikes";
        public const string TrueNeuronsPath = AnalysisPath + "/simulation_true_neurons";

        internal static string TableName(string detector) => "morphology_" + NwbSpikes.TableName(detector).Substring("spikes_".Length);

        // ---- writing ----

        /// <summary>Writes the reconstructions and, for a recording that knows it, the truth.</summary>
        public static void Write(long file, IReadOnlyList<NwbMorphology> morphologies, ISimulationTruth? truth,
            IReadOnlyDictionary<int, int> rowOf, double rate)
        {
            var names = new HashSet<string>();
            foreach (NwbMorphology m in morphologies.Where(m => m.Neurons.Count > 0))
            {
                string name = TableName(m.Detector);
                for (int k = 2; !names.Add(name); ++k) { name = TableName(m.Detector) + "_" + k; }
                WriteReconstruction(file, AnalysisPath + "/" + name, m, rowOf);
            }
            if (truth == null) { return; }
            if (truth.TrueSpikes is { Peaks.Length: > 0 } spikes) { WriteTrueSpikes(file, spikes, truth.TruthDescription, rowOf, rate); }
            if (truth.TrueMorphology is { Neurons.Length: > 0 } neurons) { WriteTrueNeurons(file, neurons, truth.TruthDescription); }
        }

        private static long Row(IReadOnlyDictionary<int, int> rowOf, int channel, string what) =>
            rowOf.TryGetValue(channel, out int row) ? row
                : throw new InvalidDataException($"{what}: electrode {channel}, which the recording does not have.");

        private static void WriteReconstruction(long file, string path, NwbMorphology m, IReadOnlyDictionary<int, int> rowOf)
        {
            IReadOnlyList<ReconstructedNeuron> n = m.Neurons;
            bool axons = n.Any(x => x.AxonChannels.Length > 0);
            var columns = new List<string> { "soma_electrode", "soma_row", "soma_col", "amplitude_uv", "spikes",
                "velocity_electrodes_per_ms", "axon_length_electrodes" };
            if (axons) { columns.AddRange(new[] { "axon_electrodes", "axon_parents" }); }

            long table = H5io.CreateGroup(file, path);
            try
            {
                H5io.Attribute(table, "colnames", columns.ToArray(), true);
                H5io.Attribute(table, "description", string.IsNullOrWhiteSpace(m.Description) ? "reconstructed neurons" : m.Description);
                H5io.Attribute(table, "bci_detector", m.Detector);
                NwbExport.Typed(table, "DynamicTable", "hdmf-common");
                NwbExport.Ids(table, n.Count);
                string what = $"Morphology from {m.Detector}";
                NwbExport.Region(file, table, "soma_electrode", n.Select(x => Row(rowOf, x.SomaChannel, what)).ToArray(),
                    "electrode with the largest spike");
                Doubles(table, "soma_row", n.Select(x => x.SomaRow), "soma row, electrode units (fractional between electrodes)");
                Doubles(table, "soma_col", n.Select(x => x.SomaCol), "soma column, electrode units");
                Doubles(table, "amplitude_uv", n.Select(x => x.AmplitudeUv), "spike amplitude on the soma electrode, µV");
                NwbExport.Column(H5io.Numbers(table, "spikes", H5T.NATIVE_INT32, n.Select(x => x.Spikes).ToArray(), keepOpen: true),
                    "spikes of the neuron on the electrode it was reconstructed from");
                Doubles(table, "velocity_electrodes_per_ms", n.Select(x => x.VelocityElectrodesPerMs),
                    "conduction velocity along the axon, electrodes per ms; NaN if not measured");
                Doubles(table, "axon_length_electrodes", n.Select(x => x.AxonLength), "path from the soma to the farthest axon electrode, electrodes");
                if (axons)
                {
                    RaggedRegion(file, table, path, "axon_electrodes", n.Select(x => x.AxonChannels.Select(ch => Row(rowOf, ch, what)).ToArray()).ToArray(),
                        "electrodes the axon passes, in the order its spike reaches them");
                    RaggedRegion(file, table, path, "axon_parents", n.Select(x => x.AxonParents.Select(ch => Row(rowOf, ch, what)).ToArray()).ToArray(),
                        "for each axon electrode, the electrode it was reached from (the soma's for the first)");
                }
            }
            finally
            {
                H5G.close(table);
            }
        }

        private static void WriteTrueSpikes(long file, TrueSpikes s, string description, IReadOnlyDictionary<int, int> rowOf, double rate)
        {
            long table = H5io.CreateGroup(file, TrueSpikesPath);
            try
            {
                H5io.Attribute(table, "colnames", new[] { "electrodes", "peak_sample", "peak_time", "unit", "type" }, true);
                H5io.Attribute(table, "description", "spikes the simulated recording truly contains: " + description);
                NwbExport.Typed(table, "DynamicTable", "hdmf-common");
                NwbExport.Ids(table, s.Peaks.Length);
                NwbExport.Region(file, table, "electrodes", s.Channels.Select(ch => Row(rowOf, ch, "True spikes")).ToArray(), "electrode of each spike");
                NwbExport.Column(H5io.Numbers(table, "peak_sample", H5T.NATIVE_INT64, s.Peaks, keepOpen: true), "sample of the spike's peak");
                Doubles(table, "peak_time", s.Peaks.Select(p => p / rate), "time of the spike's peak, s");
                NwbExport.Column(H5io.Numbers(table, "unit", H5T.NATIVE_INT32, s.Units, keepOpen: true), "neuron of the spike");
                NwbExport.Column(H5io.Numbers(table, "type", H5T.NATIVE_INT32, s.Types, keepOpen: true), "kind of neuron, -1 unknown");
            }
            finally
            {
                H5G.close(table);
            }
        }

        private static void WriteTrueNeurons(long file, MorphologyTruth truth, string description)
        {
            TrueNeuron[] n = truth.Neurons;
            var columns = new List<string> { "neuron", "type", "soma_row", "soma_col", "amplitude_uv", "velocity_electrodes_per_ms" };
            var trees = new List<(string Name, Func<TrueNeuron, TreePoints> Of)> { ("axon", x => x.Axon), ("dendrite", x => x.Dendrites) };
            trees.RemoveAll(t => n.All(x => t.Of(x).Count == 0));
            foreach (var t in trees) { columns.AddRange(new[] { t.Name + "_row", t.Name + "_col", t.Name + "_parent", t.Name + "_path" }); }

            long table = H5io.CreateGroup(file, TrueNeuronsPath);
            try
            {
                H5io.Attribute(table, "colnames", columns.ToArray(), true);
                H5io.Attribute(table, "description", "neurons of the simulated recording as placed, electrode units: " + description);
                H5io.Attribute(table, "bci_rows", truth.Rows);
                H5io.Attribute(table, "bci_cols", truth.Cols);
                H5io.Attribute(table, "bci_pitch_um", truth.PitchUm);
                NwbExport.Typed(table, "DynamicTable", "hdmf-common");
                NwbExport.Ids(table, n.Length);
                NwbExport.Column(H5io.Numbers(table, "neuron", H5T.NATIVE_INT32, n.Select(x => x.Index).ToArray(), keepOpen: true),
                    "number of the neuron, as its spikes are labelled");
                NwbExport.Column(H5io.Numbers(table, "type", H5T.NATIVE_INT32, n.Select(x => x.Type).ToArray(), keepOpen: true),
                    "kind of waveform, -1 for none");
                Doubles(table, "soma_row", n.Select(x => x.SomaRow), "soma row, electrode units");
                Doubles(table, "soma_col", n.Select(x => x.SomaCol), "soma column, electrode units");
                Doubles(table, "amplitude_uv", n.Select(x => x.AmplitudeUv), "spike amplitude right at the soma, µV");
                Doubles(table, "velocity_electrodes_per_ms", n.Select(x => x.VelocityElectrodesPerMs), "axonal conduction velocity, electrodes per ms");
                foreach (var t in trees)
                {
                    Ragged(file, table, TrueNeuronsPath, t.Name + "_row", n.Select(x => t.Of(x).Rows).ToArray(), H5T.NATIVE_DOUBLE,
                        $"{t.Name} points: row, electrode units");
                    Ragged(file, table, TrueNeuronsPath, t.Name + "_col", n.Select(x => t.Of(x).Cols).ToArray(), H5T.NATIVE_DOUBLE,
                        $"{t.Name} points: column, electrode units");
                    Ragged(file, table, TrueNeuronsPath, t.Name + "_parent", n.Select(x => t.Of(x).Parents).ToArray(), H5T.NATIVE_INT32,
                        $"{t.Name} points: the point each grows from (index within the neuron's), -1 from the soma");
                    Ragged(file, table, TrueNeuronsPath, t.Name + "_path", n.Select(x => t.Of(x).Path).ToArray(), H5T.NATIVE_DOUBLE,
                        $"{t.Name} points: path from the soma along the tree, electrodes");
                }
            }
            finally
            {
                H5G.close(table);
            }
        }

        private static void Doubles(long table, string name, IEnumerable<double> values, string description) =>
            NwbExport.Column(H5io.Numbers(table, name, H5T.NATIVE_DOUBLE, values.ToArray(), keepOpen: true), description);

        private static ulong[] Ends<T>(T[][] rows)
        {
            ulong end = 0;
            return rows.Select(r => end += (ulong)r.Length).ToArray();
        }

        /// <summary>A ragged VectorData column and its index.</summary>
        private static void Ragged<T>(long file, long table, string tablePath, string name, T[][] rows, long type, string description)
            where T : struct
        {
            NwbExport.Column(H5io.Numbers(table, name, type, rows.SelectMany(r => r).ToArray(), keepOpen: true), description);
            NwbSpikes.Index(file, table, tablePath, name, Ends(rows));
        }

        /// <summary>A ragged DynamicTableRegion column (rows of the electrodes table) and its index.</summary>
        private static void RaggedRegion(long file, long table, string tablePath, string name, long[][] rows, string description)
        {
            NwbExport.Region(file, table, name, rows.SelectMany(r => r).ToArray(), description);
            NwbSpikes.Index(file, table, tablePath, name, Ends(rows));
        }

        // ---- reading ----

        /// <summary>The reconstructions saved in the file.</summary>
        public static List<NwbMorphology> ReadMorphologies(long file, IReadOnlyList<int> channelOfRow)
        {
            var result = new List<NwbMorphology>();
            foreach (string name in H5io.Children(file, AnalysisPath).Where(n => n.StartsWith("morphology_", StringComparison.Ordinal)))
            {
                string path = AnalysisPath + "/" + name;
                long[]? soma = H5io.IntegerDataset(file, path + "/soma_electrode");
                if (soma == null) { continue; }
                int Channel(long row) => row >= 0 && row < channelOfRow.Count ? channelOfRow[(int)row] : -1;
                double[] Column(string c) => H5io.NumberDataset(file, path + "/" + c) ?? Enumerable.Repeat(double.NaN, soma.Length).ToArray();
                double[] rows = Column("soma_row"), cols = Column("soma_col"), amplitude = Column("amplitude_uv"), spikes = Column("spikes"),
                    velocity = Column("velocity_electrodes_per_ms"), length = Column("axon_length_electrodes");
                long[][] axon = RaggedIntegers(file, path, "axon_electrodes", soma.Length);
                long[][] parents = RaggedIntegers(file, path, "axon_parents", soma.Length);
                var neurons = Enumerable.Range(0, soma.Length).Select(i => new ReconstructedNeuron(Channel(soma[i]), rows[i], cols[i],
                    amplitude[i], double.IsFinite(spikes[i]) ? (int)spikes[i] : 0, axon[i].Select(Channel).ToArray(),
                    parents[i].Select(Channel).ToArray(), velocity[i], length[i])).ToList();
                result.Add(new NwbMorphology(H5io.TextAttribute(file, path, "bci_detector") ?? name,
                    H5io.TextAttribute(file, path, "description") ?? "", neurons));
            }
            return result;
        }

        /// <summary>The simulation truth saved in the file: its description, spikes and neurons, each null when absent.</summary>
        public static (string Description, TrueSpikes? Spikes, MorphologyTruth? Morphology) ReadTruth(long file, IReadOnlyList<int> channelOfRow)
        {
            TrueSpikes? spikes = null;
            long[]? rows = H5io.IntegerDataset(file, TrueSpikesPath + "/electrodes");
            long[]? peaks = H5io.IntegerDataset(file, TrueSpikesPath + "/peak_sample");
            long[]? units = H5io.IntegerDataset(file, TrueSpikesPath + "/unit");
            long[]? types = H5io.IntegerDataset(file, TrueSpikesPath + "/type");
            if (rows != null && peaks != null && units != null && types != null && rows.Length == peaks.Length
                && rows.All(r => r >= 0 && r < channelOfRow.Count && channelOfRow[(int)r] >= 0))
            {
                spikes = new TrueSpikes(rows.Select(r => channelOfRow[(int)r]).ToArray(), peaks,
                    units.Select(u => (int)u).ToArray(), types.Select(t => (int)t).ToArray());
            }

            MorphologyTruth? morphology = null;
            long[]? index = H5io.IntegerDataset(file, TrueNeuronsPath + "/neuron");
            if (index != null)
            {
                int n = index.Length;
                string p = TrueNeuronsPath;
                double[] Column(string c) => H5io.NumberDataset(file, p + "/" + c) ?? new double[n];
                double[] type = Column("type"), somaRow = Column("soma_row"), somaCol = Column("soma_col"), amplitude = Column("amplitude_uv"),
                    velocity = Column("velocity_electrodes_per_ms");
                TreePoints[] Tree(string t)
                {
                    double[][] r = RaggedDoubles(file, p, t + "_row", n), c = RaggedDoubles(file, p, t + "_col", n),
                        parent = RaggedDoubles(file, p, t + "_parent", n), path = RaggedDoubles(file, p, t + "_path", n);
                    return Enumerable.Range(0, n).Select(i => r[i].Length == 0 ? TreePoints.Empty
                        : new TreePoints(r[i], c[i], parent[i].Select(v => (int)v).ToArray(), path[i])).ToArray();
                }
                TreePoints[] axon = Tree("axon"), dendrites = Tree("dendrite");
                var neurons = Enumerable.Range(0, n).Select(i => new TrueNeuron((int)index[i], (int)type[i], somaRow[i], somaCol[i],
                    amplitude[i], velocity[i], axon[i], dendrites[i])).ToArray();
                morphology = new MorphologyTruth(
                    (int)(H5io.NumberAttribute(file, p, "bci_rows") ?? 0), (int)(H5io.NumberAttribute(file, p, "bci_cols") ?? 0),
                    H5io.NumberAttribute(file, p, "bci_pitch_um") ?? 0, neurons);
            }

            string description = H5io.TextAttribute(file, TrueSpikesPath, "description")
                ?? H5io.TextAttribute(file, TrueNeuronsPath, "description") ?? "";
            return (description, spikes, morphology);
        }

        /// <summary>Rows of a ragged column; empty rows when the column is absent.</summary>
        private static double[][] RaggedDoubles(long file, string table, string name, int rows)
        {
            double[]? values = H5io.NumberDataset(file, table + "/" + name);
            long[]? ends = H5io.IntegerDataset(file, table + "/" + name + "_index");
            if (values == null || ends == null || ends.Length != rows) { return Enumerable.Repeat(Array.Empty<double>(), rows).ToArray(); }
            return Enumerable.Range(0, rows).Select(i => values[(int)(i == 0 ? 0 : ends[i - 1])..(int)ends[i]]).ToArray();
        }

        private static long[][] RaggedIntegers(long file, string table, string name, int rows)
        {
            long[]? values = H5io.IntegerDataset(file, table + "/" + name);
            long[]? ends = H5io.IntegerDataset(file, table + "/" + name + "_index");
            if (values == null || ends == null || ends.Length != rows) { return Enumerable.Repeat(Array.Empty<long>(), rows).ToArray(); }
            return Enumerable.Range(0, rows).Select(i => values[(int)(i == 0 ? 0 : ends[i - 1])..(int)ends[i]]).ToArray();
        }
    }
}
