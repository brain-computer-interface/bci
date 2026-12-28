using System.Globalization;
using System.Text;
using CultureTraining;
using DeviceSimulator;
using NeuroInterfaces;

namespace Experiments
{
    /// <summary>Data for the figures of the README and the papers, as CSV next to the report; tools/figures draws them.</summary>
    public static class FigureExperiments
    {
        /// <summary>All of them, by name.</summary>
        public static IEnumerable<Experiment> All => new[]
        {
            new Experiment("figure-pong", "A stretch of Pong with avoidance on one culture (16×16, STDP 0.01, seed 401): ball, paddle, pulses and spikes of 30 s after a minute of play, as CSV.", PongTrace),
            new Experiment("figure-epilepsy", "Epilepsy: 30 s of a healthy and an epileptic culture (spikes, bursts), and the excitatory rate around triggers, light 1 s against sham (severe, 8 cultures × 10 min), as CSV.", EpilepsyTraces),
        };

        private static void EpilepsyTraces(Report r)
        {
            string folder = Path.Combine(Path.GetDirectoryName(r.File)!, "figure-epilepsy");
            Directory.CreateDirectory(folder);

            // Rasters: the same culture (seed 1) with healthy and with weakened slow inhibition.
            foreach ((string label, double gaba) in new[] { ("healthy", 1.5), ("severe", 0.5) })
            {
                var net = new CultureNetwork(CultureTraining.Seizures.SeizureExperiments.Epileptic(gaba) with { Seed = 1 });
                net.Advance(5000);
                long from = net.TimeMs;
                var spikes = new List<ElectrodeSpike>(net.Advance(30_000));
                var stats = CultureTraining.Seizures.BurstStats.Of(spikes, net.Rows * net.Cols, from, 30_000);
                var sb = new StringBuilder("t_ms,channel\n");
                foreach (ElectrodeSpike s in spikes) { sb.AppendLine($"{s.TimeMs - from},{s.Channel}"); }
                File.WriteAllText(Path.Combine(folder, $"raster_{label}.csv"), sb.ToString());
                var bursts = new StringBuilder("start_ms,end_ms,channels\n");
                foreach (var b in stats.List) { bursts.AppendLine($"{b.Start - from},{b.End - from},{b.Channels}"); }
                File.WriteAllText(Path.Combine(folder, $"bursts_{label}.csv"), bursts.ToString());
                r.Line(string.Format(CultureInfo.InvariantCulture, "figure-epilepsy {0}: {1} spikes, {2} bursts, {3:0.0} SLE/min", label, spikes.Count, stats.List.Count, stats.SeizuresPerMinute));
            }

            // Around triggers: excitatory spikes of the truth, 50 ms bins from −1 s to +8 s, per
            // culture the mean over its stimulated and over its sham triggers, as a rate per neuron.
            const int binMs = 50, beforeMs = 1000, afterMs = 8000, cultures = 8;
            int bins = (beforeMs + afterMs) / binMs;
            var light = new CultureTraining.Seizures.ResponsiveSettings
            {
                TriggerMs = 100, Kind = CultureTraining.Seizures.StimulusKind.InhibitoryOnly,
                Site = CultureTraining.Seizures.StimulusSite.Whole, Pulses = 200, PulseIntervalMs = 5,
            };
            var rates = new double[cultures, 2, bins];
            Parallel.For(0, cultures, i =>
            {
                var net = new CultureNetwork(CultureTraining.Seizures.SeizureExperiments.Epileptic(0.5) with { Seed = i + 1 });
                net.Advance(5000);
                var exc = new List<long>();
                net.NeuronFired = (n, t) => { if (n < net.Excitatory) { exc.Add(t); } };
                var stim = new CultureTraining.Seizures.ResponsiveStimulator(net, light with { Seed = 100 + i });
                stim.Run(600_000);
                foreach (int c in new[] { 0, 1 })
                {
                    var triggers = stim.Triggers.Where(t => t.BurstMs >= 0 && t.Stimulated == (c == 1) && t.TimeMs + afterMs <= net.TimeMs).ToArray();
                    foreach (var t in triggers)
                    {
                        int lo = exc.BinarySearch(t.TimeMs - beforeMs);
                        if (lo < 0) { lo = ~lo; }
                        for (int k = lo; k < exc.Count && exc[k] < t.TimeMs + afterMs; ++k)
                        {
                            rates[i, c, (int)((exc[k] - t.TimeMs + beforeMs) / binMs)] += 1;
                        }
                    }
                    double scale = triggers.Length == 0 ? double.NaN : 1000.0 / (binMs * net.Excitatory * triggers.Length);
                    for (int b = 0; b < bins; ++b) { rates[i, c, b] *= scale; }
                }
            });
            var psth = new StringBuilder("culture,condition,t_ms,rate_hz\n");
            for (int i = 0; i < cultures; ++i)
            {
                foreach (int c in new[] { 0, 1 })
                {
                    for (int b = 0; b < bins; ++b)
                    {
                        psth.AppendLine(string.Format(CultureInfo.InvariantCulture, "{0},{1},{2},{3:0.0000}", i + 1, c == 1 ? "light" : "sham", b * binMs - beforeMs + binMs / 2.0, rates[i, c, b]));
                    }
                }
            }
            File.WriteAllText(Path.Combine(folder, "trigger_rate.csv"), psth.ToString());
            r.Line($"figure-epilepsy: CSV in {folder}");
        }

        private static void PongTrace(Report r)
        {
            string folder = Path.Combine(Path.GetDirectoryName(r.File)!, "figure-pong");
            Directory.CreateDirectory(folder);
            PongSettings game = PongSettings.For(16, 16);
            var culture = new Taped(new CultureNetwork(PongExperiments.WeakStdp(0.01) with { Seed = 401 }));
            var pong = new PongGame(culture, game, PongCondition.Avoidance);
            pong.Play(60_000);

            var ticks = new StringBuilder("t_ms,ball_x,ball_y,paddle,signal\n");
            var pulses = new StringBuilder("t_ms,kind,channels\n");
            pong.Ticked += (x, y, signal) => ticks.AppendLine(string.Format(CultureInfo.InvariantCulture,
                "{0},{1:0.0000},{2:0.0000},{3:0.0000},{4:0.0000}", culture.TimeMs, x, y, pong.Paddle, signal));
            pong.Pulsed += (t, channels, kind) => pulses.AppendLine($"{t},{kind},{string.Join(' ', channels)}");
            culture.Spikes.Clear();
            culture.Taping = true;
            PongResult before = pong.Result;
            pong.Play(30_000);
            PongResult after = pong.Result;

            var spikes = new StringBuilder("t_ms,channel,row,col,region\n");
            var up = game.UpChannels.ToHashSet();
            var down = game.DownChannels.ToHashSet();
            var sensory = game.SensoryChannels.ToHashSet();
            foreach (ElectrodeSpike s in culture.Spikes)
            {
                string region = up.Contains(s.Channel) ? "up" : down.Contains(s.Channel) ? "down" : sensory.Contains(s.Channel) ? "sensory" : "other";
                spikes.AppendLine($"{s.TimeMs},{s.Channel},{s.Channel / 16},{s.Channel % 16},{region}");
            }
            var layout = new StringBuilder("channel,row,col,region\n");
            for (int ch = 0; ch < 256; ++ch)
            {
                string region = up.Contains(ch) ? "up" : down.Contains(ch) ? "down" : sensory.Contains(ch) ? "sensory" : "other";
                layout.AppendLine($"{ch},{ch / 16},{ch % 16},{region}");
            }
            var events = new StringBuilder("t_ms,event\n");
            foreach (long t in after.HitTimes.Skip(before.HitTimes.Count)) { events.AppendLine($"{t},hit"); }
            foreach (Rally rally in after.Rallies.Skip(before.Rallies.Count)) { events.AppendLine($"{rally.EndMs},miss"); }
            File.WriteAllText(Path.Combine(folder, "events.csv"), events.ToString());
            File.WriteAllText(Path.Combine(folder, "ticks.csv"), ticks.ToString());
            File.WriteAllText(Path.Combine(folder, "pulses.csv"), pulses.ToString());
            File.WriteAllText(Path.Combine(folder, "spikes.csv"), spikes.ToString());
            File.WriteAllText(Path.Combine(folder, "layout.csv"), layout.ToString());
            r.Line(string.Format(CultureInfo.InvariantCulture, "figure-pong: {0} spikes, {1} hits, {2} rallies in 30 s; CSV in {3}",
                culture.Spikes.Count, after.HitTimes.Count - before.HitTimes.Count, after.Rallies.Count - before.Rallies.Count, folder));
        }

        /// <summary>A closed loop that keeps the spikes it passes on, while <see cref="Taping"/>.</summary>
        private sealed class Taped(IClosedLoop inner) : IClosedLoop
        {
            public List<ElectrodeSpike> Spikes { get; } = new();

            public bool Taping { get; set; }

            public int Rows => inner.Rows;

            public int Cols => inner.Cols;

            public long TimeMs => inner.TimeMs;

            public IReadOnlyList<ElectrodeSpike> Advance(int ms)
            {
                IReadOnlyList<ElectrodeSpike> s = inner.Advance(ms);
                if (Taping) { Spikes.AddRange(s); }
                return s;
            }

            public void Stimulate(IReadOnlyCollection<int> channels) => inner.Stimulate(channels);
        }
    }
}
