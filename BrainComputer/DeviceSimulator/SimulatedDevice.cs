using NeuroInterfaces;

namespace DeviceSimulator
{
    /// <summary>
    /// Test device: records synthetic spikes whose times are known (<see cref="SpikeSimulator"/>).
    /// </summary>
    public sealed class SimulatedDevice : IStreamingDevice
    {
        private SimulatorControl? _control;

        private SimulatorControl Panel => _control ??= new SimulatorControl();

        /// <inheritdoc />
        public string Name => "Simulator";

        /// <inheritdoc />
        public Control ParametersControl => Panel;

        /// <inheritdoc />
        public Func<IProgress<int>, CancellationToken, IBrainRawData> PrepareRecording()
        {
            SimulatorSettings settings = Panel.ReadSettings();
            if (Panel.CulturePath is { } path)
            {
                // Loaded anew for each recording: the same file gives the same recording.
                CultureNetwork culture = CultureNetwork.Load(path);
                return (progress, cancel) => SpikeSimulator.Record(settings, culture, progress, cancel);
            }
            settings.Validate();
            return (progress, cancel) => SpikeSimulator.Record(settings, progress, cancel);
        }

        /// <inheritdoc />
        /// <remarks>Live recording is of a saved culture (<see cref="CultureStream"/>).</remarks>
        public IBrainStream OpenStream()
        {
            SimulatorSettings settings = Panel.ReadSettings();
            string path = Panel.CulturePath ?? throw new InvalidOperationException("Live recording is of a saved culture: choose one under Firing of a saved culture.");
            return new CultureStream(settings, CultureNetwork.Load(path), Panel.LiveSpeed);
        }

        /// <inheritdoc />
        public void Recorded(IBrainRawData raw)
        {
            if (raw is SimulatedRecording recording)
            {
                Panel.ShowRecorded(recording);
            }
        }
    }
}
