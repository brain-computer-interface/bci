using BrainComputer.BrainRaw;
using DeviceSimulator;
using NeuroInterfaces;

namespace BrainComputer.Tests
{
    public sealed class BrainRawExportBRWTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "bci-tests-" + Guid.NewGuid().ToString("N"));

        public BrainRawExportBRWTests()
        {
            Directory.CreateDirectory(_dir);
        }

        public void Dispose()
        {
            try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
        }

        private string NewPath() => Path.Combine(_dir, Guid.NewGuid().ToString("N") + ".brw");

        /// <summary>The file reads as the recording: grid, rate, ADC, raw samples and values.</summary>
        private static void AssertSame(IBrainRawData expected, BrainRawImportBRW actual)
        {
            Assert.Equal("BRW 3.x", actual.Format);
            Assert.Equal(expected.R, actual.R);
            Assert.Equal(expected.C, actual.C);
            Assert.Equal(expected.SamplesCnt, actual.SamplesCnt);
            Assert.Equal(expected.SamplingRate, actual.SamplingRate);
            Assert.Equal(expected.BitsADC, actual.BitsADC);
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

            BrainRawExportBRW.Export(rec, path, new SyncProgress(reported.Add), CancellationToken.None);

            using var brw = new BrainRawImportBRW();
            brw.Open(path);
            AssertSame(rec, brw);
            Assert.Equal(100, reported[^1]);
        }

        [Fact]
        public void Export_LargerThanOneBlock_ReadsBackTheSame()
        {
            // 4 channels × 300 000 frames: more than one write of 2^20 samples.
            var s = new SimulatorSettings { Rows = 2, Cols = 2, DurationS = 15, SamplingRate = 20000, UnitsPerChannel = 1 };
            SimulatedRecording rec = SpikeSimulator.Record(s, null, CancellationToken.None);
            string path = NewPath();

            BrainRawExportBRW.Export(rec, path, null, CancellationToken.None);

            using var brw = new BrainRawImportBRW();
            brw.Open(path);
            AssertSame(rec, brw);
        }

        [Fact]
        public void Export_BrwWithChannelSubsetAndInversion_ReadsBackTheSame()
        {
            string source = NewPath();
            SyntheticBrw.Write(source, 4, 8, 1001, bitDepth: 12, chs: new (short, short)[] { (1, 2), (3, 5), (4, 8) }, signalInversion: -1.0);
            using var original = new BrainRawImportBRW();
            original.Open(source);
            string path = NewPath();

            BrainRawExportBRW.Export(original, path, null, CancellationToken.None);

            using var copy = new BrainRawImportBRW();
            copy.Open(path);
            AssertSame(original, copy);
            Assert.Equal(3, copy.RecordedChannels);
            Assert.True(copy.IsRecorded(2, 4));
            Assert.False(copy.IsRecorded(0, 0));
        }

        [Fact]
        public void Export_Cancelled_LeavesNoFile()
        {
            SimulatedRecording rec = SpikeSimulator.Record(new SimulatorSettings { DurationS = 1 }, null, CancellationToken.None);
            string path = NewPath();
            using var cts = new CancellationTokenSource();
            cts.Cancel();

            Assert.ThrowsAny<OperationCanceledException>(() => BrainRawExportBRW.Export(rec, path, null, cts.Token));
            Assert.False(File.Exists(path));
        }

        [Fact]
        public void Export_IntoAnOpenSource_FailsAndKeepsIt()
        {
            string source = NewPath();
            SyntheticBrw.Write(source, 2, 2, 100);
            using var brw = new BrainRawImportBRW();
            brw.Open(source);

            Assert.ThrowsAny<Exception>(() => BrainRawExportBRW.Export(brw, source, null, CancellationToken.None));
            Assert.True(File.Exists(source));
            Assert.NotNull(brw.GetRaw(0, 0, 100));
        }

        [Fact]
        public void Export_EmptyRecording_Throws()
        {
            using var brw = new BrainRawImportBRW();
            Assert.Throws<InvalidDataException>(() => BrainRawExportBRW.Export(brw, NewPath(), null, CancellationToken.None));
        }

        private sealed class SyncProgress(Action<int> report) : IProgress<int>
        {
            public void Report(int value) => report(value);
        }
    }
}
