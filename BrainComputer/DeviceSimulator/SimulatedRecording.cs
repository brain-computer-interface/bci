using NeuroInterfaces;

namespace DeviceSimulator
{
    /// <summary>
    /// Recording made by the simulator, held in memory, with the spikes it contains.
    /// Channel ch = r·C + c, as on a chip.
    /// </summary>
    public sealed class SimulatedRecording : IBrainRawData
    {
        private readonly ushort[][] _raw;
        private readonly double _lsb;

        internal SimulatedRecording(SimulatorSettings settings, ushort[][] raw, GroundTruth truth)
        {
            Settings = settings;
            _raw = raw;
            Truth = truth;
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
    /// Spikes of a simulated recording, ordered by peak and channel; the peak is the trough sample.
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
