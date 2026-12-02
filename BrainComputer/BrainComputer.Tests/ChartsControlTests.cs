using ControlsUI;

namespace BrainComputer.Tests
{
    public class ChartsControlTests
    {
        [Fact]
        public void SetData_BeforeDetection_DoesNotThrow()
        {
            // Every cell of the spike rate map is NaN before detection.
            var raw = new SpikeDetectorRmsTests.FakeRaw(2, 2, new double[]?[] { new double[100], null, null, null });
            using var charts = new ChartsControl();
            charts.SetData(raw, null);
            charts.SelectChannels(new[] { 0 });
        }

        [Fact]
        public void SetData_AfterDetection_DrawsAllCharts()
        {
            // Two recorded electrodes out of four: the rate map is partly NaN.
            var rnd = new Random(1);
            double[] a = Enumerable.Range(0, 20000).Select(_ => rnd.NextDouble() * 20).ToArray();
            double[] b = Enumerable.Range(0, 20000).Select(_ => rnd.NextDouble() * 20).ToArray();
            a[5000] = -500;
            var detector = new SpikeDetectorRMS.SpikeDetectorRMS
            {
                BrainRawData = new SpikeDetectorRmsTests.FakeRaw(2, 2, new double[]?[] { a, null, b, null }),
            };
            detector.Calculate();
            Assert.Contains(5000L, detector.PeakTimes);

            using var charts = new ChartsControl();
            charts.SetData(detector.BrainRawData, detector);
            charts.SelectChannels(new[] { 0, 2 });
            charts.Position = 4000;
            charts.RenderPositionDependent();

            foreach (var mode in Enum.GetValues<ChartsControl.HotmapMode>())
            {
                charts.Mode = mode;
                charts.Position = 19999;
                charts.RenderPositionDependent();
            }

            // Latency map for a burst, and with none selected.
            charts.Mode = ChartsControl.HotmapMode.Latency;
            charts.SetBurst((4900, 5100));
            charts.SetBurst(null);
        }

        [Theory]
        // ch = r·C + c on a 64×64 chip: first column cyan, middle magenta-ish, last yellow.
        [InlineData(0, 0, 217, 217, 255)]        // r 0,  c 0:  cyan, opaque
        [InlineData(63, 217, 217, 0, 255)]       // r 0,  c 63: yellow, opaque
        [InlineData(63 * 64, 0, 217, 217, 128)]  // r 63, c 0:  cyan, 50 % transparent
        public void ChannelColor_HueByColumn_OpacityByRow(int ch, byte r, byte g, byte b, byte a)
        {
            var color = ChartsControl.ChannelColor(ch, 64, 64);
            Assert.Equal((r, g, b, a), (color.Red, color.Green, color.Blue, color.Alpha));
        }

        [Fact]
        public void ChannelColor_MiddleColumnIsMagenta_AndOpacityNeverBelowHalf()
        {
            // Column 31.5 of 0..63 would be exactly magenta (300°); 32 is just past it.
            var color = ChartsControl.ChannelColor(32, 64, 64);
            Assert.True(color.Red > 200 && color.Blue > 150 && color.Green < 20, $"{color}");
            for (int row = 0; row < 64; ++row)
            {
                Assert.InRange(ChartsControl.ChannelOpacity(row, 64), 0.5, 1);
            }
        }

        [Fact]
        public void VoltageMode_AllElectrodesUnrecorded_DoesNotThrow()
        {
            var raw = new AllNaNRaw();
            using var charts = new ChartsControl();
            charts.Mode = ChartsControl.HotmapMode.Voltage;
            charts.SetData(raw, null);
            charts.RenderPositionDependent();
        }

        /// <summary>A recording whose voltage map has no finite value.</summary>
        private sealed class AllNaNRaw : NeuroInterfaces.IBrainRawData
        {
            public uint R { get; set; } = 2;
            public uint C { get; set; } = 2;
            public double SamplingRate { get; set; } = 1000;
            public byte BitsADC { get; set; }
            public ushort MinDigitValue { get; set; }
            public ushort MaxDigitValue { get; set; }
            public double MinAnalogValue { get; set; }
            public double MaxAnalogValue { get; set; }
            public uint SamplesCnt { get; set; } = 100;
            public string GUIG { get; set; } = "";
            public double[]? GetAverage(int pos, int cnt) => null;
            public ushort[]? GetRaw(int r, int c, int pos, int cnt) => null;
            public ushort[]? GetRaw(int ch, int pos, int cnt) => null;
            public double[]? GetValue(int r, int c, int pos, int cnt) => null;
            public double[]? GetValue(int ch, int pos, int cnt) => null;
            public double[,] GetHeatMap(int pos) => new double[2, 2] { { double.NaN, double.NaN }, { double.NaN, double.NaN } };
        }
    }
}
