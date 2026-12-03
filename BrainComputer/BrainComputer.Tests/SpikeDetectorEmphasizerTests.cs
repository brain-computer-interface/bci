using ControlsUI;
using SignalFilters;
using SpikeDetectorEmphasizer;
using FakeRaw = BrainComputer.Tests.SpikeDetectorRmsTests.FakeRaw;

namespace BrainComputer.Tests
{
    public class SpikeDetectorEmphasizerTests
    {
        private const double Fs = 10000;

        /// <summary>Gaussian noise with σ = 1.</summary>
        private static double[] Noise(int n, int seed)
        {
            var rnd = new Random(seed);
            var x = new double[n];
            for (int i = 0; i < n; ++i)
            {
                double u1 = 1 - rnd.NextDouble(), u2 = rnd.NextDouble();
                x[i] = Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2);
            }
            return x;
        }

        /// <summary>Gaussian spike (σ = 1.5 samples) of the given amplitude centred at <paramref name="at"/>.</summary>
        private static void AddSpike(double[] x, int at, double amplitude)
        {
            for (int d = -8; d <= 8; ++d)
            {
                x[at + d] += amplitude * Math.Exp(-0.5 * d * d / (1.5 * 1.5));
            }
        }

        /// <summary>A DC offset and a slow 20 Hz wave (LFP) of 50 σ: the high-pass must remove them.</summary>
        private static void AddOffsetAndLfp(double[] x)
        {
            for (int i = 0; i < x.Length; ++i)
            {
                x[i] += 1000 + 50 * Math.Sin(2 * Math.PI * 20 * i / Fs);
            }
        }

        /// <summary>The detector's defaults for an emphasizer and a threshold statistic.</summary>
        private static EmphasizerSettings Settings(EmphasizerOperator op, ThresholdMethod method) =>
            EmphasizerSettings.FromUserUnits(op, method,
                SpikeDetectorEmphasizer.SpikeDetectorEmphasizer.DefaultMultiplier(op, method),
                SpikeDetectorEmphasizer.SpikeDetectorEmphasizer.DefaultThresholdMs(method),
                cutoffHz: 300, windowMs: 3, refractoryMs: 1, prePostRatio: 0.5, Fs);

        [Fact]
        public void FromUserUnits_ConvertsMsToSamples_MedianSpanIsAPowerOf5()
        {
            var s = Settings(EmphasizerOperator.ED, ThresholdMethod.Median);
            Assert.Equal(30, s.WindowSamples);
            Assert.Equal(10, s.PreSamples);
            Assert.Equal(10, s.RefractorySamples);
            Assert.Equal(25, s.ThresholdSamples); // 3.57 ms = 35.7 samples -> 25
            Assert.Equal(23, Settings(EmphasizerOperator.ED, ThresholdMethod.Mean).ThresholdSamples); // 2.29 ms

            Assert.Equal(5, EmphasizerSettings.NearestPowerOf5(3));
            Assert.Equal(25, EmphasizerSettings.NearestPowerOf5(36));
            Assert.Equal(125, EmphasizerSettings.NearestPowerOf5(65));
            Assert.Throws<ArgumentOutOfRangeException>(() => EmphasizerSettings.FromUserUnits(
                EmphasizerOperator.ED, ThresholdMethod.Mean, 10, 2, cutoffHz: 6000, 3, 1, 0.5, Fs));
        }

        [Fact]
        public void Median5_EqualsSortedMiddle()
        {
            var rnd = new Random(3);
            for (int t = 0; t < 20000; ++t)
            {
                // Small integers: many ties.
                double[] v = Enumerable.Range(0, 5).Select(_ => (double)rnd.Next(4)).ToArray();
                double expected = v.Order().ElementAt(2);
                Assert.Equal(expected, EmphasizerDetection.Median5(v[0], v[1], v[2], v[3], v[4]));
            }
            // Every order of five distinct values.
            foreach (var perm in Permutations(new double[] { 1, 2, 3, 4, 5 }))
            {
                Assert.Equal(3, EmphasizerDetection.Median5(perm[0], perm[1], perm[2], perm[3], perm[4]));
            }
        }

        private static IEnumerable<double[]> Permutations(double[] v)
        {
            if (v.Length <= 1) { yield return v; yield break; }
            for (int i = 0; i < v.Length; ++i)
            {
                double[] rest = v.Where((_, j) => j != i).ToArray();
                foreach (var p in Permutations(rest)) { yield return new[] { v[i] }.Concat(p).ToArray(); }
            }
        }

        [Fact]
        public void Emphasize_MatchesTheFormulas()
        {
            double[] x = { 1, 3, -2, 4 };
            var psi = new double[4];
            EmphasizerDetection.Emphasize(x, EmphasizerOperator.NEO, psi);
            Assert.Equal(new double[] { 0, Math.Abs(9 - 1 * -2), Math.Abs(4 - 3 * 4), 0 }, psi);
            EmphasizerDetection.Emphasize(x, EmphasizerOperator.ASO, psi);
            Assert.Equal(new double[] { 0, 3 * 2, Math.Abs(-2 * -5), 4 * 6 }, psi);
            EmphasizerDetection.Emphasize(x, EmphasizerOperator.ED, psi);
            Assert.Equal(new double[] { 0, 4, 25, 36 }, psi);
        }

        [Fact]
        public void Emphasize_Mteo_IsTheLargestNormalizedSmoothedKTeo()
        {
            double[] x = Noise(500, 21);
            AddSpike(x, 250, 15);
            int n = x.Length;
            var psi = new double[n];
            EmphasizerDetection.Emphasize(x, EmphasizerOperator.MTEO, psi);

            // Straight from the definition.
            var expected = new double[n];
            // Default sampling rate: the reference 30 kHz, k = 1, 3, 5.
            int reach = EmphasizerDetection.Reach(EmphasizerOperator.MTEO, EmphasizerDetection.MteoReferenceRate);
            Assert.Equal(15, reach);
            foreach (int k in new[] { 1, 3, 5 })
            {
                double[] w = Enumerable.Range(0, 4 * k + 1).Select(j => 0.54 - 0.46 * Math.Cos(2 * Math.PI * j / (4 * k))).ToArray();
                double Teo(int i) => x[i] * x[i] - x[i - k] * x[i + k];
                var smooth = new Dictionary<int, double>();
                for (int i = 3 * k; i < n - 3 * k; ++i) { smooth[i] = Enumerable.Range(0, w.Length).Sum(j => w[j] * Teo(i - 2 * k + j)); }
                // Noise level: median over every 8th sample.
                double[] abs = smooth.Where(p => (p.Key - 3 * k) % EmphasizerDetection.MteoLevelStride == 0)
                    .Select(p => Math.Abs(p.Value)).Order().ToArray();
                double level = abs[abs.Length / 2];
                for (int i = reach; i < n - reach; ++i) { expected[i] = Math.Max(expected[i], smooth[i] / level); }
            }
            for (int i = 0; i < n; ++i) { Assert.Equal(expected[i], psi[i], 9); }
            Assert.InRange(Array.IndexOf(psi, psi.Max()), 248, 252);
        }

        [Fact]
        public void MteoK_ScalesWithTheSamplingRate()
        {
            Assert.Equal(new[] { 1, 3, 5 }, EmphasizerDetection.MteoK(30000));
            Assert.Equal(new[] { 1, 4, 7 }, EmphasizerDetection.MteoK(40000));
            Assert.Equal(new[] { 1, 2, 4 }, EmphasizerDetection.MteoK(24500));
            Assert.Equal(new[] { 1, 2 }, EmphasizerDetection.MteoK(10000));
            Assert.Equal(new[] { 1 }, EmphasizerDetection.MteoK(7702));
            Assert.Equal(3, EmphasizerDetection.Reach(EmphasizerOperator.MTEO, 7702));
            Assert.Equal(1, EmphasizerDetection.Reach(EmphasizerOperator.NEO, 7702));
        }

        [Fact]
        public void Select_FindsTheKthSmallest()
        {
            var rnd = new Random(22);
            for (int t = 0; t < 200; ++t)
            {
                double[] v = Enumerable.Range(0, rnd.Next(1, 60)).Select(_ => (double)rnd.Next(10)).ToArray();
                int k = rnd.Next(v.Length);
                double expected = v.Order().ElementAt(k);
                Assert.Equal(expected, EmphasizerDetection.Select(v.ToArray(), k));
            }
        }

        [Fact]
        public void Detect_Mteo_IgnoresDropouts_AndFindsSpikesAtBlockBoundaries()
        {
            int b = SpikeDetectorEmphasizer.SpikeDetectorEmphasizer.BlockSamples;
            int n = 2 * b + 5000;
            double[] x = Noise(n, 23);
            AddOffsetAndLfp(x);
            for (int i = 0; i < n; ++i) { x[i] -= 1000; }
            // Right before one block boundary and right after the other.
            int[] spikes = { 3000, b - 2, b + 100, 2 * b + 1, 2 * b + 2000 };
            foreach (int s in spikes) { AddSpike(x, s, -120); }
            int[] dropouts = { 9000, 20000, b + 500 };
            foreach (int d in dropouts) { x[d] = -2048; }
            var raw = new FakeRaw(1, 1, new[] { x });

            var result = SpikeDetectorEmphasizer.SpikeDetectorEmphasizer.Detect(
                raw, Settings(EmphasizerOperator.MTEO, ThresholdMethod.Median), null, null, CancellationToken.None);
            // About 2.5 noise detections per 10 000 samples of white noise at 10 kHz (k = 1, 2).
            AssertSpikesFound(result.PeakTimes, spikes, maxFalse: 50);
            foreach (int d in dropouts) { Assert.DoesNotContain(result.PeakTimes, t => Math.Abs(t - d) <= 30); }
        }

        [Fact]
        public void LeadingPeak_TakesTheFirstPhase_NotTheLargerRebound()
        {
            // Trough −30 first, then a larger rebound +40: the trough leads.
            double[] x = { 0, -1, -10, -30, -12, 15, 40, 20, 3, 0 };
            Assert.Equal(3, EmphasizerDetection.LeadingPeak(x, 0, x.Length));
            // A small first wiggle below half the maximum does not count.
            double[] y = { 0, 5, -3, -8, 30, 50, 20, -25, -10, 0 };
            Assert.Equal(5, EmphasizerDetection.LeadingPeak(y, 0, y.Length));
            // Only the range is searched.
            Assert.Equal(6, EmphasizerDetection.LeadingPeak(x, 5, x.Length));
            // A one-sample spike after a noise dip of half its height (as at 7.7 kHz): the dip
            // leads at a half, the spike at the detection's share.
            double[] z = { 2, -10, -53, 8, 105, -18, 10, 8 };
            Assert.Equal(2, EmphasizerDetection.LeadingPeak(z, 0, z.Length));
            Assert.Equal(4, EmphasizerDetection.LeadingPeak(z, 0, z.Length, EmphasizerDetection.DetectionPhaseShare));
            Assert.Equal(3, EmphasizerDetection.LeadingPeak(x, 0, x.Length, EmphasizerDetection.DetectionPhaseShare));
        }

        [Fact]
        public void ReplaceInvalid_HoldsTheLastValidSample()
        {
            double[] x = { -2048, 5, 6, -2048, -2048, 7, 2047, 8 };
            var invalid = new bool[x.Length];
            Assert.True(RailSamples.Replace(x, -2048, 2047, invalid));
            Assert.Equal(new double[] { 5, 5, 6, 6, 6, 7, 7, 8 }, x);
            Assert.Equal(new[] { true, false, false, true, true, false, true, false }, invalid);
            Assert.False(RailSamples.Replace(new double[] { 1, 2 }, -2048, 2047, new bool[2]));
        }

        [Fact]
        public void Detect_IgnoresDropoutsAtTheAdcRail()
        {
            // Dropouts: single samples and a run at the lowest raw value (FakeRaw: −2048 µV).
            double[] x = Noise(20000, 13);
            AddOffsetAndLfp(x);
            for (int i = 0; i < x.Length; ++i) { x[i] -= 1000; } // keep the offset small: the rail stays far away
            int[] spikes = { 3000, 9000, 15000 };
            foreach (int s in spikes) { AddSpike(x, s, -120); }
            int[] single = { 5000, 5400, 12000, 17000 };
            foreach (int d in single) { x[d] = -2048; }
            for (int i = 7000; i < 7019; ++i) { x[i] = -2048; }
            var raw = new FakeRaw(1, 1, new[] { x });

            foreach (var method in new[] { ThresholdMethod.Median, ThresholdMethod.Mean })
            {
                var result = SpikeDetectorEmphasizer.SpikeDetectorEmphasizer.Detect(
                    raw, Settings(EmphasizerOperator.NEO, method), null, null, CancellationToken.None);
                AssertSpikesFound(result.PeakTimes, spikes, maxFalse: method == ThresholdMethod.Mean ? 8 : 2);
                foreach (int d in single.Append(7000).Append(7018))
                {
                    Assert.DoesNotContain(result.PeakTimes, t => Math.Abs(t - d) <= 30);
                }
            }

            // The chart shows the signal without the dropouts too.
            var detector = new SpikeDetectorEmphasizer.SpikeDetectorEmphasizer { BrainRawData = raw };
            detector.Calculate();
            double[] shown = detector.GetFiltered(raw, 0, 6900, 300)!;
            Assert.True(shown.Max(Math.Abs) < 20, $"dropout shows as {shown.Max(Math.Abs):0} µV");
        }

        [Fact]
        public void Detect_WithoutFilter_RemovesOnlyTheOffset()
        {
            double[] x = Noise(20000, 14);
            for (int i = 0; i < x.Length; ++i) { x[i] += 1000; }
            int[] spikes = { 2000, 6000, 11000, 16000 };
            foreach (int s in spikes) { AddSpike(x, s, -120); }
            var raw = new FakeRaw(1, 1, new[] { x });

            var detector = new SpikeDetectorEmphasizer.SpikeDetectorEmphasizer { BrainRawData = raw, HighPassEnabled = false };
            detector.Calculate();
            Assert.Null(detector.AppliedSettings!.Value.Filter);
            AssertSpikesFound(detector.PeakTimes, spikes, maxFalse: 2);
            // No filter: the charts show the raw signal.
            Assert.Equal("", detector.FilterName);
            Assert.Null(detector.GetFiltered(raw, 0, 1000, 100));

            // The unfiltered spike keeps its shape: one phase, no rebound.
            var y = x.ToArray();
            EmphasizerDetection.Prepare(y, null);
            Assert.Equal(0, y.Average(), 9);
            Assert.True(y.Skip(2001).Take(20).Max() < 10);
        }

        [Fact]
        public void Detect_ZeroRefractory_StillAdvances()
        {
            double[] x = Noise(5000, 12);
            AddSpike(x, 2000, -120);
            var s = Settings(EmphasizerOperator.ED, ThresholdMethod.Median) with { RefractorySamples = 0 };
            var f = new double[x.Length];
            FilterSpec.HighPass(300).Design(Fs).Apply(x, f);
            var peaks = new List<long>();
            long next = 0;
            EmphasizerDetection.Detect(f, 0, 0, x.Length, s, ref next, peaks);
            Assert.Equal(peaks.Distinct().Count(), peaks.Count);
            Assert.Contains(peaks, p => Math.Abs(p - 2000) <= 1);
        }

        [Fact]
        public void Statistic_Mean_IsTheMeanOfThePrecedingSamples()
        {
            double[] psi = Noise(200, 4).Select(Math.Abs).ToArray();
            var stat = new double[psi.Length];
            EmphasizerDetection.Statistic(psi, ThresholdMethod.Mean, 16, stat);
            for (int i = 0; i < 16; ++i) { Assert.True(double.IsNaN(stat[i])); }
            for (int i = 16; i < psi.Length; ++i)
            {
                Assert.Equal(psi.Skip(i - 16).Take(16).Average(), stat[i], 9);
            }
        }

        [Fact]
        public void Statistic_Median_IsTheMedianOfMediansOfThePrecedingSamples()
        {
            double[] psi = Noise(300, 5).Select(Math.Abs).ToArray();
            var stat = new double[psi.Length];

            EmphasizerDetection.Statistic(psi, ThresholdMethod.Median, 5, stat);
            for (int i = 5; i < psi.Length; ++i)
            {
                Assert.Equal(psi.Skip(i - 5).Take(5).Order().ElementAt(2), stat[i]);
            }

            EmphasizerDetection.Statistic(psi, ThresholdMethod.Median, 25, stat);
            for (int i = 0; i < 25; ++i) { Assert.True(double.IsNaN(stat[i])); }
            for (int i = 25; i < psi.Length; ++i)
            {
                double[] medians = psi.Skip(i - 25).Take(25).Chunk(5).Select(g => g.Order().ElementAt(2)).ToArray();
                Assert.Equal(medians.Order().ElementAt(2), stat[i]);
            }

            Assert.Throws<ArgumentException>(() => EmphasizerDetection.Statistic(psi, ThresholdMethod.Median, 16, stat));

            // Block: the median of the whole span everywhere; the window is not used.
            EmphasizerDetection.Statistic(psi, ThresholdMethod.Block, 16, stat);
            double median = psi.Order().ElementAt(psi.Length / 2);
            Assert.All(stat, v => Assert.Equal(median, v));
        }

        [Fact]
        public void HighPass_RemovesOffsetAndSlowWaves_PassesSpikeBand()
        {
            var filter = FilterSpec.HighPass(300).Design(Fs);
            double Gain(double f)
            {
                var x = Enumerable.Range(0, 20000).Select(i => 1000 + Math.Sin(2 * Math.PI * f * i / Fs)).ToArray();
                var y = new double[x.Length];
                filter.Apply(x, y);
                // Amplitude from RMS: near the Nyquist frequency the samples miss the sine's peaks.
                return Math.Sqrt(2 * y.Skip(10000).Average(v => v * v));
            }
            Assert.True(Gain(0.0001) < 1e-3, "DC offset passes");
            Assert.True(Gain(20) < 0.01, "20 Hz passes");
            Assert.InRange(Gain(300), 0.69, 0.72); // −3 dB at the cutoff
            Assert.InRange(Gain(3000), 0.98, 1.02);

            // Starting on an offset gives no transient.
            var dc = Enumerable.Repeat(1000.0, 100).ToArray();
            var outDc = new double[100];
            filter.Apply(dc, outDc);
            Assert.All(outDc, v => Assert.True(Math.Abs(v) < 1e-9));
        }

        [Theory]
        [InlineData(EmphasizerOperator.ED, ThresholdMethod.Median)]
        [InlineData(EmphasizerOperator.ED, ThresholdMethod.Mean)]
        [InlineData(EmphasizerOperator.ASO, ThresholdMethod.Median)]
        [InlineData(EmphasizerOperator.NEO, ThresholdMethod.Mean)]
        [InlineData(EmphasizerOperator.NEO, ThresholdMethod.Median)]
        [InlineData(EmphasizerOperator.MTEO, ThresholdMethod.Median)]
        [InlineData(EmphasizerOperator.MTEO, ThresholdMethod.Mean)]
        [InlineData(EmphasizerOperator.MTEO, ThresholdMethod.Block)]
        [InlineData(EmphasizerOperator.NEO, ThresholdMethod.Block)]
        [InlineData(EmphasizerOperator.ED, ThresholdMethod.Block)]
        [InlineData(EmphasizerOperator.ASO, ThresholdMethod.Block)]
        public void Detect_FindsSpikesOfBothPolarities_AtTheirPeaks(EmphasizerOperator op, ThresholdMethod method)
        {
            double[] x = Noise(20000, 1);
            int[] at = Enumerable.Range(0, 10).Select(k => 1000 + 1800 * k).ToArray();
            // A steady (block) threshold is far below a 120σ spike's filter ringing, which then
            // counts as more spikes; real spikes are a few to tens of σ.
            double amplitude = method == ThresholdMethod.Block ? 20 : 120;
            for (int k = 0; k < at.Length; ++k) { AddSpike(x, at[k], k % 2 == 0 ? -amplitude : amplitude); }
            AddOffsetAndLfp(x);

            var result = SpikeDetectorEmphasizer.SpikeDetectorEmphasizer.Detect(
                new FakeRaw(1, 1, new[] { x }), Settings(op, method), null, null, CancellationToken.None);

            // The defaults let through about 2 (mean) or 0.1 (median) noise detections per 10 000
            // samples; the MTEO about 0.5 (mean) or 1 (median); the block threshold up to about 5.
            int maxFalse = (op, method) switch
            {
                (_, ThresholdMethod.Block) => 12,
                (EmphasizerOperator.MTEO, ThresholdMethod.Mean) => 4,
                (EmphasizerOperator.MTEO, _) => 6,
                (_, ThresholdMethod.Mean) => 8,
                _ => 2,
            };
            AssertSpikesFound(result.PeakTimes, at, maxFalse);
            Assert.Equal(new[] { 0 }, result.Channels);
            Assert.All(result.Spikes, w => Assert.Equal(30, w.Length));
        }

        [Fact]
        public void Detect_AcrossBlocks_MatchesOneSpanOverTheWholeRecording()
        {
            const int n = 2 * SpikeDetectorEmphasizer.SpikeDetectorEmphasizer.BlockSamples + 5000;
            double[] x = Noise(n, 7);
            var rnd = new Random(8);
            int b = SpikeDetectorEmphasizer.SpikeDetectorEmphasizer.BlockSamples;
            // Spikes right at both block boundaries, and scattered; 10 ms apart at least, so
            // that a neighbour's filter tail does not tip a peak over to its rebound.
            var at = new SortedSet<int> { b - 1, b + 1, 2 * b - 3, 2 * b + 2 };
            while (at.Count < 60) { at.Add(rnd.Next(100, n - 100)); }
            foreach (int a in at.ToArray())
            {
                if (at.Any(o => o != a && Math.Abs(o - a) < 100)) { at.Remove(a); continue; }
                AddSpike(x, a, rnd.Next(2) == 0 ? -120 : 120);
            }
            AddOffsetAndLfp(x);

            var settings = Settings(EmphasizerOperator.ED, ThresholdMethod.Median);
            var result = SpikeDetectorEmphasizer.SpikeDetectorEmphasizer.Detect(
                new FakeRaw(1, 1, new[] { x }), settings, null, null, CancellationToken.None);

            var filtered = new double[n];
            settings.Filter!.Design(Fs).Apply(x, filtered);
            var expected = new List<long>();
            long next = 0;
            EmphasizerDetection.Detect(filtered, 0, 0, n, settings, ref next, expected);

            Assert.Equal(expected, result.PeakTimes);
            AssertSpikesFound(result.PeakTimes, at, maxFalse: 4);
        }

        /// <summary>
        /// Every planted spike is detected exactly once, within a sample of its centre (its
        /// leading phase, not the rebound the high-pass adds); at most
        /// <paramref name="maxFalse"/> detections lie away from every planted spike (noise).
        /// </summary>
        private static void AssertSpikesFound(IReadOnlyList<long> peaks, IEnumerable<int> planted, int maxFalse)
        {
            const int near = 30;
            const int tolerance = 1;
            var problems = new List<string>();
            foreach (int a in planted)
            {
                var hits = peaks.Where(t => Math.Abs(t - a) <= near).ToList();
                if (hits.Count != 1 || Math.Abs(hits[0] - a) > tolerance)
                {
                    problems.Add($"spike at {a}: detected at [{string.Join(", ", hits)}]");
                }
            }
            var noise = peaks.Where(t => planted.All(a => Math.Abs(t - a) > near)).ToList();
            if (noise.Count > maxFalse) { problems.Add($"{noise.Count} noise detections: {string.Join(", ", noise)}"); }
            Assert.True(problems.Count == 0, string.Join("; ", problems));
        }

        [Fact]
        public void Detector_ShowsTheFilteredSignal_AfterDetection()
        {
            double[] x = Noise(20000, 9);
            AddSpike(x, 5000, -120);
            AddOffsetAndLfp(x);
            var raw = new FakeRaw(1, 2, new double[]?[] { x, null });
            // Defaults: 100 Hz zero-phase; the filter's rebounds on either side of this monophasic
            // spike lie within the 1.5 ms refractory period, so they are not detected.
            var detector = new SpikeDetectorEmphasizer.SpikeDetectorEmphasizer { BrainRawData = raw };
            Assert.Equal("", detector.FilterName);

            detector.Calculate();
            Assert.Equal("high-pass 100 Hz (Butterworth, order 2, zero-phase)", detector.FilterName);
            Assert.Equal(new[] { 0 }, detector.Channels);
            AssertSpikesFound(detector.PeakTimes, new[] { 5000 }, maxFalse: 2);

            var full = new double[x.Length];
            FilterSpec.HighPass(100, phase: FilterPhase.ZeroPhase).Design(Fs).Apply(x, full);
            double[] part = detector.GetFiltered(raw, 0, 12000, 500)!;
            for (int i = 0; i < part.Length; ++i) { Assert.Equal(full[12000 + i], part[i], 6); }
            Assert.Null(detector.GetFiltered(raw, 1, 12000, 500));
            Assert.Null(detector.GetFiltered(raw, 0, 19900, 500));

            // The spike stands out of the filtered signal, the offset and the slow wave are gone.
            double[] around = detector.GetFiltered(raw, 0, 4900, 200)!;
            Assert.True(around.Min() < -60 && Math.Abs(around.Average()) < 2);

            detector.BrainRawData = raw;
            Assert.Equal("", detector.FilterName);
            Assert.Empty(detector.PeakTimes);
        }

        [Fact]
        public void FromSpikeTimes_CutsWaveforms_AndKeepsSettingsForTheSaveComment()
        {
            double[] x = Noise(5000, 10);
            var raw = new FakeRaw(1, 1, new[] { x });
            var settings = Settings(EmphasizerOperator.ED, ThresholdMethod.Median);
            var result = SpikeDetectorEmphasizer.SpikeDetectorEmphasizer.FromSpikeTimes(raw, settings,
                new[] { 0, 0, 0 }, new long[] { 3000, 5, 1000 });
            // The spike at 5 does not fit its window.
            Assert.Equal(new long[] { 1000, 3000 }, result.PeakTimes);
            Assert.Equal(raw.GetRaw(0, 990, 30), result.Spikes[0]);
        }

        [Fact]
        public void Defaults_AreMteoWithTheBlockMedian()
        {
            var detector = new SpikeDetectorEmphasizer.SpikeDetectorEmphasizer();
            Assert.Equal(EmphasizerOperator.MTEO, detector.Operator);
            Assert.Equal(ThresholdMethod.Block, detector.Method);
            Assert.Equal(12, detector.Multiplier);
            Assert.True(detector.HighPassEnabled);
            Assert.Equal(100, detector.CutoffHz);
            Assert.Equal(FilterSpec.HighPass(100, phase: FilterPhase.ZeroPhase), detector.HighPass);
            Assert.Equal(1.5, detector.RefractoryMs);
        }

        [Fact]
        public void View_HostsTheEmphasizerParameters()
        {
            // The median: its span is shown in samples (the block median has none).
            var detector = new SpikeDetectorEmphasizer.SpikeDetectorEmphasizer
            {
                BrainRawData = new FakeRaw(1, 1, new[] { Noise(20000, 11) }),
                Method = ThresholdMethod.Median,
            };
            var view = Assert.IsType<SpikeDetectionView>(detector.Control);
            using var form = new Form { Size = new Size(1200, 900) };
            view.Dock = DockStyle.Fill;
            form.Controls.Add(view);
            form.CreateControl();
            form.PerformLayout();

            var controls = SpikeDetectionViewTests.All(view).ToList();
            var parameters = Assert.Single(controls.OfType<SpikeDetectorEmphasizerControl>());
            Button calculate = controls.OfType<Button>().Single(bt => bt.Text == "Calculate");
            Rectangle c = SpikeDetectionViewTests.BoundsIn(calculate, view);
            Rectangle p = SpikeDetectionViewTests.BoundsIn(parameters, view);
            foreach (Control box in SpikeDetectionViewTests.All(parameters).Where(k => k is NumericUpDown or ComboBox))
            {
                Rectangle r = SpikeDetectionViewTests.BoundsIn(box, view);
                Assert.True(r.Bottom <= p.Bottom && r.Bottom <= c.Top, $"{box.Name} is cut off or under Calculate");
            }
            // The span shown in samples for the open recording's sampling rate.
            Assert.Contains(controls.OfType<Label>(), l => l.Text.StartsWith("Threshold over 25 samples"));
        }
    }
}
