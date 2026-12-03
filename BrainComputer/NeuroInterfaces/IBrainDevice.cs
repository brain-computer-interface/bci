namespace NeuroInterfaces
{
    /// <summary>
    /// Recording device, loaded as a plugin: the application lists it in the Device menu,
    /// shows its parameters and opens what it records as it opens a recording file.
    /// </summary>
    /// <remarks>
    /// Only whole recordings for now; live streaming is to be added as a separate capability.
    /// </remarks>
    public interface IBrainDevice
    {
        /// <summary>Device name, shown in the Device menu and as the caption of its window.</summary>
        string Name { get; }

        /// <summary>Control with the device's parameters, shown above the Record button.</summary>
        Control ParametersControl { get; }

        /// <summary>
        /// Read the parameters (on the UI thread) and return the recording to run.
        /// </summary>
        /// <returns>
        /// Recording, run on a background thread with progress (0..100) and cancellation
        /// (it then throws <see cref="OperationCanceledException"/>); it returns the recorded data,
        /// which the application opens on the UI thread.
        /// </returns>
        /// <exception cref="Exception">a parameter is invalid; the message is shown to the user</exception>
        Func<IProgress<int>, CancellationToken, IBrainRawData> PrepareRecording();

        /// <summary>
        /// Called on the UI thread with what the recording returned, once the application has
        /// opened it: e.g. to offer its ground truth for saving.
        /// </summary>
        void Recorded(IBrainRawData raw);
    }
}
