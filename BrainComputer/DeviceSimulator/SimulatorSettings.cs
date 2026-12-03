namespace DeviceSimulator
{
    /// <summary>
    /// What the simulator records: the electrode grid, the ADC, noise, LFP and the neurons.
    /// </summary>
    public sealed record SimulatorSettings
    {
        /// <summary>Largest recording, in samples of all channels together (2 bytes each).</summary>
        public const long MaxTotalSamples = 256L * 1024 * 1024;

        /// <summary>Electrode rows.</summary>
        public int Rows { get; init; } = 4;

        /// <summary>Electrode columns.</summary>
        public int Cols { get; init; } = 4;

        /// <summary>Sampling rate, Hz.</summary>
        public double SamplingRate { get; init; } = 20000;

        /// <summary>Duration, s.</summary>
        public double DurationS { get; init; } = 10;

        /// <summary>Neurons seen by each electrode.</summary>
        public int UnitsPerChannel { get; init; } = 2;

        /// <summary>
        /// Kinds of neuron, 1..<see cref="SpikeSimulator.TypeCount"/>: each neuron takes one at
        /// random and the kind's waveform (narrow, broad, triphasic…) with small variations, so
        /// a classifier's groups can be checked against them. 0: every neuron has its own random
        /// waveform.
        /// </summary>
        public int NeuronTypes { get; init; }

        /// <summary>Mean firing rate of each neuron, Hz.</summary>
        public double FiringRateHz { get; init; } = 5;

        /// <summary>Trough amplitude of the largest neuron, µV; the others are smaller, down to half.</summary>
        public double SpikeAmplitudeUv { get; init; } = 120;

        /// <summary>RMS of the white noise, µV.</summary>
        public double NoiseRmsUv { get; init; } = 10;

        /// <summary>Amplitude of the slow (1..10 Hz) local field potential, µV.</summary>
        public double LfpAmplitudeUv { get; init; } = 40;

        /// <summary>Seed of the random generator: equal settings give equal recordings.</summary>
        public int Seed { get; init; } = 1;

        /// <summary>ADC resolution, bits.</summary>
        public byte BitsAdc { get; init; } = 12;

        /// <summary>ADC range: ±this, µV.</summary>
        public double RangeUv { get; init; } = 4125;

        /// <summary>Electrodes: R·C.</summary>
        public int Channels => Rows * Cols;

        /// <summary>Samples of each channel.</summary>
        public long Samples => (long)Math.Round(DurationS * SamplingRate);

        /// <summary>Throw if a setting is out of range.</summary>
        /// <exception cref="ArgumentException">the message names the setting</exception>
        public void Validate()
        {
            Check(Rows is >= 1 and <= 64, "Rows must be 1..64.");
            Check(Cols is >= 1 and <= 64, "Columns must be 1..64.");
            Check(SamplingRate is >= 1000 and <= 100000, "Sampling rate must be 1000..100000 Hz.");
            Check(DurationS > 0 && Samples >= 1, "Duration must be positive.");
            Check(Samples <= uint.MaxValue, "Duration is too long for this sampling rate.");
            Check(Samples * Channels <= MaxTotalSamples,
                $"Recording too large: channels × samples must not exceed {MaxTotalSamples:N0}.");
            Check(UnitsPerChannel is >= 0 and <= 10, "Neurons per electrode must be 0..10.");
            Check(NeuronTypes >= 0 && NeuronTypes <= SpikeSimulator.TypeCount, $"Neuron kinds must be 0..{SpikeSimulator.TypeCount}.");
            Check(FiringRateHz is >= 0 and <= 200, "Firing rate must be 0..200 Hz.");
            Check(SpikeAmplitudeUv >= 0, "Spike amplitude must not be negative.");
            Check(NoiseRmsUv >= 0, "Noise must not be negative.");
            Check(LfpAmplitudeUv >= 0, "LFP amplitude must not be negative.");
            Check(BitsAdc is >= 8 and <= 16, "ADC bits must be 8..16.");
            Check(RangeUv > 0, "ADC range must be positive.");
        }

        private static void Check(bool ok, string message)
        {
            if (!ok) { throw new ArgumentException(message); }
        }
    }
}
