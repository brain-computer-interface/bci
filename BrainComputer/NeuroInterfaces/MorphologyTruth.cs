using System.Text.Json;

namespace NeuroInterfaces
{
    /// <summary>
    /// Points of a tree (an axon with its branches, or the dendrites), in electrode units:
    /// electrode r, c lies at row r, column c.
    /// </summary>
    /// <param name="Rows">row of each point</param>
    /// <param name="Cols">column of each point</param>
    /// <param name="Parents">point each one grows from, -1 for one that starts at the soma</param>
    /// <param name="Path">path from the soma to each point along the tree, electrodes</param>
    public sealed record TreePoints(double[] Rows, double[] Cols, int[] Parents, double[] Path)
    {
        /// <summary>A tree without points.</summary>
        public static TreePoints Empty { get; } = new(Array.Empty<double>(), Array.Empty<double>(), Array.Empty<int>(), Array.Empty<double>());

        /// <summary>Number of points.</summary>
        public int Count => Rows.Length;

        /// <summary>Total length of the tree: every point's distance from its parent, electrodes.</summary>
        public double TotalLength
        {
            get
            {
                double sum = 0;
                for (int i = 0; i < Count; ++i)
                {
                    if (Parents[i] >= 0) { sum += Math.Sqrt(Math.Pow(Rows[i] - Rows[Parents[i]], 2) + Math.Pow(Cols[i] - Cols[Parents[i]], 2)); }
                }
                return sum;
            }
        }

        /// <summary>Longest path from the soma, electrodes.</summary>
        public double Reach => Count == 0 ? 0 : Path.Max();

        /// <summary>Points where the tree branches: those with two or more children.</summary>
        public int BranchPoints => Parents.Where(p => p >= 0).GroupBy(p => p).Count(g => g.Count() > 1);

        /// <summary>Distance from a place to the nearest point, electrodes; infinity without points.</summary>
        public double DistanceTo(double row, double col)
        {
            double best = double.PositiveInfinity;
            for (int i = 0; i < Count; ++i) { best = Math.Min(best, (Rows[i] - row) * (Rows[i] - row) + (Cols[i] - col) * (Cols[i] - col)); }
            return Math.Sqrt(best);
        }
    }

    /// <summary>A neuron as it truly is, e.g. placed by a simulator, in electrode units.</summary>
    /// <param name="Index">its number, as its spikes are labelled</param>
    /// <param name="Type">kind of waveform, -1 for none</param>
    /// <param name="SomaRow">soma row</param>
    /// <param name="SomaCol">soma column</param>
    /// <param name="AmplitudeUv">spike amplitude right at the soma, µV</param>
    /// <param name="VelocityElectrodesPerMs">axonal conduction velocity, electrodes per ms</param>
    /// <param name="Axon">axon and its branches</param>
    /// <param name="Dendrites">dendrites</param>
    public sealed record TrueNeuron(int Index, int Type, double SomaRow, double SomaCol, double AmplitudeUv, double VelocityElectrodesPerMs,
        TreePoints Axon, TreePoints Dendrites);

    /// <summary>
    /// The true morphology of the neurons of a recording, to check a reconstruction against;
    /// saved as JSON.
    /// </summary>
    /// <param name="Rows">electrode rows</param>
    /// <param name="Cols">electrode columns</param>
    /// <param name="PitchUm">distance between neighbouring electrodes, µm</param>
    /// <param name="Neurons">the neurons</param>
    public sealed record MorphologyTruth(int Rows, int Cols, double PitchUm, TrueNeuron[] Neurons)
    {
        private static readonly JsonSerializerOptions Options = new() { WriteIndented = false };

        /// <summary>Write as JSON.</summary>
        public void Save(Stream stream) => JsonSerializer.Serialize(stream, this, Options);

        /// <summary>Read from JSON.</summary>
        /// <exception cref="InvalidDataException">not a morphology</exception>
        public static MorphologyTruth Load(Stream stream)
        {
            MorphologyTruth? truth;
            try
            {
                truth = JsonSerializer.Deserialize<MorphologyTruth>(stream, Options);
            }
            catch (JsonException ex)
            {
                throw new InvalidDataException("The file is not a saved morphology: " + ex.Message, ex);
            }
            if (truth?.Neurons == null || truth.Rows < 1 || truth.Cols < 1)
            {
                throw new InvalidDataException("The file is not a saved morphology.");
            }
            return truth;
        }
    }
}
