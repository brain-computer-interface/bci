namespace NeuroInterfaces
{
    /// <summary>
    /// A spike classifier plugin: groups the spikes a detector found (its result goes to the
    /// detector's <see cref="IDetectedSpikes.SpikesClustered"/>).
    /// </summary>
    public interface ISpikeClusterer
    {
        /// <summary>Name shown in the menu.</summary>
        string Name { get; }

        /// <summary>The application's spike detectors, whose spikes can be classified.</summary>
        IReadOnlyList<IDetectedSpikes> Detectors { get; set; }

        /// <summary>Window content; created on first use, on the UI thread.</summary>
        System.Windows.Forms.Control Control { get; }
    }
}
