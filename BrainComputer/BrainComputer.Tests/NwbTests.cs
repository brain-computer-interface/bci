using BrainComputer.BrainRaw;
using BrainComputer.BrainRaw.Nwb;
using DeviceSimulator;
using NeuroInterfaces;

namespace BrainComputer.Tests
{
    public sealed class NwbTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "bci-tests-" + Guid.NewGuid().ToString("N"));

        public NwbTests()
        {
            Directory.CreateDirectory(_dir);
        }

        public void Dispose()
        {
            try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
        }

        private string NewPath(string extension = ".nwb") => Path.Combine(_dir, Guid.NewGuid().ToString("N") + extension);

        /// <summary>The file reads as the recording: grid, rate, ADC range, raw samples and values.</summary>
        private static void AssertSame(IBrainRawData expected, NwbRecording actual)
        {
            Assert.Equal(expected.R, actual.R);
            Assert.Equal(expected.C, actual.C);
            Assert.Equal(expected.SamplesCnt, actual.SamplesCnt);
            Assert.Equal(expected.SamplingRate, actual.SamplingRate);
            Assert.Equal(expected.BitsADC, actual.BitsADC);
            Assert.Equal(expected.MinDigitValue, actual.MinDigitValue);
            Assert.Equal(expected.MaxDigitValue, actual.MaxDigitValue);
            int n = (int)expected.SamplesCnt;
            for (int ch = 0; ch < expected.R * expected.C; ++ch)
            {
                Assert.Equal(expected.GetRaw(ch, 0, n), actual.GetRaw(ch, 0, n));
                double[]? e = expected.GetValue(ch, 0, n), a = actual.GetValue(ch, 0, n);
                Assert.Equal(e == null, a == null);
                for (int i = 0; e != null && i < n; i += 97)
                {
                    Assert.Equal(e[i], a![i], 6);
                }
            }
        }

        [Fact]
        public void Export_SimulatedRecording_ReadsBackTheSame()
        {
            var s = new SimulatorSettings { Rows = 3, Cols = 5, DurationS = 0.5, SamplingRate = 20000 };
            SimulatedRecording rec = SpikeSimulator.Record(s, null, CancellationToken.None);
            string path = NewPath();
            var reported = new List<int>();
            var start = new DateTimeOffset(2026, 12, 7, 10, 30, 0, TimeSpan.FromHours(2));

            NwbExport.Export(rec, path, new NwbInfo { SessionDescription = "test session", SessionStart = start, Identifier = "id-1" },
                new SyncProgress(reported.Add), CancellationToken.None);

            using var nwb = NwbRecording.Open(path);
            AssertSame(rec, nwb);
            Assert.Equal(100, reported[^1]);
            Assert.Equal("NWB " + NwbExport.NwbVersion, nwb.Format);
            Assert.Equal("id-1", nwb.Identifier);
            Assert.Equal("test session", nwb.SessionDescription);
            Assert.Equal(start, nwb.SessionStart);
            Assert.Equal(15, nwb.RecordedChannels);
            Assert.Empty(nwb.Notes);

            double[,] map = nwb.GetHeatMap(123);
            Assert.Equal(rec.GetValue(2, 4, 123, 1)![0], map[2, 4], 6);
        }

        [Fact]
        public void Export_WritesOnlyWhatIsEntered()
        {
            SimulatedRecording rec = SpikeSimulator.Record(new SimulatorSettings { Rows = 2, Cols = 2, DurationS = 0.1 }, null,
                CancellationToken.None);
            string path = NewPath();

            NwbExport.Export(rec, path, new NwbInfo { SessionDescription = "x", Lab = "lab A", Experimenter = "A; B" }, null,
                CancellationToken.None);

            lock (Hdf5.Sync)
            {
                long file = HDF.PInvoke.H5F.open(path, HDF.PInvoke.H5F.ACC_RDONLY, HDF.PInvoke.H5P.DEFAULT);
                try
                {
                    Assert.Equal(new[] { "lab A" }, H5io.TextDataset(file, "/general/lab"));
                    Assert.Equal(new[] { "A", "B" }, H5io.TextDataset(file, "/general/experimenter"));
                    Assert.Null(H5io.TextDataset(file, "/general/institution"));
                    Assert.Null(H5io.TextAttribute(file, "/general/devices/array", "description"));
                    Assert.Null(H5io.NumberDataset(file, NwbExport.ElectrodesPath + "/rel_x"));
                    Assert.Equal(new[] { "r0c0", "r0c1", "r1c0", "r1c1" }, H5io.TextDataset(file, NwbExport.ElectrodesPath + "/label"));
                }
                finally
                {
                    HDF.PInvoke.H5F.close(file);
                }
            }
        }

        [Fact]
        public void Export_WithPitch_WritesPositions()
        {
            SimulatedRecording rec = SpikeSimulator.Record(new SimulatorSettings { Rows = 2, Cols = 3, DurationS = 0.1 }, null,
                CancellationToken.None);
            string path = NewPath();

            NwbExport.Export(rec, path, new NwbInfo { PitchMicrometers = 50 }, null, CancellationToken.None);

            lock (Hdf5.Sync)
            {
                long file = HDF.PInvoke.H5F.open(path, HDF.PInvoke.H5F.ACC_RDONLY, HDF.PInvoke.H5P.DEFAULT);
                try
                {
                    Assert.Equal(new[] { 0.0, 50, 100, 0, 50, 100 }, H5io.NumberDataset(file, NwbExport.ElectrodesPath + "/rel_x"));
                    Assert.Equal(new[] { 0.0, 0, 0, 50, 50, 50 }, H5io.NumberDataset(file, NwbExport.ElectrodesPath + "/rel_y"));
                }
                finally
                {
                    HDF.PInvoke.H5F.close(file);
                }
            }
        }

        [Fact]
        public void Export_LargerThanOneBlockAndChunk_ReadsBackTheSame()
        {
            // 4 channels × 300 000 frames: more than one write of 2^20 samples, many chunks.
            var s = new SimulatorSettings { Rows = 2, Cols = 2, DurationS = 15, SamplingRate = 20000, UnitsPerChannel = 1 };
            SimulatedRecording rec = SpikeSimulator.Record(s, null, CancellationToken.None);
            string path = NewPath();

            NwbExport.Export(rec, path, new NwbInfo(), null, CancellationToken.None);

            using var nwb = NwbRecording.Open(path);
            AssertSame(rec, nwb);
        }

        [Fact]
        public void Export_BrwWithChannelSubsetAndInversion_ReadsBackTheSame()
        {
            string source = NewPath(".brw");
            SyntheticBrw.Write(source, 4, 8, 1001, bitDepth: 12, chs: new (short, short)[] { (1, 2), (3, 5), (4, 8) }, signalInversion: -1.0);
            using var original = new BrainRawImportBRW();
            original.Open(source);
            string path = NewPath();

            NwbExport.Export(original, path, new NwbInfo(), null, CancellationToken.None);

            using var copy = NwbRecording.Open(path);
            AssertSame(original, copy);
            Assert.Equal(3, copy.RecordedChannels);
            Assert.Null(copy.GetRaw(0, 0, 0, 10));
            Assert.True(double.IsNaN(copy.GetHeatMap(0)[0, 0]));
        }

        [Fact]
        public void Export_Cancelled_LeavesNoFile()
        {
            SimulatedRecording rec = SpikeSimulator.Record(new SimulatorSettings { DurationS = 1 }, null, CancellationToken.None);
            string path = NewPath();
            using var cts = new CancellationTokenSource();
            cts.Cancel();

            Assert.ThrowsAny<OperationCanceledException>(() => NwbExport.Export(rec, path, new NwbInfo(), null, cts.Token));
            Assert.False(File.Exists(path));
        }

        [Fact]
        public void Open_OtherHdf5File_Throws()
        {
            string brw = NewPath(".brw");
            SyntheticBrw.Write(brw, 2, 2, 100);

            Assert.Throws<InvalidDataException>(() => NwbRecording.Open(brw));
        }

        [Fact]
        public void Open_ClosedRecording_ReadsNothing()
        {
            SimulatedRecording rec = SpikeSimulator.Record(new SimulatorSettings { Rows = 2, Cols = 2, DurationS = 0.1 }, null,
                CancellationToken.None);
            string path = NewPath();
            NwbExport.Export(rec, path, new NwbInfo(), null, CancellationToken.None);
            var nwb = NwbRecording.Open(path);

            nwb.Dispose();

            Assert.Null(nwb.GetRaw(0, 0, 10));
        }

        private sealed class SyncProgress(Action<int> report) : IProgress<int>
        {
            public void Report(int value) => report(value);
        }
    }
}
