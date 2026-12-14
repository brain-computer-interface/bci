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
