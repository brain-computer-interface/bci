using BrainComputer.BrainRaw;

namespace BrainComputer.Tests
{
    /// <summary>
    /// Tests against public 3Brain files (see TestData/README.md).
    /// Expected raw values were read independently with h5py.
    /// </summary>
    public sealed class RealBrwFilesTests
    {
        private static string TestFile(string name) =>
            Path.Combine(AppContext.BaseDirectory, "TestData", name);

        [Fact]
        public void Brw3_BrainWave4_ChannelSubset()
        {
            using var brw = new BrainRawImportBRW();
            brw.Open(TestFile("biocam_hw3.0_fw1.6.brw"));

            Assert.Equal("BRW 3.x", brw.Format);
            Assert.Equal(64u, brw.R);
            Assert.Equal(64u, brw.C);
            Assert.Equal(36, brw.RecordedChannels);
            Assert.Equal(19754u, brw.SamplesCnt); // = NRecFrames
            Assert.Equal(19753.774423337854, brw.SamplingRate, 6);
            Assert.Equal(12, brw.BitsADC);

            // Chs are 1-based (20..25, 20..25) -> 0-based rows/cols 19..24.
            Assert.Equal((ushort)2043, brw.GetRaw(19, 19, 0, 1)![0]);
            Assert.Equal((ushort)2047, brw.GetRaw(24, 24, 0, 1)![0]);
            Assert.Equal((ushort)2068, brw.GetRaw(20, 20, 1000, 1)![0]);
            Assert.Equal((ushort)2047, brw.GetRaw(24, 24, 19753, 1)![0]);

            // µV = SignalInversion·MinVolt + raw·SignalInversion·(MaxVolt−MinVolt)/2^BitDepth
            Assert.Equal(-4125.0 + 2043 * 8250.0 / 4096, brw.GetValue(19, 19, 0, 1)![0], 9);

            Assert.False(brw.IsRecorded(0, 0));
            Assert.Null(brw.GetRaw(0, 0, 0, 10));
            double[,] map = brw.GetHeatMap(0);
            Assert.True(double.IsNaN(map[0, 0]));
            Assert.False(double.IsNaN(map[19, 19]));
        }

        [Theory]
        [InlineData("version_100.brw")] // Raw as T×W matrix
        [InlineData("version_101.brw")] // Raw as N×1 array
        public void Brw3_RawShapes_ReadIdentically(string file)
        {
            using var brw = new BrainRawImportBRW();
            brw.Open(TestFile(file));

            Assert.Equal(64, brw.RecordedChannels);
            Assert.Equal(1000u, brw.SamplesCnt);

            // value = sample * 64 + channel; channels are an 8x8 block at rows/cols 1..8 (1-based).
            for (int r = 0; r < 8; ++r)
            {
                for (int c = 0; c < 8; ++c)
                {
                    int s = r * 8 + c;
                    ushort[]? raw = brw.GetRaw(r, c, 10, 5);
                    Assert.NotNull(raw);
                    Assert.Equal(Enumerable.Range(10, 5).Select(t => (ushort)(t * 64 + s)), raw!);
                }
            }

            double[,] map = brw.GetHeatMap(999);
            double coff = 8250.0 / 4096;
            Assert.Equal(-4125.0 + (999 * 64 + 63) * coff, map[7, 7], 9);
            Assert.True(double.IsNaN(map[8, 8]));
        }

        [Fact]
        public void Brw4_BrainWave5_UncompressedRaw()
        {
            using var brw = new BrainRawImportBRW();
            brw.Open(TestFile("biocam_hw3.0_fw1.7.0.12_raw.brw"));

            // This file has no root attributes: values come from the ExperimentSettings JSON.
            Assert.Equal("BRW 4.x", brw.Format);
            Assert.Equal(64u, brw.R);
            Assert.Equal(64u, brw.C);
            Assert.Equal(100, brw.RecordedChannels);
            Assert.Equal(5000u, brw.SamplesCnt);
            Assert.Equal(19753.775390625, brw.SamplingRate, 6);
            Assert.Equal(12, brw.BitsADC);
            Assert.Equal(4095, brw.MaxDigitValue);

            // StoredChIdxs 0..99 are 0-based linear indexes on the 64x64 well.
            Assert.Equal((ushort)2048, brw.GetRaw(0, 0, 0, 1)![0]);
            Assert.Equal((ushort)2047, brw.GetRaw(1, 35, 0, 1)![0]);
            Assert.Equal((ushort)2045, brw.GetRaw(1, 0, 2500, 1)![0]);
            Assert.Equal((ushort)2046, brw.GetRaw(1, 35, 4999, 1)![0]);

            // µV = MinAnalog + raw·(MaxAnalog−MinAnalog)/(MaxDigital−MinDigital)
            Assert.Equal(-8000.0 + 2048 * 16000.0 / 4095, brw.GetValue(0, 0, 0, 1)![0], 9);

            Assert.Null(brw.GetRaw(1, 36, 0, 1));
        }

        [Fact]
        public void Brw4_CompressedRaw_IsReportedAsNotSupported()
        {
            using var brw = new BrainRawImportBRW();
            var ex = Assert.Throws<NotSupportedException>(() => brw.Open(TestFile("BioCAM_BrainWave5_HW_3.0_FW_1.7.brw")));
            Assert.Contains("EventsBasedSparseRaw", ex.Message);
        }
    }
}
