using BrainComputer.BrainRaw;

namespace BrainComputer.Tests
{
    public sealed class Brw1FormatTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "bci-brw1-" + Guid.NewGuid().ToString("N"));

        public Brw1FormatTests()
        {
            Directory.CreateDirectory(_dir);
        }

        public void Dispose()
        {
            try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
        }

        private static (ushort, ushort)[] FullChip(int rows, int cols) =>
            Enumerable.Range(0, rows * cols).Select(i => ((ushort)(i / cols + 1), (ushort)(i % cols + 1))).ToArray();

        [Theory]
        [InlineData(false)] // layout of the hippocampal culture demo file
        [InlineData(true)]  // layout of the slice demo file (extra bytes before the sampling rate)
        public void Open_SyntheticFile_ReadsHeaderAndSamples(bool extraSysChannel)
        {
            string path = Path.Combine(_dir, "full.brw");
            SyntheticBrw1.Write(path, 16, 16, FullChip(16, 16), frames: 500, extraSysChannel: extraSysChannel);

            using var brw = new BrainRawImportBRW();
            brw.Open(path);

            Assert.Equal("BRW 1.x", brw.Format);
            Assert.Equal(16u, brw.R);
            Assert.Equal(16u, brw.C);
            Assert.Equal(256, brw.RecordedChannels);
            Assert.Equal(500u, brw.SamplesCnt); // trailer is not counted
            Assert.Equal(7022, brw.SamplingRate);
            Assert.Equal(12, brw.BitsADC);

            Assert.Equal(SyntheticBrw1.Sample(0, 0), brw.GetRaw(0, 0, 0, 1)![0]);
            Assert.Equal(SyntheticBrw1.Sample(499, 255), brw.GetRaw(15, 15, 499, 1)![0]);
            ushort[]? series = brw.GetRaw(3, 7, 100, 50);
            Assert.Equal(Enumerable.Range(100, 50).Select(t => SyntheticBrw1.Sample(t, 3 * 16 + 7)), series!);

            // µV = MVOffset + raw·ADCCountsToMV, with SignalInversion = -1
            double coff = -(SyntheticBrw1.MaxVolt - SyntheticBrw1.MinVolt) / 4096;
            Assert.Equal(4125.0 + SyntheticBrw1.Sample(10, 5) * coff, brw.GetValue(0, 5, 10, 1)![0], 9);

            double[,] map = brw.GetHeatMap(42);
            Assert.Equal(4125.0 + SyntheticBrw1.Sample(42, 2 * 16 + 9) * coff, map[2, 9], 9);
        }

        [Fact]
        public void Open_ChannelSubset_MapsPositions()
        {
            var chs = new (ushort, ushort)[] { (5, 6), (1, 1), (16, 16) };
            string path = Path.Combine(_dir, "subset.brw");
            SyntheticBrw1.Write(path, 16, 16, chs, frames: 300);

            using var brw = new BrainRawImportBRW();
            brw.Open(path);

            Assert.Equal(3, brw.RecordedChannels);
            Assert.Equal(300u, brw.SamplesCnt);
            Assert.Equal(SyntheticBrw1.Sample(7, 0), brw.GetRaw(4, 5, 7, 1)![0]);
            Assert.Equal(SyntheticBrw1.Sample(7, 2), brw.GetRaw(15, 15, 7, 1)![0]);
            Assert.Null(brw.GetRaw(2, 2, 0, 1));
            Assert.True(double.IsNaN(brw.GetHeatMap(0)[2, 2]));
        }

        [Fact]
        public void Open_ThenHdf5_SwitchesFormats()
        {
            string brw1 = Path.Combine(_dir, "a.brw");
            SyntheticBrw1.Write(brw1, 8, 8, FullChip(8, 8), frames: 10);
            string brw3 = Path.Combine(_dir, "b.brw");
            SyntheticBrw.Write(brw3, 4, 8, 20);

            using var brw = new BrainRawImportBRW();
            brw.Open(brw1);
            Assert.Equal("BRW 1.x", brw.Format);
            brw.Open(brw3);
            Assert.Equal("BRW 3.x", brw.Format);
            Assert.Equal(20u, brw.SamplesCnt);
        }

        /// <summary>
        /// 3Brain demo recordings (2011/2013) from the archived 3brain.com download page.
        /// They are too large for the repository: the test runs only if they are found in
        /// BCI_DEMO_DATA (default D:\Data\3Brain), otherwise it returns without checks.
        /// Expected values were read independently with numpy.
        /// </summary>
        [Theory]
        [InlineData("DataSet_05_Slice_3sec.brw", 7022, 21066u, 2049, 2053, 2048)]
        [InlineData("DataSet_01_HippoDissociated_32DIV_5Sec.brw", 7702, 38510u, 2065, 2070, 2081)]
        public void Open_DemoRecording(string file, double samplingRate, uint frames,
            int raw0At2_2, int raw1000At55_32, int rawLastAt64_64)
        {
            string dir = Environment.GetEnvironmentVariable("BCI_DEMO_DATA") ?? @"D:\Data\3Brain";
            string path = Path.Combine(dir, file);
            if (!File.Exists(path)) { return; }

            using var brw = new BrainRawImportBRW();
            brw.Open(path);

            Assert.Equal("BRW 1.x", brw.Format);
            Assert.Equal(64u, brw.R);
            Assert.Equal(64u, brw.C);
            Assert.Equal(4096, brw.RecordedChannels);
            Assert.Equal(samplingRate, brw.SamplingRate);
            Assert.Equal(frames, brw.SamplesCnt);
            Assert.Equal((ushort)raw0At2_2, brw.GetRaw(1, 1, 0, 1)![0]);
            Assert.Equal((ushort)raw1000At55_32, brw.GetRaw(54, 31, 1000, 1)![0]);
            Assert.Equal((ushort)rawLastAt64_64, brw.GetRaw(63, 63, (int)frames - 1, 1)![0]);
        }
    }
}
