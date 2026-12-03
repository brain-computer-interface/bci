using ControlsUI;
using SignalFilters;
using SpikeDetectorEmphasizer;
using SpikeDetectorFIR;
using FakeRaw = BrainComputer.Tests.SpikeDetectorRmsTests.FakeRaw;

namespace BrainComputer.Tests
{
    public class SpikeDetectorFIRTests
    {
        private const double Fs = 10000;

        /// <summary>Gaussian noise with σ = 1, lightly low-passed (correlated like real noise), plus an offset.</summary>
        private static double[] Noise(int n, int seed)
        {
            var rnd = new Random(seed);
            var x = new double[n];
            double prev = 0;
            for (int i = 0; i < n; ++i)
            {
                double u1 = 1 - rnd.NextDouble(), u2 = rnd.NextDouble();
                double g = Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2);
                prev = 0.5 * prev + g;
                x[i] = prev;
            }
            for (int i = 0; i < n; ++i) { x[i] = 500 + x[i] / Math.Sqrt(1 / 0.75); }
            return x;
        }

        /// <summary>Biphasic spike: a sharp trough at <paramref name="at"/> and a slower, smaller rebound.</summary>
        private static double Shape(int d) => -Math.Exp(-0.5 * d * d / (1.2 * 1.2)) + 0.35 * Math.Exp(-0.5 * (d - 5) * (d - 5) / (2.5 * 2.5));

        private static void AddSpike(double[] x, int at, double amplitude)
        {
            for (int d = -8; d <= 15; ++d) { x[at + d] += amplitude * Shape(d); }
        }

        /// <summary>Spike times at least <paramref name="gap"/> samples apart, away from the ends.</summary>
        private static int[] SpikeTimes(int n, int count, int gap, int seed)
        {
            var rnd = new Random(seed);
            var at = new SortedSet<int>();
            while (at.Count < count)
            {
                int a = rnd.Next(200, n - 200);
                if (at.All(o => Math.Abs(o - a) >= gap)) { at.Add(a); }
            }
            return at.ToArray();
        }

        private static FirSettings Settings(double trainingS = 10, double fixedThreshold = 0) =>
            FirSettings.FromUserUnits(SpikeDetectorFIR.SpikeDetectorFIR.DefaultTemplateMs, trainingS,
                SpikeDetectorFIR.SpikeDetectorFIR.DefaultRefinements, SpikeDetectorFIR.SpikeDetectorFIR.DefaultMteoMultiplier,
                SpikeDetectorFIR.SpikeDetectorFIR.DefaultMinSnr,
                fixedThreshold, cutoffHz: 300, windowMs: 3, refractoryMs: 1, prePostRatio: 0.5, Fs);

        [Fact]
        public void FromUserUnits_ConvertsToSamples()
        {
            var s = Settings();
            Assert.Equal(15, s.TemplateSamples);
            Assert.Equal(100000, s.TrainingSamples);
            Assert.Equal(30, s.WindowSamples);
            Assert.Equal(10, s.PreSamples);
            Assert.Equal(10, s.RefractorySamples);
            Assert.Equal(15, s.SpikePeriodSamples);
            Assert.True(s.AutoThreshold);
            Assert.False(Settings(fixedThreshold: 0.4).AutoThreshold);
            Assert.Throws<ArgumentOutOfRangeException>(() => FirSettings.FromUserUnits(0.1, 10, 2, 8, 0.65, 0, 300, 3, 1, 0.5, Fs));
            Assert.Throws<ArgumentOutOfRangeException>(() => FirSettings.FromUserUnits(1.5, 10, 2, 8, 0.65, 0, 6000, 3, 1, 0.5, Fs));
        }

        [Fact]
        public void SolveToeplitz_SolvesTheSystem()
        {
            double[] r = { 2, 0.9, 0.3, -0.1, 0.05 };
            double[] b = { 1, -2, 0.5, 3, 0 };
            double[] z = FirDetection.SolveToeplitz(r, b);
            for (int i = 0; i < b.Length; ++i)
            {
                double s = 0;
                for (int j = 0; j < b.Length; ++j) { s += r[Math.Abs(i - j)] * z[j]; }
                Assert.Equal(b[i], s, 6);
            }
        }

        [Fact]
        public void Apply_IsTheCrossCorrelation()
        {
            double[] x = Noise(1000, 1);
            double[] f = Enumerable.Range(0, 13).Select(i => Math.Sin(i)).ToArray();
            var y = new double[x.Length];
            FirDetection.Apply(x, f, y);
            for (int t = 0; t <= x.Length - f.Length; ++t)
            {
                double s = 0;
                for (int j = 0; j < f.Length; ++j) { s += f[j] * x[t + j]; }
                Assert.Equal(s, y[t], 9);
            }
            Assert.All(y[(x.Length - f.Length + 1)..], v => Assert.Equal(0, v));
        }

        [Fact]
        public void NormalCdf_IsTheStandardNormalDistribution()
        {
            Assert.Equal(0.5, FirDetection.NormalCdf(0), 7);
            Assert.Equal(0.975002, FirDetection.NormalCdf(1.96), 5);
            Assert.Equal(0.024998, FirDetection.NormalCdf(-1.96), 5);
            Assert.Equal(0.841345, FirDetection.NormalCdf(1), 5);
        }

        [Fact]
        public void OptimalThreshold_TradesMissesAgainstCountedFalsePeaks()
        {
            var rnd = new Random(1);
            double Gauss() => Math.Sqrt(-2 * Math.Log(1 - rnd.NextDouble())) * Math.Cos(2 * Math.PI * rnd.NextDouble());
            const double sigma = 0.2;
            // Noise peaks on both sides alike; 200 spikes respond 1 ± σ.
            double[] noise = Enumerable.Range(0, 3000).Select(_ => Math.Abs(sigma * Gauss())).ToArray();
            double[] spikes = Enumerable.Range(0, 200).Select(_ => 1 + sigma * Gauss()).ToArray();
            double[] negative = Enumerable.Range(0, 3000).Select(_ => Math.Abs(sigma * Gauss())).Order().ToArray();
            double[] positive = noise.Concat(spikes).Order().ToArray();

            double eps = FirDetection.OptimalThreshold(positive, negative, sigma);
            int Errors(double e) => spikes.Count(v => v <= e) + noise.Count(v => v > e);
            int best = Enumerable.Range(20, 76).Min(k => Errors(k / 100.0));
            Assert.True(Errors(eps) <= best + 4, $"ε {eps}: {Errors(eps)} errors, best {best}");
            Assert.InRange(eps, 0.5, 0.8);

            // No spikes: the threshold goes as high as allowed, and nothing stands above the noise.
            Assert.Equal(0.95, FirDetection.OptimalThreshold(negative, negative, sigma));
            Assert.Equal(3, FirDetection.CountAbove(new[] { 0.1, 0.2, 0.2, 0.3, 0.4, 0.5 }, 0.2));
            Assert.Equal(0, FirDetection.CountAbove(Array.Empty<double>(), 0.2));
        }

        [Fact]
        public void Train_LearnsTheSpikeShape_AndAFilterThatRespondsOneToIt()
        {
            double[] x = Noise(100000, 2);
            foreach (int a in SpikeTimes(x.Length, 150, 60, 3)) { AddSpike(x, a, 8); }
            var settings = Settings();
            var f = new double[x.Length];
            settings.Filter!.Design(Fs).Apply(x, f);

            FirModel model = FirDetection.Train(f, default, settings);

            Assert.True(model.Usable, model.Reason);
            Assert.Equal(15, model.Template.Length);
            Assert.Equal(1, FirDetection.Dot(model.Template, model.Filter), 9);
            // The trough (largest |ξ|) lies at 0.4 of the template, and the template follows the planted shape.
            Assert.InRange(model.PeakIndex, 5, 7);
            Assert.True(model.Template[model.PeakIndex] < -4, $"trough {model.Template[model.PeakIndex]}");
            // The planted shape as the high-pass passes it, aligned at its trough.
            var lone = new double[400];
            AddSpike(lone, 200, 1);
            settings.Filter!.Design(Fs).Apply(lone, lone);
            int trough = Array.IndexOf(lone, lone.Min());
            double[] truth = Enumerable.Range(0, 15).Select(j => lone[trough - model.PeakIndex + j]).ToArray();
            Assert.True(Correlation(model.Template, truth) > 0.97, $"correlation {Correlation(model.Template, truth)}");
            Assert.InRange(model.TrainingSpikes, 140, 160);
            Assert.InRange(model.Threshold, 0.3, 0.95);
            Assert.True(model.Snr > 1, $"SNR {model.Snr}");
        }

        private static double Correlation(double[] a, double[] b)
        {
            double ma = a.Average(), mb = b.Average(), sab = 0, saa = 0, sbb = 0;
            for (int i = 0; i < a.Length; ++i) { sab += (a[i] - ma) * (b[i] - mb); saa += (a[i] - ma) * (a[i] - ma); sbb += (b[i] - mb) * (b[i] - mb); }
            return sab / Math.Sqrt(saa * sbb);
        }

        [Fact]
        public void Train_NoiseOnly_GivesNoUsableFilter()
        {
            double[] x = Noise(100000, 4);
            var settings = Settings();
            var f = new double[x.Length];
            settings.Filter!.Design(Fs).Apply(x, f);
            FirModel model = FirDetection.Train(f, default, settings);
            Assert.False(model.Usable, $"SNR {model.Snr}");
        }

        [Fact]
        public void Detect_FindsSpikesAtTheirTrough_AcrossBlocks_AndSkipsNoiseChannels()
        {
            int n = 2 * SpikeDetectorFIR.SpikeDetectorFIR.BlockSamples + 7000;
            double[] x = Noise(n, 5);
            int b = SpikeDetectorFIR.SpikeDetectorFIR.BlockSamples;
            var at = SpikeTimes(n, 200, 60, 6).Where(a => Math.Abs(a - b) > 60 && Math.Abs(a - 2 * b) > 60).ToList();
            // Spikes right at both block boundaries.
            at.AddRange(new[] { b - 1, b + 2, 2 * b - 2, 2 * b + 1 });
            at.Sort();
            foreach (int a in at) { AddSpike(x, a, 7); }
            var raw = new FakeRaw(1, 3, new double[]?[] { x, Noise(n, 7), null });

            FirResult result = SpikeDetectorFIR.SpikeDetectorFIR.Detect(raw, Settings(), null, null, CancellationToken.None);

            Assert.Equal(new[] { 0, 1 }, result.Channels);
            Assert.True(result.Models[0].Usable, result.Models[0].Reason);
            Assert.False(result.Models[1].Usable);
            Assert.All(result.ChannelIdx, ch => Assert.Equal(0, ch));
            Assert.All(result.Spikes, w => Assert.Equal(30, w.Length));
            AssertSpikesFound(result.PeakTimes, at, maxMissed: 2, maxFalse: 4);

            // The same spikes as one span over the whole channel with the learned filter.
            FirModel model = result.Models[0];
            var f = new double[n];
            FilterSpec.HighPass(300).Design(Fs).Apply(x, f);
            var y = new double[n];
            FirDetection.Apply(f, model.Filter, y);
            var starts = new List<long>();
            long next = 0;
            FirDetection.DetectStarts(y, n - model.Filter.Length + 1, FirDetection.InvalidPrefix(default, n), 0, 0, n,
                model.Threshold, model.Filter.Length, Settings().RefractorySamples, ref next, starts);
            Assert.Equal(starts.Select(t => t + model.PeakIndex), result.PeakTimes);
        }

        [Fact]
        public void Detect_IgnoresDropoutsAtTheAdcRail()
        {
            int n = 60000;
            double[] x = Noise(n, 8);
            int[] at = SpikeTimes(n, 120, 80, 9);
            foreach (int a in at) { AddSpike(x, a, 7); }
            // Runs of the raw-0 value (-2048 µV in FakeRaw) away from the spikes.
            var drops = new List<int>();
            for (int s = 1000; s < n - 1000; s += 4000)
            {
                if (at.Any(a => Math.Abs(a - s) < 80)) { continue; }
                for (int i = s; i < s + 20; ++i) { x[i] = -2048; }
                drops.Add(s);
            }
            var raw = new FakeRaw(1, 1, new[] { x });

            FirResult result = SpikeDetectorFIR.SpikeDetectorFIR.Detect(raw, Settings(), null, null, CancellationToken.None);

            Assert.True(result.Models[0].Usable, result.Models[0].Reason);
            Assert.DoesNotContain(result.PeakTimes, p => drops.Any(d => p > d - 40 && p < d + 60));
            AssertSpikesFound(result.PeakTimes, at.Where(a => drops.All(d => Math.Abs(a - d) > 60)), maxMissed: 2, maxFalse: 3);
        }

        /// <summary>
        /// At most <paramref name="maxMissed"/> planted spikes are not detected exactly once
        /// within a sample of their trough; at most <paramref name="maxFalse"/> detections lie
        /// away from every planted spike.
        /// </summary>
        private static void AssertSpikesFound(IReadOnlyList<long> peaks, IEnumerable<int> planted, int maxMissed, int maxFalse)
        {
            const int near = 20;
            var problems = new List<string>();
            foreach (int a in planted)
            {
                var hits = peaks.Where(t => Math.Abs(t - a) <= near).ToList();
                if (hits.Count != 1 || Math.Abs(hits[0] - a) > 1) { problems.Add($"{a}: [{string.Join(", ", hits)}]"); }
            }
            var noise = peaks.Where(t => planted.All(a => Math.Abs(t - a) > near)).ToList();
            Assert.True(problems.Count <= maxMissed, $"{problems.Count} missed or misplaced: {string.Join("; ", problems)}");
            Assert.True(noise.Count <= maxFalse, $"{noise.Count} noise detections: {string.Join(", ", noise)}");
        }

        [Fact]
        public void Detector_ShowsTheFilteredSignal_AndLoadsSpikeTimes()
        {
            double[] x = Noise(30000, 10);
            foreach (int a in SpikeTimes(x.Length, 60, 80, 11)) { AddSpike(x, a, 8); }
            var raw = new FakeRaw(1, 1, new[] { x });
            var detector = new SpikeDetectorFIR.SpikeDetectorFIR { BrainRawData = raw };
            Assert.Equal("", detector.FilterName);

            detector.Calculate();
            Assert.Equal("high-pass 300 Hz (Butterworth, order 2)", detector.FilterName);
            Assert.NotEmpty(detector.PeakTimes);
            Assert.NotNull(detector.GetFiltered(raw, 0, 1000, 500));

            FirResult loaded = SpikeDetectorFIR.SpikeDetectorFIR.FromSpikeTimes(raw, detector.AppliedSettings!.Value,
                new[] { 0, 0, 0 }, new long[] { 3000, 5, 1000 });
            Assert.Equal(new long[] { 1000, 3000 }, loaded.PeakTimes);
            Assert.Equal(raw.GetRaw(0, 990, 30), loaded.Spikes[0]);

            detector.BrainRawData = raw;
            Assert.Equal("", detector.FilterName);
            Assert.Empty(detector.PeakTimes);
            Assert.Empty(detector.Models);
        }

        [Fact]
        public void View_HostsTheFirParameters()
        {
            var detector = new SpikeDetectorFIR.SpikeDetectorFIR
            {
                BrainRawData = new FakeRaw(1, 1, new[] { Noise(20000, 12) }),
            };
            var view = Assert.IsType<SpikeDetectionView>(detector.Control);
            using var form = new Form { Size = new Size(1200, 900) };
            view.Dock = DockStyle.Fill;
            form.Controls.Add(view);
            form.CreateControl();
            form.PerformLayout();

            var controls = SpikeDetectionViewTests.All(view).ToList();
            var parameters = Assert.Single(controls.OfType<SpikeDetectorFIRControl>());
            Button calculate = controls.OfType<Button>().Single(bt => bt.Text == "Calculate");
            Rectangle c = SpikeDetectionViewTests.BoundsIn(calculate, view);
            Rectangle p = SpikeDetectionViewTests.BoundsIn(parameters, view);
            foreach (Control box in SpikeDetectionViewTests.All(parameters).Where(k => k is NumericUpDown or CheckBox))
            {
                Rectangle r = SpikeDetectionViewTests.BoundsIn(box, view);
                Assert.True(r.Bottom <= p.Bottom && r.Bottom <= c.Top, $"{box.Name} is cut off or under Calculate");
            }
            Assert.Contains(controls.OfType<Label>(), l => l.Text.StartsWith("Template 15 samples"));
        }
    }
}
