namespace NeuroInterfaces
{
    /// <summary>The spikes a simulated recording truly contains.</summary>
    /// <param name="Channels">channel of each spike (ch = r·C + c)</param>
    /// <param name="Peaks">peak sample of each spike</param>
    /// <param name="Units">neuron of each spike</param>
    /// <param name="Types">kind of neuron of each spike, -1 unknown</param>
    public sealed record TrueSpikes(int[] Channels, long[] Peaks, int[] Units, int[] Types);

    /// <summary>
    /// Optional interface of a recording that knows what it truly contains (a simulator's, or a
    /// file that saved it): to score detection and reconstruction against.
    /// </summary>
    public interface ISimulationTruth
    {
        /// <summary>How the recording was made, e.g. the simulator's settings.</summary>
        string TruthDescription { get; }

        /// <summary>The true spikes; null when unknown.</summary>
        TrueSpikes? TrueSpikes { get; }

        /// <summary>The true morphology of its neurons; null when it has none.</summary>
        MorphologyTruth? TrueMorphology { get; }
    }
}
