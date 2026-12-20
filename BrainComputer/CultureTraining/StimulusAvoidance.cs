using System.Globalization;
using DeviceSimulator;

namespace CultureTraining
{
    /// <summary>
    /// The stimulus-avoidance task (after Shahaf and Marom 2001, Sinapayen et al. 2017), as its
    /// simplest: one input electrode is pulsed every <see cref="PeriodMs"/> until a pulse is
    /// followed, within that period, by a spike on an "up" electrode; then it is left alone for
    /// <see cref="PauseMs"/>. A culture that learns comes to answer up, sooner and more often.
    /// </summary>
    public sealed record AvoidanceTask
    {
        /// <summary>The electrode pulsed.</summary>
        public required int Input { get; init; }

        /// <summary>Electrodes whose spike after a pulse ends the stimulation for a while.</summary>
        public required int[] Up { get; init; }

        /// <summary>Electrodes whose spikes are only counted, as the control of <see cref="Up"/>.</summary>
        public required int[] Down { get; init; }

        /// <summary>A pulse every this many ms, and the window its response is read in.</summary>
        public int PeriodMs { get; init; } = 10;

        /// <summary>After an up response, no pulse for this long, ms, from the window's end.</summary>
        public int PauseMs { get; init; } = 1000;

        /// <summary>Time to settle before the task, ms.</summary>
        public int SettleMs { get; init; } = 5000;

        /// <summary>The synapse truth is read from the neurons within this distance of the input electrode, electrodes.</summary>
        public double SourceRadius { get; init; } = 1.5;

        /// <summary>
        /// The task on a 16 × 16 array as it was run: the input at row 8, column 5; up and down
        /// two rows above and below it, either one electrode each (<paramref name="spot"/> false)
        /// or a 2 × 3 spot each.
        /// </summary>
        public static AvoidanceTask Standard(bool spot, int pauseMs, int cols = 16, int mid = 8)
        {
            int[] Block(int r0, int r1, int c0, int c1) =>
                Enumerable.Range(0, (mid * 2) * cols).Where(x => x / cols >= r0 && x / cols <= r1 && x % cols >= c0 && x % cols <= c1).ToArray();
            return new AvoidanceTask
            {
                Input = mid * cols + 5,
                Up = spot ? Block(mid - 3, mid - 2, 4, 6) : Block(mid - 2, mid - 2, 5, 5),
                Down = spot ? Block(mid + 2, mid + 3, 4, 6) : Block(mid + 2, mid + 2, 5, 5),
                PauseMs = pauseMs,
            };
        }

        /// <summary>
        /// One culture: <paramref name="blocks"/> blocks of <paramref name="blockMs"/>. Without
        /// <paramref name="yoke"/> the pulses follow the task; with it, they come at its times
        /// (from the task's start) whatever the culture does.
        /// </summary>
        public AvoidanceRun Run(CultureSettings culture, long blockMs, int blocks, IReadOnlyList<long>? yoke = null, CancellationToken cancel = default)
        {
            var up = new HashSet<int>(Up);
            var down = new HashSet<int>(Down);
            var net = new CultureNetwork(culture);
            int cols = net.Cols, ar = Input / cols, ac = Input % cols;
            bool Src(int i) => (net.Row[i] - ar) * (net.Row[i] - ar) + (net.Col[i] - ac) * (net.Col[i] - ac) + net.Height[i] * net.Height[i] <= SourceRadius * SourceRadius;
            bool ToUp(int j) => net.ChannelOf(j) >= 0 && up.Contains(net.ChannelOf(j));
            bool ToDown(int j) => net.ChannelOf(j) >= 0 && down.Contains(net.ChannelOf(j));
            double W() => net.MeanWeight(Src, ToUp) - net.MeanWeight(Src, ToDown);
            net.Advance(SettleMs);
            double w0 = W();
            var schedule = new List<long>();
            long start = net.TimeMs;
            var dw = new double[blocks];
            var index = new double[blocks];
            var rate = new double[blocks];
            var judged = new int[blocks];
            int idx = 0;
            long windowEnd = long.MinValue, resumeAt = 0;
            bool u = false, d = false;
            int nU = 0, nD = 0, n = 0;
            void Close()
            {
                if (windowEnd == long.MinValue) { return; }
                n++;
                if (u) { nU++; }
                if (d) { nD++; }
                windowEnd = long.MinValue;
            }
            for (int b = 0; b < blocks; ++b)
            {
                long end = start + (b + 1) * blockMs, spikes = net.TotalSpikes;
                nU = nD = n = 0;
                while (net.TimeMs < end)
                {
                    cancel.ThrowIfCancellationRequested();
                    long t = net.TimeMs - start;
                    if (windowEnd != long.MinValue && t >= windowEnd) { Close(); }
                    bool pulse = yoke != null ? idx < yoke.Count && yoke[idx] == t : t >= resumeAt && windowEnd == long.MinValue;
                    if (pulse)
                    {
                        if (yoke != null) { ++idx; Close(); }
                        net.Stimulate(new[] { Input });
                        schedule.Add(t);
                        windowEnd = t + PeriodMs;
                        u = d = false;
                    }
                    foreach (var sp in net.Advance(1))
                    {
                        if (windowEnd == long.MinValue) { continue; }
                        if (up.Contains(sp.Channel)) { u = true; }
                        if (down.Contains(sp.Channel)) { d = true; }
                    }
                    // The window counts to its end, so up and down are seen alike; no pulse before the pause ends.
                    if (yoke == null && u && windowEnd != long.MinValue && resumeAt <= t) { resumeAt = windowEnd + PauseMs; }
                }
                dw[b] = W() - w0;
                index[b] = n == 0 ? double.NaN : (nU - nD) / (double)n;
                rate[b] = (net.TotalSpikes - spikes) / (blockMs / 1000.0) / net.NeuronCount;
                judged[b] = n;
            }
            return new AvoidanceRun(schedule, dw, index, rate, judged);
        }

        /// <summary>
        /// The task against a yoked control on each culture: every seed plays the task, then
        /// is given, yoked, the pulse times of the next seed's task (the last, the first's).
        /// One line per block: the synapse change, contingent − yoked, and the behaviour index,
        /// each with the signed-rank test that the contingent culture is ahead.
        /// </summary>
        public IReadOnlyList<string> Sweep(string name, CultureSettings culture, IReadOnlyList<int> seeds, long blockMs, int blocks, Action<string>? line = null)
        {
            var cont = new AvoidanceRun[seeds.Count];
            Parallel.For(0, seeds.Count, i => cont[i] = Run(culture with { Seed = seeds[i] }, blockMs, blocks));
            var yoked = new AvoidanceRun[seeds.Count];
            Parallel.For(0, seeds.Count, i => yoked[i] = Run(culture with { Seed = seeds[i] }, blockMs, blocks, cont[(i + 1) % seeds.Count].Schedule));
            var lines = new List<string>();
            for (int b = 0; b < blocks; ++b)
            {
                var pw = RankTests.SignedRank(cont.Select(x => x.DeltaW[b]).ToArray(), yoked.Select(x => x.DeltaW[b]).ToArray());
                var pi = RankTests.SignedRank(cont.Select(x => x.Index[b] - x.Index[0]).ToArray(), yoked.Select(x => x.Index[b] - x.Index[0]).ToArray());
                var pa = RankTests.SignedRank(cont.Select(x => x.Index[b]).ToArray(), yoked.Select(x => x.Index[b]).ToArray());
                double[] diff = cont.Zip(yoked, (c, y) => c.DeltaW[b] - y.DeltaW[b]).ToArray();
                string s = string.Format(CultureInfo.InvariantCulture,
                    "{0} {1,4} min: ΔW cont−yoked median {2:+0.00;-0.00}, {3}/{4} +, p {5:0.000} | index cont {6:+0.000;-0.000} yoked {7:+0.000;-0.000} p {8:0.000}, change p {9:0.000} | pulses/block {10:0} | rate {11:0.0}/{12:0.0} Hz",
                    name, (b + 1) * blockMs / 60000, diff.OrderBy(x => x).ElementAt(diff.Length / 2), diff.Count(x => x > 0), diff.Length, pw.Greater,
                    cont.Average(x => x.Index[b]), yoked.Average(x => x.Index[b]), pa.Greater, pi.Greater,
                    cont.Average(x => x.Judged[b]), cont.Average(x => x.Rate[b]), yoked.Average(x => x.Rate[b]));
                lines.Add(s);
                line?.Invoke(s);
            }
            return lines;
        }
    }

    /// <summary>One culture's run of the <see cref="AvoidanceTask"/>.</summary>
    /// <param name="Schedule">pulse times from the task's start, ms: what a yoked culture is given</param>
    /// <param name="DeltaW">per block, the change since the start of the input's mean weight to up minus to down</param>
    /// <param name="Index">per block, the share of responses with an up spike minus with a down spike</param>
    /// <param name="Rate">per block, mean rate of every neuron, Hz</param>
    /// <param name="Judged">per block, responses read</param>
    public sealed record AvoidanceRun(IReadOnlyList<long> Schedule, double[] DeltaW, double[] Index, double[] Rate, int[] Judged);
}
