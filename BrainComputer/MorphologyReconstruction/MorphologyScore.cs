using System.Globalization;
using System.Text;
using NeuroInterfaces;

namespace MorphologyReconstruction
{
    /// <summary>
    /// How far a reconstruction is from the true morphology. Each true neuron is paired with the
    /// unpaired reconstructed one whose soma is nearest, within <see cref="SomaMatch"/>
    /// electrodes. A reconstructed axon electrode is right when it lies within
    /// <see cref="AxonNear"/> of the true axon; the true axon's electrodes are those within
    /// <see cref="AxonOn"/> of it, beyond <see cref="SomaReach"/> of the soma.
    /// </summary>
    /// <param name="True">true neurons</param>
    /// <param name="Found">reconstructed neurons</param>
    /// <param name="Matched">true neurons paired with a reconstructed one</param>
    /// <param name="SomaError">mean distance of the paired somata, electrodes</param>
    /// <param name="NearestError">mean distance from the true soma to the paired one's soma electrode: what the electrode alone would give</param>
    /// <param name="VelocityError">mean |measured / true − 1| of the paired neurons with a velocity</param>
    /// <param name="WithVelocity">paired neurons with a velocity</param>
    /// <param name="AxonPrecision">share of the paired neurons' axon electrodes that are right</param>
    /// <param name="AxonRecall">share of the true axon electrodes the paired neurons found</param>
    /// <param name="Detail">a line per true neuron</param>
    public sealed record MorphologyScore(int True, int Found, int Matched, double SomaError, double NearestError,
        double VelocityError, int WithVelocity, double AxonPrecision, double AxonRecall, string Detail)
    {
        /// <summary>Somata farther apart than this are not the same neuron, electrodes.</summary>
        public const double SomaMatch = 1.5;

        /// <summary>A reconstructed axon electrode this close to the true axon is right, electrodes.</summary>
        public const double AxonNear = 0.75;

        /// <summary>An electrode this close to the true axon is on it, electrodes.</summary>
        public const double AxonOn = 0.3;

        /// <summary>Electrodes this close to the soma are not counted as axon, electrodes.</summary>
        public const double SomaReach = 1.5;

        /// <summary>Unpaired reconstructed neurons: duplicates or neurons that are not there.</summary>
        public int Extra => Found - Matched;

        /// <summary>Compare.</summary>
        public static MorphologyScore Compare(MorphologyTruth truth, IReadOnlyList<ReconstructedNeuron> found)
        {
            int cols = truth.Cols, channels = truth.Rows * truth.Cols;
            var used = new HashSet<int>();
            var somaErr = new List<double>();
            var nearErr = new List<double>();
            var velErr = new List<double>();
            int right = 0, foundAxon = 0, hit = 0, trueAxon = 0;
            var detail = new StringBuilder();
            CultureInfo inv = CultureInfo.InvariantCulture;
            foreach (TrueNeuron t in truth.Neurons)
            {
                double Dist(double r, double c) => Math.Sqrt((r - t.SomaRow) * (r - t.SomaRow) + (c - t.SomaCol) * (c - t.SomaCol));
                int best = -1;
                for (int k = 0; k < found.Count; ++k)
                {
                    if (!used.Contains(k) && (best < 0 || Dist(found[k].SomaRow, found[k].SomaCol) < Dist(found[best].SomaRow, found[best].SomaCol))) { best = k; }
                }
                if (best < 0 || Dist(found[best].SomaRow, found[best].SomaCol) > SomaMatch)
                {
                    detail.AppendLine(string.Format(inv, "true {0} at ({1:0.0},{2:0.0}) {3:0} µV: not found", t.Index, t.SomaRow, t.SomaCol, t.AmplitudeUv));
                    continue;
                }
                used.Add(best);
                ReconstructedNeuron n = found[best];
                somaErr.Add(Dist(n.SomaRow, n.SomaCol));
                nearErr.Add(Dist(n.SomaChannel / cols, n.SomaChannel % cols));
                if (double.IsFinite(n.VelocityElectrodesPerMs) && t.VelocityElectrodesPerMs > 0)
                {
                    velErr.Add(Math.Abs(n.VelocityElectrodesPerMs / t.VelocityElectrodesPerMs - 1));
                }
                int ok = n.AxonChannels.Count(ch => t.Axon.DistanceTo(ch / cols, ch % cols) <= AxonNear);
                right += ok;
                foundAxon += n.AxonChannels.Length;
                int[] onAxon = Enumerable.Range(0, channels)
                    .Where(ch => t.Axon.DistanceTo(ch / cols, ch % cols) <= AxonOn && Dist(ch / cols, ch % cols) > SomaReach).ToArray();
                int caught = onAxon.Count(ch => n.AxonChannels.Contains(ch));
                trueAxon += onAxon.Length;
                hit += caught;
                detail.AppendLine(string.Format(inv,
                    "true {0} at ({1:0.0},{2:0.0}) {3:0} µV, axon {4:0.0} el, {5} branch points → ({6:0.0},{7:0.0}) {8:0} µV, axon {9} el ({10} right, {11}/{12} found), v {13:0.0} (true {14:0.0})",
                    t.Index, t.SomaRow, t.SomaCol, t.AmplitudeUv, t.Axon.TotalLength, t.Axon.BranchPoints, n.SomaRow, n.SomaCol, n.AmplitudeUv,
                    n.AxonChannels.Length, ok, caught, onAxon.Length, n.VelocityElectrodesPerMs, t.VelocityElectrodesPerMs));
            }
            return new MorphologyScore(truth.Neurons.Length, found.Count, somaErr.Count,
                somaErr.DefaultIfEmpty(double.NaN).Average(), nearErr.DefaultIfEmpty(double.NaN).Average(),
                velErr.DefaultIfEmpty(double.NaN).Average(), velErr.Count,
                foundAxon == 0 ? double.NaN : (double)right / foundAxon, trueAxon == 0 ? double.NaN : (double)hit / trueAxon,
                detail.ToString());
        }

        /// <summary>One paragraph: neurons, soma, axon and velocity.</summary>
        public string Summary => string.Format(CultureInfo.CurrentCulture,
            "{0} of {1} true neurons found, {2} extra; soma error {3:0.00} el (its electrode alone {4:0.00}); " +
            "axon electrodes: {5:P0} right, {6:P0} of the true found; velocity error {7:P0} on {8} neurons.",
            Matched, True, Extra, SomaError, NearestError, AxonPrecision, AxonRecall, VelocityError, WithVelocity);

        /// <inheritdoc />
        public override string ToString() => Summary + Environment.NewLine + Detail;
    }
}
