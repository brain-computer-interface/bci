namespace NeuroInterfaces
{
    /// <summary>
    /// Optional interface of a spike detector that detects in a filtered signal: the signal
    /// as the detector saw it, so the charts can show it instead of the raw one.
    /// </summary>
    public interface ISignalFilter
    {
        /// <summary>
        /// Short description of the filter, e.g. "high-pass 300 Hz"; empty while there is none
        /// </summary>
        string FilterName { get; }

        /// <summary>
        /// Filtered samples of a channel, µV; null if the channel was not recorded or the
        /// range lies outside the recording
        /// </summary>
        /// <param name="raw">recording</param>
        /// <param name="ch">chip channel (ch = r·C + c)</param>
        /// <param name="start">first sample</param>
        /// <param name="count">samples</param>
        double[]? GetFiltered(IBrainRawData raw, int ch, long start, int count);
    }
}
