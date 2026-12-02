namespace NeuroInterfaces
{
    /// <summary>
    /// Interface for represent detected spikes
    /// </summary>
    public interface IDetectedSpikes
    {
        /// <summary>
        /// delegate
        /// </summary>
        /// <param name="sender">IDetectedSpikes</param>
        delegate void OnDetectedSpikesEventHandler(object sender);

        /// <summary>
        /// event
        /// </summary>
        event OnDetectedSpikesEventHandler OnDetectedSpikes;

        /// <summary>
        /// Spike detection method
        /// </summary>
        string MethodName { get; }

        /// <summary>
        /// Recording to detect spikes in; null when no recording is open
        /// </summary>
        IBrainRawData? BrainRawData { get; set; }

        /// <summary>
        /// Method parameters
        /// </summary>
        List<Tuple<string, Type>> Parameters { get; set; }

        /// <summary>
        /// Minimal digital value
        /// </summary>
        ushort MinDigitValue { get; set; }

        /// <summary>
        /// Maximal digital value
        /// </summary>
        ushort MaxDigitValue { get; set; }

        /// <summary>
        /// Minimal analog value
        /// </summary>
        double MinAnalogValue { get; set; }

        /// <summary>
        /// Maximal analog value
        /// </summary>
        double MaxAnalogValue { get; set; }

        /// <summary>
        /// Sampling rate
        /// </summary>
        double SamplingRate { get; set; }

        /// <summary>
        /// Channel of each detected spike (chip channel ch = r·C + c), parallel to <see cref="PeakTimes"/>
        /// </summary>
        int[] ChannelIdx { get; set; }

        /// <summary>
        /// Channels to process (chip channels ch = r·C + c); empty means all.
        /// After detection: the channels that were processed.
        /// </summary>
        int[] Channels { get; set; }

        /// <summary>
        /// Pre/Post peak relation
        /// </summary>
        double PeekRelation { get; set; }

        /// <summary>
        /// Peaks times, samples from the start of the recording
        /// </summary>
        long[] PeakTimes { get; set; }

        /// <summary>
        /// Spike size in samples counts
        /// </summary>
        int SpikeSize { get; set; }

        /// <summary>
        /// Spikes forms
        /// </summary>
        List<ushort[]> Spikes { get; set; }

        /// <summary>
        /// Interface for clustered spikes
        /// </summary>
        ISpikesClustered? SpikesClustered { get; set; }

        /// <summary>
        /// Interface for spike trains
        /// </summary>
        ISpikesTrains? SpikesTrains { get; set; }

        /// <summary>
        /// Spike detector control
        /// </summary>
        System.Windows.Forms.Control Control { get; set; }

    }
}
