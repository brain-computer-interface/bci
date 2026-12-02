namespace NeuroInterfaces
{
    /// <summary>
    /// Signal level of a channel over one block of samples, as a spike detector estimated it.
    /// </summary>
    /// <param name="Start">first sample of the block</param>
    /// <param name="End">sample after the block</param>
    /// <param name="Mean">mean, µV</param>
    /// <param name="Rms">RMS around the mean (the standard deviation), µV</param>
    public readonly record struct SignalLevel(long Start, long End, double Mean, double Rms);

    /// <summary>
    /// Optional interface of a spike detector that thresholds at a multiple of the signal RMS:
    /// the levels it used, so they can be drawn over the signal.
    /// </summary>
    public interface ISignalLevels
    {
        /// <summary>
        /// Threshold the levels were used with, multiples of RMS
        /// </summary>
        double LevelsThreshold { get; }

        /// <summary>
        /// Levels of a channel in time order; empty if unknown
        /// </summary>
        /// <param name="ch">chip channel (ch = r·C + c)</param>
        IReadOnlyList<SignalLevel> GetLevels(int ch);
    }
}
