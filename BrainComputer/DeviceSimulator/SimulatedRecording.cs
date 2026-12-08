using NeuroInterfaces;

namespace DeviceSimulator
{
    /// <summary>
    /// Recording made by the simulator, held in memory, with the spikes it contains.
    /// Channel ch = r·C + c, as on a chip.
    /// </summary>
    public sealed class SimulatedRecording : IBrainRawData, ISimulationTruth
    {
        private readonly ushort[][] _raw;
        private readonly double _lsb;

        internal SimulatedRecording(SimulatorSettings settings, ushort[][] raw, GroundTruth truth, IReadOnlyList<SimulatedNeuron> neurons,
            CultureSource? culture = null)
        {
            Settings = settings;
            Culture = culture;
            _raw = raw;
            Truth = truth;
            Neurons = neurons;
            R = (uint)settings.Rows;
            C = (uint)settings.Cols;
            SamplingRate = settings.SamplingRate;
            SamplesCnt = (uint)settings.Samples;
            BitsADC = settings.BitsAdc;
            MinDigitValue = 0;
            MaxDigitValue = (ushort)((1 << settings.BitsAdc) - 1);
            MinAnalogValue = -settings.RangeUv;
            MaxAnalogValue = settings.RangeUv;
            _lsb = (MaxAnalogValue - MinAnalogValue) / MaxDigitValue;
        }

        /// <summary>Settings the recording was made with.</summary>
        public SimulatorSettings Settings { get; }

        /// <summary>Spikes the recording contains.</summary>
        public GroundTruth Truth { get; }

        /// <summary>Neurons placed over the array (<see cref="SimulatorSettings.Neurons"/>); empty otherwise.</summary>
        public IReadOnlyList<SimulatedNeuron> Neurons { get; }

        /// <summary>The morphology of <see cref="Neurons"/>, to check a reconstruction against.</summary>
        public MorphologyTruth Morphology => new(Settings.Rows, Settings.Cols, Settings.PitchUm, Neurons.Select(n => n.ToTruth()).ToArray());

        /// <summary>The culture whose spikes the neurons fire, or null for the simulator's own firing.</summary>
        public CultureSource? Culture { get; }

        /// <inheritdoc />
        public string TruthDescription => Culture == null ? SimulatorControl.Comment(Settings)
            : SimulatorControl.Comment(Settings) + "; firing of a " + Culture.Description;

        /// <inheritdoc />
        TrueSpikes? ISimulationTruth.TrueSpikes => new(Truth.Channels, Truth.Peaks, Truth.Units, Truth.Types);

        /// <inheritdoc />
        public MorphologyTruth? TrueMorphology => Neurons.Count > 0 ? Morphology : null;

        /// <inheritdoc />
        public uint R { get; set; }

        /// <inheritdoc />
        public uint C { get; set; }

        /// <inheritdoc />
        public double SamplingRate { get; set; }

        /// <inheritdoc />
        public byte BitsADC { get; set; }

        /// <inheritdoc />
        public ushort MinDigitValue { get; set; }

        /// <inheritdoc />
        public ushort MaxDigitValue { get; set; }

        /// <inheritdoc />
        public double MinAnalogValue { get; set; }

        /// <inheritdoc />
        public double MaxAnalogValue { get; set; }

        /// <inheritdoc />
        public uint SamplesCnt { get; set; }

        /// <inheritdoc />
        public string GUIG { get; set; } = Guid.NewGuid().ToString();

        /// <summary>Value of a raw sample, µV.</summary>
        public double ToAnalog(ushort raw) => MinAnalogValue + raw * _lsb;

        /// <inheritdoc />
        public double[]? GetAverage(int pos, int cnt) => null;

        /// <inheritdoc />
        public ushort[]? GetRaw(int ch, int pos, int cnt)
        {
            if (ch < 0 || ch >= _raw.Length || pos < 0 || cnt <= 0 || (long)pos + cnt > SamplesCnt)
            {
                return null;
            }
            return _raw[ch].AsSpan(pos, cnt).ToArray();
        }

        /// <inheritdoc />
        public ushort[]? GetRaw(int r, int c, int pos, int cnt) =>
            r < 0 || c < 0 || r >= R || c >= C ? null : GetRaw(r * (int)C + c, pos, cnt);

        /// <inheritdoc />
        public double[]? GetValue(int ch, int pos, int cnt) => ToAnalog(GetRaw(ch, pos, cnt));

        /// <inheritdoc />
        public double[]? GetValue(int r, int c, int pos, int cnt) => ToAnalog(GetRaw(r, c, pos, cnt));

        /// <inheritdoc />
        public double[,] GetHeatMap(int pos)
        {
            var map = new double[R, C];
            for (int ch = 0; ch < _raw.Length; ++ch)
            {
                map[ch / C, ch % C] = pos >= 0 && pos < SamplesCnt ? ToAnalog(_raw[ch][pos]) : double.NaN;
            }
            return map;
        }

        private double[]? ToAnalog(ushort[]? raw) => raw == null ? null : Array.ConvertAll(raw, ToAnalog);
    }

    /// <summary>
    /// A neuron placed over the array, in electrode units: row and column, fractional between
    /// electrodes (electrode r, c is at row r, column c).
    /// </summary>
    /// <param name="Index">its number, as <see cref="GroundTruth.Units"/> gives it</param>
    /// <param name="Type">kind (<see cref="SpikeSimulator.TypeNames"/>); -1 without kinds</param>
    /// <param name="SomaRow">soma row</param>
    /// <param name="SomaCol">soma column</param>
    /// <param name="AmplitudeUv">trough amplitude right at the soma, µV</param>
    /// <param name="Axon">axon with its branches, from a point at the soma</param>
    /// <param name="Dendrites">dendrites</param>
    /// <param name="VelocityElectrodesPerMs">conduction velocity, electrodes per ms</param>
    /// <param name="AisLength">length of the axon initial segment, electrodes; 0 for none</param>
    public sealed record SimulatedNeuron(int Index, int Type, double SomaRow, double SomaCol, double AmplitudeUv,
        TreePoints Axon, TreePoints Dendrites, double VelocityElectrodesPerMs, double AisLength)
    {
        /// <summary>Rows of the axon's points.</summary>
        public double[] AxonRows => Axon.Rows;

        /// <summary>Columns of the axon's points.</summary>
        public double[] AxonCols => Axon.Cols;

        /// <summary>Total length of the axon with its branches, electrodes.</summary>
        public double AxonLength => Axon.TotalLength;

        /// <summary>Electrode nearest to the soma, for an array of <paramref name="cols"/> columns.</summary>
        public int SomaChannel(int cols) => (int)Math.Round(SomaRow) * cols + (int)Math.Round(SomaCol);

        /// <summary>The neuron as a reconstruction is checked against.</summary>
        public TrueNeuron ToTruth() => new(Index, Type, SomaRow, SomaCol, AmplitudeUv, VelocityElectrodesPerMs, Axon, Dendrites);
    }

    /// <summary>The culture a recording was made of.</summary>
    /// <param name="Description">the culture, its settings and when the recording started in its time</param>
    /// <param name="Neurons">the culture's neuron of each <see cref="SimulatedNeuron.Index"/></param>
    public sealed record CultureSource(string Description, IReadOnlyList<int> Neurons);

    /// <summary>
    /// Spikes of a simulated recording, ordered by peak and channel; the peak is the trough
    /// sample. Neurons over the array: each spike once, at the electrode nearest its soma, and
    /// <see cref="Units"/> is the neuron's <see cref="SimulatedNeuron.Index"/>.
    /// </summary>
    /// <param name="Channels">channel of each spike</param>
    /// <param name="Peaks">peak sample of each spike</param>
    /// <param name="Units">neuron of each spike, 0 = the largest on its channel</param>
    /// <param name="Types">kind of the neuron of each spike (<see cref="SpikeSimulator.TypeNames"/>); -1 without kinds</param>
    public sealed record GroundTruth(int[] Channels, long[] Peaks, int[] Units, int[] Types)
    {
        /// <summary>Number of spikes.</summary>
        public int Count => Peaks.Length;
    }
}
