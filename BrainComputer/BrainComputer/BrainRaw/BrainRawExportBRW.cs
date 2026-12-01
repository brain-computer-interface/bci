using NeuroInterfaces;

namespace BrainComputer.BrainRaw
{
    /// <summary>
    /// BRW export. Not implemented yet.
    /// </summary>
    internal class BrainRawExportBRW : IBrainRawData
    {
        #region IBrainRawData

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
        public string GUIG { get; set; } = "";

        /// <inheritdoc />
        public double[]? GetAverage(int pos, int cnt) => null;

        /// <inheritdoc />
        public ushort[]? GetRaw(int r, int c, int pos, int cnt) => throw new NotImplementedException();

        /// <inheritdoc />
        public ushort[]? GetRaw(int ch, int pos, int cnt) => throw new NotImplementedException();

        /// <inheritdoc />
        public double[]? GetValue(int r, int c, int pos, int cnt) => throw new NotImplementedException();

        /// <inheritdoc />
        public double[]? GetValue(int ch, int pos, int cnt) => throw new NotImplementedException();

        /// <inheritdoc />
        public double[,] GetHeatMap(int pos) => throw new NotImplementedException();
        #endregion

        /// <summary>
        /// Export to BRW file.
        /// </summary>
        /// <param name="fileName">target file name</param>
        /// <exception cref="NotSupportedException">always: export is not implemented yet</exception>
        public void Export(string fileName)
        {
            throw new NotSupportedException("BRW export is not implemented yet.");
        }
    }
}
