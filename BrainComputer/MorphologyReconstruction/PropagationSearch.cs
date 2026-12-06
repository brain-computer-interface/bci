namespace MorphologyReconstruction
{
    /// <summary>
    /// Reconstruction by a breadth-first search on each spike: from the unit's electrode at the
    /// spike's trough, every neighbour whose signal exceeds the threshold within
    /// ±<see cref="ReconstructionSettings.StepMs"/> of the electrode it is reached from joins,
    /// at the time of its extremum, and the search goes on from it. The electrodes reached on
    /// at least <see cref="ReconstructionSettings.ReachShare"/> of the unit's spikes are the
    /// neuron: the largest is the soma, those reached later the axon, each joined to the
    /// electrode it was most often reached from.
    /// </summary>
    internal static class PropagationSearch
    {
        /// <summary>Most samples of all channels held at once.</summary>
        private const long MaxChunkValues = 64L * 1024 * 1024;

        /// <summary>What the searches of one unit found, channel by channel.</summary>
        private sealed class Tally(int channels)
        {
            public int Spikes;
            public readonly int[] Reached = new int[channels];
            public readonly List<float>?[] LatencyMs = new List<float>?[channels];
            public readonly List<float>?[] Amplitude = new List<float>?[channels];
            public readonly Dictionary<(int Ch, int From), int> From = new();
        }

        public static ReconstructionResult Reconstruct(SpikeInput input, ReconstructionSettings s, IProgress<int>? progress, CancellationToken cancel)
        {
            int channels = input.Rows * input.Cols, cols = input.Cols;
            double fs = input.SamplingRate;
            int pre = (int)Math.Round(s.BeforeMs * fs / 1000), post = (int)Math.Round(s.AfterMs * fs / 1000);
            int step = Math.Max(1, (int)Math.Round(s.StepMs * fs / 1000));

            Reconstructor.Unit[] units = Reconstructor.Units(input, s);
            if (s.AlignToTrough)
            {
                Parallel.For(0, units.Length, new ParallelOptions { CancellationToken = cancel }, u => units[u] = Reconstructor.AlignToTrough(units[u], input, fs));
            }
            bool[][] covers = units.Select(u => Enumerable.Range(0, channels).Select(ch => Reconstructor.Covered(input, s, u.Home, ch)).ToArray()).ToArray();
            int[][] neighbours = Enumerable.Range(0, channels).Select(ch =>
            {
                int r = ch / cols, c = ch % cols, k = s.NeighbourElectrodes;
                var list = new List<int>();
                for (int dr = -k; dr <= k; ++dr)
                {
                    for (int dc = -k; dc <= k; ++dc)
                    {
                        int nr = r + dr, nc = c + dc;
                        if ((dr != 0 || dc != 0) && nr >= 0 && nr < input.Rows && nc >= 0 && nc < cols) { list.Add(nr * cols + nc); }
                    }
                }
                // Nearest first: the search reaches an electrode from its nearest neighbour when it can.
                return list.OrderBy(n => Math.Max(Math.Abs(n / cols - r), Math.Abs(n % cols - c))).ToArray();
            }).ToArray();

            var triggers = units.SelectMany((u, k) => u.Averaged.Select(p => (P: p, U: k)))
                .Where(t => t.P - pre >= 0 && t.P + post < input.Samples).OrderBy(t => t.P).ToArray();
            var tallies = units.Select(_ => new Tally(channels)).ToArray();
            var sigmaSum = new double[channels];
            var sigmaCount = new int[channels];

            long chunk = Math.Max(10L * (pre + post + 1), MaxChunkValues / Math.Max(1, channels) - pre - post);
            int next = 0;
            for (long a = 0; a < input.Samples && next < triggers.Length; a += chunk)
            {
                cancel.ThrowIfCancellationRequested();
                long b = Math.Min(input.Samples, a + chunk);
                int first = next;
                while (next < triggers.Length && triggers[next].P < b) { ++next; }
                if (next == first) { continue; }
                long from = Math.Max(0, a - pre), to = Math.Min(input.Samples, b + post);
                var x = new float[]?[channels];
                var sigma = new double[channels];
                Parallel.For(0, channels, new ParallelOptions { CancellationToken = cancel }, ch =>
                {
                    double[]? d = input.Read(ch, from, (int)(to - from));
                    if (d == null) { return; }
                    x[ch] = Array.ConvertAll(d, v => (float)v);
                    sigma[ch] = NoiseOf(d);
                });
                for (int ch = 0; ch < channels; ++ch)
                {
                    if (x[ch] != null && sigma[ch] > 0) { sigmaSum[ch] += sigma[ch]; ++sigmaCount[ch]; }
                }

                Parallel.For(first, next, new ParallelOptions { CancellationToken = cancel }, i =>
                {
                    (long p, int u) = triggers[i];
                    Search(x, sigma, neighbours, covers[u], units[u].Home, (int)(p - from), (int)(p - pre - from), (int)(p + post - from),
                        step, s.ThresholdSigma, fs, tallies[u]);
                });
                progress?.Report((int)(90L * next / triggers.Length));
            }

            var noise = Enumerable.Range(0, channels).Select(ch => sigmaCount[ch] > 0 ? sigmaSum[ch] / sigmaCount[ch] : double.NaN).ToArray();
            var found = new List<NeuronMorphology>();
            int silent = 0;
            for (int u = 0; u < units.Length; ++u)
            {
                NeuronMorphology? n = Describe(units[u], tallies[u], noise, input, s, pre, fs);
                if (n == null) { ++silent; } else { found.Add(n); }
            }
            progress?.Report(95);
            List<NeuronMorphology> neurons = Reconstructor.Merge(found, units, input, s, fs);
            progress?.Report(100);
            return new ReconstructionResult
            {
                Settings = s, Rows = input.Rows, Cols = input.Cols, SamplingRate = fs,
                Morphologies = neurons.OrderByDescending(n => n.AmplitudeUv).ToList(), Units = units.Length, Silent = silent,
            };
        }

        /// <summary>Noise level of a signal: median |x| / 0.6745, from at most 20 000 of its samples.</summary>
        private static double NoiseOf(double[] d)
        {
            int stride = Math.Max(1, d.Length / 20000);
            var v = new double[(d.Length + stride - 1) / stride];
            for (int i = 0, k = 0; i < d.Length; i += stride, ++k) { v[k] = Math.Abs(d[i]); }
            Array.Sort(v);
            return v.Length == 0 ? 0 : v[v.Length / 2] / 0.6745;
        }

        /// <summary>One spike's search, from its electrode at sample <paramref name="t0"/> of the chunk; the electrodes it reaches go into the tally.</summary>
        private static void Search(float[]?[] x, double[] sigma, int[][] neighbours, bool[] covered, int home, int t0, int lo, int hi,
            int step, double threshold, double fs, Tally tally)
        {
            if (x[home] == null) { return; }
            var time = new Dictionary<int, int> { [home] = t0 };
            var parent = new Dictionary<int, int> { [home] = -1 };
            var value = new Dictionary<int, float> { [home] = x[home]![t0] };
            var queue = new Queue<int>();
            queue.Enqueue(home);
            while (queue.Count > 0)
            {
                int e = queue.Dequeue();
                int te = time[e];
                foreach (int nb in neighbours[e])
                {
                    if (time.ContainsKey(nb) || !covered[nb] || x[nb] is not { } w || !(sigma[nb] > 0)) { continue; }
                    int from = Math.Max(lo, te - step), to = Math.Min(hi, te + step);
                    int best = -1;
                    float top = 0;
                    for (int j = from; j <= to; ++j)
                    {
                        float a = Math.Abs(w[j]);
                        if (a > top) { top = a; best = j; }
                    }
                    if (best < 0 || top <= threshold * sigma[nb]) { continue; }
                    time[nb] = best;
                    parent[nb] = e;
                    value[nb] = w[best];
                    queue.Enqueue(nb);
                }
            }
            lock (tally)
            {
                ++tally.Spikes;
                foreach ((int ch, int t) in time)
                {
                    ++tally.Reached[ch];
                    (tally.LatencyMs[ch] ??= new()).Add((float)((t - t0) * 1000 / fs));
                    (tally.Amplitude[ch] ??= new()).Add(Math.Abs(value[ch]));
                    if (parent[ch] >= 0)
                    {
                        tally.From.TryGetValue((ch, parent[ch]), out int c);
                        tally.From[(ch, parent[ch])] = c + 1;
                    }
                }
            }
        }

        private static double Median(List<float> v)
        {
            float[] a = v.ToArray();
            Array.Sort(a);
            return a.Length % 2 == 1 ? a[a.Length / 2] : (a[a.Length / 2 - 1] + a[a.Length / 2]) / 2.0;
        }

        /// <summary>The neuron the searches of a unit found; null if it had no spike searched.</summary>
        private static NeuronMorphology? Describe(Reconstructor.Unit unit, Tally t, double[] noise, SpikeInput input, ReconstructionSettings s,
            int pre, double fs)
        {
            if (t.Spikes == 0) { return null; }
            int channels = t.Reached.Length, cols = input.Cols;
            var share = t.Reached.Select(r => (double)r / t.Spikes).ToArray();
            var amp = Enumerable.Repeat(double.NaN, channels).ToArray();
            var lat = Enumerable.Repeat(double.NaN, channels).ToArray();
            var kept = new bool[channels];
            for (int ch = 0; ch < channels; ++ch)
            {
                if (share[ch] < s.ReachShare || t.Amplitude[ch] == null) { continue; }
                kept[ch] = true;
                amp[ch] = Median(t.Amplitude[ch]!);
                lat[ch] = Median(t.LatencyMs[ch]!);
            }
            int soma = Enumerable.Range(0, channels).Where(ch => kept[ch]).MaxBy(ch => amp[ch]);
            int sr = soma / cols, sc = soma % cols;
            double t0 = lat[soma];
            double tolerance = Math.Max(1000 / fs, 0.05);

            var somaChannels = new List<int>();
            var axon = new List<int>();
            for (int ch = 0; ch < channels; ++ch)
            {
                if (!kept[ch]) { continue; }
                if (lat[ch] > t0 + tolerance) { axon.Add(ch); } else { somaChannels.Add(ch); }
            }
            somaChannels.Sort((a, b) => a == soma ? -1 : b == soma ? 1 : a.CompareTo(b));

            // Soma position: centre of the soma electrode and its neighbours that see the spike at its time, weighted by amplitude.
            double wsum = 0, rsum = 0, csum = 0;
            foreach (int ch in somaChannels)
            {
                int r = ch / cols, c = ch % cols;
                if (Math.Abs(r - sr) > 1 || Math.Abs(c - sc) > 1) { continue; }
                wsum += amp[ch]; rsum += amp[ch] * r; csum += amp[ch] * c;
            }
            double somaRow = rsum / wsum, somaCol = csum / wsum;

            // Axon tree in order of latency: each electrode hangs from the one it was most often
            // reached from, if that is the soma's or already in the tree; else from the nearest in it.
            axon.Sort((a, b) => lat[a].CompareTo(lat[b]));
            var somaSet = new HashSet<int>(somaChannels);
            var placed = new Dictionary<int, double>();   // channel → path
            var parents = new List<int>();
            var path = new List<double>();
            var delay = new List<double>();
            double Dist(double r1, double c1, double r2, double c2) => Math.Sqrt((r1 - r2) * (r1 - r2) + (c1 - c2) * (c1 - c2));
            foreach (int ch in axon)
            {
                double r = ch / cols, c = ch % cols;
                int parent = -1;
                int most = 0;
                foreach (((int to, int fromCh), int count) in t.From)
                {
                    if (to != ch || count <= most || !(somaSet.Contains(fromCh) || placed.ContainsKey(fromCh))) { continue; }
                    parent = fromCh;
                    most = count;
                }
                if (parent < 0)
                {
                    double best = double.MaxValue;
                    foreach (int k in placed.Keys.Append(soma))
                    {
                        double d = Dist(r, c, k / cols, k % cols);
                        if (d < best) { best = d; parent = k; }
                    }
                }
                double fromPath;
                double length;
                if (placed.TryGetValue(parent, out double pp)) { fromPath = pp; length = Dist(r, c, parent / cols, parent % cols); }
                else { parent = soma; fromPath = 0; length = Dist(r, c, somaRow, somaCol); }
                placed[ch] = fromPath + length;
                parents.Add(parent);
                path.Add(fromPath + length);
                delay.Add(lat[ch] - t0);
            }
            double velocity = Reconstructor.TreeVelocity(axon.Select(ch => (double)(ch / cols)).ToArray(), axon.Select(ch => (double)(ch % cols)).ToArray(),
                parents.Select(p => axon.IndexOf(p)).ToArray(), path.ToArray(), delay.ToArray(), axon.Select(_ => true).ToArray());

            var footprint = new Footprint(amp, lat, (double[])noise.Clone(), kept, new double[]?[channels], new double[]?[channels], pre);
            return new NeuronMorphology(unit.Home, unit.Group, unit.Peaks.Length, soma, somaRow, somaCol, amp[soma], amp[soma] / noise[soma],
                somaChannels.ToArray(), axon.ToArray(), parents.ToArray(), path.ToArray(), delay.ToArray(), velocity, Array.Empty<int>(), footprint)
            {
                AxonThresholdSigma = s.ThresholdSigma,
                Reached = share,
            };
        }
    }
}
