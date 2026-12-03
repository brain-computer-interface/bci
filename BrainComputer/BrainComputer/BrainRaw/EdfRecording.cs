using System.Globalization;
using System.IO.MemoryMappedFiles;
using System.Text;
using NeuroInterfaces;

namespace BrainComputer.BrainRaw
{
    /// <summary>
    /// Recording in European Data Format: EDF, EDF+ and BDF (24-bit), read from the file as needed.
    /// </summary>
    /// <remarks>
    /// <list type="bullet">
    /// <item>The annotation signal of EDF+ is skipped. Signals sampled slower than the fastest are
    /// left out (the application has one sampling rate per recording); <see cref="Notes"/> tells.</item>
    /// <item>The signals are laid on a nearly square grid, signal i at ch = i (ch = r·C + c); the
    /// cells past the last signal are empty.</item>
    /// <item>Raw samples share one scale, as the application expects. When every signal has the same
    /// digital and physical range (the usual case) the 16-bit samples are passed through exactly.
    /// Otherwise, and for BDF, the file is read once for the range of the signals, which is then
    /// divided into 16-bit steps; a sample at its signal's digital limit (clipped) becomes
    /// <see cref="MinDigitValue"/> or <see cref="MaxDigitValue"/>.</item>
    /// <item>Values are in µV when the physical dimension is a voltage (nV, uV, mV, V). Signals of
    /// other measures are left out when there are voltages.</item>
    /// <item>EDF+D (discontinuous) records are read one after another, without the gaps.</item>
    /// </list>
    /// </remarks>
    internal sealed class EdfRecording : IBrainRawData, IDisposable
    {
        private const int Rail = 0, Top = ushort.MaxValue;

        /// <summary>A signal of the file.</summary>
        private sealed record Signal(string Label, string Dimension, double PhysMin, double PhysMax,
            int DigMin, int DigMax, int SamplesPerRecord, long OffsetInRecord)
        {
            /// <summary>µV per digital step.</summary>
            public double Gain { get; init; }

            /// <summary>µV at digital 0.</summary>
            public double Offset { get; init; }

            public double ToMicrovolts(int digital) => Offset + digital * Gain;
        }

        private readonly ReaderWriterLockSlim _lock = new();
        private MemoryMappedFile? _file;
        private MemoryMappedViewAccessor? _view;
        private readonly Signal[] _signals;
        private readonly int _bytesPerSample;
        private readonly long _headerBytes, _recordBytes;
        private readonly int _samplesPerRecord;
        private readonly long _records;

        // One scale for every signal: exact (digital + 32768) or requantized (lo + (u - 1)·lsb).
        private readonly bool _exact;
        private readonly double _lo, _lsb;

        private EdfRecording(string fileName, byte[] header, long fileLength, IProgress<int>? progress)
        {
            FileName = Path.GetFullPath(fileName);
            string Field(int offset, int length) => Encoding.ASCII.GetString(header, offset, length).Trim();

            bool bdf = header[0] == 0xFF && Encoding.ASCII.GetString(header, 1, 7) == "BIOSEMI";
            if (!bdf && Field(0, 8) != "0")
            {
                throw new InvalidDataException("Not an EDF or BDF file: the version field is not \"0\" or BIOSEMI.");
            }
            _bytesPerSample = bdf ? 3 : 2;
            string reserved = Field(192, 44);
            Format = bdf ? "BDF" : reserved.StartsWith("EDF+D", StringComparison.Ordinal) ? "EDF+D"
                : reserved.StartsWith("EDF+C", StringComparison.Ordinal) ? "EDF+C" : "EDF";

            _headerBytes = ParseLong(Field(184, 8), "header size");
            long records = ParseLong(Field(236, 8), "number of data records");
            double duration = ParseDouble(Field(244, 8), "record duration");
            int ns = (int)ParseLong(Field(252, 4), "number of signals");
            if (ns <= 0 || _headerBytes != 256L * (ns + 1))
            {
                throw new InvalidDataException($"Header size {_headerBytes} does not match {ns} signals.");
            }
            if (duration <= 0)
            {
                throw new InvalidDataException("Record duration is 0: the file has no continuous signals.");
            }
            if (header.Length < _headerBytes)
            {
                throw new InvalidDataException("The file is shorter than its header.");
            }

            // Signal fields: each is an array of ns fields, one after another.
            int at = 256;
            string[] Fields(int length)
            {
                var values = new string[ns];
                for (int i = 0; i < ns; ++i) { values[i] = Field(at + i * length, length); }
                at += ns * length;
                return values;
            }
            string[] labels = Fields(16), transducers = Fields(80), dims = Fields(8), pmins = Fields(8), pmaxs = Fields(8),
                dmins = Fields(8), dmaxs = Fields(8), prefilters = Fields(80), spr = Fields(8);

            var all = new List<(Signal Signal, bool Annotation)>();
            long offset = 0;
            for (int i = 0; i < ns; ++i)
            {
                int n = (int)ParseLong(spr[i], $"samples per record of signal {i + 1}");
                bool annotation = labels[i] is "EDF Annotations" or "BDF Annotations";
                var s = new Signal(labels[i], dims[i],
                    annotation ? 0 : ParseDouble(pmins[i], $"physical minimum of {labels[i]}"),
                    annotation ? 1 : ParseDouble(pmaxs[i], $"physical maximum of {labels[i]}"),
                    annotation ? 0 : (int)ParseLong(dmins[i], $"digital minimum of {labels[i]}"),
                    annotation ? 1 : (int)ParseLong(dmaxs[i], $"digital maximum of {labels[i]}"),
                    n, offset * _bytesPerSample);
                offset += n;
                all.Add((s, annotation));
            }
            _recordBytes = offset * _bytesPerSample;

            long available = _recordBytes == 0 ? 0 : (fileLength - _headerBytes) / _recordBytes;
            if (records < 0 || records > available)
            {
                if (records > available) { Notes.Add($"The file holds {available} of its {records} data records: it is cut short."); }
                records = available;
            }
            _records = records;

            var data = all.Where(a => !a.Annotation && a.Signal.SamplesPerRecord > 0).Select(a => a.Signal).ToList();
            if (data.Count == 0)
            {
                throw new InvalidDataException("The file has no signals, only annotations.");
            }
            _samplesPerRecord = data.Max(s => s.SamplesPerRecord);
            var slower = data.Where(s => s.SamplesPerRecord != _samplesPerRecord).ToList();
            if (slower.Count > 0)
            {
                Notes.Add($"Left out, sampled slower than {_samplesPerRecord / duration:0.###} Hz: "
                    + string.Join(", ", slower.Select(s => $"{s.Label} ({s.SamplesPerRecord / duration:0.###} Hz)")) + ".");
            }
            if (Format == "EDF+D")
            {
                Notes.Add("EDF+D: the data records are read one after another, without the gaps between them.");
            }

            data = data.Where(s => s.SamplesPerRecord == _samplesPerRecord).ToList();
            // Other measures (a photic stimulator, breathing, ...) would share the samples' one
            // scale with the voltages and coarsen it: left out when there are voltages.
            var other = data.Where(s => double.IsNaN(MicrovoltsPer(s.Dimension))).ToList();
            if (other.Count > 0 && other.Count < data.Count)
            {
                Notes.Add("Left out, not a voltage: " + string.Join(", ", other.Select(s => $"{s.Label} ({s.Dimension})")) + ".");
                data = data.Except(other).ToList();
            }

            var units = new HashSet<string>(StringComparer.Ordinal);
            _signals = data.Select(s =>
            {
                double toMicro = MicrovoltsPer(s.Dimension);
                if (double.IsNaN(toMicro)) { units.Add(s.Dimension); toMicro = 1; }
                if (s.DigMax == s.DigMin)
                {
                    throw new InvalidDataException($"{s.Label}: digital minimum equals digital maximum.");
                }
                double gain = (s.PhysMax - s.PhysMin) / (s.DigMax - s.DigMin) * toMicro;
                return s with { Gain = gain, Offset = s.PhysMin * toMicro - s.DigMin * gain };
            }).ToArray();
            if (units.Count > 0)
            {
                Notes.Add($"Not a voltage, kept as is: {string.Join(", ", units.Select(u => u.Length == 0 ? "(no unit)" : u))}.");
            }
            Labels = _signals.Select(s => s.Label).ToArray();

            SamplingRate = _samplesPerRecord / duration;
            long samples = _records * _samplesPerRecord;
            if (samples > uint.MaxValue)
            {
                throw new NotSupportedException($"{samples} samples per signal: more than {uint.MaxValue} are not supported.");
            }
            SamplesCnt = (uint)samples;
            C = (uint)Math.Ceiling(Math.Sqrt(_signals.Length));
            R = (uint)((_signals.Length + C - 1) / C);
            GUIG = GuidOf(header, (int)_headerBytes);

            _file = MemoryMappedFile.CreateFromFile(FileName, FileMode.Open, null, 0, MemoryMappedFileAccess.Read);
            _view = _file.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
            try
            {
                (_exact, _lo, _lsb) = Scale(bdf, progress);
            }
            catch
            {
                Dispose();
                throw;
            }
            MinAnalogValue = ToAnalog(MinDigitValue);
            MaxAnalogValue = ToAnalog(MaxDigitValue);
        }

        /// <summary>The common scale of the samples (see the remarks of the class).</summary>
        private (bool Exact, double Lo, double Lsb) Scale(bool bdf, IProgress<int>? progress)
        {
            Signal first = _signals[0];
            BitsADC = 16;
            if (!bdf && _signals.All(s => s.DigMin == first.DigMin && s.DigMax == first.DigMax
                && Same(s.Gain, first.Gain) && Same(s.Offset, first.Offset)))
            {
                MinDigitValue = (ushort)(first.DigMin + 32768);
                MaxDigitValue = (ushort)(first.DigMax + 32768);
                return (true, 0, 0);
            }
            (double lo, double hi) = Range(progress);
            double lsb = hi > lo ? (hi - lo) / (Top - 3) : 1;
            MinDigitValue = Rail;
            MaxDigitValue = Top;
            Notes.Add(bdf
                ? $"BDF: 24-bit samples on a 16-bit scale of {lsb:0.####} µV per step."
                : $"The signals have different ranges: on one scale of {lsb:0.####} µV per step.");
            return (false, lo, lsb);
        }

        /// <summary>
        /// Opens an EDF, EDF+ or BDF file.
        /// </summary>
        /// <param name="fileName">file</param>
        /// <param name="progress">percent, while the file is read for its range (BDF, or signals of different ranges)</param>
        /// <exception cref="InvalidDataException">not a valid EDF or BDF file</exception>
        public static EdfRecording Open(string fileName, IProgress<int>? progress = null)
        {
            if (!File.Exists(fileName))
            {
                throw new FileNotFoundException("EDF file not found", fileName);
            }
            byte[] header;
            long length;
            using (var stream = new FileStream(fileName, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                length = stream.Length;
                var fixedPart = new byte[256];
                if (stream.Read(fixedPart, 0, 256) < 256)
                {
                    throw new InvalidDataException("The file is shorter than an EDF header.");
                }
                int ns = (int)ParseLong(Encoding.ASCII.GetString(fixedPart, 252, 4).Trim(), "number of signals");
                if (ns <= 0 || ns > 100000)
                {
                    throw new InvalidDataException($"Number of signals {ns} is not valid.");
                }
                header = new byte[256L * (ns + 1)];
                Array.Copy(fixedPart, header, 256);
                stream.ReadExactly(header, 256, header.Length - 256);
            }
            return new EdfRecording(fileName, header, length, progress);
        }

        /// <summary>Full path of the file.</summary>
        public string FileName { get; }

        /// <summary>EDF, EDF+C, EDF+D or BDF.</summary>
        public string Format { get; }

        /// <summary>Label of each signal kept, by channel.</summary>
        public IReadOnlyList<string> Labels { get; }

        /// <summary>What was left out or changed on reading, for the user.</summary>
        public List<string> Notes { get; } = new();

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
        public string GUIG { get; set; }

        /// <inheritdoc />
        public double ToAnalog(ushort raw) => _exact
            ? _signals[0].ToMicrovolts(raw - 32768)
            : _lo + (raw - 1) * _lsb;

        /// <inheritdoc />
        public double[]? GetAverage(int pos, int cnt) => null;

        /// <inheritdoc />
        public ushort[]? GetRaw(int ch, int pos, int cnt)
        {
            if (ch < 0 || ch >= _signals.Length || pos < 0 || cnt <= 0 || (long)pos + cnt > SamplesCnt)
            {
                return null;
            }
            var result = new ushort[cnt];
            return Read(_signals[ch], pos, cnt, (i, d) => result[i] = ToRaw(_signals[ch], d)) ? result : null;
        }

        /// <inheritdoc />
        public ushort[]? GetRaw(int r, int c, int pos, int cnt) =>
            r < 0 || c < 0 || r >= R || c >= C ? null : GetRaw(r * (int)C + c, pos, cnt);

        /// <inheritdoc />
        public double[]? GetValue(int ch, int pos, int cnt)
        {
            ushort[]? raw = GetRaw(ch, pos, cnt);
            return raw == null ? null : Array.ConvertAll(raw, ToAnalog);
        }

        /// <inheritdoc />
        public double[]? GetValue(int r, int c, int pos, int cnt) =>
            r < 0 || c < 0 || r >= R || c >= C ? null : GetValue(r * (int)C + c, pos, cnt);

        /// <inheritdoc />
        /// <remarks>Cells past the last signal are NaN.</remarks>
        public double[,] GetHeatMap(int pos)
        {
            var map = new double[R, C];
            for (int ch = 0; ch < R * C; ++ch)
            {
                double[]? v = ch < _signals.Length ? GetValue(ch, pos, 1) : null;
                map[ch / C, ch % C] = v == null ? double.NaN : v[0];
            }
            return map;
        }

        /// <summary>Closes the file; reads after it return nothing.</summary>
        public void Dispose()
        {
            _lock.EnterWriteLock();
            try
            {
                _view?.Dispose();
                _file?.Dispose();
                _view = null;
                _file = null;
            }
            finally
            {
                _lock.ExitWriteLock();
            }
        }

        /// <summary>The raw sample of a digital value of a signal, on the common scale.</summary>
        private ushort ToRaw(Signal s, int digital)
        {
            if (_exact) { return (ushort)Math.Clamp(digital + 32768, 0, Top); }
            if (digital <= s.DigMin) { return Rail; }
            if (digital >= s.DigMax) { return Top; }
            double u = Math.Round((s.ToMicrovolts(digital) - _lo) / _lsb) + 1;
            return (ushort)Math.Clamp(u, 1, Top - 1);
        }

        /// <summary>
        /// Reads samples of a signal, record by record, giving each digital value to <paramref name="take"/>.
        /// False when the file is closed.
        /// </summary>
        private bool Read(Signal s, long pos, int cnt, Action<int, int> take)
        {
            _lock.EnterReadLock();
            try
            {
                if (_view == null) { return false; }
                var buffer = new byte[Math.Min(cnt, _samplesPerRecord) * _bytesPerSample];
                int done = 0;
                while (done < cnt)
                {
                    long record = (pos + done) / _samplesPerRecord;
                    int first = (int)((pos + done) % _samplesPerRecord);
                    int n = Math.Min(cnt - done, _samplesPerRecord - first);
                    long at = _headerBytes + record * _recordBytes + s.OffsetInRecord + (long)first * _bytesPerSample;
                    _view.ReadArray(at, buffer, 0, n * _bytesPerSample);
                    if (_bytesPerSample == 2)
                    {
                        for (int i = 0; i < n; ++i) { take(done + i, (short)(buffer[2 * i] | buffer[2 * i + 1] << 8)); }
                    }
                    else
                    {
                        for (int i = 0; i < n; ++i)
                        {
                            int v = buffer[3 * i] | buffer[3 * i + 1] << 8 | buffer[3 * i + 2] << 16;
                            take(done + i, v << 8 >> 8);
                        }
                    }
                    done += n;
                }
                return true;
            }
            finally
            {
                _lock.ExitReadLock();
            }
        }

        /// <summary>The smallest and largest value of all signals, µV, clipped samples aside.</summary>
        private (double Lo, double Hi) Range(IProgress<int>? progress)
        {
            double lo = double.PositiveInfinity, hi = double.NegativeInfinity;
            long total = (long)_signals.Length * SamplesCnt, seen = 0;
            int reported = -1;
            const int Block = 1 << 16;
            foreach (Signal s in _signals)
            {
                for (long pos = 0; pos < SamplesCnt; pos += Block)
                {
                    int n = (int)Math.Min(Block, SamplesCnt - pos);
                    Read(s, pos, n, (i, d) =>
                    {
                        if (d <= s.DigMin || d >= s.DigMax) { return; }
                        double v = s.ToMicrovolts(d);
                        if (v < lo) { lo = v; }
                        if (v > hi) { hi = v; }
                    });
                    seen += n;
                    int percent = (int)(100 * seen / Math.Max(1, total));
                    if (percent != reported) { progress?.Report(reported = percent); }
                }
            }
            if (double.IsInfinity(lo))
            {
                // Nothing but clipped samples: the declared ranges.
                lo = _signals.Min(s => Math.Min(s.ToMicrovolts(s.DigMin), s.ToMicrovolts(s.DigMax)));
                hi = _signals.Max(s => Math.Max(s.ToMicrovolts(s.DigMin), s.ToMicrovolts(s.DigMax)));
            }
            return (lo, hi);
        }

        /// <summary>µV per unit of a physical dimension; NaN when it is not a voltage.</summary>
        private static double MicrovoltsPer(string dimension) => dimension switch
        {
            "nV" => 1e-3,
            "uV" or "µV" or "μV" => 1,
            "mV" => 1e3,
            "V" => 1e6,
            _ => double.NaN,
        };

        private static bool Same(double a, double b) => Math.Abs(a - b) <= 1e-9 * Math.Max(1, Math.Max(Math.Abs(a), Math.Abs(b)));

        private static long ParseLong(string text, string what)
        {
            if (long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out long v)) { return v; }
            // Some writers put a decimal point in integer fields.
            if (double.TryParse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double d) && d == Math.Floor(d))
            {
                return (long)d;
            }
            throw new InvalidDataException($"EDF header: {what} \"{text}\" is not a number.");
        }

        private static double ParseDouble(string text, string what)
        {
            if (double.TryParse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double v)) { return v; }
            throw new InvalidDataException($"EDF header: {what} \"{text}\" is not a number.");
        }

        private static string GuidOf(byte[] header, int length)
        {
            byte[] hash = System.Security.Cryptography.MD5.HashData(header.AsSpan(0, length));
            return new Guid(hash).ToString();
        }
    }
}
