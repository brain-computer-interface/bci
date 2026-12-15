namespace CultureTraining.Seizures
{
    /// <summary>
    /// Network bursts followed as they happen, bin by bin: the causal counterpart of
    /// <see cref="ControlsUI.Bursts.Detect"/>. A burst starts in a bin where at least the high
    /// threshold of electrodes spike, goes on while at least half of it do, and ends after
    /// <see cref="GapBins"/> quieter bins. Unlike the offline detection it cannot reach back to
    /// the quieter bins before the start, so a burst is seen a bin or two late and a little short.
    /// </summary>
    public sealed class BurstTracker
    {
        private readonly int _high, _low;
        private int _quiet;

        /// <summary>Quieter bins a burst may have and still go on.</summary>
        public const int GapBins = 2;

        /// <summary>The usual bin, ms.</summary>
        public const int DefaultBinMs = 10;

        /// <param name="electrodes">electrodes of the array</param>
        /// <param name="binMs">bin, ms</param>
        /// <param name="minPercent">share of electrodes for the start of a burst, %</param>
        public BurstTracker(int electrodes, int binMs = 10, double minPercent = BurstStats.DefaultMinPercent)
        {
            BinMs = binMs;
            _high = Math.Max(1, (int)Math.Ceiling(electrodes * minPercent / 100));
            _low = Math.Max(1, _high / 2);
        }

        /// <summary>Bin, ms.</summary>
        public int BinMs { get; }

        /// <summary>Electrodes a bin needs for a burst to start.</summary>
        public int High => _high;

        /// <summary>Whether a burst is going on.</summary>
        public bool InBurst { get; private set; }

        /// <summary>How long the burst going on (or the last one) has lasted, ms.</summary>
        public long BurstMs { get; private set; }

        /// <summary>Bursts so far, and those that reached <see cref="BurstStats.SeizureMs"/>.</summary>
        public int Bursts { get; private set; }

        /// <inheritdoc cref="Bursts"/>
        public int Seizures { get; private set; }

        /// <summary>Whether the burst going on has reached <see cref="BurstStats.SeizureMs"/>.</summary>
        public bool Seizure => InBurst && BurstMs >= BurstStats.SeizureMs;

        /// <summary>The next bin: how many electrodes spiked in it.</summary>
        /// <returns>true if a burst started in this bin</returns>
        public bool Add(int activeElectrodes)
        {
            if (!InBurst)
            {
                if (activeElectrodes < _high) { return false; }
                InBurst = true;
                BurstMs = BinMs;
                _quiet = 0;
                ++Bursts;
                return true;
            }
            bool wasSeizure = BurstMs >= BurstStats.SeizureMs;
            if (activeElectrodes >= _low) { _quiet = 0; }
            else if (++_quiet > GapBins)
            {
                InBurst = false;
                BurstMs -= GapBins * BinMs;
                return false;
            }
            BurstMs += BinMs;
            if (!wasSeizure && BurstMs >= BurstStats.SeizureMs) { ++Seizures; }
            return false;
        }
    }
}
