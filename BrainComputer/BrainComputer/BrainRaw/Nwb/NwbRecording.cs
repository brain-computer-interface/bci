using System.Globalization;
using System.Runtime.InteropServices;
using HDF.PInvoke;
using NeuroInterfaces;

namespace BrainComputer.BrainRaw.Nwb
{
    /// <summary>
    /// Recording in an NWB 2.x file: the first ElectricalSeries of <c>/acquisition</c>, read from the
    /// file as needed.
    /// </summary>
    /// <remarks>
    /// <list type="bullet">
    /// <item>Samples of 8 or 16 bits are passed through exactly (signed ones shifted by half the
    /// range); volts = data·conversion + offset, shown in µV. Other types are not read yet.</item>
    /// <item>The channels go to the grid by the <c>row</c> and <c>col</c> columns of the electrodes
    /// table when it has them (files written by <see cref="NwbExport"/>), otherwise channel i to
    /// cell i of a nearly square grid.</item>
    /// <item>A series with timestamps instead of a rate is taken as evenly sampled.</item>
    /// </list>
    /// </remarks>
    internal sealed class NwbRecording : IBrainRawData, ISimulationTruth, IDisposable
    {
        private long _file = -1, _data = -1;
        private readonly int _width;
        private readonly int[] _columnOf;          // grid cell → column of data, or -1
        private readonly bool _signed;
        private readonly int _shift;               // raw = stored + shift
        private readonly double _offset, _gain;    // µV = offset + stored·gain

        private NwbRecording(string fileName)
        {
            FileName = Path.GetFullPath(fileName);
            lock (Hdf5.Sync)
            {
                _file = H5F.open(FileName, H5F.ACC_RDONLY, H5P.DEFAULT);
                if (_file < 0) { throw new InvalidDataException($"Not an HDF5 file: {fileName}"); }
                try
                {
                    if (H5io.TextAttribute(_file, "/", "neurodata_type") != "NWBFile")
                    {
                        throw new InvalidDataException("Not an NWB file: the root is not an NWBFile.");
                    }
                    NwbVersion = H5io.TextAttribute(_file, "/", "nwb_version") ?? "";
                    Identifier = H5io.TextDataset(_file, "/identifier")?.FirstOrDefault() ?? "";
                    SessionDescription = H5io.TextDataset(_file, "/session_description")?.FirstOrDefault() ?? "";
                    string? start = H5io.TextDataset(_file, "/session_start_time")?.FirstOrDefault();
                    if (start != null && DateTimeOffset.TryParse(start, CultureInfo.InvariantCulture, DateTimeStyles.None, out var t))
                    {
                        SessionStart = t;
                    }

                    string series = FindSeries() ?? throw new InvalidDataException("The file has no ElectricalSeries in /acquisition.");
                    SeriesName = series.Substring(series.LastIndexOf('/') + 1);
                    _data = H5D.open(_file, series + "/data", H5P.DEFAULT);
                    if (_data < 0) { throw new InvalidDataException($"{series} has no data."); }

                    ulong[] dims = H5io.Dimensions(_data);
                    if (dims.Length is < 1 or > 2 || dims[0] == 0)
                    {
                        throw new InvalidDataException($"{series}/data: {dims.Length}-D data is not supported.");
                    }
                    if (dims[0] > uint.MaxValue)
                    {
                        throw new NotSupportedException($"{dims[0]} samples per channel: more than {uint.MaxValue} are not supported.");
                    }
                    SamplesCnt = (uint)dims[0];
                    _width = dims.Length == 2 ? (int)dims[1] : 1;

                    (_signed, int bytes) = SampleType(_data, series);
                    _shift = _signed ? 1 << (8 * bytes - 1) : 0;
                    BitsADC = (byte)(8 * bytes);

                    string dataPath = series + "/data";
                    double conversion = H5io.NumberAttribute(_file, dataPath, "conversion") ?? 1;
                    double offset = H5io.NumberAttribute(_file, dataPath, "offset") ?? 0;
                    double[]? perChannel = H5io.NumberDataset(_file, series + "/channel_conversion");
                    if (perChannel != null && perChannel.Length > 0)
                    {
                        if (perChannel.Any(c => c != perChannel[0]))
                        {
                            throw new NotSupportedException("Channels with different conversions (channel_conversion) are not supported yet.");
                        }
                        conversion *= perChannel[0];
                    }
                    string unit = H5io.TextAttribute(_file, dataPath, "unit") ?? "volts";
                    double toMicro = unit is "volts" or "V" or "volt" ? 1e6 : 1;
                    if (toMicro == 1) { Notes.Add($"The unit is \"{unit}\", not volts: values are shown as they are."); }
                    _gain = conversion * toMicro;
                    _offset = offset * toMicro;

                    SamplingRate = Rate(series);

                    int[] tableRow;
                    (R, C, _columnOf, tableRow) = Grid(series);

                    double? min = H5io.NumberAttribute(_file, dataPath, "bci_digital_min");
                    double? max = H5io.NumberAttribute(_file, dataPath, "bci_digital_max");
                    double? bits = H5io.NumberAttribute(_file, dataPath, "bci_adc_bits");
                    MinDigitValue = (ushort)Math.Clamp(min ?? 0, 0, ushort.MaxValue);
                    MaxDigitValue = (ushort)Math.Clamp(max ?? (bytes == 1 ? byte.MaxValue : ushort.MaxValue), 0, ushort.MaxValue);
                    if (bits is >= 1 and <= 16) { BitsADC = (byte)bits.Value; }
                    MinAnalogValue = ToAnalog(MinDigitValue);
                    MaxAnalogValue = ToAnalog(MaxDigitValue);
                    GUIG = Identifier.Length > 0 ? Identifier : Guid.NewGuid().ToString();

                    IReadOnlyList<int> channelOfRow = ChannelOfRow(tableRow);
                    Detections = NwbSpikes.ReadDetections(_file, channelOfRow, SamplingRate);
                    Units = NwbSpikes.ReadUnits(_file, channelOfRow);
                    Morphologies = NwbAnalysis.ReadMorphologies(_file, channelOfRow);
                    (TruthDescription, TrueSpikes, TrueMorphology) = NwbAnalysis.ReadTruth(_file, channelOfRow);
                }
                catch
                {
                    CloseUnlocked();
                    throw;
                }
            }
        }

        /// <summary>Opens an NWB 2.x file.</summary>
        /// <exception cref="InvalidDataException">not an NWB file, or no ElectricalSeries</exception>
        public static NwbRecording Open(string fileName)
        {
            if (!File.Exists(fileName)) { throw new FileNotFoundException("NWB file not found", fileName); }
            return new NwbRecording(fileName);
        }

        /// <summary>Full path of the file.</summary>
        public string FileName { get; }

        public string Format => "NWB " + NwbVersion;

        public string NwbVersion { get; } = "";

        public string Identifier { get; } = "";

        public string SessionDescription { get; } = "";

        public DateTimeOffset? SessionStart { get; }

        /// <summary>Name of the ElectricalSeries read.</summary>
        public string SeriesName { get; } = "";

        /// <summary>Number of channels in the file.</summary>
        public int RecordedChannels => _width;

        /// <summary>Spikes of detectors saved in the file.</summary>
        public IReadOnlyList<NwbDetections> Detections { get; } = Array.Empty<NwbDetections>();

        /// <summary>Units of the file (a cluster on an electrode).</summary>
        public IReadOnlyList<NwbUnit> Units { get; } = Array.Empty<NwbUnit>();

        /// <summary>Neurons reconstructed and saved in the file.</summary>
        public IReadOnlyList<NwbMorphology> Morphologies { get; } = Array.Empty<NwbMorphology>();

        /// <inheritdoc />
        public string TruthDescription { get; } = "";

        /// <inheritdoc />
        public TrueSpikes? TrueSpikes { get; }

        /// <inheritdoc />
        public MorphologyTruth? TrueMorphology { get; }

        /// <summary>What was changed or left out on reading, for the user.</summary>
        public List<string> Notes { get; } = new();

        public uint R { get; set; }
        public uint C { get; set; }
        public double SamplingRate { get; set; }
        public byte BitsADC { get; set; }
        public ushort MinDigitValue { get; set; }
        public ushort MaxDigitValue { get; set; }
        public double MinAnalogValue { get; set; }
        public double MaxAnalogValue { get; set; }
        public uint SamplesCnt { get; set; }
        public string GUIG { get; set; } = "";

        public double ToAnalog(ushort raw) => _offset + (raw - _shift) * _gain;

        public double[]? GetAverage(int pos, int cnt) => null;

        public ushort[]? GetRaw(int ch, int pos, int cnt)
        {
            if (ch < 0 || ch >= _columnOf.Length || _columnOf[ch] < 0 || pos < 0 || cnt <= 0 || (long)pos + cnt > SamplesCnt)
            {
                return null;
            }
            return Read((ulong)pos, (ulong)cnt, (ulong)_columnOf[ch], 1);
        }

        public ushort[]? GetRaw(int r, int c, int pos, int cnt) =>
            r < 0 || c < 0 || r >= R || c >= C ? null : GetRaw(r * (int)C + c, pos, cnt);

        public double[]? GetValue(int ch, int pos, int cnt)
        {
            ushort[]? raw = GetRaw(ch, pos, cnt);
            return raw == null ? null : Array.ConvertAll(raw, ToAnalog);
        }

        public double[]? GetValue(int r, int c, int pos, int cnt) =>
            r < 0 || c < 0 || r >= R || c >= C ? null : GetValue(r * (int)C + c, pos, cnt);

        /// <remarks>Cells without a channel are NaN.</remarks>
        public double[,] GetHeatMap(int pos)
        {
            var map = new double[R, C];
            ushort[]? frame = pos >= 0 && pos < SamplesCnt ? Read((ulong)pos, 1, 0, (ulong)_width) : null;
            for (int ch = 0; ch < R * C; ++ch)
            {
                int col = _columnOf[ch];
                map[ch / C, ch % C] = frame == null || col < 0 ? double.NaN : ToAnalog(frame[col]);
            }
            return map;
        }

        public void Dispose()
        {
            lock (Hdf5.Sync) { CloseUnlocked(); }
        }

        private void CloseUnlocked()
        {
            if (_data >= 0) { H5D.close(_data); _data = -1; }
            if (_file >= 0) { H5F.close(_file); _file = -1; }
        }

        /// <summary>
        /// Samples [t0, t0+n) of columns [col0, col0+w), time-major, as raw values; null when the
        /// file is closed.
        /// </summary>
        private ushort[]? Read(ulong t0, ulong n, ulong col0, ulong w)
        {
            var result = new ushort[n * w];
            lock (Hdf5.Sync)
            {
                if (_data < 0) { return null; }
                long fileSpace = H5D.get_space(_data);
                long memSpace = H5S.create_simple(1, new[] { n * w }, null);
                GCHandle handle = GCHandle.Alloc(result, GCHandleType.Pinned);
                try
                {
                    bool twoD = H5S.get_simple_extent_ndims(fileSpace) == 2;
                    int status = twoD
                        ? H5S.select_hyperslab(fileSpace, H5S.seloper_t.SET, new[] { t0, col0 }, null, new[] { n, w }, null)
                        : H5S.select_hyperslab(fileSpace, H5S.seloper_t.SET, new[] { t0 }, null, new[] { n }, null);
                    if (status < 0) { return null; }
                    // Read as stored (signed or not, 8 or 16 bits) into 16 bits, then shift.
                    long memType = _signed ? H5T.NATIVE_INT16 : H5T.NATIVE_UINT16;
                    if (H5D.read(_data, memType, memSpace, fileSpace, H5P.DEFAULT, handle.AddrOfPinnedObject()) < 0) { return null; }
                }
                finally
                {
                    handle.Free();
                    H5S.close(memSpace);
                    H5S.close(fileSpace);
                }
            }
            if (_shift != 0)
            {
                for (int i = 0; i < result.Length; ++i) { result[i] = (ushort)((short)result[i] + _shift); }
            }
            return result;
        }


        /// <summary>Signed or not, and bytes per sample; integers of 1 or 2 bytes only.</summary>
        private static (bool Signed, int Bytes) SampleType(long dataset, string series)
        {
            long type = H5D.get_type(dataset);
            try
            {
                int bytes = (int)H5T.get_size(type);
                if (H5T.get_class(type) != H5T.class_t.INTEGER || bytes > 2)
                {
                    throw new NotSupportedException(
                        $"{series}/data: only 8- and 16-bit integer samples can be read yet ({H5T.get_class(type)}, {bytes} bytes).");
                }
                return (H5T.get_sign(type) == H5T.sign_t.SGN_2, bytes);
            }
            finally
            {
                H5T.close(type);
            }
        }

        /// <summary>Path of the first ElectricalSeries in /acquisition, by name.</summary>
        private string? FindSeries()
        {
            foreach (string name in H5io.Children(_file, "/acquisition"))
            {
                string path = "/acquisition/" + name;
                if (H5io.TextAttribute(_file, path, "neurodata_type") == "ElectricalSeries") { return path; }
            }
            return null;
        }

        private double Rate(string series)
        {
            double? rate = H5io.NumberAttribute(_file, series + "/starting_time", "rate");
            if (rate is > 0) { return rate.Value; }
            double[]? times = H5io.NumberDataset(_file, series + "/timestamps");
            if (times != null && times.Length > 1 && times[^1] > times[0])
            {
                Notes.Add("The series has timestamps, not a rate: it is taken as evenly sampled.");
                return (times.Length - 1) / (times[^1] - times[0]);
            }
            throw new InvalidDataException($"{series}: no sampling rate.");
        }

        /// <summary>Grid channel of each row of the electrodes table; -1 for a row without data.</summary>
        private int[] ChannelOfRow(int[] tableRow)
        {
            long rows = H5io.IntegerDataset(_file, NwbExport.ElectrodesPath + "/id")?.Length ?? 0;
            rows = Math.Max(rows, tableRow.Length == 0 ? 0 : tableRow.Max() + 1);
            var channelOf = Enumerable.Repeat(-1, (int)rows).ToArray();
            for (int cell = 0; cell < _columnOf.Length; ++cell)
            {
                int j = _columnOf[cell];
                if (j >= 0 && tableRow[j] >= 0) { channelOf[tableRow[j]] = cell; }
            }
            return channelOf;
        }

        /// <summary>The grid and, for each cell, the column of data on it.</summary>
        private (uint R, uint C, int[] ColumnOf, int[] TableRow) Grid(string series)
        {
            // Rows of the electrodes table of each column of data.
            double[]? region = H5io.NumberDataset(_file, series + "/electrodes");
            int[] tableRow = region != null && region.Length == _width
                ? region.Select(v => (int)v).ToArray()
                : Enumerable.Range(0, _width).ToArray();

            double[]? rows = H5io.NumberDataset(_file, NwbExport.ElectrodesPath + "/row");
            double[]? cols = H5io.NumberDataset(_file, NwbExport.ElectrodesPath + "/col");
            if (rows != null && cols != null && rows.Length == cols.Length && tableRow.All(i => i >= 0 && i < rows.Length))
            {
                int[] r = tableRow.Select(i => (int)rows[i]).ToArray();
                int[] c = tableRow.Select(i => (int)cols[i]).ToArray();
                if (r.All(v => v >= 0) && c.All(v => v >= 0))
                {
                    uint nr = (uint)r.Max() + 1, nc = (uint)c.Max() + 1;
                    var columnOf = Enumerable.Repeat(-1, (int)(nr * nc)).ToArray();
                    bool unique = true;
                    for (int j = 0; j < _width; ++j)
                    {
                        int cell = r[j] * (int)nc + c[j];
                        if (columnOf[cell] >= 0) { unique = false; break; }
                        columnOf[cell] = j;
                    }
                    if (unique) { return (nr, nc, columnOf, tableRow); }
                    Notes.Add("Several channels share a grid cell: the channels are laid out in order.");
                }
            }

            uint gc = (uint)Math.Ceiling(Math.Sqrt(_width));
            uint gr = (uint)((_width + gc - 1) / gc);
            var order = Enumerable.Range(0, (int)(gr * gc)).Select(i => i < _width ? i : -1).ToArray();
            return (gr, gc, order, tableRow);
        }
    }
}
