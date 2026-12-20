using CultureTraining.Seizures;
using DeviceSimulator;
using NeuroInterfaces;

namespace BrainComputer.Tests
{
    public class SeizureTests
    {
        private static readonly CultureSettings Fixed = new() { Plasticity = PlasticityRule.None };

        [Fact]
        public void Culture_Nmda_MakesBurstsLonger_UpToSeizureLikeEvents()
        {
            BurstStats Bursts(CultureSettings s)
            {
                var net = new CultureNetwork(s);
                net.Advance(5000);
                return BurstStats.Run(net, 30000);
            }

            BurstStats healthy = Bursts(Fixed);
            BurstStats epileptic = Bursts(Fixed with { NmdaRatio = 0.6, NmdaTauMs = 200 });

            Assert.True(healthy.List.Count > 0);
            Assert.InRange(BurstStats.Quantile(healthy.Durations, 0.5), 10, 100);
            Assert.Equal(0, healthy.SeizuresPerMinute);
            Assert.True(BurstStats.Quantile(epileptic.Durations, 0.5) >= BurstStats.SeizureMs,
                $"median {BurstStats.Quantile(epileptic.Durations, 0.5)} ms");
            Assert.True(epileptic.SeizuresPerMinute > 5);
        }

        [Fact]
        public void Culture_SavedWithNmda_GoesOnBursting()
        {
            var culture = new CultureNetwork(Fixed with { NmdaRatio = 0.6, NmdaTauMs = 200 });
            culture.Advance(3000);
            using var stream = new MemoryStream();

            culture.Save(stream);
            stream.Position = 0;
            CultureNetwork loaded = CultureNetwork.Load(stream);

            Assert.Equal(culture.Settings, loaded.Settings);
            BurstStats b = BurstStats.Run(loaded, 10000);
            Assert.True(BurstStats.Quantile(b.Durations, 0.5) >= BurstStats.SeizureMs);
        }

        [Fact]
        public void Culture_SavedBeforeNmda_StillLoads()
        {
            var culture = new CultureNetwork(new CultureSettings { Rows = 8, Cols = 8, Neurons = 300, SynapsesPerNeuron = 40 });
            culture.Advance(1000);
            using var stream = new MemoryStream();
            culture.Save(stream);
            byte[] now = stream.ToArray();
            // Version 1: the same without the slow excitation and inhibition at the end; the version follows the magic string.
            byte[] old = now[..^(2 * (4 + 8 * culture.NeuronCount))];
            int at = 1 + "BCI-CULTURE".Length;
            Assert.Equal(3, BitConverter.ToInt32(old, at));
            BitConverter.GetBytes(1).CopyTo(old, at);

            CultureNetwork loaded = CultureNetwork.Load(new MemoryStream(old));

            Assert.Equal(culture.TimeMs, loaded.TimeMs);
            Assert.Equal(0, loaded.Settings.NmdaRatio);
        }

        [Fact]
        public void Culture_WeakerGaba_MoreSeizureLikeEvents()
        {
            // Slow excitation held back by slow inhibition; weakened, as in Dravet syndrome, the culture seizes.
            double Seizures(double gaba)
            {
                double sum = 0;
                for (int seed = 1; seed <= 2; ++seed)
                {
                    var net = new CultureNetwork(Fixed with { NmdaRatio = 0.6, NmdaTauMs = 200, GabaRatio = gaba, GabaTauMs = 50, Seed = seed });
                    net.Advance(5000);
                    sum += BurstStats.Run(net, 30000).SeizuresPerMinute;
                }
                return sum / 2;
            }

            double healthy = Seizures(1.5), severe = Seizures(0.5);

            Assert.True(healthy < 1, $"healthy {healthy}/min");
            Assert.True(severe > 5, $"severe {severe}/min");
        }

        [Fact]
        public void Culture_SavedWithGaba_KeepsItsSettingsAndState()
        {
            var culture = new CultureNetwork(Fixed with { NmdaRatio = 0.6, NmdaTauMs = 200, GabaRatio = 1, GabaTauMs = 50 });
            culture.Advance(3000);
            using var stream = new MemoryStream();

            culture.Save(stream);
            stream.Position = 0;
            CultureNetwork loaded = CultureNetwork.Load(stream);

            Assert.Equal(culture.Settings, loaded.Settings);
            Assert.Equal(stream.Length, stream.Position);
        }

        [Fact]
        public void CultureSettings_NegativeSlowCurrents_Throw()
        {
            Assert.Throws<ArgumentException>(() => new CultureNetwork(new CultureSettings { NmdaRatio = -0.1 }));
            Assert.Throws<ArgumentException>(() => new CultureNetwork(new CultureSettings { NmdaTauMs = 0 }));
            Assert.Throws<ArgumentException>(() => new CultureNetwork(new CultureSettings { GabaRatio = -0.1 }));
            Assert.Throws<ArgumentException>(() => new CultureNetwork(new CultureSettings { GabaTauMs = 0 }));
        }

        [Fact]
        public void BurstTracker_FollowsBursts_AndCountsSeizureLikeOnesOnce()
        {
            var t = new BurstTracker(100, binMs: 10, minPercent: 10);   // starts at 10 electrodes, goes on at 5
            Assert.Equal(10, t.High);

            Assert.False(t.Add(9));
            Assert.True(t.Add(10));
            t.Add(5);
            t.Add(0);
            t.Add(0);                       // two quiet bins: still going
            Assert.True(t.InBurst);
            t.Add(6);
            t.Add(0); t.Add(0); t.Add(0);   // the third ends it
            Assert.False(t.InBurst);
            Assert.Equal(1, t.Bursts);
            Assert.Equal(50, t.BurstMs);    // five bins: the quiet ones after it do not count

            Assert.True(t.Add(50));
            for (int k = 0; k < 80; ++k) { t.Add(20); }
            Assert.True(t.Seizure);
            for (int k = 0; k < 3; ++k) { t.Add(0); }
            Assert.False(t.InBurst);
            Assert.Equal(2, t.Bursts);
            Assert.Equal(1, t.Seizures);
            Assert.Equal(810, t.BurstMs);
        }

        [Fact]
        public void BurstStats_CountsBursts_AndSeizureLikeEvents()
        {
            // 20 electrodes over a minute: a short burst at 10 s, a 0.6 s one at 30 s, lone spikes between.
            var spikes = new List<ElectrodeSpike>();
            for (int ch = 0; ch < 20; ++ch) { spikes.Add(new ElectrodeSpike(ch, 10_000 + ch % 3)); }
            for (long t = 30_000; t < 30_600; t += 5)
            {
                for (int ch = 0; ch < 20; ch += 2) { spikes.Add(new ElectrodeSpike(ch + (int)(t / 5 % 2), t)); }
            }
            for (long t = 0; t < 60_000; t += 1000) { spikes.Add(new ElectrodeSpike(3, t + 500)); }
            spikes.Sort((a, b) => a.TimeMs.CompareTo(b.TimeMs));

            BurstStats s = BurstStats.Of(spikes, 20, 0, 60_000);

            Assert.Equal(2, s.List.Count);
            Assert.Equal(2, s.PerMinute, 9);
            Assert.Equal(1, s.SeizuresPerMinute, 9);
            Assert.InRange(s.Durations[^1], 600, 620);
            Assert.Equal(spikes.Count, s.Spikes);
        }

        [Fact]
        public void Culture_StimulateInhibitory_FiresOnlyInterneurons_WithNoArtefact()
        {
            var net = new CultureNetwork(new CultureSettings { Rows = 8, Cols = 8, Neurons = 300, SynapsesPerNeuron = 40, BackgroundHz = 0, Plasticity = PlasticityRule.None });
            net.Advance(200);
            var fired = new List<int>();
            net.NeuronFired = (i, _) => fired.Add(i);

            net.StimulateInhibitory(Enumerable.Range(0, 64).ToArray());
            IReadOnlyList<ElectrodeSpike> seen = net.Advance(3);

            Assert.NotEmpty(fired);
            // The first to fire are interneurons; excitatory ones only later, through synapses (none in 3 ms with inhibition only).
            Assert.All(fired, i => Assert.True(i >= net.Excitatory, $"neuron {i} is excitatory"));
            // Nothing blanked: the electrodes see them at once.
            Assert.NotEmpty(seen);
        }

        [Fact]
        public void Responsive_AllSham_NoPulses_EveryLongBurstTriggersOnce()
        {
            var net = new CultureNetwork(Fixed with { NmdaRatio = 0.6, NmdaTauMs = 200, GabaRatio = 0.5, GabaTauMs = 50 });
            net.Advance(5000);
            var r = new ResponsiveStimulator(net, new ResponsiveSettings { TriggerMs = 100, StimulatedShare = 0 });

            r.Run(20000);

            Assert.Equal(0, r.PulsesDelivered);
            Assert.NotEmpty(r.Triggers);
            Assert.All(r.Triggers, t => Assert.False(t.Stimulated));
            Assert.All(r.Triggers.Where(t => t.BurstMs >= 0), t => Assert.True(t.BurstMs >= 100));
            // One per burst: no two within a burst's length.
            for (int k = 1; k < r.Triggers.Count; ++k)
            {
                Assert.True(r.Triggers[k].TimeMs - r.Triggers[k - 1].TimeMs >= r.Triggers[k - 1].BurstMs);
            }
            Assert.True(r.Tracker.Bursts >= r.Triggers.Count);
        }

        [Fact]
        public void Responsive_AllStimulated_DeliversEveryTrain()
        {
            var net = new CultureNetwork(Fixed with { NmdaRatio = 0.6, NmdaTauMs = 200, GabaRatio = 0.5, GabaTauMs = 50 });
            net.Advance(5000);
            var r = new ResponsiveStimulator(net, new ResponsiveSettings
            {
                TriggerMs = 100, StimulatedShare = 1, Pulses = 3, PulseIntervalMs = 10,
                Site = StimulusSite.Whole, Kind = StimulusKind.InhibitoryOnly,
            });

            r.Run(20000);
            r.Run(100);    // let the last train finish

            Assert.NotEmpty(r.Triggers);
            Assert.All(r.Triggers, t => Assert.True(t.Stimulated));
            Assert.All(r.Triggers, t => Assert.Equal(16 * 16, t.Electrodes));
            Assert.Equal(3 * r.Triggers.Count, r.PulsesDelivered);
        }

        [Fact]
        public void Responsive_Taper_AddsSparserPulses_AboutHalfTheTrainRateOverIt()
        {
            static ResponsiveStimulator Run(int taper)
            {
                var net = new CultureNetwork(Fixed with { NmdaRatio = 0.6, NmdaTauMs = 200, GabaRatio = 0.5, GabaTauMs = 50 });
                net.Advance(5000);
                var r = new ResponsiveStimulator(net, new ResponsiveSettings
                {
                    TriggerMs = 100, StimulatedShare = 1, Pulses = 2, PulseIntervalMs = 10, TaperMs = taper,
                    Site = StimulusSite.Whole, Kind = StimulusKind.InhibitoryOnly,
                });
                // Until the first trigger, then no more: its train and taper alone.
                while (r.Triggers.Count == 0) { r.Step(); }
                r.Paused = true;
                r.Run(taper + 100);
                return r;
            }

            ResponsiveStimulator plain = Run(0), tapered = Run(400);

            Assert.Equal(2, plain.PulsesDelivered);
            // A rate falling evenly from 1 in 10 ms to none over 400 ms: about 20 more pulses.
            Assert.InRange(tapered.PulsesDelivered - 2, 18, 21);
        }

        [Fact]
        public void Responsive_Paused_NoTriggers()
        {
            var net = new CultureNetwork(Fixed with { NmdaRatio = 0.6, NmdaTauMs = 200, GabaRatio = 0.5, GabaTauMs = 50 });
            net.Advance(5000);
            var r = new ResponsiveStimulator(net, new ResponsiveSettings { StimulatedShare = 1 }) { Paused = true };

            r.Run(10000);

            Assert.Empty(r.Triggers);
            Assert.Equal(0, r.PulsesDelivered);
            Assert.True(r.Tracker.Bursts > 0);
        }

        [Fact]
        public void Responsive_Yoked_PulsesAtThePartnersTimes()
        {
            CultureSettings s = Fixed with { NmdaRatio = 0.6, NmdaTauMs = 200, GabaRatio = 0.5, GabaTauMs = 50 };
            var rs = new ResponsiveSettings { StimulatedShare = 1, Site = StimulusSite.Whole, Pulses = 2 };
            var a = new CultureNetwork(s);
            a.Advance(5000);
            var partner = new ResponsiveStimulator(a, rs);
            partner.Run(10000);
            var b = new CultureNetwork(s with { Seed = 2 });
            b.Advance(5000);
            var yoked = new ResponsiveStimulator(b, rs) { Yoke = partner.Schedule };

            yoked.Run(10000);

            Assert.NotEmpty(partner.Schedule);
            Assert.Equal(partner.Schedule, yoked.Schedule);
            Assert.Equal(partner.PulsesDelivered, yoked.PulsesDelivered);
        }

        [Fact]
        public void SeizureExperiments_RunAbort_CountsTheTruthInEveryWindowOfEveryTrigger()
        {
            AbortRun run = SeizureExperiments.RunAbort(SeizureExperiments.Epileptic(0.5), new ResponsiveSettings { TriggerMs = 100 }, 30000);

            Assert.NotEmpty(run.Triggers);
            Assert.Equal(SeizureExperiments.Windows.Length, run.ByWindow.Length);
            Assert.All(run.ByWindow, w => Assert.Equal(run.Triggers.Length, w.Length));
            // The last window spans all the others.
            for (int k = 0; k < run.Triggers.Length; ++k)
            {
                Assert.Equal(run.ByWindow.Take(5).Sum(w => w[k]), run.ByWindow[5][k]);
            }
            Assert.Contains(run.Triggers, t => t.Stimulated);
        }

        [Fact]
        public void SeizureExperiments_Chronic_YokedGetsItsPartnersTrains()
        {
            var lines = new List<string>();
            CultureSettings cs = SeizureExperiments.Plastic(0.5, 0.03) with { Seed = 1 };
            var rs = new ResponsiveSettings { TriggerMs = 100, Site = StimulusSite.Whole };
            ChronicRun resp = SeizureExperiments.RunChronic(cs, rs, ChronicGroup.Responsive, null, 1, 20000, 10000, lines.Add);
            ChronicRun yoked = SeizureExperiments.RunChronic(cs with { Seed = 2 }, rs, ChronicGroup.Yoked, resp.Schedule, 1, 20000, 10000, lines.Add);
            ChronicRun none = SeizureExperiments.RunChronic(cs, rs, ChronicGroup.None, null, 1, 20000, 10000);

            Assert.NotEmpty(resp.Schedule);
            Assert.Equal(resp.Schedule, yoked.Schedule);
            Assert.Empty(none.Schedule);
            Assert.Equal(2, resp.Sle.Length);
            Assert.Equal(4, lines.Count);
        }

        [Fact]
        public void ResponsiveSettings_OutOfRange_Throw()
        {
            var net = new CultureNetwork(new CultureSettings { Rows = 8, Cols = 8, Neurons = 300, SynapsesPerNeuron = 40 });
            Assert.Throws<ArgumentException>(() => new ResponsiveStimulator(net, new ResponsiveSettings { TriggerMs = 15 }));
            Assert.Throws<ArgumentException>(() => new ResponsiveStimulator(net, new ResponsiveSettings { StimulatedShare = 1.5 }));
            Assert.Throws<ArgumentException>(() => new ResponsiveStimulator(net, new ResponsiveSettings { Pulses = 0 }));
        }

        [Fact]
        public void PluginLoader_FindsTheEpilepsyProgram()
        {
            var plugins = BrainComputer.Collections.PluginLoader.Load<IBrainProgram>(AppContext.BaseDirectory);
            Assert.Contains(plugins, p => p.Name == "Epilepsy (simulated culture)");
        }

        [Fact]
        public void Window_RunsAndShowsTheBursts()
        {
            Exception? error = null;
            var thread = new Thread(() => { try { RunWindow(); } catch (Exception ex) { error = ex; } });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
            Assert.Null(error);

            static void RunWindow()
            {
                var program = new EpilepsyProgram();
                using var form = new Form { Size = new Size(1200, 800) };
                form.Controls.Add(program.Control);
                form.Show();
                Application.DoEvents();
                IEnumerable<Control> All(Control c) => c.Controls.Cast<Control>().SelectMany(x => All(x).Prepend(x));
                Control[] controls = All(form).ToArray();
                foreach (ComboBox box in controls.OfType<ComboBox>())
                {
                    foreach (object item in box.Items) { Assert.True(TextRenderer.MeasureText(item.ToString(), box.Font).Width < box.Width, $"{item} does not fit"); }
                }
                controls.OfType<ComboBox>().Single(c => c.Items.Contains("Max")).SelectedItem = "Max";
                controls.OfType<Button>().Single(b => b.Text == "Start").PerformClick();
                Label stats = controls.OfType<Label>().Single(l => l.Font.FontFamily.Name == FontFamily.GenericMonospace.Name);
                var clock = System.Diagnostics.Stopwatch.StartNew();
                while (clock.ElapsedMilliseconds < 30000 && !(stats.Text.Contains("Since the start:") && !stats.Text.Contains(": 0 bursts")))
                {
                    Application.DoEvents();
                    Thread.Sleep(20);
                }
                Assert.Contains("Since the start:", stats.Text);
                Assert.DoesNotContain(": 0 bursts", stats.Text);
                using var bitmap = new Bitmap(form.Width, form.Height);
                form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, form.Size));
                bitmap.Save(Path.Combine(Path.GetTempPath(), "bci-epilepsy-window.png"));
                var closing = System.Diagnostics.Stopwatch.StartNew();
                form.Close();
                Assert.InRange(closing.ElapsedMilliseconds, 0, 3000);
            }
        }
    }
}
