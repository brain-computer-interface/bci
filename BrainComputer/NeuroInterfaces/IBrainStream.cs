namespace NeuroInterfaces
{
    /// <summary>
    /// What a stream's samples are: the electrode grid, the sampling rate and the ADC. Channel
    /// ch = r·C + c, as in a recording.
    /// </summary>
    /// <param name="Rows">electrode rows</param>
    /// <param name="Cols">electrode columns</param>
    /// <param name="SamplingRate">samples per second of each channel</param>
    /// <param name="BitsAdc">ADC resolution, bits</param>
    /// <param name="MinDigit">smallest raw value</param>
    /// <param name="MaxDigit">largest raw value</param>
    /// <param name="MinUv">value of <paramref name="MinDigit"/>, µV</param>
    /// <param name="MaxUv">value of <paramref name="MaxDigit"/>, µV</param>
    public sealed record StreamFormat(int Rows, int Cols, double SamplingRate, byte BitsAdc, ushort MinDigit, ushort MaxDigit,
        double MinUv, double MaxUv)
    {
        /// <summary>Electrodes.</summary>
        public int Channels => Rows * Cols;

        /// <summary>Value of a raw sample, µV, as a recording of this format gives it.</summary>
        public double ToAnalog(ushort raw) => MaxDigit == MinDigit ? MinUv : MinUv + (raw - MinDigit) * (MaxUv - MinUv) / (MaxDigit - MinDigit);
    }

    /// <summary>
    /// Samples as a device records them, chunk by chunk. Used from one thread at a time:
    /// <see cref="Read"/> on a worker, the rest once it has stopped.
    /// </summary>
    public interface IBrainStream : IDisposable
    {
        /// <summary>What the samples are.</summary>
        StreamFormat Format { get; }

        /// <summary>Most samples of each channel one <see cref="Read"/> gives.</summary>
        int ChunkSamples { get; }

        /// <summary>Samples of each channel read so far.</summary>
        long Position { get; }

        /// <summary>
        /// The next chunk: waits until the device has recorded it (a simulator may keep to
        /// real time or run as fast as it can).
        /// </summary>
        /// <param name="chunk">one array per channel, each at least <see cref="ChunkSamples"/> long; filled from 0</param>
        /// <param name="cancel">cancellation: throws <see cref="OperationCanceledException"/></param>
        /// <returns>samples of each channel in the chunk; 0 when the stream has ended</returns>
        int Read(ushort[][] chunk, CancellationToken cancel);

        /// <summary>
        /// Everything read so far, as a recording the application opens as a recorded one (a
        /// simulator's with what it truly contains).
        /// </summary>
        IBrainRawData Recorded();
    }

    /// <summary>A pulse given through a stream: the sample it was delivered at, from the stream's start, and its electrodes.</summary>
    public sealed record StreamPulse(long Sample, int[] Channels);

    /// <summary>
    /// A stream whose device can also stimulate: optional, on top of <see cref="IBrainStream"/>.
    /// Called from the thread that reads, between reads: a closed loop reads, finds spikes,
    /// and pulses in answer.
    /// </summary>
    public interface IStimulatingStream : IBrainStream
    {
        /// <summary>
        /// Pulse <paramref name="channels"/> together as soon as the device can: at a sample at
        /// or after <see cref="IBrainStream.Position"/>, which is returned. The pulse's artifact
        /// shows in the samples, as a real device's would.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">a channel is not on the array</exception>
        long Stimulate(IReadOnlyCollection<int> channels);

        /// <summary>Pulses given so far, in order.</summary>
        IReadOnlyList<StreamPulse> Pulses { get; }
    }

    /// <summary>A recording device that can also stream live: optional, on top of <see cref="IBrainDevice"/>.</summary>
    public interface IStreamingDevice : IBrainDevice
    {
        /// <summary>
        /// Read the parameters (on the UI thread) and open a stream with them.
        /// </summary>
        /// <exception cref="Exception">a parameter is invalid, or the device cannot stream so; the message is shown to the user</exception>
        IBrainStream OpenStream();
    }

    /// <summary>A spike found while streaming: its channel and peak sample from the stream's start.</summary>
    public readonly record struct OnlineSpike(int Channel, long Peak);

    /// <summary>
    /// Spike detection on a stream, chunk by chunk, as the samples come: each spike is reported
    /// a short time after its peak (<see cref="DelaySamples"/>), never waiting for the end.
    /// Used from one thread.
    /// </summary>
    public interface IOnlineSpikeDetector
    {
        /// <summary>Method, as the detector's <see cref="IDetectedSpikes.MethodName"/>.</summary>
        string MethodName { get; }

        /// <summary>The method and its settings, one line.</summary>
        string Description { get; }

        /// <summary>Longest time from a spike's peak to its report, samples (beyond the chunk it lies in).</summary>
        int DelaySamples { get; }

        /// <summary>
        /// The next chunk of every channel, µV; the spikes found are added in time order per channel.
        /// </summary>
        /// <param name="chunk">one array per channel</param>
        /// <param name="count">samples of each channel in the chunk</param>
        /// <param name="found">spikes found, added to</param>
        void Process(double[][] chunk, int count, List<OnlineSpike> found);
    }

    /// <summary>
    /// A spike detector (an <see cref="IDetectedSpikes"/> plugin) that can also detect on a
    /// stream: optional.
    /// </summary>
    public interface IOnlineDetection
    {
        /// <summary>
        /// A detector for a stream with the parameters set in the detector's window (read on the UI thread).
        /// </summary>
        /// <exception cref="Exception">a parameter does not suit the stream; the message is shown to the user</exception>
        IOnlineSpikeDetector CreateOnline(StreamFormat format);
    }
}
