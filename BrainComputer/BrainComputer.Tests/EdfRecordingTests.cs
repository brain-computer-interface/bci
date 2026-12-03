using System.Text;
using BrainComputer.BrainRaw;

namespace BrainComputer.Tests
{
    public class EdfRecordingTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "edf-tests-" + Guid.NewGuid().ToString("N"));

        public EdfRecordingTests() => Directory.CreateDirectory(_dir);

        public void Dispose() => Directory.Delete(_dir, true);

        /// <summary>A signal to write: digital samples of every record, joined.</summary>
        internal sealed record TestSignal(string Label, string Dimension, double PhysMin, double PhysMax,
            int DigMin, int DigMax, int SamplesPerRecord, int[] Digital);

        /// <summary>Writes an EDF (or BDF) file.</summary>
        internal static void Write(string path, IReadOnlyList<TestSignal> signals, int records, double duration = 1,
            bool bdf = false, string reserved = "", int declaredRecords = int.MinValue)
        {
            var header = new StringBuilder();
            void Field(string text, int length) => header.Append(text.PadRight(length)[..length]);
            Field(bdf ? "\xFF" + "BIOSEMI" : "0", 8);
            Field("X X X X", 80);
            Field("Startdate 01-JAN-2020 X X X", 80);
            Field("01.01.20", 8);
            Field("00.00.00", 8);
            Field((256 * (signals.Count + 1)).ToString(), 8);
            Field(bdf ? "24BIT" : reserved, 44);
            Field((declaredRecords == int.MinValue ? records : declaredRecords).ToString(), 8);
            Field(duration.ToString(System.Globalization.CultureInfo.InvariantCulture), 8);
            Field(signals.Count.ToString(), 4);
            foreach (var s in signals) { Field(s.Label, 16); }
            foreach (var s in signals) { Field("", 80); }
            foreach (var s in signals) { Field(s.Dimension, 8); }
            foreach (var s in signals) { Field(s.PhysMin.ToString(System.Globalization.CultureInfo.InvariantCulture), 8); }
            foreach (var s in signals) { Field(s.PhysMax.ToString(System.Globalization.CultureInfo.InvariantCulture), 8); }
            foreach (var s in signals) { Field(s.DigMin.ToString(), 8); }
            foreach (var s in signals) { Field(s.DigMax.ToString(), 8); }
            foreach (var s in signals) { Field("", 80); }
            foreach (var s in signals) { Field(s.SamplesPerRecord.ToString(), 8); }
            foreach (var s in signals) { Field("", 32); }

            using var stream = File.Create(path);
            byte[] bytes = Encoding.Latin1.GetBytes(header.ToString());
            stream.Write(bytes);
            for (int r = 0; r < records; ++r)
            {
                foreach (var s in signals)
                {
                    for (int i = 0; i < s.SamplesPerRecord; ++i)
                    {
                        int v = s.Digital[r * s.SamplesPerRecord + i];
                        stream.WriteByte((byte)v);
                        stream.WriteByte((byte)(v >> 8));
                        if (bdf) { stream.WriteByte((byte)(v >> 16)); }
                    }
                }
            }
        }

        private static int[] Ramp(int n, int seed, int amplitude)
        {
            var rnd = new Random(seed);
            return Enumerable.Range(0, n).Select(_ => rnd.Next(-amplitude, amplitude + 1)).ToArray();
        }

        private static TestSignal Eeg(string label, int[] digital, int spr) =>
            new(label, "uV", -5000, 5000, -32768, 32767, spr, digital);

        [Fact]
        public void SameScale_IsReadExactly_OnASquareGrid_AcrossRecords()
        {
            const int spr = 100, records = 5;
            var digital = Enumerable.Range(0, 5).Select(i => Ramp(spr * records, i, 20000)).ToArray();
            digital[2][137] = -32768; // clipped
            var signals = digital.Select((d, i) => Eeg($"EEG {i}", d, spr)).ToList();
            signals.Add(new TestSignal("EDF Annotations", "", -1, 1, -32768, 32767, 30, new int[30 * records]));
            string path = Path.Combine(_dir, "a.edf");
            Write(path, signals, records, reserved: "EDF+C");

            using var edf = EdfRecording.Open(path);
            Assert.Equal("EDF+C", edf.Format);
            Assert.Equal(100, edf.SamplingRate);
            Assert.Equal((uint)(spr * records), edf.SamplesCnt);
            Assert.Equal((3u, 2u), (edf.C, edf.R));
            Assert.Equal(new[] { "EEG 0", "EEG 1", "EEG 2", "EEG 3", "EEG 4" }, edf.Labels);
            Assert.Empty(edf.Notes);

            double gain = 10000.0 / 65535;
            double[] v = edf.GetValue(3, 90, 150)!; // records 0, 1 and 2
            for (int i = 0; i < v.Length; ++i)
            {
                Assert.Equal(-5000 + (digital[3][90 + i] + 32768) * gain, v[i], 9);
            }
            Assert.Equal(edf.MinDigitValue, edf.GetRaw(2, 137, 1)![0]);
            Assert.Equal(-5000, edf.ToAnalog(edf.MinDigitValue), 9);
            Assert.Equal(5000, edf.ToAnalog(edf.MaxDigitValue), 9);

            Assert.Null(edf.GetRaw(5, 0, 10));          // empty cell of the grid
            Assert.Null(edf.GetRaw(0, spr * records - 5, 10));
            double[,] map = edf.GetHeatMap(42);
            Assert.Equal(edf.GetValue(4, 42, 1)![0], map[1, 1]);
            Assert.True(double.IsNaN(map[1, 2]));
        }

        [Fact]
        public void DifferentScales_ShareOneFineScale_AndKeepClipping()
        {
            const int spr = 200, records = 3;
            int[] a = Ramp(spr * records, 1, 3000), b = Ramp(spr * records, 2, 3000);
            b[10] = 32767; // clipped
            string path = Path.Combine(_dir, "b.edf");
            Write(path, new[]
            {
                new TestSignal("A", "uV", -1000, 1000, -32768, 32767, spr, a),
                new TestSignal("B", "mV", -2, 2, -32768, 32767, spr, b),
            }, records);

            using var edf = EdfRecording.Open(path);
            Assert.Contains(edf.Notes, n => n.Contains("different ranges"));
            double lsb = edf.ToAnalog(2) - edf.ToAnalog(1);
            Assert.True(lsb < 0.2, $"{lsb} µV per step");
            double[] va = edf.GetValue(0, 0, spr * records)!, vb = edf.GetValue(1, 0, spr * records)!;
            for (int i = 0; i < va.Length; ++i)
            {
                Assert.Equal(-1000 + (a[i] + 32768) * 2000.0 / 65535, va[i], lsb / 2 + 1e-9);
                if (i != 10) { Assert.Equal(-2000 + (b[i] + 32768) * 4000.0 / 65535, vb[i], lsb / 2 + 1e-9); }
            }
            Assert.Equal(edf.MaxDigitValue, edf.GetRaw(1, 10, 1)![0]);
        }

        [Fact]
        public void Bdf_24Bit_IsRead()
        {
            const int spr = 64, records = 4;
            int[] d = Ramp(spr * records, 3, 100000);
            d[5] = -8388608; // clipped
            string path = Path.Combine(_dir, "c.bdf");
            Write(path, new[] { new TestSignal("A1", "uV", -262144, 262143, -8388608, 8388607, spr, d) }, records, bdf: true);

            using var edf = EdfRecording.Open(path);
            Assert.Equal("BDF", edf.Format);
            double lsb = edf.ToAnalog(2) - edf.ToAnalog(1);
            double[] v = edf.GetValue(0, 0, spr * records)!;
            for (int i = 0; i < v.Length; ++i)
            {
                if (i == 5) { continue; }
                Assert.Equal(-262144 + (d[i] + 8388608) * (524287.0 / 16777215), v[i], lsb / 2 + 1e-9);
            }
            Assert.Equal(edf.MinDigitValue, edf.GetRaw(0, 5, 1)![0]);
        }

        [Fact]
        public void SlowerAndOtherSignals_AreLeftOut_CutFileIsReadToItsEnd()
        {
            string path = Path.Combine(_dir, "d.edf");
            Write(path, new[]
            {
                Eeg("Fast", Ramp(500 * 4, 1, 100), 500),
                Eeg("Slow", Ramp(10 * 4, 2, 100), 10),
                new TestSignal("Photic", "mm", -100, 100, -32768, 32767, 500, Ramp(500 * 4, 3, 100)),
            }, records: 4, duration: 0.5, declaredRecords: 6);

            using var edf = EdfRecording.Open(path);
            Assert.Equal(1000, edf.SamplingRate);
            Assert.Equal(new[] { "Fast" }, edf.Labels);
            Assert.Equal(2000u, edf.SamplesCnt);
            Assert.Contains(edf.Notes, n => n.Contains("Slow (20 Hz)"));
            Assert.Contains(edf.Notes, n => n.Contains("Photic (mm)"));
            Assert.Contains(edf.Notes, n => n.Contains("4 of its 6"));
        }

        [Fact]
        public void MainWindow_SummarizesTheRecording()
        {
            string path = Path.Combine(_dir, "s.edf");
            Write(path, Enumerable.Range(0, 5).Select(i => Eeg($"E{i}", Ramp(250 * 321, i, 10), 250)).ToList(), records: 321);
            using var edf = EdfRecording.Open(path);
            Assert.Equal("5 channels (2×3) · 250 Hz" + Environment.NewLine + "5:21.000 (80 250 samples)", BrainComputerForm.Summary(edf));

            string one = Path.Combine(_dir, "one.edf");
            Write(one, new[] { Eeg("A", Ramp(20000 * 2, 1, 10), 20000) }, records: 2);
            using var single = EdfRecording.Open(one);
            Assert.Equal("1 channel · 20 kHz" + Environment.NewLine + "0:02.000 (40 000 samples)", BrainComputerForm.Summary(single));
        }

        [Fact]
        public void NotEdf_IsRefused_AndAClosedFileReadsNothing()
        {
            string bad = Path.Combine(_dir, "bad.edf");
            File.WriteAllBytes(bad, Encoding.ASCII.GetBytes(new string('x', 600)));
            Assert.Throws<InvalidDataException>(() => EdfRecording.Open(bad));

            string path = Path.Combine(_dir, "e.edf");
            Write(path, new[] { Eeg("A", Ramp(100, 1, 10), 100) }, 1);
            var edf = EdfRecording.Open(path);
            edf.Dispose();
            Assert.Null(edf.GetRaw(0, 0, 10));
        }

        [Fact]
        public void Detector_FindsASpikeInAnEdfFile()
        {
            const int spr = 20000, records = 1;
            var rnd = new Random(1);
            int[] d = Enumerable.Range(0, spr).Select(_ => (int)(rnd.NextDouble() * 200 - 100)).ToArray();
            for (int i = -3; i <= 3; ++i) { d[5000 + i] = -3000 + 400 * Math.Abs(i); }
            string path = Path.Combine(_dir, "f.edf");
            Write(path, new[] { Eeg("A", d, spr) }, records);

            using var edf = EdfRecording.Open(path);
            var detector = new SpikeDetectorRMS.SpikeDetectorRMS { BrainRawData = edf };
            detector.Calculate();
            Assert.Contains(detector.PeakTimes, p => Math.Abs(p - 5000) <= 2);
        }
    }
}
