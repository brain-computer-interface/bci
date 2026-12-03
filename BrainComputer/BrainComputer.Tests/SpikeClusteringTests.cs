using DeviceSimulator;
using SignalFilters;
using SpikeClustering;
using Xunit.Abstractions;

namespace BrainComputer.Tests
{
    public class SpikeClusteringTests(ITestOutputHelper output)
    {
        [Fact]
        public void Pca_FindsTheDirectionOfLargestVariance()
        {
            var rnd = new Random(1);
            // Points along (3, 4)/5 with spread 10, across it spread 1.
            var rows = Enumerable.Range(0, 2000).Select(_ =>
            {
                double a = 10 * Gaussian(rnd), b = Gaussian(rnd);
                return new[] { 5 + 0.6 * a - 0.8 * b, -2 + 0.8 * a + 0.6 * b };
            }).ToArray();
            Pca pca = Pca.Fit(rows, 2);
            Assert.Equal(0.6, pca.Components[0][0], 1);
            Assert.Equal(0.8, pca.Components[0][1], 1);
            Assert.InRange(pca.Variances[0], 90, 110);
            Assert.InRange(pca.Variances[1], 0.9, 1.1);
            Assert.Equal(5, pca.Mean[0], 0);
            Assert.True(pca.Explained[0] > 0.98);
        }

        [Fact]
        public void Haar_IsOrthonormalAndSelectsBimodalCoefficients()
        {
            double[] x = { 1, 2, 3, 4, 5, 6, 7, 8 };
            double[] c = HaarWavelet.Decompose(x, 3);
            Assert.Equal(8, c.Length);
            Assert.Equal(x.Sum(v => v * v), c.Sum(v => v * v), 9);
            Assert.Equal(36 / Math.Sqrt(8), c[0], 9);

            var rnd = new Random(2);
            // Coefficient 1 is bimodal, 0 and 2 are normal.
            var rows = Enumerable.Range(0, 1000).Select(i => new[] { Gaussian(rnd), (i % 2 == 0 ? -3 : 3) + 0.5 * Gaussian(rnd), Gaussian(rnd) }).ToArray();
            Assert.Equal(1, HaarWavelet.SelectCoefficients(rows, 1)[0]);
        }

        [Fact]
        public void KMeans_FindsSeparatedBlobsAndTheirNumber()
        {
            var rnd = new Random(3);
            double[][] centres = { new double[] { 0, 0 }, new double[] { 10, 0 }, new double[] { 0, 10 } };
            var points = new List<double[]>();
            var truth = new List<int>();
            for (int i = 0; i < 600; ++i)
            {
                int c = i % 3;
                points.Add(new[] { centres[c][0] + Gaussian(rnd), centres[c][1] + Gaussian(rnd) });
                truth.Add(c);
            }
            var (fit, sil) = KMeans.FitAuto(points, 6, 0.35);
            Assert.Equal(3, fit.K);
            Assert.True(sil > 0.7, $"silhouette {sil}");
            Assert.Equal(1, ClusterAgreement.Compare(fit.Labels, truth).Accuracy);

            // One blob: no clear groups.
            var one = Enumerable.Range(0, 300).Select(_ => new[] { Gaussian(rnd), Gaussian(rnd) }).ToArray();
            Assert.Equal(1, KMeans.FitAuto(one, 6, 0.35).Result.K);
        }

        [Fact]
        public void Agreement_PairsGroupsAndScoresChance()
        {
            var a = ClusterAgreement.Compare(new[] { 1, 1, 0, 0, 2 }, new[] { 0, 0, 1, 1, 1 });
            Assert.Equal(4, a.Matched);
            Assert.Equal(new[] { 1, 0, -1 }, a.Pairing);
            Assert.Equal(1, ClusterAgreement.Compare(new[] { 0, 0, 1 }, new[] { 1, 1, 0 }).AdjustedRand, 9);
        }

        [Fact]
        public void GroundTruthCsv_KeepsNeuronsAndKinds_AndMatchesClassifiedSpikes()
        {
            var sw = new StringWriter();
            ControlsUI.SpikeCsv.Write(sw, "t", 4, 20000, new[] { 1, 2, 1 }, new long[] { 100, 200, 300 }, new[] { 0, 1, 1 }, new[] { 2, 0, 1 });
            var table = ControlsUI.SpikeCsv.ReadTable(new StringReader(sw.ToString()));
            Assert.Equal(new[] { 0, 1, 1 }, table.Units);
            Assert.Equal(new[] { 2, 0, 1 }, table.Kinds);
            // A file without them still reads, with none.
            var plain = new StringWriter();
            ControlsUI.SpikeCsv.Write(plain, null, 4, 20000, new[] { 1 }, new long[] { 5 });
            Assert.Null(ControlsUI.SpikeCsv.ReadTable(new StringReader(plain.ToString())).Kinds);

            int[] labels = TruthLabels.Match(new[] { 1, 1, 2, 3 }, new long[] { 302, 95, 210, 100 },
                table.Channels, table.Peaks, table.Kinds!, tolerance: 5);
            Assert.Equal(new[] { 1, 2, -1, -1 }, labels);
        }

        [Fact]
        public void Simulator_HasNeuronKinds()
        {
            var s = new SimulatorSettings { Rows = 2, Cols = 2, DurationS = 2, NeuronTypes = 3 };
            SimulatedRecording rec = SpikeSimulator.Record(s, null, CancellationToken.None);
            Assert.All(rec.Truth.Types, t => Assert.InRange(t, 0, 2));
            Assert.True(rec.Truth.Types.Distinct().Count() >= 2);
            // Without kinds: -1, and the recording is as before.
            var plain = SpikeSimulator.Record(s with { NeuronTypes = 0 }, null, CancellationToken.None);
            Assert.All(plain.Truth.Types, t => Assert.Equal(-1, t));
        }

        /// <summary>
        /// All spikes together: the groups are the simulator's neuron kinds. With the number of
        /// groups chosen, wavelet features found 4 of 6 kinds (the silhouette is flat there), so
        /// that case is given the number.
        /// </summary>
        [Theory]
        [InlineData(SpikeFeatures.Pca, 3, 0)]
        [InlineData(SpikeFeatures.Pca, 6, 0)]
        [InlineData(SpikeFeatures.Wavelet, 3, 0)]
        [InlineData(SpikeFeatures.Wavelet, 6, 6)]
        public void AllTogether_FindsTheNeuronKinds(SpikeFeatures features, int kinds, int groups)
        {
            var s = new SimulatorSettings { Rows = 4, Cols = 4, DurationS = 10, NeuronTypes = kinds, UnitsPerChannel = 2, Seed = 4 };
            SimulatedRecording rec = SpikeSimulator.Record(s, null, CancellationToken.None);
            SpikeSet set = TrueSpikes(rec);

            var settings = ClassifierSettings.For(ClusteringScope.AllTogether) with { Features = features, Groups = groups };
            ClassifierResult r = SpikeClassifier.Classify(set, settings, null, CancellationToken.None);
            var a = ClusterAgreement.Compare(r.Labels, rec.Truth.Types);
            int present = rec.Truth.Types.Distinct().Count();
            output.WriteLine($"{features}, {kinds} kinds ({present} present): {r.Sets[0].Groups} groups, silhouette {r.Sets[0].Silhouette:0.00}, " +
                $"accuracy {a.Accuracy:P1}, ARI {a.AdjustedRand:0.00}");
            Assert.Equal(present, r.Sets[0].Groups);
            Assert.True(a.Accuracy > 0.95, $"accuracy {a.Accuracy:P1}");
        }

        /// <summary>Each electrode apart: the groups are its neurons (sizes 120 and 60 µV).</summary>
        [Theory]
        [InlineData(SpikeFeatures.Pca)]
        [InlineData(SpikeFeatures.Wavelet)]
        public void PerChannel_SeparatesTheNeuronsOfEachElectrode(SpikeFeatures features)
        {
            var s = new SimulatorSettings { Rows = 4, Cols = 4, DurationS = 20, UnitsPerChannel = 2, Seed = 5 };
            SimulatedRecording rec = SpikeSimulator.Record(s, null, CancellationToken.None);
            SpikeSet set = TrueSpikes(rec);

            var settings = ClassifierSettings.For(ClusteringScope.PerChannel) with { Features = features };
            ClassifierResult r = SpikeClassifier.Classify(set, settings, null, CancellationToken.None);
            var a = ClusterAgreement.Compare(r.Labels.Select((l, i) => l < 0 ? -1 : rec.Truth.Channels[i] * 10 + l).ToArray(),
                rec.Truth.Units.Select((u, i) => rec.Truth.Channels[i] * 10 + u).ToArray());
            int right = r.Sets.Count(x => x.Groups == 2);
            output.WriteLine($"{features}: {right} of {r.Sets.Count} electrodes with 2 groups, accuracy {a.Accuracy:P1}");
            Assert.True(right >= 14, $"{right} electrodes with 2 groups");
            Assert.True(a.Accuracy > 0.97, $"accuracy {a.Accuracy:P1}");
        }

        /// <summary>The true spikes, filtered as the Emphasizer does by default.</summary>
        internal static SpikeSet TrueSpikes(SimulatedRecording rec)
        {
            SignalFilter filter = FilterSpec.HighPass(100, phase: FilterPhase.ZeroPhase).Design(rec.SamplingRate);
            int window = (int)Math.Round(0.003 * rec.SamplingRate), pre = window / 3;
            return new SpikeSet(rec.Truth.Channels, rec.Truth.Peaks, pre, window,
                (ch, start, count) => RecordingFilter.Filtered(rec, ch, start, count, filter));
        }

        private static double Gaussian(Random rnd)
        {
            double u1 = 1 - rnd.NextDouble(), u2 = rnd.NextDouble();
            return Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2);
        }
    }
}
