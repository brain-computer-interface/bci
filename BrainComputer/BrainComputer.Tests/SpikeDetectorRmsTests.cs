using NeuroInterfaces;
using ControlsUI;
using SignalFilters;
using SpikeDetectorRMS;

namespace BrainComputer.Tests
{
    public class SpikeDetectorRmsTests
    {
        private const double Fs = 10000;

        /// <summary>
        /// In-memory recording: raw = value + 2048, 1 µV per count; null channels are not recorded.
        /// </summary>
        internal sealed class FakeRaw : IBrainRawData
        {
            private readonly double[]?[] _channels;

            public FakeRaw(uint r, uint c, double[]?[] channels)
            {
                R = r;
                C = c;
                _channels = channels;
                SamplesCnt = (uint)channels.First(ch => ch != null)!.Length;
            }

            public uint R { get; set; }
            public uint C { get; set; }
            public double SamplingRate { get; set; } = Fs;
            public byte BitsADC { get; set; } = 12;
            public ushort MinDigitValue { get; set; }
            public ushort MaxDigitValue { get; set; } = 4095;
            public double MinAnalogValue { get; set; } = -2048;
            public double MaxAnalogValue { get; set; } = 2047;
            public uint SamplesCnt { get; set; }
            public string GUIG { get; set; } = "";

            public double[]? GetAverage(int pos, int cnt) => null;

            public double[]? GetValue(int ch, int pos, int cnt)
            {
                if (ch < 0 || ch >= _channels.Length || _channels[ch] == null) { return null; }
                if (pos < 0 || cnt <= 0 || (long)pos + cnt > SamplesCnt) { return null; }
                return _channels[ch]!.AsSpan(pos, cnt).ToArray();
            }

            public double[]? GetValue(int r, int c, int pos, int cnt) => GetValue(r * (int)C + c, pos, cnt);

            public ushort[]? GetRaw(int ch, int pos, int cnt) =>
                GetValue(ch, pos, cnt)?.Select(v => (ushort)Math.Clamp(Math.Round(v) + 2048, 0, 4095)).ToArray();

            public ushort[]? GetRaw(int r, int c, int pos, int cnt) => GetRaw(r * (int)C + c, pos, cnt);

            public double[,] GetHeatMap(int pos) => new double[R, C];
        }

        /// <summary>Gaussian noise with σ = 10 around an offset of 100.</summary>
        private static double[] Noise(int n, int seed)
        {
            var rnd = new Random(seed);
            var x = new double[n];
            for (int i = 0; i < n; ++i)
            {
                double u1 = 1 - rnd.NextDouble(), u2 = rnd.NextDouble();
                x[i] = 100 + 10 * Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2);
            }
            return x;
        }

        /// <summary>Adds a triangular spike of the given amplitude peaking at <paramref name="at"/>.</summary>
        private static void AddSpike(double[] x, int at, double amplitude)
        {
            for (int d = -3; d <= 3; ++d)
            {
                x[at + d] += amplitude * (1 - Math.Abs(d) / 4.0);
            }
        }

        private static RmsSettings Settings(double threshold = 6, int blockWindows = 100) =>
            RmsSettings.FromUserUnits(threshold, windowMs: 3, blockWindows, prePostRatio: 0.5, Fs);

        [Fact]
        public void FromUserUnits_ConvertsMsToSamples()
        {
            var s = Settings();
            Assert.Equal(30, s.WindowSamples);
            Assert.Equal(10, s.PreSamples);
            Assert.Equal(20, s.PostSamples);
            Assert.Equal(3000, s.BlockSamples);
        }

        [Fact]
        public void Rms_RemovesMean()
        {
            double rms = RmsDetection.Rms(new double[] { 9, 11, 9, 11 }, out double mean);
            Assert.Equal(10, mean, 12);
            Assert.Equal(1, rms, 12);
        }

        [Fact]
        public void Detect_FindsSpikesOfBothPolarities_AtTheirPeaks()
        {
            double[] x = Noise(20000, 1);
            int[] at = { 1000, 5000, 9050, 15000 };
            AddSpike(x, at[0], -150);
            AddSpike(x, at[1], 150);
            AddSpike(x, at[2], -150);
            AddSpike(x, at[3], -150);

            var raw = new FakeRaw(1, 1, new[] { x });
            RmsResult result = SpikeDetectorRMS.SpikeDetectorRMS.Detect(raw, Settings(), null, null, CancellationToken.None);

            Assert.Equal(at.Select(a => (long)a), result.PeakTimes);
            Assert.All(result.ChannelIdx, ch => Assert.Equal(0, ch));
            Assert.Equal(new[] { 0 }, result.Channels);
            Assert.InRange(result.ChannelRms[0], 9, 12);
        }

        [Fact]
        public void Detect_StoresLevelsOfEveryBlock()
        {
            double[] x = Noise(10000, 15);
            // Without the high-pass: the levels are those of the raw signal, offset included.
            var detector = new SpikeDetectorRMS.SpikeDetectorRMS
            {
                BrainRawData = new FakeRaw(1, 1, new[] { x }), Threshold = 6, BlockWindows = 100, HighPassEnabled = false,
            };

            detector.Calculate();

            // 3000-sample blocks: 0, 3000, 6000, 9000 (the last one is short).
            var levels = detector.GetLevels(0);
            Assert.Equal(new long[] { 0, 3000, 6000, 9000 }, levels.Select(l => l.Start));
            Assert.Equal(10000, levels[^1].End);
            Assert.All(levels, l => Assert.InRange(l.Mean, 98, 102));
            Assert.All(levels, l => Assert.InRange(l.Rms, 9, 11));
            double rms0 = RmsDetection.Rms(x.AsSpan(0, 3000), out double mean0);
            Assert.Equal(mean0, levels[0].Mean, 9);
            Assert.Equal(rms0, levels[0].Rms, 9);
            Assert.Equal(6, detector.LevelsThreshold);
            Assert.Empty(detector.GetLevels(1));
        }

        [Fact]
        public void Detect_PureNoise_FindsNothing()
        {
            var raw = new FakeRaw(1, 1, new[] { Noise(50000, 2) });
            RmsResult result = SpikeDetectorRMS.SpikeDetectorRMS.Detect(raw, Settings(), null, null, CancellationToken.None);
            Assert.Empty(result.PeakTimes);
        }

        [Fact]
        public void Detect_CutsWaveformAroundPeak()
        {
            double[] x = Noise(20000, 3);
            AddSpike(x, 7000, -300);
            var raw = new FakeRaw(1, 1, new[] { x });

            RmsResult result = SpikeDetectorRMS.SpikeDetectorRMS.Detect(raw, Settings(), null, null, CancellationToken.None);

            ushort[] wave = Assert.Single(result.Spikes);
            Assert.Equal(30, wave.Length);
            // The minimum of the waveform is at PreSamples.
            Assert.Equal(10, Array.IndexOf(wave, wave.Min()));
            Assert.Equal(raw.GetRaw(0, 7000 - 10, 30), wave);
        }

        [Fact]
        public void Detect_DeadTime_MergesCloseCrossings()
        {
            double[] x = Noise(20000, 4);
            AddSpike(x, 4000, -150);
            AddSpike(x, 4012, -200); // within one window of the first peak
            var raw = new FakeRaw(1, 1, new[] { x });

            RmsResult result = SpikeDetectorRMS.SpikeDetectorRMS.Detect(raw, Settings(), null, null, CancellationToken.None);

            // The peak search covers the post-peak part of the window, so the larger spike wins.
            Assert.Equal(new long[] { 4012 }, result.PeakTimes);
        }

        [Fact]
        public void Detect_SpikeOnBlockBoundary_IsFoundOnce()
        {
            double[] x = Noise(20000, 5);
            // Block = 3000 samples; the crossing starts in block 0 and peaks in block 1.
            AddSpike(x, 3001, -150);
            var raw = new FakeRaw(1, 1, new[] { x });

            RmsResult result = SpikeDetectorRMS.SpikeDetectorRMS.Detect(raw, Settings(), null, null, CancellationToken.None);

            Assert.Equal(new long[] { 3001 }, result.PeakTimes);
            Assert.Single(result.Spikes);
        }

        [Fact]
        public void Detect_SpikeAtRecordingEdge_IsDropped()
        {
            double[] x = Noise(20000, 6);
            AddSpike(x, 4, -150);       // fewer than PreSamples before it
            AddSpike(x, 19994, -150);   // window runs past the end
            AddSpike(x, 10000, -150);
            var raw = new FakeRaw(1, 1, new[] { x });

            RmsResult result = SpikeDetectorRMS.SpikeDetectorRMS.Detect(raw, Settings(), null, null, CancellationToken.None);

            Assert.Equal(new long[] { 10000 }, result.PeakTimes);
        }

        [Fact]
        public void Detect_SkipsUnrecordedChannels_AndGroupsByChannel()
        {
            double[] a = Noise(20000, 7), c = Noise(20000, 8);
            AddSpike(a, 6000, -150);
            AddSpike(c, 2000, -150);
            AddSpike(c, 12000, 150);
            var raw = new FakeRaw(2, 2, new[] { a, null, c, null });

            RmsResult result = SpikeDetectorRMS.SpikeDetectorRMS.Detect(raw, Settings(), null, null, CancellationToken.None);

            Assert.Equal(new[] { 0, 2 }, result.Channels);
            Assert.Equal(new[] { 0, 2, 2 }, result.ChannelIdx);
            Assert.Equal(new long[] { 6000, 2000, 12000 }, result.PeakTimes);
        }

        [Fact]
        public void Detect_OnlyRequestedChannels()
        {
            double[] a = Noise(20000, 9), b = Noise(20000, 10);
            AddSpike(a, 6000, -150);
            AddSpike(b, 7000, -150);
            var raw = new FakeRaw(1, 2, new[] { a, b });

            RmsResult result = SpikeDetectorRMS.SpikeDetectorRMS.Detect(raw, Settings(), new[] { 1 }, null, CancellationToken.None);

            Assert.Equal(new[] { 1 }, result.Channels);
            Assert.Equal(new long[] { 7000 }, result.PeakTimes);
        }

        [Fact]
        public void Detect_Cancelled_Throws()
        {
            var raw = new FakeRaw(1, 1, new[] { Noise(20000, 11) });
            using var cts = new CancellationTokenSource();
            cts.Cancel();
            Assert.Throws<OperationCanceledException>(() =>
                SpikeDetectorRMS.SpikeDetectorRMS.Detect(raw, Settings(), null, null, cts.Token));
        }

        [Fact]
        public void Detector_Calculate_FillsInterfaceAndRaisesEvent()
        {
            double[] x = Noise(20000, 12);
            AddSpike(x, 8000, -150);
            var detector = new SpikeDetectorRMS.SpikeDetectorRMS { BrainRawData = new FakeRaw(1, 1, new[] { x }), Threshold = 6 };
            int raised = 0;
            detector.OnDetectedSpikes += s => ++raised;

            detector.Calculate();

            Assert.Equal(1, raised);
            Assert.Equal(new long[] { 8000 }, detector.PeakTimes);
            Assert.Equal(30, detector.SpikeSize);
            Assert.Single(detector.Spikes);

            // A new recording clears the result.
            detector.BrainRawData = null;
            Assert.Empty(detector.PeakTimes);
            Assert.Empty(detector.Channels);
        }

        [Fact]
        public void SpikeCsv_RoundTrips_AndFromSpikeTimesCutsWaveforms()
        {
            double[] a = Noise(20000, 13), b = Noise(20000, 14);
            var raw = new FakeRaw(1, 2, new[] { a, b });

            var sw = new StringWriter();
            SpikeCsv.Write(sw, "test", cols: 2, Fs, new[] { 1, 0, 1 }, new long[] { 9000, 500, 100 });
            (int[] channels, long[] peaks) = SpikeCsv.Read(new StringReader(sw.ToString()));
            Assert.Equal(new[] { 1, 0, 1 }, channels);
            Assert.Equal(new long[] { 9000, 500, 100 }, peaks);
            Assert.Contains("1,0,1,9000,0.9", sw.ToString());

            RmsResult result = SpikeDetectorRMS.SpikeDetectorRMS.FromSpikeTimes(raw, Settings(), channels, peaks);
            Assert.Equal(new[] { 0, 1 }, result.Channels);
            Assert.Equal(new[] { 0, 1, 1 }, result.ChannelIdx);
            Assert.Equal(new long[] { 500, 100, 9000 }, result.PeakTimes);
            Assert.Equal(raw.GetRaw(1, 9000 - 10, 30), result.Spikes[2]);
        }

        [Fact]
        public void SpikeCsv_BadLine_Throws()
        {
            Assert.Throws<FormatException>(() => SpikeCsv.Read(new StringReader(SpikeCsv.Header + "\n1,2,x\n")));
        }

        [Fact]
        public void HighPass_RemovesOffsetAndSlowWave_KeepsSpikes()
        {
            // Noise σ 10 on an offset of 100, plus a 5 Hz wave of 200 µV that alone would
            // raise the block RMS far above a 6·RMS threshold for 150 µV spikes.
            double[] x = Noise(40000, 21);
            for (int i = 0; i < x.Length; ++i) { x[i] += 200 * Math.Sin(2 * Math.PI * 5 * i / Fs); }
            int[] at = { 5000, 12000, 21000, 33000 };
            foreach (int a in at) { AddSpike(x, a, -150); }
            var raw = new FakeRaw(1, 1, new[] { x });

            var filtered = SpikeDetectorRMS.SpikeDetectorRMS.Detect(raw, Settings() with { Filter = FilterSpec.HighPass(300), SamplingRate = Fs }, null, null, CancellationToken.None);
            var unfiltered = SpikeDetectorRMS.SpikeDetectorRMS.Detect(raw, Settings(), null, null, CancellationToken.None);

            // The filter shifts the phase of so sharp a spike: its peak moves by a few samples.
            Assert.Equal(at.Length, filtered.PeakTimes.Length);
            Assert.All(at.Zip(filtered.PeakTimes), p => Assert.InRange(p.Second - p.First, -5, 5));
            Assert.All(filtered.Levels[0], l => Assert.InRange(l.Mean, -2, 2));
            Assert.InRange(filtered.ChannelRms[0], 5, 11);
            Assert.True(unfiltered.PeakTimes.Length < at.Length, "without the filter the slow wave hides spikes");
        }

        [Fact]
        public void HighPass_IsTheDefault_AndShownAsTheChartsFilter()
        {
            var detector = new SpikeDetectorRMS.SpikeDetectorRMS { BrainRawData = new FakeRaw(1, 1, new[] { Noise(20000, 22) }) };
            Assert.True(detector.HighPassEnabled);
            Assert.Equal(100, detector.CurrentSettings(detector.BrainRawData!).Filter!.LowHz);
            Assert.Equal("", detector.FilterName);

            detector.Calculate();

            Assert.Equal("high-pass 100 Hz (Butterworth, order 2, zero-phase)", detector.FilterName);
            double[]? f = detector.GetFiltered(detector.BrainRawData!, 0, 1000, 500);
            Assert.NotNull(f);
            Assert.InRange(f!.Average(), -3, 3);

            detector.HighPassEnabled = false;
            detector.Calculate();
            Assert.Equal("", detector.FilterName);
            Assert.Null(detector.GetFiltered(detector.BrainRawData!, 0, 1000, 500));
        }

        [Fact]
        public void FromUserUnits_RejectsCutoffAboveNyquist()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => RmsSettings.FromUserUnits(5, 3, 100, 0.5, Fs, cutoffHz: Fs / 2));
        }
    }
}
