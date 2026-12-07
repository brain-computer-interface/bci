namespace NeuroInterfaces
{
    /// <summary>A spike seen on an electrode.</summary>
    /// <param name="Channel">electrode, r·C + c</param>
    /// <param name="TimeMs">time, ms from the start</param>
    public readonly record struct ElectrodeSpike(int Channel, long TimeMs);

    /// <summary>
    /// A culture recorded and stimulated as it runs: time moves on in steps, and after each
    /// one the program sees the spikes of that step and may stimulate. Electrodes are numbered
    /// r·C + c, as in a recording.
    /// </summary>
    public interface IClosedLoop
    {
        /// <summary>Electrode rows.</summary>
        int Rows { get; }

        /// <summary>Electrode columns.</summary>
        int Cols { get; }

        /// <summary>Time so far, ms.</summary>
        long TimeMs { get; }

        /// <summary>Let <paramref name="ms"/> milliseconds pass; the spikes seen meanwhile, in order of time.</summary>
        IReadOnlyList<ElectrodeSpike> Advance(int ms);

        /// <summary>A stimulation pulse on these electrodes, delivered at the start of the next step.</summary>
        void Stimulate(IReadOnlyCollection<int> channels);
    }
}
