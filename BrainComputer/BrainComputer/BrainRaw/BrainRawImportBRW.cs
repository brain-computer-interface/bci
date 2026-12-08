using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using HDF.PInvoke;
using NeuroInterfaces;
using NwbFormat;

namespace BrainComputer.BrainRaw
{
    /// <summary>
    /// Reads 3Brain BRW recordings: BRW 3.x (BrainWave 3/4) and BRW 4.x (BrainWave 5), both HDF5,
    /// and the older binary "Level 1" BRW (BrainWave 2.x).
    /// Only metadata is loaded on open; raw samples are read from the file on demand,
    /// so recordings larger than available memory can be opened.
    /// </summary>
    /// <remarks>
    /// Based on the 3Brain specifications "BRW v3.x / BXR v2.x" (v1.2.0) and
    /// "BRW v4.x / BXR v3.x / BCMP v1.x" (v1.1.3).
    /// <list type="bullet">
    /// <item>BRW 3.x: <c>/3BData/Raw</c> holds W recorded channels listed in
    /// <c>/3BRecInfo/3BMeaStreams/Raw/Chs</c> (1-based Row/Col), either as an N×1 array of frames
    /// (Version 101) or as a T×W matrix (Version 100).
    /// µV = SignalInversion·MinVolt + raw·SignalInversion·(MaxVolt−MinVolt)/2^BitDepth.</item>
    /// <item>BRW 4.x: <c>/Well_A1/Raw</c> holds frames of the channels listed in
    /// <c>/Well_A1/StoredChIdxs</c> (0-based linear index on the 64×64 well).
    /// µV = MinAnalog + raw·(MaxAnalog−MinAnalog)/(MaxDigital−MinDigital).
    /// Compressed raw data (EventsBasedSparseRaw, WaveletBasedEncodedRaw) is not supported.</item>
    /// <item>BRW 1.x ("Level 1", binary, no public specification; layout inferred from 3Brain demo files):
    /// text signature, 64×64 electrode map (rows of [int32 L][L bytes]), then int32 sampling rate,
    /// int32 N, N × (uint16 Row, uint16 Col) 1-based, int16 bit depth, 5 doubles
    /// (MinVolt, MaxVolt, ADCCountsToMV, MVOffset, SignalInversion), then frames of N uint16 samples.
    /// µV = MVOffset + raw·ADCCountsToMV.</item>
    /// </list>
    /// Channel indexes used by this class (<c>ch</c>) are chip positions: ch = r·C + c.
    /// </remarks>
    internal sealed class BrainRawImportBRW : IBrainRawData, IDisposable
    {
        /// <summary>
        /// Import progress delegate
        /// </summary>
        /// <param name="sender">sender</param>
        /// <param name="progress">progress</param>
        public delegate void Progress(object sender, int progress);

        /// <summary>
        /// Import error delegate
        /// </summary>
        /// <param name="sender">sender</param>
        /// <param name="error">error</param>
        public delegate void Error(object sender, Exception error);

        /// <summary>
        /// Import progress event (0..100). Raised from a background thread.
        /// </summary>
        public event Progress? OnProgress;

        /// <summary>
        /// Import error event. Raised from a background thread.
        /// </summary>
        public event Error? OnError;

        private enum RawLayout
        {
            /// <summary>1D array, frame after frame: [t * W + s]</summary>
            Frames,
            /// <summary>2D T×W matrix: [t, s]</summary>
            Matrix,
            /// <summary>Binary BRW 1.x: frames of W uint16 at a byte offset, read via memory mapping</summary>
            Binary,
        }

        private const string Brw1Signature = "BRAINWAVE Source Data File";
        private const int Brw1HeaderProbeBytes = 1 << 20;
        private const int Brw1DataLengthOffset = 0xF7;

        private MemoryMappedFile? _mmf;
        private MemoryMappedViewAccessor? _view;
        private long _dataOffset;

        /// <summary>Start of the mapped BRW 1.x file; null when none is mapped.</summary>
        private unsafe byte* _mapped;

        /// <summary>
        /// BRW 1.x reads share it, so channels are read in parallel; closing takes it
        /// exclusively, so the mapping is never removed under a read.
        /// </summary>
        private readonly ReaderWriterLockSlim _mapLock = new();

        private const byte DefaultBitDepth = 14;
        private const int Brw4WellSize = 64;

        /// <summary>HDF5 calls of every file go through one lock: see <see cref="Hdf5"/>.</summary>
        private readonly object _lock = Hdf5.Sync;
        private long _fileId = -1;
        private long _rawId = -1;
        private RawLayout _layout;
        private int _rawRank;
        private int _streamCount;
        private int[] _chipToStream = Array.Empty<int>();
        private double _coff = 1;
        private double _offset;

        /// <summary>
        /// Detected format: "BRW 3.x" or "BRW 4.x"; empty when no file is open.
        /// </summary>
        public string Format { get; private set; } = "";

        /// <summary>
        /// Number of recorded channels (may be smaller than R*C).
        /// </summary>
        public int RecordedChannels => _streamCount;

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
        public double[]? GetAverage(int pos, int cnt)
        {
            return null;
        }

        /// <inheritdoc />
        public ushort[]? GetRaw(int r, int c, int pos, int cnt)
        {
            int s = StreamIndex(r, c);
            if (s < 0 || !IsRangeValid(pos, cnt)) { return null; }

            if (_layout == RawLayout.Binary)
            {
                return ReadBinary(((long)pos * _streamCount + s) * 2, 2L * _streamCount, cnt);
            }
            return _layout == RawLayout.Frames
                ? ReadFrames((ulong)pos * (ulong)_streamCount + (ulong)s, (ulong)_streamCount, (ulong)cnt)
                : ReadHyperslab(new[] { (ulong)pos, (ulong)s }, new ulong[] { 1, 1 }, new[] { (ulong)cnt, 1UL });
        }

        /// <inheritdoc />
        public ushort[]? GetRaw(int ch, int pos, int cnt)
        {
            if (ch < 0 || C == 0 || ch >= R * C) { return null; }
            return GetRaw((int)(ch / C), (int)(ch % C), pos, cnt);
        }

        /// <inheritdoc />
        public double[]? GetValue(int r, int c, int pos, int cnt)
        {
            return ToAnalog(GetRaw(r, c, pos, cnt));
        }

        /// <inheritdoc />
        public double[]? GetValue(int ch, int pos, int cnt)
        {
            return ToAnalog(GetRaw(ch, pos, cnt));
        }

        /// <inheritdoc />
        /// <remarks>Electrodes that were not recorded are NaN.</remarks>
        public double[,] GetHeatMap(int pos)
        {
            double[,] result = new double[R, C];
            for (int r = 0; r < R; ++r)
            {
                for (int c = 0; c < C; ++c)
                {
                    result[r, c] = double.NaN;
                }
            }
            if (!IsRangeValid(pos, 1)) { return result; }

            ushort[]? frame = _layout switch
            {
                RawLayout.Binary => ReadBinary((long)pos * _streamCount * 2, 2, _streamCount),
                RawLayout.Frames => ReadFrames((ulong)pos * (ulong)_streamCount, 1, (ulong)_streamCount),
                _ => ReadHyperslab(new[] { (ulong)pos, 0UL }, new ulong[] { 1, 1 }, new[] { 1UL, (ulong)_streamCount }),
            };
            if (frame == null) { return result; }

            for (int i = 0; i < _chipToStream.Length; ++i)
            {
                int s = _chipToStream[i];
                if (s >= 0)
                {
                    result[i / C, i % C] = _offset + frame[s] * _coff;
                }
            }
            return result;
        }
        #endregion

        /// <summary>
        /// True if the electrode at (r, c) was recorded.
        /// </summary>
        public bool IsRecorded(int r, int c) => StreamIndex(r, c) >= 0;

        /// <summary>
        /// Import BRW raw file in background. Completion is reported by
        /// <see cref="OnProgress"/> with 100, failure by <see cref="OnError"/>.
        /// </summary>
        /// <param name="fileName">brw file name</param>
        public void Import(string fileName)
        {
            Task.Run(() =>
            {
                try
                {
                    OnProgress?.Invoke(this, 0);
                    Open(fileName);
                    OnProgress?.Invoke(this, 100);
                }
                catch (Exception ex)
                {
                    Logging.Logging.Instance.LogError($"BRW import failed: {fileName}: {ex}");
                    OnError?.Invoke(this, ex);
                }
            });
        }

        /// <summary>
        /// Open BRW file synchronously: read metadata and keep the raw dataset open.
        /// </summary>
        /// <param name="fileName">brw file name</param>
        /// <exception cref="FileNotFoundException">file does not exist</exception>
        /// <exception cref="InvalidDataException">file is not a valid BRW recording</exception>
        /// <exception cref="NotSupportedException">BRW variant that is not supported (e.g. compressed raw)</exception>
        public void Open(string fileName)
        {
            if (!File.Exists(fileName))
            {
                throw new FileNotFoundException("BRW file not found", fileName);
            }

            lock (_lock)
            {
                CloseNoLock();
                try
                {
                    if (IsBrw1(fileName))
                    {
                        OpenBrw1(fileName);
                        Logging.Logging.Instance.LogInfo(
                            $"Opened {Format}: {R}x{C} chip, {_streamCount} channels, {SamplesCnt} frames @ {SamplingRate} Hz: {fileName}");
                        return;
                    }

                    _fileId = H5F.open(fileName, H5F.ACC_RDONLY, H5P.DEFAULT);
                    if (_fileId < 0)
                    {
                        throw new InvalidDataException($"Not an HDF5 file: {fileName}");
                    }

                    if (Exists("/3BData"))
                    {
                        OpenBrw3();
                    }
                    else if (Exists("/Well_A1"))
                    {
                        OpenBrw4();
                    }
                    else
                    {
                        throw new InvalidDataException("Unknown file layout: neither /3BData (BRW 3.x) nor /Well_A1 (BRW 4.x) found");
                    }

                    Logging.Logging.Instance.LogInfo(
                        $"Opened {Format}: {R}x{C} chip, {_streamCount} channels, {SamplesCnt} frames @ {SamplingRate} Hz: {fileName}");
                }
                catch
                {
                    CloseNoLock();
                    throw;
                }
            }
        }

        /// <summary>
        /// Close the file.
        /// </summary>
        public void Dispose()
        {
            lock (_lock)
            {
                CloseNoLock();
            }
        }

        #region BRW 1.x (binary)

        private static bool IsBrw1(string fileName)
        {
            using var fs = new FileStream(fileName, FileMode.Open, FileAccess.Read, FileShare.Read);
            byte[] head = new byte[Brw1Signature.Length];
            int n = fs.Read(head, 0, head.Length);
            return n == head.Length && Encoding.ASCII.GetString(head) == Brw1Signature;
        }

        private void OpenBrw1(string fileName)
        {
            Format = "BRW 1.x";
            long size = new FileInfo(fileName).Length;
            byte[] h = new byte[(int)Math.Min(size, Brw1HeaderProbeBytes)];
            using (var fs = new FileStream(fileName, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                fs.ReadExactly(h);
            }

            string signature = Encoding.ASCII.GetString(h, 0, Math.Min(h.Length, 128));
            if (!signature.Contains("Level 1", StringComparison.Ordinal))
            {
                throw new NotSupportedException($"Unsupported binary BRW variant: '{signature.Split('\0')[0]}'");
            }

            // Electrode map: R rows of [int32 C][C bytes, 0 or 1].
            var (mapEnd, mapRows, mapCols) = FindBrw1ChannelMap(h);
            int searchFrom = mapEnd > 0 ? mapEnd : Brw1Signature.Length;

            // Sampling rate, channel list, bit depth and conversion doubles; located by validating
            // their content, because the bytes between the map and the sampling rate vary between files.
            for (int p = searchFrom; p + 8 <= Math.Min(h.Length, searchFrom + 4096); ++p)
            {
                int sr = BitConverter.ToInt32(h, p);
                int n = BitConverter.ToInt32(h, p + 4);
                long listEnd = p + 8 + 4L * n;
                if (sr < 1000 || sr > 1_000_000 || n < 1 || n > 65536 || listEnd + 42 > h.Length)
                {
                    continue;
                }

                int maxRow = mapRows > 0 ? mapRows : 1024;
                int maxCol = mapCols > 0 ? mapCols : 1024;
                var chs = new (int Row, int Col)[n];
                bool valid = true;
                for (int i = 0; i < n && valid; ++i)
                {
                    int row = BitConverter.ToUInt16(h, p + 8 + 4 * i);
                    int col = BitConverter.ToUInt16(h, p + 10 + 4 * i);
                    valid = row >= 1 && col >= 1 && row <= maxRow && col <= maxCol;
                    chs[i] = (row, col);
                }
                if (!valid) { continue; }

                int le = (int)listEnd;
                int bits = BitConverter.ToInt16(h, le);
                double minVolt = BitConverter.ToDouble(h, le + 2);
                double maxVolt = BitConverter.ToDouble(h, le + 10);
                double countsToMv = BitConverter.ToDouble(h, le + 18);
                double mvOffset = BitConverter.ToDouble(h, le + 26);
                double inversion = BitConverter.ToDouble(h, le + 34);
                if (bits < 1 || bits > 16 || !(minVolt < maxVolt) || Math.Abs(Math.Abs(inversion) - 1) > 1e-9)
                {
                    continue;
                }

                SamplingRate = sr;
                SetBitDepth(bits);
                MinAnalogValue = minVolt;
                MaxAnalogValue = maxVolt;
                double expectedCoff = inversion * (maxVolt - minVolt) / Math.Pow(2, bits);
                bool storedOk = Math.Abs(countsToMv - expectedCoff) < 1e-6 * Math.Abs(expectedCoff)
                    && Math.Abs(mvOffset - inversion * minVolt) < 1e-6 * Math.Abs(minVolt);
                if (!storedOk)
                {
                    Logging.Logging.Instance.LogWarning(
                        $"BRW 1.x: stored conversion ({countsToMv}, {mvOffset}) differs from MinVolt/MaxVolt; recomputed");
                }
                _coff = storedOk ? countsToMv : expectedCoff;
                _offset = storedOk ? mvOffset : inversion * minVolt;

                R = (uint)(mapRows > 0 ? mapRows : chs.Max(ch => ch.Row));
                C = (uint)(mapCols > 0 ? mapCols : chs.Max(ch => ch.Col));
                BuildChannelMap(chs.Select(ch => (ch.Row - 1, ch.Col - 1)));

                _dataOffset = le + 42;
                long frameBytes = 2L * _streamCount;
                long frames = (size - _dataOffset) / frameBytes;
                // The header stores the data length; prefer it when consistent (files end with a short trailer).
                if (h.Length >= Brw1DataLengthOffset + 4)
                {
                    long dataLength = BitConverter.ToUInt32(h, Brw1DataLengthOffset);
                    if (dataLength > 0 && dataLength % frameBytes == 0 && _dataOffset + dataLength <= size)
                    {
                        frames = dataLength / frameBytes;
                    }
                }
                if (frames <= 0 || frames > uint.MaxValue)
                {
                    throw new InvalidDataException($"BRW 1.x: invalid number of frames: {frames}");
                }
                SamplesCnt = (uint)frames;

                var stream = new FileStream(fileName, FileMode.Open, FileAccess.Read, FileShare.Read);
                _mmf = MemoryMappedFile.CreateFromFile(stream, null, 0, MemoryMappedFileAccess.Read,
                    HandleInheritability.None, leaveOpen: false);
                _view = _mmf.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
                MapView();
                _layout = RawLayout.Binary;
                return;
            }

            throw new InvalidDataException("BRW 1.x: channel list and recording parameters not found in the header");
        }

        /// <summary>
        /// Finds the electrode map: at least 8 consecutive blocks of [int32 L][L bytes of 0/1] with the same L.
        /// </summary>
        /// <returns>(end offset, rows, columns), or (-1, 0, 0) if not found</returns>
        private static (int End, int Rows, int Cols) FindBrw1ChannelMap(byte[] h)
        {
            for (int p = Brw1Signature.Length; p + 4 <= Math.Min(h.Length, 16384); ++p)
            {
                int len = BitConverter.ToInt32(h, p);
                if (len < 8 || len > 1024) { continue; }

                int rows = 0;
                int q = p;
                while (q + 4 + len <= h.Length && BitConverter.ToInt32(h, q) == len
                    && h.AsSpan(q + 4, len).IndexOfAnyExcept((byte)0, (byte)1) < 0)
                {
                    ++rows;
                    q += 4 + len;
                }
                if (rows >= 8)
                {
                    return (q, rows, len);
                }
            }
            return (-1, 0, 0);
        }

        private unsafe void MapView()
        {
            _mapLock.EnterWriteLock();
            try
            {
                byte* p = null;
                _view!.SafeMemoryMappedViewHandle.AcquirePointer(ref p);
                _mapped = p + _view.PointerOffset;
            }
            finally
            {
                _mapLock.ExitWriteLock();
            }
        }

        private unsafe void UnmapView()
        {
            _mapLock.EnterWriteLock();
            try
            {
                if (_mapped != null)
                {
                    _view!.SafeMemoryMappedViewHandle.ReleasePointer();
                    _mapped = null;
                }
                _view?.Dispose();
                _view = null;
                _mmf?.Dispose();
                _mmf = null;
            }
            finally
            {
                _mapLock.ExitWriteLock();
            }
        }

        /// <summary>
        /// Strided read from the mapped BRW 1.x file; any number of threads at once.
        /// </summary>
        private unsafe ushort[]? ReadBinary(long byteOffset, long strideBytes, int cnt)
        {
            _mapLock.EnterReadLock();
            try
            {
                if (_mapped == null) { return null; }
                ushort[] buffer = new ushort[cnt];
                // The data may start at an odd offset: read unaligned.
                byte* p = _mapped + _dataOffset + byteOffset;
                for (int i = 0; i < cnt; ++i)
                {
                    buffer[i] = System.Runtime.CompilerServices.Unsafe.ReadUnaligned<ushort>(p + i * strideBytes);
                }
                return buffer;
            }
            finally
            {
                _mapLock.ExitReadLock();
            }
        }

        #endregion

        #region BRW 3.x

        private void OpenBrw3()
        {
            Format = "BRW 3.x";
            const string vars = "/3BRecInfo/3BRecVars/";

            MaxAnalogValue = ReadScalar(vars + "MaxVolt") ?? throw new InvalidDataException("MaxVolt is missing");
            MinAnalogValue = ReadScalar(vars + "MinVolt") ?? throw new InvalidDataException("MinVolt is missing");
            SamplingRate = ReadScalar(vars + "SamplingRate") ?? throw new InvalidDataException("SamplingRate is missing");
            double bits = ReadScalar(vars + "BitDepth") ?? DefaultBitDepth;
            double inversion = ReadScalar(vars + "SignalInversion") ?? 1.0;
            SetBitDepth(bits);

            _coff = inversion * (MaxAnalogValue - MinAnalogValue) / Math.Pow(2, BitsADC);
            _offset = inversion * MinAnalogValue;

            R = (uint)(ReadScalar("/3BRecInfo/3BMeaChip/NRows") ?? throw new InvalidDataException("NRows is missing"));
            C = (uint)(ReadScalar("/3BRecInfo/3BMeaChip/NCols") ?? throw new InvalidDataException("NCols is missing"));
            if (R == 0 || C == 0)
            {
                throw new InvalidDataException($"Invalid chip size: {R}x{C}");
            }

            // Recorded channels; without the list the whole chip is recorded in row-major order.
            (int Row, int Col)[] chs = Exists("/3BRecInfo/3BMeaStreams/Raw/Chs")
                ? ReadChannels("/3BRecInfo/3BMeaStreams/Raw/Chs")
                : Enumerable.Range(0, (int)(R * C)).Select(i => (i / (int)C + 1, i % (int)C + 1)).ToArray();
            BuildChannelMap(chs.Select(ch => (ch.Row - 1, ch.Col - 1)));

            if (!Exists("/3BData/Raw"))
            {
                throw Exists("/3BData/RawEncoded")
                    ? new NotSupportedException("Encoded raw data (/3BData/RawEncoded) is not supported. Export uncompressed raw data from BrainWave.")
                    : new InvalidDataException("/3BData/Raw is missing");
            }
            OpenRaw("/3BData/Raw");

            double? nRecFrames = ReadScalar(vars + "NRecFrames");
            if (nRecFrames.HasValue && nRecFrames.Value != SamplesCnt)
            {
                Logging.Logging.Instance.LogWarning($"NRecFrames = {nRecFrames} but /3BData/Raw holds {SamplesCnt} frames");
            }
        }

        #endregion

        #region BRW 4.x

        private void OpenBrw4()
        {
            Format = "BRW 4.x";

            foreach (string compressed in new[] { "EventsBasedSparseRaw", "WaveletBasedEncodedRaw" })
            {
                if (Exists("/Well_A1/" + compressed) && !Exists("/Well_A1/Raw"))
                {
                    throw new NotSupportedException(
                        $"Compressed raw data (/Well_A1/{compressed}) is not supported. Export uncompressed raw data from BrainWave.");
                }
            }
            if (!Exists("/Well_A1/Raw") || !Exists("/Well_A1/StoredChIdxs"))
            {
                throw new InvalidDataException("/Well_A1/Raw or /Well_A1/StoredChIdxs is missing");
            }

            // Value conversion: root attributes, or ExperimentSettings JSON when attributes are absent.
            JsonElement? settings = ReadExperimentSettings();
            double minAnalog = ReadRootAttribute("MinAnalogValue") ?? SettingsValue(settings, "ValueConverter", "MinAnalogValue")
                ?? throw new InvalidDataException("MinAnalogValue is missing");
            double maxAnalog = ReadRootAttribute("MaxAnalogValue") ?? SettingsValue(settings, "ValueConverter", "MaxAnalogValue")
                ?? throw new InvalidDataException("MaxAnalogValue is missing");
            double minDigital = ReadRootAttribute("MinDigitalValue") ?? SettingsValue(settings, "ValueConverter", "MinDigitalValue")
                ?? throw new InvalidDataException("MinDigitalValue is missing");
            double maxDigital = ReadRootAttribute("MaxDigitalValue") ?? SettingsValue(settings, "ValueConverter", "MaxDigitalValue")
                ?? throw new InvalidDataException("MaxDigitalValue is missing");
            SamplingRate = ReadRootAttribute("SamplingRate") ?? SettingsValue(settings, "TimeConverter", "FrameRate")
                ?? throw new InvalidDataException("SamplingRate is missing");
            if (maxDigital <= minDigital)
            {
                throw new InvalidDataException($"Invalid digital range: {minDigital}..{maxDigital}");
            }

            MinAnalogValue = minAnalog;
            MaxAnalogValue = maxAnalog;
            SetBitDepth(Math.Ceiling(Math.Log2(maxDigital - minDigital + 1)));
            MinDigitValue = (ushort)minDigital;
            MaxDigitValue = (ushort)maxDigital;
            _coff = (maxAnalog - minAnalog) / (maxDigital - minDigital);
            _offset = minAnalog;

            R = Brw4WellSize;
            C = Brw4WellSize;
            int[] idx = ReadInts("/Well_A1/StoredChIdxs");
            if (idx.Any(i => i < 0 || i >= Brw4WellSize * Brw4WellSize))
            {
                throw new NotSupportedException("Only single-well (64x64) BRW 4.x recordings are supported");
            }
            BuildChannelMap(idx.Select(i => (i / Brw4WellSize, i % Brw4WellSize)));

            OpenRaw("/Well_A1/Raw");

            if (Exists("/TOC") && ReadDims("/TOC") is { Length: 2 } toc && toc[0] > 1)
            {
                Logging.Logging.Instance.LogWarning(
                    $"Recording has {toc[0]} chunks (TOC); they are shown back to back without time gaps");
            }
        }

        private JsonElement? ReadExperimentSettings()
        {
            if (!Exists("/ExperimentSettings")) { return null; }
            try
            {
                string? json = ReadVariableString("/ExperimentSettings");
                return json == null ? null : JsonDocument.Parse(json).RootElement.Clone();
            }
            catch (Exception ex) when (ex is JsonException or InvalidDataException)
            {
                Logging.Logging.Instance.LogWarning($"Cannot parse /ExperimentSettings: {ex.Message}");
                return null;
            }
        }

        private static double? SettingsValue(JsonElement? settings, string section, string name)
        {
            if (settings is JsonElement root
                && root.TryGetProperty(section, out JsonElement s)
                && s.TryGetProperty(name, out JsonElement v)
                && v.TryGetDouble(out double d))
            {
                return d;
            }
            return null;
        }

        #endregion

        #region Common

        private void SetBitDepth(double bits)
        {
            if (bits < 1 || bits > 16)
            {
                throw new InvalidDataException($"Unsupported bit depth: {bits}");
            }
            BitsADC = (byte)bits;
            MinDigitValue = 0;
            MaxDigitValue = (ushort)((1 << BitsADC) - 1);
        }

        private void BuildChannelMap(IEnumerable<(int Row, int Col)> channels)
        {
            _chipToStream = Enumerable.Repeat(-1, (int)(R * C)).ToArray();
            int s = 0;
            foreach (var (row, col) in channels)
            {
                if (row < 0 || col < 0 || row >= R || col >= C)
                {
                    throw new InvalidDataException($"Channel ({row + 1}, {col + 1}) is outside the {R}x{C} chip");
                }
                _chipToStream[row * C + col] = s++;
            }
            _streamCount = s;
            if (_streamCount == 0)
            {
                throw new InvalidDataException("No recorded channels");
            }
        }

        private void OpenRaw(string path)
        {
            _rawId = H5D.open(_fileId, path, H5P.DEFAULT);
            if (_rawId < 0)
            {
                throw new InvalidDataException($"Cannot open {path}");
            }

            ulong[] dims = DatasetDims(_rawId);
            _rawRank = dims.Length;
            ulong frames;
            if (dims.Length == 1 || (dims.Length == 2 && dims[1] == 1 && _streamCount != 1))
            {
                // N or N×1 (BRW 3.x Version 101, BRW 4.x): all channels of a frame, then the next frame.
                _layout = RawLayout.Frames;
                frames = dims[0] / (ulong)_streamCount;
                if (dims[0] % (ulong)_streamCount != 0)
                {
                    Logging.Logging.Instance.LogWarning(
                        $"{path}: {dims[0] % (ulong)_streamCount} trailing samples do not form a full frame and are ignored");
                }
            }
            else if (dims.Length == 2 && dims[1] == (ulong)_streamCount)
            {
                // T×W (BRW 3.x Version 100).
                _layout = RawLayout.Matrix;
                frames = dims[0];
            }
            else
            {
                throw new InvalidDataException(
                    $"{path}: shape [{string.Join(", ", dims)}] does not match {_streamCount} recorded channels");
            }

            if (frames > uint.MaxValue)
            {
                throw new InvalidDataException($"Too many frames: {frames}");
            }
            SamplesCnt = (uint)frames;
        }

        private int StreamIndex(int r, int c)
        {
            if (r < 0 || c < 0 || r >= R || c >= C || _chipToStream.Length == 0) { return -1; }
            return _chipToStream[r * C + c];
        }

        private bool IsRangeValid(int pos, int cnt)
        {
            return pos >= 0 && cnt > 0 && (ulong)pos + (ulong)cnt <= SamplesCnt;
        }

        /// <inheritdoc />
        public double ToAnalog(ushort raw) => _offset + raw * _coff;

        private double[]? ToAnalog(ushort[]? raw)
        {
            if (raw == null) { return null; }
            double[] result = new double[raw.Length];
            for (int i = 0; i < raw.Length; ++i)
            {
                result[i] = ToAnalog(raw[i]);
            }
            return result;
        }

        /// <summary>
        /// Strided read from a frame-ordered raw dataset (N or N×1).
        /// </summary>
        private ushort[]? ReadFrames(ulong start, ulong stride, ulong count)
        {
            return _rawRank == 2
                ? ReadHyperslab(new[] { start, 0UL }, new[] { stride, 1UL }, new[] { count, 1UL })
                : ReadHyperslab(new[] { start }, new[] { stride }, new[] { count });
        }

        /// <summary>
        /// Read a strided selection of the raw dataset into a flat array.
        /// </summary>
        private ushort[]? ReadHyperslab(ulong[] start, ulong[] stride, ulong[] count)
        {
            lock (_lock)
            {
                if (_rawId < 0) { return null; }

                ulong total = count.Aggregate(1UL, (a, b) => a * b);
                ushort[] buffer = new ushort[total];
                long fileSpace = H5D.get_space(_rawId);
                long memSpace = H5S.create_simple(1, new[] { total }, null);
                GCHandle handle = GCHandle.Alloc(buffer, GCHandleType.Pinned);
                try
                {
                    if (H5S.select_hyperslab(fileSpace, H5S.seloper_t.SET, start, stride, count, null) < 0)
                    {
                        return null;
                    }
                    int status = H5D.read(_rawId, H5T.NATIVE_USHORT, memSpace, fileSpace,
                        H5P.DEFAULT, handle.AddrOfPinnedObject());
                    return status < 0 ? null : buffer;
                }
                finally
                {
                    handle.Free();
                    H5S.close(memSpace);
                    H5S.close(fileSpace);
                }
            }
        }

        private void CloseNoLock()
        {
            if (_rawId >= 0)
            {
                H5D.close(_rawId);
                _rawId = -1;
            }
            if (_fileId >= 0)
            {
                H5F.close(_fileId);
                _fileId = -1;
            }
            UnmapView();
            _dataOffset = 0;
            SamplesCnt = 0;
            _streamCount = 0;
            _chipToStream = Array.Empty<int>();
            Format = "";
        }

        #endregion

        #region HDF5 helpers

        /// <summary>
        /// Checks every component of an absolute path, so that missing parents do not raise HDF5 errors.
        /// </summary>
        private bool Exists(string path)
        {
            string current = "";
            foreach (string part in path.Split('/', StringSplitOptions.RemoveEmptyEntries))
            {
                current += "/" + part;
                if (H5L.exists(_fileId, current, H5P.DEFAULT) <= 0)
                {
                    return false;
                }
            }
            return true;
        }

        private static ulong[] DatasetDims(long dataset)
        {
            long space = H5D.get_space(dataset);
            try
            {
                int rank = H5S.get_simple_extent_ndims(space);
                ulong[] dims = new ulong[Math.Max(rank, 0)];
                if (rank > 0)
                {
                    H5S.get_simple_extent_dims(space, dims, null);
                }
                return dims;
            }
            finally
            {
                H5S.close(space);
            }
        }

        private ulong[]? ReadDims(string path)
        {
            long dset = H5D.open(_fileId, path, H5P.DEFAULT);
            if (dset < 0) { return null; }
            try
            {
                return DatasetDims(dset);
            }
            finally
            {
                H5D.close(dset);
            }
        }

        private T[]? ReadArray<T>(string path, long memType) where T : struct
        {
            if (!Exists(path)) { return null; }
            long dset = H5D.open(_fileId, path, H5P.DEFAULT);
            if (dset < 0) { return null; }
            try
            {
                ulong n = DatasetDims(dset).Aggregate(1UL, (a, b) => a * b);
                T[] values = new T[n];
                if (n == 0) { return values; }
                GCHandle handle = GCHandle.Alloc(values, GCHandleType.Pinned);
                try
                {
                    return H5D.read(dset, memType, H5S.ALL, H5S.ALL, H5P.DEFAULT, handle.AddrOfPinnedObject()) < 0
                        ? null : values;
                }
                finally
                {
                    handle.Free();
                }
            }
            finally
            {
                H5D.close(dset);
            }
        }

        /// <summary>First element of a numeric dataset, converted to double by HDF5.</summary>
        private double? ReadScalar(string path)
        {
            double[]? values = ReadArray<double>(path, H5T.NATIVE_DOUBLE);
            return values is { Length: > 0 } ? values[0] : null;
        }

        private int[] ReadInts(string path)
        {
            return ReadArray<int>(path, H5T.NATIVE_INT32) ?? throw new InvalidDataException($"Cannot read {path}");
        }

        /// <summary>Reads an array of BwCh compound values (Row, Col as 16-bit integers).</summary>
        private (int Row, int Col)[] ReadChannels(string path)
        {
            long memType = H5T.create(H5T.class_t.COMPOUND, new IntPtr(4));
            long dset = H5D.open(_fileId, path, H5P.DEFAULT);
            try
            {
                if (dset < 0)
                {
                    throw new InvalidDataException($"Cannot open {path}");
                }
                H5T.insert(memType, "Row", new IntPtr(0), H5T.NATIVE_SHORT);
                H5T.insert(memType, "Col", new IntPtr(2), H5T.NATIVE_SHORT);

                // Each compound element holds two shorts.
                ulong n = DatasetDims(dset).Aggregate(1UL, (a, b) => a * b);
                short[] buffer = new short[n * 2];
                GCHandle handle = GCHandle.Alloc(buffer, GCHandleType.Pinned);
                try
                {
                    if (H5D.read(dset, memType, H5S.ALL, H5S.ALL, H5P.DEFAULT, handle.AddrOfPinnedObject()) < 0)
                    {
                        throw new InvalidDataException($"Cannot read {path}");
                    }
                }
                finally
                {
                    handle.Free();
                }
                var result = new (int, int)[n];
                for (ulong i = 0; i < n; ++i)
                {
                    result[i] = (buffer[2 * i], buffer[2 * i + 1]);
                }
                return result;
            }
            finally
            {
                if (dset >= 0) { H5D.close(dset); }
                H5T.close(memType);
            }
        }

        private double? ReadRootAttribute(string name)
        {
            if (H5A.exists(_fileId, name) <= 0) { return null; }
            long attr = H5A.open(_fileId, name, H5P.DEFAULT);
            if (attr < 0) { return null; }
            try
            {
                double[] value = new double[1];
                GCHandle handle = GCHandle.Alloc(value, GCHandleType.Pinned);
                try
                {
                    return H5A.read(attr, H5T.NATIVE_DOUBLE, handle.AddrOfPinnedObject()) < 0 ? null : value[0];
                }
                finally
                {
                    handle.Free();
                }
            }
            finally
            {
                H5A.close(attr);
            }
        }

        /// <summary>Reads the first element of a variable-length string dataset.</summary>
        private string? ReadVariableString(string path)
        {
            long dset = H5D.open(_fileId, path, H5P.DEFAULT);
            if (dset < 0) { return null; }
            long memType = H5T.copy(H5T.C_S1);
            long space = H5D.get_space(dset);
            try
            {
                H5T.set_size(memType, H5T.VARIABLE);
                H5T.set_cset(memType, H5T.cset_t.UTF8);
                ulong n = DatasetDims(dset).Aggregate(1UL, (a, b) => a * b);
                if (n == 0) { return null; }
                IntPtr[] ptrs = new IntPtr[n];
                GCHandle handle = GCHandle.Alloc(ptrs, GCHandleType.Pinned);
                try
                {
                    if (H5D.read(dset, memType, H5S.ALL, H5S.ALL, H5P.DEFAULT, handle.AddrOfPinnedObject()) < 0)
                    {
                        throw new InvalidDataException($"Cannot read {path}");
                    }
                    string? text = Marshal.PtrToStringUTF8(ptrs[0]);
                    H5D.vlen_reclaim(memType, space, H5P.DEFAULT, handle.AddrOfPinnedObject());
                    return text;
                }
                finally
                {
                    handle.Free();
                }
            }
            finally
            {
                H5S.close(space);
                H5T.close(memType);
                H5D.close(dset);
            }
        }

        #endregion
    }
}
