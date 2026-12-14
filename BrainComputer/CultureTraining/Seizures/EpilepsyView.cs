using System.Diagnostics;
using System.Globalization;
using DeviceSimulator;
using NeuroInterfaces;

namespace CultureTraining.Seizures
{
    /// <summary>A simulated epileptic culture, its bursts and seizure-like events watched as they come: the Program menu's entry.</summary>
    public sealed class EpilepsyProgram : IBrainProgram
    {
        private EpilepsyControl? _control;

        /// <inheritdoc />
        public string Name => "Epilepsy (simulated culture)";

        /// <inheritdoc />
        public Control Control => _control ??= new EpilepsyControl();
    }

    /// <summary>
    /// The culture's settings above; the electrode array (spikes flash and fade) and its
    /// population activity, electrodes spiking per 10 ms over the last 20 s, in the middle: grey
    /// between bursts, orange in a burst, red once a burst has lasted long enough to be a
    /// seizure-like event; the bursts of the last minute below. The culture runs on a thread of
    /// its own; the window draws what it has done so far some 30 times a second.
    /// </summary>
    public sealed class EpilepsyControl : UserControl
    {
        private const int Rows = 16, Cols = 16, Electrodes = Rows * Cols, BinMs = 10, TraceBins = 2000, SettleMs = 5000;

        // Slow excitation keeps bursts going; slow inhibition holds them back, and weakening it (as in
        // Dravet syndrome) brings seizure-like events: over 8 cultures, 2 min each, GABA 1.5 → 0 SLE/min,
        // 1.0 → ~2, 0.5 → ~15.
        private static readonly (string Name, double Inhibition, double Use, double Recovery, double Nmda, double Tau, double Gaba, double GabaTau)[] Presets =
        {
            ("Fast synapses only", -5, 0.6, 2000, 0, 100, 0, 50),
            ("Healthy", -5, 0.6, 2000, 0.6, 200, 1.5, 50),
            ("Epileptic, mild", -5, 0.6, 2000, 0.6, 200, 1.0, 50),
            ("Epileptic, severe", -5, 0.6, 2000, 0.6, 200, 0.5, 50),
            ("Status epilepticus", -5, 0.6, 2000, 0.8, 200, 0, 50),
        };

        private readonly ComboBox _preset = new() { DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly NumericUpDown _inhibition = new() { Minimum = -30, Maximum = 0, DecimalPlaces = 1, Increment = 0.5m };
        private readonly NumericUpDown _use = new() { Minimum = 0, Maximum = 0.95m, DecimalPlaces = 2, Increment = 0.05m };
        private readonly NumericUpDown _recovery = new() { Minimum = 100, Maximum = 10000, Increment = 100 };
        private readonly NumericUpDown _nmda = new() { Minimum = 0, Maximum = 2, DecimalPlaces = 2, Increment = 0.05m };
        private readonly NumericUpDown _tau = new() { Minimum = 10, Maximum = 1000, Increment = 10 };
        private readonly NumericUpDown _gaba = new() { Minimum = 0, Maximum = 5, DecimalPlaces = 2, Increment = 0.25m };
        private readonly NumericUpDown _gabaTau = new() { Minimum = 2, Maximum = 500, Increment = 5 };
        private readonly ComboBox _plasticity = new() { DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly NumericUpDown _seed = new() { Minimum = 1, Maximum = 100000, Value = 1 };
        private readonly ComboBox _speed = new() { DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly Button _start = new() { Text = "Start", AutoSize = true };
        private readonly Button _reset = new() { Text = "New culture", AutoSize = true };
        private readonly Button _save = new() { Text = "Save culture…", AutoSize = true };
        private readonly Button _load = new() { Text = "Load culture…", AutoSize = true };
        private readonly Canvas _array = new(), _trace = new();
        private readonly Label _stats = new StatsLabel { Dock = DockStyle.Fill, Font = new Font(FontFamily.GenericMonospace, 9), AutoSize = false };
        private readonly System.Windows.Forms.Timer _timer = new() { Interval = 33 };

        private CancellationTokenSource? _cancel;
        private Task? _task;
        private volatile bool _paused;
        private bool _settingPreset;

        // The culture: advanced by the simulation under _netLock, saved by the window under it.
        private readonly object _netLock = new();
        private CultureNetwork? _net;
        // The window waiting for _netLock: the simulation lets it in before its next step.
        private int _windowWaiting;

        // Shared with the simulation thread, under _lock (held only to copy).
        private readonly object _lock = new();
        private readonly int[] _spikes = new int[Electrodes];
        private readonly int[] _bins = new int[TraceBins];
        private readonly byte[] _kinds = new byte[TraceBins];
        private long _binCount;
        private int _high = 1;
        private string _status = "Press Start.", _minute = "", _total = "";

        // The window's own copy.
        private readonly double[] _activity = new double[Electrodes];
        private readonly int[] _viewBins = new int[TraceBins];
        private readonly byte[] _viewKinds = new byte[TraceBins];
        private long _viewCount;

        // Read by the simulation thread; set on the UI thread.
        private double _speedFactor = 3;
        private int _speedChanged;

        /// <summary>Make the window's content.</summary>
        public EpilepsyControl()
        {
            Dock = DockStyle.Fill;
            _preset.Items.AddRange(Presets.Select(p => (object)p.Name).Append("Custom").ToArray());
            _plasticity.Items.AddRange(new object[] { "Fixed weights", "Weak STDP (0.01, once)", "STDP (Izhikevich 2006)" });
            _plasticity.SelectedIndex = 0;
            _speed.Items.AddRange(new object[] { "×1", "×3", "×10", "×30", "Max" });
            _speed.SelectedIndex = 1;
            _speed.SelectedIndexChanged += (_, _) =>
            {
                Volatile.Write(ref _speedFactor, _speed.SelectedIndex switch { 0 => 1, 1 => 3, 2 => 10, 3 => 30, _ => double.PositiveInfinity });
                Interlocked.Exchange(ref _speedChanged, 1);
            };
            _preset.SelectedIndexChanged += (_, _) => ApplyPreset();
            foreach (NumericUpDown n in new[] { _inhibition, _use, _recovery, _nmda, _tau, _gaba, _gabaTau })
            {
                n.ValueChanged += (_, _) => { if (!_settingPreset) { _preset.SelectedIndex = Presets.Length; } };
            }
            _preset.SelectedIndex = 2;

            var top = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true, Padding = new Padding(4) };
            void Add(string caption, Control c, string tip)
            {
                var label = new Label { Text = caption, AutoSize = true, Margin = new Padding(8, 7, 2, 0) };
                var tt = new ToolTip();
                tt.SetToolTip(label, tip);
                tt.SetToolTip(c, tip);
                // Caption and field together, so a narrow window wraps them as one.
                var pair = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
                pair.Controls.Add(label);
                pair.Controls.Add(c);
                top.Controls.Add(pair);
            }
            Add("Culture", _preset, "Ready-made settings: fast synapses only (the default culture), a healthy one with slow excitation held back by slow inhibition, "
                + "epileptic ones with that inhibition weakened (as in Dravet syndrome), and one that never stops.");
            Add("Inhibition", _inhibition, "Weight of an inhibitory synapse (default −5): its 1 ms kick, and what the slow inhibition is a part of.");
            Add("Depression", _use, "Short-term depression: the part of a synapse's resources each spike uses (default 0.6). Less: bursts come more often.");
            Add("Recovery, ms", _recovery, "Short-term depression: how fast the resources come back (default 2000 ms).");
            Add("NMDA", _nmda, "Slow, NMDA-like excitation, as a part of each excitatory spike (0: none). It keeps a burst going: ~0.4 long bursts, ~0.6 seizure-like events, ~0.8 no end.");
            Add("NMDA τ, ms", _tau, "How long the slow excitation lasts (default 100 ms; the presets use 200).");
            Add("GABA", _gaba, "Slow, GABA-like inhibition, as a part of each inhibitory spike (0: none). With NMDA 0.6: 1.5 healthy, 1.0 rare seizure-like events, 0.5 frequent ones.");
            Add("GABA τ, ms", _gabaTau, "How long the slow inhibition lasts (default 20 ms; the presets use 50).");
            Add("Plasticity", _plasticity, "How the excitatory synapses change as it runs.");
            Add("Seed", _seed, "Which culture: equal seeds give equal cultures.");
            Add("Speed", _speed, "Simulated time against real time. Changes at once; the rest takes effect with a new culture.");
            top.Controls.Add(_start);
            top.Controls.Add(_reset);
            top.Controls.Add(_save);
            top.Controls.Add(_load);
            FitToText();

            var split = new SplitContainer { Dock = DockStyle.Fill };
            split.SizeChanged += (_, _) => { if (split.Width > 100) { split.SplitterDistance = split.Width * 2 / 5; } };
            _array.Dock = DockStyle.Fill;
            _trace.Dock = DockStyle.Fill;
            _array.Paint += (_, e) => DrawArray(e.Graphics, _array.ClientRectangle);
            _trace.Paint += (_, e) => DrawTrace(e.Graphics, _trace.ClientRectangle);
            split.Panel1.Controls.Add(_array);
            split.Panel2.Controls.Add(_trace);

            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            // Four lines of the stats' font, whatever the screen's scale; long lines wrap.
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 4 * _stats.Font.Height + 10));
            layout.Controls.Add(top, 0, 0);
            layout.Controls.Add(split, 0, 1);
            layout.Controls.Add(_stats, 0, 2);
            Controls.Add(layout);

            _start.Click += (_, _) => StartOrPause();
            _reset.Click += (_, _) => Restart(run: !_paused && _task != null);
            _save.Click += (_, _) => SaveCulture();
            _load.Click += (_, _) => LoadCulture();
            _timer.Tick += (_, _) => Refresh_();
            _timer.Start();
            Disposed += (_, _) => Stop();
            HandleDestroyed += (_, _) => Stop();
        }

        private void ApplyPreset()
        {
            if (_preset.SelectedIndex < 0 || _preset.SelectedIndex >= Presets.Length) { return; }
            var p = Presets[_preset.SelectedIndex];
            _settingPreset = true;
            try
            {
                _inhibition.Value = (decimal)p.Inhibition;
                _use.Value = (decimal)p.Use;
                _recovery.Value = (decimal)p.Recovery;
                _nmda.Value = (decimal)p.Nmda;
                _tau.Value = (decimal)p.Tau;
                _gaba.Value = (decimal)p.Gaba;
                _gabaTau.Value = (decimal)p.GabaTau;
            }
            finally { _settingPreset = false; }
        }

        /// <summary>
        /// Widths from the text they show, in this font on this screen: set in pixels they cut the
        /// text off on a screen scaled up.
        /// </summary>
        private void FitToText()
        {
            int arrows = SystemInformation.VerticalScrollBarWidth + 12;
            int Measure(string text) => TextRenderer.MeasureText(text, Font).Width;
            foreach (ComboBox box in new[] { _preset, _plasticity, _speed })
            {
                box.Width = box.Items.Cast<object>().Max(i => Measure(i.ToString() ?? "")) + arrows;
            }
            foreach (NumericUpDown number in new[] { _inhibition, _use, _recovery, _nmda, _tau, _gaba, _gabaTau, _seed })
            {
                string widest = Math.Max(Math.Abs(number.Minimum), number.Maximum).ToString(CultureInfo.InvariantCulture);
                number.Width = Measure("-" + new string('0', widest.Length + number.DecimalPlaces + 1)) + arrows;
            }
        }

        /// <inheritdoc />
        protected override void OnFontChanged(EventArgs e)
        {
            base.OnFontChanged(e);
            FitToText();
        }

        /// <inheritdoc />
        protected override void OnDpiChangedAfterParent(EventArgs e)
        {
            base.OnDpiChangedAfterParent(e);
            FitToText();
        }

        private CultureSettings Culture()
        {
            var s = new CultureSettings
            {
                Rows = Rows, Cols = Cols, Seed = (int)_seed.Value,
                InhibitoryWeight = (double)_inhibition.Value,
                DepressionUse = (double)_use.Value,
                DepressionRecoveryMs = (double)_recovery.Value,
                NmdaRatio = (double)_nmda.Value,
                NmdaTauMs = (double)_tau.Value,
                GabaRatio = (double)_gaba.Value,
                GabaTauMs = (double)_gabaTau.Value,
            };
            return _plasticity.SelectedIndex switch
            {
                0 => s with { Plasticity = PlasticityRule.None },
                1 => s with { Plasticity = PlasticityRule.Stdp, StdpAmplitude = 0.01, StdpCarryOver = 0, StdpDriftPerSecond = 0 },
                _ => s with { Plasticity = PlasticityRule.Stdp },
            };
        }

        private void StartOrPause()
        {
            if (_task == null) { Restart(run: true); return; }
            _paused = !_paused;
            _start.Text = _paused ? "Continue" : "Pause";
        }

        private void Stop()
        {
            _cancel?.Cancel();
            try { _task?.Wait(2000); } catch (AggregateException) { }
            _task = null;
        }

        private void Restart(bool run, CultureNetwork? loaded = null)
        {
            Stop();
            CultureSettings culture = Culture();
            lock (_netLock) { _net = null; }
            lock (_lock)
            {
                Array.Clear(_spikes);
                Array.Clear(_bins);
                Array.Clear(_kinds);
                _binCount = 0;
                _status = "Making the culture…";
                _minute = _total = "";
            }
            Array.Clear(_activity);
            _paused = !run;
            _start.Text = run ? "Pause" : "Continue";
            var cancel = new CancellationTokenSource();
            _cancel = cancel;
            _task = Task.Run(() => Simulate(culture, loaded, cancel.Token));
        }

        private void Simulate(CultureSettings culture, CultureNetwork? loaded, CancellationToken cancel)
        {
            try
            {
                CultureNetwork net = loaded ?? new CultureNetwork(culture);
                if (loaded == null)
                {
                    lock (_lock) { _status = "Letting it settle…"; }
                    net.Advance(SettleMs);
                }
                lock (_netLock) { _net = net; }
                var tracker = new BurstTracker(Electrodes, BinMs);
                lock (_lock) { _high = tracker.High; }
                var recent = new Queue<ElectrodeSpike>();
                var active = new HashSet<int>();
                long start = net.TimeMs, nextStats = start + 1000, longest = 0;
                var clock = Stopwatch.StartNew();
                long anchorSim = net.TimeMs;
                double anchorReal = 0;
                bool wasPaused = false;

                while (!cancel.IsCancellationRequested)
                {
                    if (_paused) { wasPaused = true; Thread.Sleep(20); continue; }
                    double speed = Volatile.Read(ref _speedFactor);
                    if (wasPaused || Interlocked.Exchange(ref _speedChanged, 0) == 1)
                    {
                        wasPaused = false;
                        anchorSim = net.TimeMs;
                        anchorReal = clock.Elapsed.TotalMilliseconds;
                    }
                    if (!double.IsPositiveInfinity(speed) && net.TimeMs - anchorSim >= (clock.Elapsed.TotalMilliseconds - anchorReal) * speed)
                    {
                        Thread.Sleep(1);
                        continue;
                    }
                    while (Volatile.Read(ref _windowWaiting) > 0) { Thread.Sleep(1); }

                    IReadOnlyList<ElectrodeSpike> seen;
                    lock (_netLock) { seen = net.Advance(BinMs); }
                    active.Clear();
                    foreach (ElectrodeSpike s in seen) { active.Add(s.Channel); recent.Enqueue(s); }
                    tracker.Add(active.Count);
                    if (tracker.InBurst) { longest = Math.Max(longest, tracker.BurstMs); }
                    long now = net.TimeMs;
                    while (recent.Count > 0 && recent.Peek().TimeMs < now - 60000) { recent.Dequeue(); }

                    string? minute = null;
                    if (now >= nextStats)
                    {
                        nextStats += 1000;
                        long from = Math.Max(start, now - 60000);
                        minute = (now - from >= 60000 ? "Last minute: " : $"Last {(now - from) / 1000} s: ")
                            + BurstStats.Of(recent, Electrodes, from, now - from).Describe();
                    }
                    lock (_lock)
                    {
                        foreach (ElectrodeSpike s in seen) { ++_spikes[s.Channel]; }
                        int k = (int)(_binCount % TraceBins);
                        _bins[k] = active.Count;
                        _kinds[k] = (byte)(tracker.Seizure ? 2 : tracker.InBurst ? 1 : 0);
                        ++_binCount;
                        _status = string.Format(CultureInfo.InvariantCulture, "{0:0.0} min | {1}", (now - start) / 60000.0, net.Settings);
                        _total = string.Format(CultureInfo.InvariantCulture, "Since the start: {0} bursts, {1} seizure-like (≥{2:0} ms), longest {3:0.0} s{4}",
                            tracker.Bursts, tracker.Seizures, BurstStats.SeizureMs, longest / 1000.0,
                            tracker.Seizure ? $" | SEIZURE going on, {tracker.BurstMs / 1000.0:0.0} s" : "");
                        if (minute != null) { _minute = minute; }
                    }
                }
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                lock (_lock) { _status = ex.Message; }
            }
        }

        /// <summary>The window's turn at _netLock: the simulation stops before its next step and lets it in.</summary>
        private T WithCulture<T>(Func<CultureNetwork?, T> action)
        {
            Interlocked.Increment(ref _windowWaiting);
            try { lock (_netLock) { return action(_net); } }
            finally { Interlocked.Decrement(ref _windowWaiting); }
        }

        private void SaveCulture()
        {
            using var dialog = new SaveFileDialog { Filter = "Culture (*.culture)|*.culture", FileName = "epileptic.culture" };
            bool wasPaused = _paused;
            _paused = true;
            try
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) { return; }
                bool saved = WithCulture(net =>
                {
                    if (net == null) { return false; }
                    net.Save(dialog.FileName);
                    return true;
                });
                if (!saved) { MessageBox.Show(this, "No culture yet.", "Save culture"); }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                MessageBox.Show(this, ex.Message, "Save culture", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally { _paused = wasPaused; }
        }

        /// <summary>Load a saved culture: its settings fill the window, and it runs on from where it was.</summary>
        private void LoadCulture()
        {
            using var dialog = new OpenFileDialog { Filter = "Culture (*.culture)|*.culture|All files (*.*)|*.*" };
            if (dialog.ShowDialog(this) != DialogResult.OK) { return; }
            CultureNetwork net;
            try
            {
                net = CultureNetwork.Load(dialog.FileName);
                if (net.Rows != Rows || net.Cols != Cols) { throw new InvalidDataException($"The culture is on {net.Rows}×{net.Cols} electrodes; this window shows {Rows}×{Cols}."); }
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException or ArgumentException)
            {
                MessageBox.Show(this, ex.Message, "Load culture", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            CultureSettings s = net.Settings;
            static decimal Fit(NumericUpDown n, double x) => Math.Clamp((decimal)x, n.Minimum, n.Maximum);
            _settingPreset = true;
            try
            {
                _inhibition.Value = Fit(_inhibition, s.InhibitoryWeight);
                _use.Value = Fit(_use, s.DepressionUse);
                _recovery.Value = Fit(_recovery, s.DepressionRecoveryMs);
                _nmda.Value = Fit(_nmda, s.NmdaRatio);
                _tau.Value = Fit(_tau, s.NmdaTauMs);
                _gaba.Value = Fit(_gaba, s.GabaRatio);
                _gabaTau.Value = Fit(_gabaTau, s.GabaTauMs);
                _seed.Value = Fit(_seed, s.Seed);
            }
            finally { _settingPreset = false; }
            _preset.SelectedIndex = Presets.Length;
            _plasticity.SelectedIndex = s.Plasticity == PlasticityRule.None ? 0 : s.StdpAmplitude < 0.1 ? 1 : 2;
            Restart(run: true, loaded: net);
        }

        private readonly int[] _taken = new int[Electrodes];

        private void Refresh_()
        {
            string text;
            lock (_lock)
            {
                Array.Copy(_spikes, _taken, Electrodes);
                Array.Clear(_spikes);
                Array.Copy(_bins, _viewBins, TraceBins);
                Array.Copy(_kinds, _viewKinds, TraceBins);
                _viewCount = _binCount;
                text = _status + Environment.NewLine + _minute + Environment.NewLine + _total;
            }
            for (int ch = 0; ch < Electrodes; ++ch) { _activity[ch] = 0.85 * _activity[ch] + _taken[ch]; }
            _stats.Text = text;
            _array.Invalidate();
            _trace.Invalidate();
        }

        private void DrawArray(Graphics g, Rectangle bounds)
        {
            g.Clear(Color.FromArgb(24, 24, 28));
            float cell = Math.Max(4, Math.Min((bounds.Width - 20) / (float)Cols, (bounds.Height - 20 - Font.Height) / (float)Rows));
            float x0 = 10, y0 = 10;
            for (int ch = 0; ch < Electrodes; ++ch)
            {
                int r = ch / Cols, c = ch % Cols;
                double a = Math.Min(1, _activity[ch] / 3);
                using var b = new SolidBrush(Blend(Color.FromArgb(40, 40, 44), Color.White, a));
                g.FillRectangle(b, x0 + c * cell + 1, y0 + r * cell + 1, cell - 2, cell - 2);
            }
            g.DrawString("white: spikes on the electrode", Font, Brushes.Gray, x0, y0 + Rows * cell + 4);
        }

        private void DrawTrace(Graphics g, Rectangle bounds)
        {
            g.Clear(Color.FromArgb(24, 24, 28));
            float line = Font.Height;
            var plot = new RectangleF(10, 10 + line, Math.Max(10, bounds.Width - 20), Math.Max(10, bounds.Height - 30 - 2 * line));
            g.DrawRectangle(Pens.DimGray, plot.X, plot.Y, plot.Width, plot.Height);
            g.DrawString("electrodes spiking per 10 ms, last 20 s — grey: quiet, orange: burst, red: seizure-like (≥ 0.5 s)",
                Font, Brushes.Gray, plot.X, 6);
            int high;
            lock (_lock) { high = _high; }
            float Y(double v) => plot.Bottom - (float)(v / Electrodes * plot.Height);
            using (var dash = new Pen(Color.DimGray) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dash })
            {
                g.DrawLine(dash, plot.X, Y(high), plot.Right, Y(high));
            }

            // Newest on the right; each pixel column the busiest of its bins.
            long count = _viewCount;
            int shown = (int)Math.Min(count, TraceBins);
            int columns = Math.Max(1, (int)plot.Width);
            Brush[] brushes = { Brushes.Gray, Brushes.Orange, Brushes.Red };
            for (int x = 0; x < columns; ++x)
            {
                int b0 = x * TraceBins / columns, b1 = Math.Max(b0 + 1, (x + 1) * TraceBins / columns);
                int peak = -1, kind = 0;
                for (int b = b0; b < b1; ++b)
                {
                    int age = TraceBins - 1 - b;        // bins back from the newest
                    if (age >= shown) { continue; }
                    int k = (int)((count - 1 - age) % TraceBins);
                    if (_viewBins[k] > peak) { peak = _viewBins[k]; }
                    kind = Math.Max(kind, _viewKinds[k]);
                }
                if (peak <= 0) { continue; }
                float top = Y(peak);
                g.FillRectangle(brushes[kind], plot.X + x, top, 1, plot.Bottom - top);
            }
            g.DrawString("−20 s", Font, Brushes.Gray, plot.X, plot.Bottom + 2);
            SizeF now = g.MeasureString("now", Font);
            g.DrawString("now", Font, Brushes.Gray, plot.Right - now.Width, plot.Bottom + 2);
        }

        private static Color Blend(Color a, Color b, double t) => Color.FromArgb(
            (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));

        /// <summary>Text redrawn often: drawn off screen and shown whole.</summary>
        private sealed class StatsLabel : Label
        {
            public StatsLabel()
            {
                DoubleBuffered = true;
                ResizeRedraw = true;
            }
        }

        /// <summary>A panel that draws without flicker.</summary>
        private sealed class Canvas : Panel
        {
            public Canvas()
            {
                DoubleBuffered = true;
                ResizeRedraw = true;
            }
        }
    }
}
