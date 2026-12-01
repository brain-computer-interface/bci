using BrainComputer.BrainRaw;

namespace BrainComputer.Tests
{
    public sealed class BrainRawImportBRWTests : IDisposable
    {
        private const uint Rows = 4;
        private const uint Cols = 8;
        private const int Sz = (int)(Rows * Cols);
        // Not a multiple of 100: the old importer lost the tail of such recordings.
        private const uint Frames = 1001;

        private readonly string _dir = Path.Combine(Path.GetTempPath(), "bci-tests-" + Guid.NewGuid().ToString("N"));

        public BrainRawImportBRWTests()
        {
            Directory.CreateDirectory(_dir);
        }

        public void Dispose()
        {
            try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
        }

        private string NewFile(byte bitDepth = 12, int trailingSamples = 0, bool writeBitDepth = true)
        {
            string path = Path.Combine(_dir, Guid.NewGuid().ToString("N") + ".brw");
            SyntheticBrw.Write(path, Rows, Cols, Frames, bitDepth, trailingSamples, writeBitDepth);
            return path;
        }

        [Fact]
        public void Open_ReadsMetadata()
        {
            using var brw = new BrainRawImportBRW();
            brw.Open(NewFile(bitDepth: 12));

            Assert.Equal(Rows, brw.R);
            Assert.Equal(Cols, brw.C);
            Assert.Equal(Frames, brw.SamplesCnt);
            Assert.Equal(SyntheticBrw.SamplingRate, brw.SamplingRate);
            Assert.Equal(12, brw.BitsADC);
            Assert.Equal(0, brw.MinDigitValue);
            Assert.Equal(4095, brw.MaxDigitValue);
        }

        [Fact]
        public void GetRaw_Channel_ReturnsWholeRecordingIncludingTail()
        {
            using var brw = new BrainRawImportBRW();
            brw.Open(NewFile());

            for (int ch = 0; ch < Sz; ch += 5)
            {
                ushort[]? all = brw.GetRaw(ch, 0, (int)Frames);
                Assert.NotNull(all);
                for (int t = 0; t < Frames; ++t)
                {
                    Assert.Equal(SyntheticBrw.Sample(t, ch, 12), all![t]);
                }
            }

            ushort[]? tail = brw.GetRaw(Sz - 1, (int)Frames - 11, 11);
            Assert.NotNull(tail);
            Assert.Equal(SyntheticBrw.Sample(Frames - 1, Sz - 1, 12), tail![10]);
        }

        [Fact]
        public void GetRaw_RowColumn_MapsToChannel()
        {
            using var brw = new BrainRawImportBRW();
            brw.Open(NewFile());

            ushort[]? byRc = brw.GetRaw(2, 3, 100, 50);
            ushort[]? byCh = brw.GetRaw(2 * (int)Cols + 3, 100, 50);
            Assert.NotNull(byRc);
            Assert.Equal(byCh, byRc);
        }

        [Fact]
        public void GetHeatMap_ReturnsOneFrame()
        {
            using var brw = new BrainRawImportBRW();
            brw.Open(NewFile(bitDepth: 12));
            const int pos = 777;
            double coff = (SyntheticBrw.MaxVolt - SyntheticBrw.MinVolt) / 4096;

            double[,] map = brw.GetHeatMap(pos);

            Assert.Equal((int)Rows, map.GetLength(0));
            Assert.Equal((int)Cols, map.GetLength(1));
            for (int r = 0; r < Rows; ++r)
            {
                for (int c = 0; c < Cols; ++c)
                {
                    double expected = SyntheticBrw.MinVolt + SyntheticBrw.Sample(pos, r * (int)Cols + c, 12) * coff;
                    Assert.Equal(expected, map[r, c], 9);
                }
            }
        }

        [Fact]
        public void GetValue_ConvertsToAnalog()
        {
            using var brw = new BrainRawImportBRW();
            brw.Open(NewFile(bitDepth: 12));
            double coff = (SyntheticBrw.MaxVolt - SyntheticBrw.MinVolt) / 4096;

            double[]? values = brw.GetValue(5, 10, 3);

            Assert.NotNull(values);
            for (int i = 0; i < 3; ++i)
            {
                Assert.Equal(SyntheticBrw.MinVolt + SyntheticBrw.Sample(10 + i, 5, 12) * coff, values![i], 9);
            }
        }

        [Fact]
        public void Open_16BitFile_HasFiniteScale()
        {
            // The old importer computed (ushort)(1 << 16) == 0 and divided by zero.
            using var brw = new BrainRawImportBRW();
            brw.Open(NewFile(bitDepth: 16));

            Assert.Equal(16, brw.BitsADC);
            Assert.Equal(ushort.MaxValue, brw.MaxDigitValue);
            double[]? values = brw.GetValue(0, 0, 10);
            Assert.NotNull(values);
            Assert.All(values!, v => Assert.True(double.IsFinite(v)));
        }

        [Fact]
        public void Open_MissingBitDepth_DefaultsTo14()
        {
            using var brw = new BrainRawImportBRW();
            brw.Open(NewFile(writeBitDepth: false));

            Assert.Equal(14, brw.BitsADC);
        }

        [Fact]
        public void Open_PartialTrailingFrame_IsIgnored()
        {
            using var brw = new BrainRawImportBRW();
            brw.Open(NewFile(trailingSamples: 5));

            Assert.Equal(Frames, brw.SamplesCnt);
        }

        [Theory]
        [InlineData(0, -1, 10)]
        [InlineData(0, 0, 0)]
        [InlineData(0, 995, 10)]
        [InlineData(-1, 0, 10)]
        [InlineData(Sz, 0, 10)]
        public void GetRaw_OutOfRange_ReturnsNull(int ch, int pos, int cnt)
        {
            using var brw = new BrainRawImportBRW();
            brw.Open(NewFile());

            Assert.Null(brw.GetRaw(ch, pos, cnt));
        }

        [Fact]
        public void GetRaw_AfterDispose_ReturnsNull()
        {
            var brw = new BrainRawImportBRW();
            brw.Open(NewFile());
            brw.Dispose();

            Assert.Null(brw.GetRaw(0, 0, 10));
        }

        [Fact]
        public void Open_ChannelSubset_MapsChipPositionsToStream()
        {
            // Recorded: (1-based) (2,3), (4,8), (1,1) in this stream order.
            var chs = new (short, short)[] { (2, 3), (4, 8), (1, 1) };
            string path = Path.Combine(_dir, "subset.brw");
            SyntheticBrw.Write(path, Rows, Cols, Frames, chs: chs);

            using var brw = new BrainRawImportBRW();
            brw.Open(path);

            Assert.Equal(3, brw.RecordedChannels);
            Assert.Equal(Frames, brw.SamplesCnt);
            Assert.Equal(SyntheticBrw.Sample(500, 0, 12), brw.GetRaw(1, 2, 500, 1)![0]);
            Assert.Equal(SyntheticBrw.Sample(500, 1, 12), brw.GetRaw(3, 7, 500, 1)![0]);
            Assert.Equal(SyntheticBrw.Sample(Frames - 1, 2, 12), brw.GetRaw(0, 0, (int)Frames - 1, 1)![0]);
            Assert.Null(brw.GetRaw(0, 1, 0, 1));

            double[,] map = brw.GetHeatMap(0);
            Assert.Equal(3, map.Cast<double>().Count(v => !double.IsNaN(v)));
        }

        [Fact]
        public void Open_SignalInversion_InvertsValues()
        {
            string path = Path.Combine(_dir, "inverted.brw");
            SyntheticBrw.Write(path, Rows, Cols, Frames, bitDepth: 12, signalInversion: -1.0);
            using var brw = new BrainRawImportBRW();
            brw.Open(path);
            double coff = (SyntheticBrw.MaxVolt - SyntheticBrw.MinVolt) / 4096;

            double v = brw.GetValue(5, 10, 1)![0];

            Assert.Equal(-SyntheticBrw.MinVolt - SyntheticBrw.Sample(10, 5, 12) * coff, v, 9);
        }

        [Fact]
        public void Open_MissingFile_Throws()
        {
            using var brw = new BrainRawImportBRW();
            Assert.Throws<FileNotFoundException>(() => brw.Open(Path.Combine(_dir, "missing.brw")));
        }

        [Fact]
        public async Task Import_ReportsCompletion()
        {
            using var brw = new BrainRawImportBRW();
            var done = new TaskCompletionSource<int>();
            brw.OnProgress += (s, p) => { if (p == 100) done.TrySetResult(p); };
            brw.OnError += (s, e) => done.TrySetException(e);

            brw.Import(NewFile());

            Assert.Equal(100, await done.Task.WaitAsync(TimeSpan.FromSeconds(30)));
            Assert.Equal(Frames, brw.SamplesCnt);
        }

        [Fact]
        public async Task Import_MissingFile_RaisesOnError()
        {
            using var brw = new BrainRawImportBRW();
            var failed = new TaskCompletionSource<Exception>();
            brw.OnError += (s, e) => failed.TrySetResult(e);

            brw.Import(Path.Combine(_dir, "missing.brw"));

            Assert.IsType<FileNotFoundException>(await failed.Task.WaitAsync(TimeSpan.FromSeconds(30)));
        }
    }
}
