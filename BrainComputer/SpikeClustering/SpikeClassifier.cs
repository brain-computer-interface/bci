using NeuroInterfaces;

namespace SpikeClustering
{
    /// <summary>Features spikes are grouped by.</summary>
    public enum SpikeFeatures
    {
        /// <summary>Principal components of the waveforms.</summary>
        Pca,

        /// <summary>Haar wavelet coefficients least like a normal distribution (Wave_clus).</summary>
        Wavelet,
    }

    /// <summary>Which spikes are grouped together.</summary>
    public enum ClusteringScope
    {
        /// <summary>
        /// Every spike of every electrode in one pool: groups are kinds of waveform (narrow,
        /// broad, triphasic…), wherever they were recorded.
        /// </summary>
        AllTogether,

        /// <summary>The spikes of each electrode apart: groups are the neurons that electrode sees.</summary>
        PerChannel,
    }

    /// <summary>Classification parameters.</summary>
    public sealed record ClassifierSettings
    {
        /// <summary>Features.</summary>
        public SpikeFeatures Features { get; init; } = SpikeFeatures.Pca;

        /// <summary>Principal components used.</summary>
        public int Components { get; init; } = 3;

        /// <summary>Levels of the Haar decomposition.</summary>
        public int WaveletLevels { get; init; } = 4;

        /// <summary>Wavelet coefficients used.</summary>
        public int Coefficients { get; init; } = 10;

        /// <summary>Which spikes are grouped together.</summary>
        public ClusteringScope Scope { get; init; } = ClusteringScope.AllTogether;

        /// <summary>
        /// Each waveform divided by its largest |value|: groups by shape, not by size (which
        /// mostly tells how far the neuron is from the electrode). Off when separating the
        /// neurons of one electrode, where size is what tells them apart best.
        /// </summary>
        public bool Normalize { get; init; } = true;

        /// <summary>Most groups when their number is chosen.</summary>
        public int MaxGroups { get; init; } = 6;

        /// <summary>Number of groups; 0 chooses it (2..<see cref="MaxGroups"/> by silhouette, or 1).</summary>
        public int Groups { get; init; }

        /// <summary>Mean silhouette below which a set is left as one group.</summary>
        public double MinSilhouette { get; init; } = 0.35;

        /// <summary>Sets of fewer spikes are left as one group.</summary>
        public int MinSpikes { get; init; } = 10;

        /// <summary>Random seed of k-means.</summary>
        public int Seed { get; init; } = 1;

        /// <summary>Most groups there can be.</summary>
        public const int MaxGroupsLimit = 10;

        /// <summary>Default settings for a scope.</summary>
        public static ClassifierSettings For(ClusteringScope scope) => new()
        {
            Scope = scope,
            Normalize = scope == ClusteringScope.AllTogether,
            MaxGroups = scope == ClusteringScope.AllTogether ? 6 : 4,
        };

        /// <summary>Throw if a setting is out of range.</summary>
        public void Validate()
        {
            if (Components < 1) { throw new ArgumentOutOfRangeException(nameof(Components), "At least one principal component."); }
            if (WaveletLevels < 1) { throw new ArgumentOutOfRangeException(nameof(WaveletLevels)); }
            if (Coefficients < 1) { throw new ArgumentOutOfRangeException(nameof(Coefficients), "At least one wavelet coefficient."); }
            if (MaxGroups is < 1 or > MaxGroupsLimit) { throw new ArgumentOutOfRangeException(nameof(MaxGroups), $"Groups must be 1..{MaxGroupsLimit}."); }
            if (Groups < 0 || Groups > MaxGroupsLimit) { throw new ArgumentOutOfRangeException(nameof(Groups), $"Groups must be 0 (choose) or 1..{MaxGroupsLimit}."); }
        }

        /// <summary>E.g. "PCA 3, all electrodes together, normalized, groups chosen up to 6".</summary>
        public override string ToString()
        {
            string features = Features == SpikeFeatures.Pca ? $"PCA {Components} components" : $"Haar wavelet {WaveletLevels} levels, {Coefficients} coefficients";
            string scope = Scope == ClusteringScope.AllTogether ? "all electrodes together" : "each electrode apart";
            string groups = Groups > 0 ? $"{Groups} groups" : $"groups chosen up to {MaxGroups} (silhouette ≥ {MinSilhouette:0.##})";
            return $"{features}, {scope}, {(Normalize ? "normalized" : "not normalized")}, k-means, {groups}";
        }
    }

    /// <summary>Spikes to classify.</summary>
    /// <param name="Channels">channel of each spike</param>
    /// <param name="Peaks">peak sample of each spike</param>
    /// <param name="PreSamples">samples of the window before the peak</param>
    /// <param name="WindowSamples">window length</param>
    /// <param name="Read">samples of a channel (channel, start, count), filtered as the detector saw them; null where unavailable</param>
    public sealed record SpikeSet(int[] Channels, long[] Peaks, int PreSamples, int WindowSamples, Func<int, long, int, double[]?> Read);

    /// <summary>One clustering: all spikes together, or those of one electrode.</summary>
    /// <param name="Channel">electrode; -1 for all together</param>
    /// <param name="Spikes">indexes of the spikes in the <see cref="SpikeSet"/></param>
    /// <param name="Labels">group of each of them</param>
    /// <param name="Groups">number of groups</param>
    /// <param name="Silhouette">mean silhouette of the grouping; NaN for one group</param>
    /// <param name="Points">feature coordinates of each spike (the first two are plotted)</param>
    /// <param name="MeanWaveforms">mean waveform of each group</param>
    /// <param name="FeatureNames">name of each feature</param>
    public sealed record ClusterSet(int Channel, int[] Spikes, int[] Labels, int Groups, double Silhouette,
        double[][] Points, double[][] MeanWaveforms, string[] FeatureNames);

    /// <summary>Result of a classification.</summary>
    public sealed class ClassifierResult : ISpikesClustered
    {
        /// <summary>Settings.</summary>
        public required ClassifierSettings Settings { get; init; }

        /// <summary>Group of each spike of the set; -1 where its waveform could not be read.</summary>
        public required int[] Labels { get; init; }

        /// <summary>The clusterings: one, or one per electrode.</summary>
        public required IReadOnlyList<ClusterSet> Sets { get; init; }

        /// <summary>Most groups of any set.</summary>
        public int MaxGroups => Sets.Count == 0 ? 0 : Sets.Max(s => s.Groups);

        /// <inheritdoc />
        public byte[] SpikesGroup
        {
            get => Labels.Select(l => l < 0 ? byte.MaxValue : (byte)l).ToArray();
            set => throw new NotSupportedException();
        }

        /// <inheritdoc />
        public string[] SpikesGroupsNames
        {
            get => Enumerable.Range(1, MaxGroups).Select(g => Settings.Scope == ClusteringScope.AllTogether ? $"Group {g}" : $"Unit {g}").ToArray();
            set => throw new NotSupportedException();
        }

        /// <inheritdoc />
        public string AlgorithmInfo
        {
            get => Settings.ToString();
            set => throw new NotSupportedException();
        }
    }

    /// <summary>
    /// Classifies spikes by the shape of their waveforms: features (principal components or
    /// Haar wavelet coefficients), then k-means.
    /// </summary>
    public static class SpikeClassifier
    {
        /// <summary>Classify.</summary>
        public static ClassifierResult Classify(SpikeSet spikes, ClassifierSettings settings, IProgress<int>? progress, CancellationToken cancel)
        {
            settings.Validate();
            int n = spikes.Peaks.Length;
            double[]?[] waves = Waveforms(spikes, settings.Normalize, cancel);
            progress?.Report(30);

            var labels = Enumerable.Repeat(-1, n).ToArray();
            IEnumerable<(int Channel, int[] Idx)> sets = settings.Scope == ClusteringScope.AllTogether
                ? new[] { (-1, Enumerable.Range(0, n).Where(i => waves[i] != null).ToArray()) }
                : Enumerable.Range(0, n).Where(i => waves[i] != null).GroupBy(i => spikes.Channels[i])
                    .OrderBy(g => g.Key).Select(g => (g.Key, g.ToArray()));
            var list = sets.Where(s => s.Idx.Length > 0).ToArray();
            var results = new ClusterSet[list.Length];
            int done = 0;
            Parallel.For(0, list.Length, new ParallelOptions { CancellationToken = cancel }, j =>
            {
                results[j] = ClusterOne(list[j].Channel, list[j].Idx, waves, settings);
                int d = Interlocked.Increment(ref done);
                progress?.Report(30 + 70 * d / list.Length);
            });
            foreach (ClusterSet set in results)
            {
                for (int i = 0; i < set.Spikes.Length; ++i) { labels[set.Spikes[i]] = set.Labels[i]; }
            }
            progress?.Report(100);
            return new ClassifierResult { Settings = settings, Labels = labels, Sets = results };
        }

        /// <summary>
        /// Waveform of each spike, its median removed (the electrode's offset, when the
        /// detector did not filter), divided by its largest |value| if normalized; null where
        /// the window is not in the recording.
        /// </summary>
        public static double[]?[] Waveforms(SpikeSet spikes, bool normalize, CancellationToken cancel)
        {
            int n = spikes.Peaks.Length;
            var waves = new double[]?[n];
            Parallel.For(0, n, new ParallelOptions { CancellationToken = cancel }, i =>
            {
                double[]? w = spikes.Read(spikes.Channels[i], spikes.Peaks[i] - spikes.PreSamples, spikes.WindowSamples);
                if (w == null || w.Length != spikes.WindowSamples) { return; }
                double median = w.Order().ElementAt(w.Length / 2);
                double big = 0;
                for (int j = 0; j < w.Length; ++j) { w[j] -= median; big = Math.Max(big, Math.Abs(w[j])); }
                if (normalize && big > 0) { for (int j = 0; j < w.Length; ++j) { w[j] /= big; } }
                waves[i] = w;
            });
            return waves;
        }

        private static ClusterSet ClusterOne(int channel, int[] idx, double[]?[] waves, ClassifierSettings s)
        {
            double[][] rows = idx.Select(i => waves[i]!).ToArray();
            (double[][] points, string[] names) = Features(rows, s);

            int[] labels;
            int k;
            double silhouette = double.NaN;
            if (rows.Length < s.MinSpikes || s.Groups == 1 || (s.Groups == 0 && s.MaxGroups == 1))
            {
                labels = new int[rows.Length];
                k = 1;
            }
            else if (s.Groups > 0)
            {
                KMeansResult fit = KMeans.Fit(points, s.Groups, s.Seed);
                labels = fit.Labels;
                k = fit.K;
                silhouette = KMeans.Silhouette(points, labels, k);
            }
            else
            {
                (KMeansResult fit, double sil) = KMeans.FitAuto(points, s.MaxGroups, s.MinSilhouette, s.Seed);
                labels = fit.Labels;
                k = fit.K;
                silhouette = k > 1 ? sil : double.NaN;
            }

            int len = rows[0].Length;
            var means = new double[k][];
            var counts = new int[k];
            for (int c = 0; c < k; ++c) { means[c] = new double[len]; }
            for (int i = 0; i < rows.Length; ++i)
            {
                ++counts[labels[i]];
                for (int j = 0; j < len; ++j) { means[labels[i]][j] += rows[i][j]; }
            }
            for (int c = 0; c < k; ++c) { for (int j = 0; j < len; ++j) { means[c][j] /= Math.Max(1, counts[c]); } }
            return new ClusterSet(channel, idx, labels, k, silhouette, points, means, names);
        }

        /// <summary>Feature coordinates of each waveform, and the features' names.</summary>
        public static (double[][] Points, string[] Names) Features(double[][] rows, ClassifierSettings s)
        {
            if (s.Features == SpikeFeatures.Pca)
            {
                Pca pca = Pca.Fit(rows, s.Components);
                return (rows.Select(pca.Project).ToArray(),
                    pca.Explained.Select((e, i) => $"PC{i + 1} ({e:P0})").ToArray());
            }
            double[][] coeffs = rows.Select(r => HaarWavelet.Decompose(r, s.WaveletLevels)).ToArray();
            int[] chosen = HaarWavelet.SelectCoefficients(coeffs, s.Coefficients);
            double[][] points = coeffs.Select(c => chosen.Select(j => c[j]).ToArray()).ToArray();
            // Normalized waveforms: each coefficient in units of its own spread, since the largest
            // would otherwise decide every distance (on the simulator 3 of 6 kinds were found
            // without this, 6 with it). Not normalized: the coefficients' size is the spike's
            // size, which separates the neurons of one electrode best; scaled, the noisy
            // coefficients weighed as much and 4 of 16 electrodes were split.
            for (int j = 0; s.Normalize && j < chosen.Length; ++j)
            {
                double mean = points.Average(p => p[j]);
                double sd = Math.Sqrt(points.Sum(p => (p[j] - mean) * (p[j] - mean)) / Math.Max(1, points.Length - 1));
                foreach (double[] p in points) { p[j] = sd > 0 ? (p[j] - mean) / sd : 0; }
            }
            return (points, chosen.Select(j => $"Wavelet c{j}").ToArray());
        }
    }
}
