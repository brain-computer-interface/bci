using System.Globalization;
using DeviceSimulator;
using NeuroInterfaces;

namespace CultureTraining.Seizures
{
    /// <summary>A trigger's outcome with the culture's true excitatory spikes after it.</summary>
    /// <param name="Triggers">triggers that came during a burst</param>
    /// <param name="ByWindow">per window of <see cref="SeizureExperiments.Windows"/>, per trigger, excitatory spikes in it</param>
    public sealed record AbortRun(TriggerRecord[] Triggers, int[][] ByWindow);

    /// <summary>A culture's chronic run: per test (the first before any training), SLE and bursts per minute and mean excitatory weight.</summary>
    /// <param name="Schedule">times of the trains given: what a yoked culture is given</param>
    public sealed record ChronicRun(long[] Schedule, double[] Sle, double[] Bursts, double[] Weight);

    /// <summary>Which stimulation a culture of a chronic experiment gets.</summary>
    public enum ChronicGroup
    {
        /// <summary>None: every trigger is a sham.</summary>
        None,

        /// <summary>A train at every trigger.</summary>
        Responsive,

        /// <summary>Another culture's trains, at its times.</summary>
        Yoked,
    }

    /// <summary>
    /// The experiments of the epilepsy protocol on the simulated culture, each over several
    /// cultures (seeds 1, 2, …) and reported a line at a time: calibrating the epileptic
    /// culture, the trigger, acute abort by stimulation against sham, chronic stimulation
    /// against yoked and none.
    /// </summary>
    public static class SeizureExperiments
    {
        /// <summary>The epileptic culture: NMDA-like slow excitation and weakened GABA-like slow inhibition, fixed weights.</summary>
        /// <param name="gaba">slow inhibition: 1.0 mild, 0.5 severe</param>
        public static CultureSettings Epileptic(double gaba) =>
            new() { NmdaRatio = 0.6, NmdaTauMs = 200, GabaRatio = gaba, GabaTauMs = 50, Plasticity = PlasticityRule.None };

        /// <summary>The epileptic culture with weak STDP (once, no drift), for the chronic experiments.</summary>
        public static CultureSettings Plastic(double gaba, double amplitude) =>
            Epileptic(gaba) with { Plasticity = PlasticityRule.Stdp, StdpAmplitude = amplitude, StdpCarryOver = 0, StdpDriftPerSecond = 0 };

        /// <summary>Windows after a trigger the true excitatory spikes are counted in, ms.</summary>
        public static readonly (int From, int To)[] Windows = { (0, 300), (300, 1000), (1000, 2000), (2000, 4000), (4000, 8000), (0, 8000) };

        /// <summary>Bursts and SLE of each culture setting, pooled over the seeds, <paramref name="ms"/> each after 5 s settling.</summary>
        public static void BurstGrid(string name, IEnumerable<CultureSettings> grid, int[] seeds, long ms, Func<CultureSettings, string> label, Action<string> line)
        {
            line($"--- {name} {DateTime.Now:HH:mm}");
            foreach (CultureSettings cs in grid)
            {
                var r = new BurstStats[seeds.Length];
                Parallel.For(0, seeds.Length, i =>
                {
                    var net = new CultureNetwork(cs with { Seed = seeds[i] });
                    net.Advance(5000);
                    r[i] = BurstStats.Run(net, ms);
                });
                var all = new BurstStats(r.Sum(x => x.Minutes), r.Sum(x => x.Spikes), r.SelectMany(x => x.List).ToList(), r[0].Electrodes);
                line($"{label(cs)} | {all.Describe()}");
            }
        }

        /// <summary>
        /// Phase 1: every burst triggers (all sham) on 8 cultures × 5 min; for each trigger delay
        /// D, how many triggers a minute, how many become SLE and how many SLE are caught.
        /// </summary>
        public static void Trigger(IEnumerable<double> gabas, Action<string> line)
        {
            foreach (double gaba in gabas)
            {
                var all = new List<long>[8];
                Parallel.For(0, 8, i =>
                {
                    var net = new CultureNetwork(Epileptic(gaba) with { Seed = i + 1 });
                    net.Advance(5000);
                    var r = new ResponsiveStimulator(net, new ResponsiveSettings { TriggerMs = 10, StimulatedShare = 0 });
                    r.Run(300_000);
                    all[i] = r.Triggers.Where(t => t.BurstMs >= 0).Select(t => t.BurstMs).ToList();
                });
                long[] d = all.SelectMany(x => x).ToArray();
                int sle = d.Count(x => x >= BurstStats.SeizureMs);
                line($"--- trigger gaba {gaba} {DateTime.Now:HH:mm}: {d.Length} bursts in 40 min, {sle} SLE ({sle / 40.0:0.0}/min)");
                foreach (int delay in new[] { 10, 30, 50, 100, 150, 200, 300 })
                {
                    int fired = d.Count(x => x >= delay);
                    line(string.Format(CultureInfo.InvariantCulture, "  D {0,3} ms: {1,5:0.0} triggers/min, {2,4:P0} of them become SLE, SLE caught {3:P0}",
                        delay, fired / 40.0, fired == 0 ? 0 : sle / (double)fired, sle == 0 ? 0 : d.Count(x => x >= Math.Max(delay, (long)BurstStats.SeizureMs)) / (double)sle));
                }
            }
        }

        /// <summary>
        /// One culture under responsive stimulation for <paramref name="ms"/> after 5 s settling,
        /// with the true excitatory spikes in each of <see cref="Windows"/> after each trigger.
        /// The truth, not the electrodes: inhibitory pulses make interneurons fire, which
        /// electrodes would count as burst.
        /// </summary>
        public static AbortRun RunAbort(CultureSettings cs, ResponsiveSettings rs, long ms)
        {
            var net = new CultureNetwork(cs);
            net.Advance(5000);
            var exc = new List<long>();
            net.NeuronFired = (i, t) => { if (i < net.Excitatory) { exc.Add(t); } };
            var r = new ResponsiveStimulator(net, rs);
            r.Run(ms);
            TriggerRecord[] trig = r.Triggers.Where(t => t.BurstMs >= 0).ToArray();
            int Count(long a, long b)
            {
                int lo = exc.BinarySearch(a);
                if (lo < 0) { lo = ~lo; }
                int hi = exc.BinarySearch(b);
                if (hi < 0) { hi = ~hi; }
                return hi - lo;
            }
            int[][] windows = Windows.Select(w => trig.Select(t => Count(t.TimeMs + w.From, t.TimeMs + w.To)).ToArray()).ToArray();
            return new AbortRun(trig, windows);
        }

        private static AbortRun[] Abort(CultureSettings cs, ResponsiveSettings rs, int cultures, long ms)
        {
            var res = new AbortRun[cultures];
            Parallel.For(0, cultures, i => res[i] = RunAbort(cs with { Seed = i + 1 }, rs with { Seed = 100 + i }, ms));
            return res;
        }

        private static double Mean(IEnumerable<double> x)
        {
            double[] a = x.ToArray();
            return a.Length == 0 ? double.NaN : a.Average();
        }

        /// <summary>
        /// Phase 2: half the triggers stimulated, half sham, on each culture; per condition, the
        /// burst's length, its chance to become SLE and the excitatory spikes in the 300 ms after,
        /// stimulated against sham, culture by culture.
        /// </summary>
        public static void AbortGrid(string name, CultureSettings cs, IEnumerable<(string Label, ResponsiveSettings S)> conditions, int cultures, long ms, Action<string> line)
        {
            line($"--- {name} {DateTime.Now:HH:mm}: {cultures} cultures × {ms / 60000} min, 50/50 stimulated/sham");
            foreach (var (label, rs) in conditions)
            {
                AbortRun[] res = Abort(cs, rs, cultures, ms);
                double[] Of(Func<AbortRun, TriggerRecord, int, double> value, bool stimulated) =>
                    res.Select(r => Mean(r.Triggers.Select((t, k) => (t, k)).Where(x => x.t.Stimulated == stimulated).Select(x => value(r, x.t, x.k)))).ToArray();
                double[] dStim = Of((_, t, _) => t.BurstMs, true), dSham = Of((_, t, _) => t.BurstMs, false);
                double[] sStim = Of((_, t, _) => t.Seizure ? 1 : 0, true), sSham = Of((_, t, _) => t.Seizure ? 1 : 0, false);
                double[] eStim = Of((r, _, k) => r.ByWindow[0][k], true), eSham = Of((r, _, k) => r.ByWindow[0][k], false);
                var pd = RankTests.SignedRank(dStim, dSham);
                var ps = RankTests.SignedRank(sStim, sSham);
                var pe = RankTests.SignedRank(eStim, eSham);
                line(string.Format(CultureInfo.InvariantCulture,
                    "{0,-28} | {1,4} triggers | burst stim {2,4:0} sham {3,4:0} ms, shorter in {4}/{5}, p(longer) {6:0.000} p2 {7:0.000} | SLE stim {8,4:P0} sham {9,4:P0} p2 {10:0.000} | exc 300 ms stim {11,5:0} sham {12,5:0} p2 {13:0.000}",
                    label, res.Sum(r => r.Triggers.Length), dStim.Average(), dSham.Average(), dStim.Zip(dSham).Count(x => x.First < x.Second), cultures, pd.Greater, pd.TwoSided,
                    sStim.Average(), sSham.Average(), ps.TwoSided, eStim.Average(), eSham.Average(), pe.TwoSided));
            }
        }

        /// <summary>Phase 2 by the truth: excitatory spikes in each window after the trigger, stimulated against sham.</summary>
        public static void WindowGrid(string name, CultureSettings cs, IEnumerable<(string Label, ResponsiveSettings S)> conditions, int cultures, long ms, Action<string> line)
        {
            line($"--- {name} {DateTime.Now:HH:mm}: {cultures} cultures × {ms / 60000} min; excitatory spikes after the trigger, stim/sham, cultures lower, p2");
            foreach (var (label, rs) in conditions)
            {
                AbortRun[] res = Abort(cs, rs, cultures, ms);
                var parts = new List<string>();
                for (int w = 0; w < Windows.Length; ++w)
                {
                    int ww = w;
                    double[] st = res.Select(r => r.Triggers.Select((t, k) => (t, k)).Where(x => x.t.Stimulated).Average(x => (double)r.ByWindow[ww][x.k])).ToArray();
                    double[] sh = res.Select(r => r.Triggers.Select((t, k) => (t, k)).Where(x => !x.t.Stimulated).Average(x => (double)r.ByWindow[ww][x.k])).ToArray();
                    var p = RankTests.SignedRank(st, sh);
                    parts.Add(string.Format(CultureInfo.InvariantCulture, "{0}–{1} ms {2,5:0}/{3,5:0} ({4:+0;-0}%) {5}/{6} p {7:0.000}",
                        Windows[w].From, Windows[w].To, st.Average(), sh.Average(), 100 * (st.Average() / sh.Average() - 1),
                        st.Zip(sh).Count(x => x.First < x.Second), cultures, p.TwoSided));
                }
                line($"{label,-28} | {string.Join(" | ", parts)}");
            }
        }

        /// <summary>
        /// Phase 3, one culture: a test with the stimulation paused, then blocks of training each
        /// followed by such a test, counting SLE and bursts on the electrodes.
        /// </summary>
        public static ChronicRun RunChronic(CultureSettings cs, ResponsiveSettings rs, ChronicGroup group, long[]? yoke, int blocks, long trainMs, long testMs, Action<string>? line = null, string name = "")
        {
            var net = new CultureNetwork(cs);
            net.Advance(5000);
            var stim = new ResponsiveStimulator(net, rs with { StimulatedShare = group == ChronicGroup.None ? 0 : 1 }) { Yoke = group == ChronicGroup.Yoked ? yoke : null };
            var seen = new List<ElectrodeSpike>();
            stim.BinDone = (spikes, _) => { if (stim.Paused) { seen.AddRange(spikes); } };
            var sle = new double[blocks + 1];
            var bursts = new double[blocks + 1];
            var w = new double[blocks + 1];
            for (int b = 0; b <= blocks; ++b)
            {
                if (b > 0) { stim.Paused = false; stim.Run(trainMs); }
                stim.Paused = true;
                seen.Clear();
                long from = net.TimeMs;
                stim.Run(testMs);
                BurstStats s = BurstStats.Of(seen, net.Rows * net.Cols, from, testMs);
                sle[b] = s.SeizuresPerMinute;
                bursts[b] = s.PerMinute;
                w[b] = net.MeanExcitatoryWeight;
                line?.Invoke(string.Format(CultureInfo.InvariantCulture, "  {0} {1,-10} seed {2,2} block {3}: SLE {4,5:0.0}/min bursts {5,5:0.0}/min w {6:0.000} trains {7}",
                    name, group, cs.Seed, b, sle[b], bursts[b], w[b], stim.Triggers.Count(t => t.Stimulated)));
            }
            return new ChronicRun(stim.Schedule, sle, bursts, w);
        }

        /// <summary>
        /// Phase 3: groups of <paramref name="cultures"/> (seeds 1, 2, …): responsive, none and
        /// yoked (each to the next seed's responsive culture); per block, the change in SLE from
        /// the first test, compared pair by pair, and the mean excitatory weight.
        /// </summary>
        public static void Chronic(string name, CultureSettings cs, ResponsiveSettings rs, int cultures, int blocks, long trainMs, long testMs, Action<string> line)
        {
            line($"--- chronic {name} {DateTime.Now:HH:mm}: {cultures} cultures/group, {blocks} × {trainMs / 60000} min training, tests {testMs / 60000} min; {cs.Plasticity} a{cs.StdpAmplitude}");
            var none = new ChronicRun[cultures];
            var resp = new ChronicRun[cultures];
            var yoked = new ChronicRun[cultures];
            ChronicRun One(int i, ChronicGroup g, long[]? yoke) => RunChronic(cs with { Seed = i + 1 }, rs with { Seed = 100 + i }, g, yoke, blocks, trainMs, testMs, line, name);
            Parallel.For(0, 2 * cultures, k =>
            {
                int i = k % cultures;
                if (k < cultures) { resp[i] = One(i, ChronicGroup.Responsive, null); } else { none[i] = One(i, ChronicGroup.None, null); }
            });
            Parallel.For(0, cultures, i => yoked[i] = One(i, ChronicGroup.Yoked, resp[(i + 1) % cultures].Schedule));
            for (int b = 1; b <= blocks; ++b)
            {
                double[] Change(ChronicRun[] g) => g.Select(r => r.Sle[b] - r.Sle[0]).ToArray();
                double[] cr = Change(resp), cy = Change(yoked), cn = Change(none);
                var pry = RankTests.SignedRank(cr, cy);
                var prn = RankTests.SignedRank(cr, cn);
                var pyn = RankTests.SignedRank(cy, cn);
                var pw = RankTests.SignedRank(resp.Select(r => r.Weight[b]).ToArray(), yoked.Select(r => r.Weight[b]).ToArray());
                line(string.Format(CultureInfo.InvariantCulture,
                    "{0} {1,4} min: ΔSLE/min resp {2:+0.0;-0.0} yoked {3:+0.0;-0.0} none {4:+0.0;-0.0} | resp<yoked {5}/{6} p2 {7:0.000} | resp vs none p2 {8:0.000} | yoked vs none p2 {9:0.000} | w resp {10:0.000} yoked {11:0.000} none {12:0.000} p2 {13:0.000}",
                    name, b * trainMs / 60000, cr.Average(), cy.Average(), cn.Average(), cr.Zip(cy).Count(x => x.First < x.Second), cultures,
                    pry.TwoSided, prn.TwoSided, pyn.TwoSided, resp.Average(r => r.Weight[b]), yoked.Average(r => r.Weight[b]), none.Average(r => r.Weight[b]), pw.TwoSided));
            }
        }
    }
}
