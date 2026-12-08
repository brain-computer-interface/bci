namespace NeuroInterfaces
{
    /// <summary>
    /// Neurons reconstructed from the electrical footprints of their spikes on the electrode
    /// array. Positions and lengths are in electrode units: electrode r, c lies at row r,
    /// column c, so the distance between neighbours is 1 whatever the chip's pitch.
    /// </summary>
    public interface IReconstructedMorphology
    {
        /// <summary>The neurons.</summary>
        IReadOnlyList<ReconstructedNeuron> Neurons { get; }

        /// <summary>How they were reconstructed.</summary>
        string AlgorithmInfo { get; }
    }

    /// <summary>A neuron: its soma and axon on the electrode array, in electrode units.</summary>
    /// <param name="SomaChannel">electrode with the largest spike (ch = r·C + c)</param>
    /// <param name="SomaRow">soma row, fractional between electrodes</param>
    /// <param name="SomaCol">soma column, fractional between electrodes</param>
    /// <param name="AmplitudeUv">spike amplitude on <paramref name="SomaChannel"/>, µV</param>
    /// <param name="Spikes">spikes of the neuron the detector found on the electrode it was reconstructed from</param>
    /// <param name="AxonChannels">electrodes the axon passes, in the order its spike reaches them</param>
    /// <param name="AxonParents">for each of <paramref name="AxonChannels"/>, the electrode it was reached from (the soma's for the first)</param>
    /// <param name="VelocityElectrodesPerMs">conduction velocity along the axon, electrodes per ms; NaN if it could not be measured</param>
    /// <param name="AxonLength">path from the soma to the farthest axon electrode, electrodes</param>
    public sealed record ReconstructedNeuron(int SomaChannel, double SomaRow, double SomaCol, double AmplitudeUv, int Spikes,
        int[] AxonChannels, int[] AxonParents, double VelocityElectrodesPerMs, double AxonLength);

    /// <summary>
    /// A morphology reconstruction plugin: from the spikes a detector found (and their
    /// classification, if any), the neurons' somata and axons.
    /// </summary>
    public interface IMorphologyReconstructor
    {
        /// <summary>Name shown in the menu.</summary>
        string Name { get; }

        /// <summary>The application's spike detectors, whose spikes can be used.</summary>
        IReadOnlyList<IDetectedSpikes> Detectors { get; set; }

        /// <summary>Window content; created on first use, on the UI thread.</summary>
        System.Windows.Forms.Control Control { get; }

        /// <summary>The last reconstruction, while it fits its detector's spikes; null if none.</summary>
        IReconstructedMorphology? Result => null;

        /// <summary>The detector whose spikes <see cref="Result"/> was reconstructed from.</summary>
        IDetectedSpikes? ResultDetector => null;
    }
}
