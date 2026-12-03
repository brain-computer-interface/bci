namespace NeuroInterfaces
{
    /// <summary>
    /// What a spike detector supplies to the spike detection view (ControlsUI.SpikeDetectionView):
    /// its parameters and its detection. Everything else (charts, channel and burst lists, playback, Save/Load)
    /// is the view's.
    /// </summary>
    public interface ISpikeDetectorPanel
    {
        /// <summary>Detector name, used as the caption of message boxes.</summary>
        string Title { get; }

        /// <summary>The detector whose spikes the view shows.</summary>
        IDetectedSpikes Spikes { get; }

        /// <summary>
        /// Incremented whenever the recording is replaced: a result computed for an older
        /// generation belongs to another recording.
        /// </summary>
        int Generation { get; }

        /// <summary>Raised when the recording is replaced, before the spikes are removed.</summary>
        event EventHandler? RecordingChanged;

        /// <summary>
        /// Control with the detector's parameters, shown above the Calculate button.
        /// </summary>
        Control ParametersControl { get; }

        /// <summary>
        /// Read the parameters (on the UI thread) and return the detection to run.
        /// </summary>
        /// <param name="raw">recording</param>
        /// <returns>
        /// Detection, run on a background thread with progress (0..100) and cancellation; it
        /// returns the action that stores its result in the detector, which the view calls on
        /// the UI thread unless the recording has been replaced meanwhile.
        /// </returns>
        /// <exception cref="Exception">a parameter is invalid; the message is shown to the user</exception>
        Func<IProgress<int>, CancellationToken, Action> PrepareDetection(IBrainRawData raw);

        /// <summary>
        /// Comment line of a saved spike file: the method and its parameters.
        /// </summary>
        string SaveComment(IBrainRawData raw);

        /// <summary>
        /// Store spikes loaded from a file in the detector, cutting their waveforms from the recording.
        /// </summary>
        /// <param name="raw">recording</param>
        /// <param name="channels">channel of each spike</param>
        /// <param name="peaks">peak sample of each spike</param>
        void ApplySpikeTimes(IBrainRawData raw, int[] channels, long[] peaks);

        /// <summary>
        /// Text added to a channel's line in the channel list, e.g. ", RMS 12 µV"; empty for none.
        /// </summary>
        string ChannelDetails(int ch);
    }
}
