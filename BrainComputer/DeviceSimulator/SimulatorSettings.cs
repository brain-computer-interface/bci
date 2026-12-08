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

        /// <summary>Neurons seen by each electrode (when <see cref="Neurons"/> is 0).</summary>
        public int UnitsPerChannel { get; init; } = 2;

        /// <summary>
        /// Neurons placed over the array, each seen by the electrodes around its soma and along
        /// its axon (<see cref="SpikeSimulator"/>); 0: each electrode sees its own
        /// <see cref="UnitsPerChannel"/> neurons, which no other electrode sees.
        /// </summary>
        public int Neurons { get; init; }

        /// <summary>Distance between neighbouring electrodes, µm (neurons over the array).</summary>
        public double PitchUm { get; init; } = 42;

        /// <summary>Axon length, µm (neurons over the array); it ends earlier where it leaves the array.</summary>
        public double AxonLengthUm { get; init; } = 1000;

        /// <summary>Axonal conduction velocity, m/s (neurons over the array).</summary>
        public double VelocityMps { get; init; } = 0.4;

        /// <summary>Trough amplitude of the axonal spike on an electrode right at the axon, µV (neurons over the array).</summary>
        public double AxonAmplitudeUv { get; init; } = 20;

        /// <summary>
        /// Branch points of an axon per mm of its path, on average (neurons over the array); a
        /// branch grows to the side for part of the length left, and branches again, two
        /// levels deep at most. 0: unbranched.
        /// </summary>
        public double BranchesPerMm { get; init; }

        /// <summary>Dendrites of each neuron (neurons over the array): their return current, the soma's spike upside down and smaller.</summary>
        public int Dendrites { get; init; }

        /// <summary>Longest dendrite, µm; each is 0.5..1 of it.</summary>
        public double DendriteLengthUm { get; init; } = 150;

        /// <summary>
        /// Length of the axon initial segment, µm (neurons over the array): the spike starts
        /// there, before the soma's, and is larger there than along the rest of the axon. 0: none.
        /// </summary>
        public double AisLengthUm { get; init; }

        /// <summary>Conduction velocity of each neuron varies by up to this part around <see cref="VelocityMps"/>.</summary>
        public double VelocitySpread { get; init; }

        /// <summary>
        /// Network bursts per second (neurons over the array): the whole culture fires together
        /// for <see cref="BurstMs"/>, each neuron <see cref="BurstSpikes"/> spikes on average
        /// on top of its own. 0: none.
        /// </summary>
        public double BurstRateHz { get; init; }

        /// <summary>Length of a network burst, ms.</summary>
        public double BurstMs { get; init; } = 100;

        /// <summary>Spikes of each neuron in a network burst, on average.</summary>
        public double BurstSpikes { get; init; } = 3;

        /// <summary>
        /// Kinds of neuron, 1..<see cref="SpikeSimulator.TypeCount"/>: each neuron takes one at
        /// random and the kind's waveform (narrow, broad, triphasic…) with small variations, so
        /// a classifier's groups can be checked against them. 0: every neuron has its own random
        /// waveform.
        /// </summary>
        public int NeuronTypes { get; init; }

        /// <summary>Mean firing rate of each neuron, Hz.</summary>
        public double FiringRateHz { get; init; } = 5;

        /// <summary>
        /// Trough amplitude of the largest neuron, µV; the others are smaller, down to half. Over
        /// the array: on an electrode right at the soma.
        /// </summary>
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
                $"Recording too large: channels × samples must not exceed {MaxTotalSamples:N0}, "
                + $"so {Channels} channels at {SamplingRate:N0} Hz take at most {Math.Floor(MaxTotalSamples / (double)Channels / SamplingRate):N0} s.");
            Check(UnitsPerChannel is >= 0 and <= 10, "Neurons per electrode must be 0..10.");
            Check(Neurons is >= 0 and <= 500, "Neurons over the array must be 0..500.");
            Check(PitchUm is >= 1 and <= 1000, "Electrode pitch must be 1..1000 µm.");
            Check(AxonLengthUm is >= 0 and <= 20000, "Axon length must be 0..20000 µm.");
            Check(VelocityMps is >= 0.01 and <= 100, "Conduction velocity must be 0.01..100 m/s.");
            Check(AxonAmplitudeUv >= 0, "Axon amplitude must not be negative.");
            Check(BranchesPerMm is >= 0 and <= 100, "Axon branch points must be 0..100 per mm.");
            Check(Dendrites is >= 0 and <= 20, "Dendrites must be 0..20.");
            Check(DendriteLengthUm is >= 0 and <= 5000, "Dendrite length must be 0..5000 µm.");
            Check(AisLengthUm is >= 0 and <= 200, "Axon initial segment must be 0..200 µm.");
            Check(VelocitySpread is >= 0 and < 1, "Velocity spread must be 0..1 (exclusive).");
            Check(BurstRateHz is >= 0 and <= 10, "Network bursts must be 0..10 per second.");
            Check(BurstMs is >= 1 and <= 2000, "Network burst length must be 1..2000 ms.");
            Check(BurstSpikes is >= 0 and <= 50, "Spikes per neuron in a burst must be 0..50.");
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
