using System.Runtime.InteropServices;
using HDF.PInvoke;
using HDF5CSharp;
using NeuroInterfaces;

namespace BrainComputer.BrainRaw
{
    /// <summary>
    /// Reads 3Brain BRW (HDF5) recordings.
    /// Only metadata is loaded on import; raw samples are read from the file on demand,
    /// so recordings larger than available memory can be opened.
    /// </summary>
    /// <remarks>
    /// Layout of <c>/3BData/Raw</c>: a 1D array of frames, each frame holds R*C samples
    /// (channel index = r * C + c). Analog value = MinVolt + raw * (MaxVolt - MinVolt) / 2^BitDepth.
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

        private const string RawDatasetPath = "/3BData/Raw";
        private const byte DefaultBitDepth = 14;

        private readonly object _lock = new object();
        private long _fileId = -1;
        private long _rawId = -1;
        private double _coff = 1;
        private uint _sz;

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
            if (r < 0 || c < 0 || r >= R || c >= C) { return null; }
            return GetRaw((int)(r * C + c), pos, cnt);
        }

        /// <inheritdoc />
        public ushort[]? GetRaw(int ch, int pos, int cnt)
        {
            if (ch < 0 || ch >= _sz || !IsRangeValid(pos, cnt)) { return null; }

            // Samples of one channel are strided by the frame size.
            return ReadHyperslab((ulong)pos * _sz + (ulong)ch, _sz, cnt);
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
        public double[,] GetHeatMap(int pos)
        {
            double[,] result = new double[R, C];
            if (!IsRangeValid(pos, 1)) { return result; }

            // One frame is a contiguous block of R*C samples.
            ushort[]? frame = ReadHyperslab((ulong)pos * _sz, 1, (int)_sz);
            if (frame == null) { return result; }

            for (int i = 0; i < frame.Length; ++i)
            {
                result[i / C, i % C] = MinAnalogValue + frame[i] * _coff;
            }
            return result;
        }
        #endregion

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
                    _fileId = Hdf5.OpenFile(fileName, readOnly: true);
                    if (_fileId < 0)
                    {
                        throw new InvalidDataException($"Cannot open HDF5 file: {fileName}");
                    }
                    ReadMetadata();
                    OpenRawDataset();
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

        private void ReadMetadata()
        {
            MaxAnalogValue = ReadScalar<double>("/3BRecInfo/3BRecVars/MaxVolt")
                ?? throw new InvalidDataException("MaxVolt is missing");
            MinAnalogValue = ReadScalar<double>("/3BRecInfo/3BRecVars/MinVolt")
                ?? throw new InvalidDataException("MinVolt is missing");
            SamplingRate = ReadScalar<double>("/3BRecInfo/3BRecVars/SamplingRate")
                ?? throw new InvalidDataException("SamplingRate is missing");
            BitsADC = ReadScalar<byte>("/3BRecInfo/3BRecVars/BitDepth") ?? DefaultBitDepth;
            if (BitsADC == 0 || BitsADC > 16)
            {
                throw new InvalidDataException($"Unsupported BitDepth: {BitsADC}");
            }

            MinDigitValue = 0;
            MaxDigitValue = (ushort)((1 << BitsADC) - 1);
            _coff = (MaxAnalogValue - MinAnalogValue) / (1 << BitsADC);

            R = ReadScalar<uint>("/3BRecInfo/3BMeaChip/NRows")
                ?? throw new InvalidDataException("NRows is missing");
            C = ReadScalar<uint>("/3BRecInfo/3BMeaChip/NCols")
                ?? throw new InvalidDataException("NCols is missing");
            if (R == 0 || C == 0)
            {
                throw new InvalidDataException($"Invalid chip size: {R}x{C}");
            }
            _sz = R * C;
        }

        private void OpenRawDataset()
        {
            _rawId = H5D.open(_fileId, RawDatasetPath, H5P.DEFAULT);
            if (_rawId < 0)
            {
                throw new InvalidDataException($"{RawDatasetPath} is missing");
            }

            long space = H5D.get_space(_rawId);
            try
            {
                ulong[] dims = new ulong[1];
                if (H5S.get_simple_extent_dims(space, dims, null) != 1)
                {
                    throw new InvalidDataException($"{RawDatasetPath} must be one-dimensional");
                }

                ulong frames = dims[0] / _sz;
                if (dims[0] % _sz != 0)
                {
                    Logging.Logging.Instance.LogWarning(
                        $"{RawDatasetPath}: {dims[0] % _sz} trailing samples do not form a full frame and are ignored");
                }
                if (frames > uint.MaxValue)
                {
                    throw new InvalidDataException($"Too many frames: {frames}");
                }
                SamplesCnt = (uint)frames;
            }
            finally
            {
                H5S.close(space);
            }
        }

        private T? ReadScalar<T>(string path) where T : struct
        {
            var (success, result) = Hdf5.ReadDatasetToArray<T>(_fileId, path);
            if (!success || result is not T[] values || values.Length == 0)
            {
                return null;
            }
            return values[0];
        }

        private bool IsRangeValid(int pos, int cnt)
        {
            return pos >= 0 && cnt > 0 && (ulong)pos + (ulong)cnt <= SamplesCnt;
        }

        private double[]? ToAnalog(ushort[]? raw)
        {
            if (raw == null) { return null; }
            double[] result = new double[raw.Length];
            for (int i = 0; i < raw.Length; ++i)
            {
                result[i] = MinAnalogValue + raw[i] * _coff;
            }
            return result;
        }

        /// <summary>
        /// Read <paramref name="cnt"/> samples starting at <paramref name="start"/>
        /// with the given <paramref name="stride"/> from the raw dataset.
        /// </summary>
        private ushort[]? ReadHyperslab(ulong start, ulong stride, int cnt)
        {
            lock (_lock)
            {
                if (_rawId < 0) { return null; }

                ushort[] buffer = new ushort[cnt];
                long fileSpace = H5D.get_space(_rawId);
                long memSpace = H5S.create_simple(1, new ulong[] { (ulong)cnt }, null);
                GCHandle handle = GCHandle.Alloc(buffer, GCHandleType.Pinned);
                try
                {
                    int status = H5S.select_hyperslab(fileSpace, H5S.seloper_t.SET,
                        new ulong[] { start }, new ulong[] { stride },
                        new ulong[] { (ulong)cnt }, null);
                    if (status < 0) { return null; }

                    status = H5D.read(_rawId, H5T.NATIVE_USHORT, memSpace, fileSpace,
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
                Hdf5.CloseFile(_fileId);
                _fileId = -1;
            }
            SamplesCnt = 0;
            _sz = 0;
        }
    }
}
