using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Globalization;
using DeviceSimulator;
using NeuroInterfaces;
using SpikeDetectorRMS;

namespace CultureTraining
{
    /// <summary>Pong played by a simulated culture, watched as it plays: the Program menu's entry.</summary>
    public sealed class PongProgram : IBrainProgram
    {
        private PongControl? _control;

        /// <inheritdoc />
        public string Name => "Pong (simulated culture)";

        /// <inheritdoc />
        public Control Control => _control ??= new PongControl();
    }

    /// <summary>
    /// A culture between the program and the game that remembers what passed: the spikes on
    /// each electrode and the electrodes pulsed, for drawing.
    /// </summary>
    internal sealed class RecordingLoop(IClosedLoop inner) : IWrappingLoop
    {
        public IClosedLoop Inner => inner;
        public int Rows => inner.Rows;
        public int Cols => inner.Cols;
        public long TimeMs => inner.TimeMs;

        /// <summary>Spikes per electrode since the last <see cref="Take"/>.</summary>
        public readonly int[] Spikes = new int[inner.Rows * inner.Cols];

        /// <summary>Pulses per electrode since the last <see cref="Take"/>.</summary>
        public readonly int[] Pulses = new int[inner.Rows * inner.Cols];

        public IReadOnlyList<ElectrodeSpike> Advance(int ms)
        {
            IReadOnlyList<ElectrodeSpike> seen = inner.Advance(ms);
            foreach (ElectrodeSpike s in seen) { ++Spikes[s.Channel]; }
            return seen;
        }

        public void Stimulate(IReadOnlyCollection<int> channels)
        {
            foreach (int ch in channels) { ++Pulses[ch]; }
            inner.Stimulate(channels);
        }

        /// <summary>Copy the counts out and clear them.</summary>
        public void Take(int[] spikes, int[] pulses)
        {
            Array.Copy(Spikes, spikes, Spikes.Length);
            Array.Copy(Pulses, pulses, Pulses.Length);
            Array.Clear(Spikes);
            Array.Clear(Pulses);
        }
    }

    /// <summary>
    /// The game on the left, the electrode array on the right (spikes flash and fade, pulses ring
    /// yellow), the culture's settings above and how it plays below. The culture runs on a thread
    /// of its own; the window draws what it has done so far some 30 times a second.
    /// </summary>
    public sealed class PongControl : UserControl
    {
        private const int Rows = 16, Cols = 16, SettleMs = 5000;

        private readonly NumericUpDown _layers = new() { Minimum = 1, Maximum = 5, Value = 1, Width = 45 };
        private readonly ComboBox _plasticity = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 190 };
        private readonly NumericUpDown _planted = new() { Minimum = 0, Maximum = 10, Value = 0, Width = 45 };
        private readonly CheckBox _wrongWay = new() { Text = "wrong way", AutoSize = true };
        private readonly CheckBox _throughSignal = new() { Text = "through the signal", AutoSize = true };
        private readonly ComboBox _condition = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 110 };
        private readonly NumericUpDown _seed = new() { Minimum = 1, Maximum = 100000, Value = 1, Width = 60 };
        private readonly ComboBox _speed = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 70 };
        private readonly Button _start = new() { Text = "Start", AutoSize = true };
        private readonly Button _reset = new() { Text = "New culture", AutoSize = true };
        private readonly Button _save = new() { Text = "Save culture…", AutoSize = true };
        private readonly Button _load = new() { Text = "Load culture…", AutoSize = true };
        private readonly Button _saveSession = new() { Text = "Save session (NWB)…", AutoSize = true };
        private readonly Canvas _field = new(), _array = new();
        private readonly Label _stats = new StatsLabel { Dock = DockStyle.Fill, Font = new Font(FontFamily.GenericMonospace, 9), AutoSize = false };
        private readonly System.Windows.Forms.Timer _timer = new() { Interval = 33 };

        private readonly object _lock = new();

        // The window waiting for _lock: the simulation lets it in before its next tick. Without this a
        // simulation slower than the speed asked for (through the signal) takes the lock back at once,
        // tick after tick, and the window hangs waiting.
        private int _windowWaiting;
        private CancellationTokenSource? _cancel;
        private Task? _task;
        private volatile bool _paused;

        // Shared with the simulation thread, under _lock.
        private CultureNetwork? _net;
        private RecordingLoop? _loop;
        private StreamLoop? _live;
        private PongLog? _session;
        private PongCondition _playing;
        private NwbFormat.NwbInfo? _nwbInfo;
        private PongGame? _game;
        private PongSettings _settings = PongSettings.For(Rows, Cols);
        private long _playFrom;
        private double _signal;
        private readonly double[] _minuteSums = new double[3];
        private readonly List<double> _minuteTracking = new();
        private string _status = "Press Start.";

        // The window's own copy.
        private readonly int[] _spikes = new int[Rows * Cols], _pulses = new int[Rows * Cols];
        private readonly double[] _activity = new double[Rows * Cols], _ring = new double[Rows * Cols];
        private Snapshot _view = new();
        private long _frameMs, _lastFrameAt = -1;

        private sealed record Snapshot
        {
            public bool Ready { get; init; }
            public double BallX { get; init; } = 1;
            public double BallY { get; init; } = 0.5;
            public double Paddle { get; init; } = 0.5;
            public double PaddleHeight { get; init; } = 0.3;
            public bool Waiting { get; init; }
            public bool HitFlash { get; init; }
            public double Signal { get; init; }
            public double[] MinuteHits { get; init; } = Array.Empty<double>();
            public string Text { get; init; } = "";
        }

        /// <summary>Make the window's content.</summary>
        public PongControl()
        {
            Dock = DockStyle.Fill;
            _plasticity.Items.AddRange(new object[] { "Fixed weights", "STDP (Izhikevich 2006)", "Weak STDP (0.03, once)", "Rewarded STDP" });
            _plasticity.SelectedIndex = 2;
            _condition.Items.AddRange(Enum.GetNames<PongCondition>());
            _condition.SelectedItem = nameof(PongCondition.Feedback);
            _speed.Items.AddRange(new object[] { "×1", "×3", "×10", "×30", "Max" });
            _speed.SelectedIndex = 1;
            _speed.SelectedIndexChanged += (_, _) => Volatile.Write(ref _speedFactor,
                _speed.SelectedIndex switch { 0 => 1, 1 => 3, 2 => 10, 3 => 30, _ => double.PositiveInfinity });

            var top = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true, Padding = new Padding(4) };
            void Add(string caption, Control c, string tip)
            {
                var label = new Label { Text = caption, AutoSize = true, Margin = new Padding(8, 7, 2, 0) };
                var tt = new ToolTip();
                tt.SetToolTip(label, tip);
                tt.SetToolTip(c, tip);
                top.Controls.Add(label);
                top.Controls.Add(c);
            }
            Add("Layers", _layers, "Layers of 1000 neurons each over the 16×16 array; only the lowest is seen and stimulated.");
            Add("Plasticity", _plasticity, "How the excitatory synapses change while it plays.");
            Add("Planted", _planted, "Positive control: synapses from the ball's electrodes to the region that moves the paddle towards it made this much stronger.");
            top.Controls.Add(_wrongWay);
            Add("Feedback", _condition, "Feedback: predictable pulses after a hit, random ones after a miss (Kagan et al. 2022). NoFeedback: only the ball. Silent: no pulses at all.");
            top.Controls.Add(_throughSignal);
            new ToolTip().SetToolTip(_throughSignal, "Play as through a real device: the culture's raw signal is made live, spikes are found in it online (RMS), "
                + "and the pulses go through the stream with their artifacts. Slower; takes effect with a new culture.");
            Add("Seed", _seed, "Which culture: equal seeds give equal cultures.");
            Add("Speed", _speed, "Simulated time against real time. Changes at once; the rest takes effect with a new culture.");
            top.Controls.Add(_start);
            top.Controls.Add(_reset);
            top.Controls.Add(_save);
            top.Controls.Add(_load);
            top.Controls.Add(_saveSession);
            FitToText();

            var split = new SplitContainer { Dock = DockStyle.Fill };
            split.SizeChanged += (_, _) => { if (split.Width > 100) { split.SplitterDistance = split.Width / 2; } };
            _field.Dock = DockStyle.Fill;
            _array.Dock = DockStyle.Fill;
            _field.Paint += (_, e) => DrawField(e.Graphics, _field.ClientRectangle);
            _array.Paint += (_, e) => DrawArray(e.Graphics, _array.ClientRectangle);
            split.Panel1.Controls.Add(_field);
            split.Panel2.Controls.Add(_array);

            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
            // The whole width, fixed: an autosized column follows the stats' text, and the window would lay itself out anew every frame.
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            // Four lines of the stats' font, whatever the screen's scale; long lines wrap into the fourth.
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 4 * _stats.Font.Height + 10));
            layout.Controls.Add(top, 0, 0);
            layout.Controls.Add(split, 0, 1);
            layout.Controls.Add(_stats, 0, 2);
            Controls.Add(layout);

            _save.Click += (_, _) => SaveCulture();
            _load.Click += (_, _) => LoadCulture();
            _saveSession.Click += async (_, _) => await SaveSessionAsync();
            _start.Click += (_, _) => StartOrPause();
            _reset.Click += (_, _) => Restart(run: !_paused && _task != null);
            _timer.Tick += (_, _) => Refresh_();
            _timer.Start();
            Disposed += (_, _) => Stop();
            HandleDestroyed += (_, _) => Stop();
        }

        /// <summary>
        /// Widths from the text they show, in this font on this screen: set in pixels they cut the
        /// text off on a screen scaled up.
        /// </summary>
        private void FitToText()
        {
            int arrows = SystemInformation.VerticalScrollBarWidth + 12;
            int Measure(string text) => TextRenderer.MeasureText(text, Font).Width;
            foreach (ComboBox box in new[] { _plasticity, _condition, _speed })
            {
                box.Width = box.Items.Cast<object>().Max(i => Measure(i.ToString() ?? "")) + arrows;
            }
            foreach (NumericUpDown number in new[] { _layers, _planted, _seed })
            {
                number.Width = Measure(new string('0', number.Maximum.ToString(CultureInfo.InvariantCulture).Length)) + arrows;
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

        /// <summary>Take _lock from the window: the simulation stops before its next tick and lets it in.</summary>
        private void Locked(Action action)
        {
            using (WindowTurn())
            lock (_lock) { action(); }
        }

        /// <summary>The window's turn at _lock: until disposed, the simulation waits before its next tick.</summary>
        private IDisposable WindowTurn()
        {
            Interlocked.Increment(ref _windowWaiting);
            return new Turn(this);
        }

        private sealed class Turn(PongControl owner) : IDisposable
        {
            private int _done;

            public void Dispose()
            {
                if (Interlocked.Exchange(ref _done, 1) == 0) { owner.EndTurn(); }
            }
        }

        private void EndTurn() => Interlocked.Decrement(ref _windowWaiting);

        private CultureSettings Culture()
        {
            int layers = (int)_layers.Value;
            var s = new CultureSettings { Rows = Rows, Cols = Cols, Layers = layers, Neurons = 1000 * layers, Seed = (int)_seed.Value };
            return _plasticity.SelectedIndex switch
            {
                0 => s with { Plasticity = PlasticityRule.None },
                1 => s with { Plasticity = PlasticityRule.Stdp },
                2 => s with { Plasticity = PlasticityRule.Stdp, StdpAmplitude = 0.03, StdpCarryOver = 0, StdpDriftPerSecond = 0 },
                _ => s with { Plasticity = PlasticityRule.RewardedStdp },
            };
        }

        // Read by the simulation thread; set on the UI thread.
        private double _speedFactor = 3;

        private double Speed => Volatile.Read(ref _speedFactor);

        /// <summary>
        /// Save the culture as trained so far (its synapses, not the game), to load it later and
        /// watch it play or train it further.
        /// </summary>
        private void SaveCulture()
        {
            using var dialog = new SaveFileDialog { Filter = "Culture (*.culture)|*.culture", FileName = "culture.culture" };
            bool wasPaused = _paused;
            _paused = true;
            try
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) { return; }
                bool saved = false;
                Locked(() =>
                {
                    if (_net == null) { return; }
                    _net.Save(dialog.FileName);
                    saved = true;
                });
                if (!saved) { MessageBox.Show(this, "No culture yet.", "Save culture"); }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                MessageBox.Show(this, ex.Message, "Save culture", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally { _paused = wasPaused; }
        }

        /// <summary>Load a saved culture: its settings fill the window, and it plays on from where it was.</summary>
        private void LoadCulture()
        {
            using var dialog = new OpenFileDialog { Filter = "Culture (*.culture)|*.culture|All files (*.*)|*.*" };
            if (dialog.ShowDialog(this) != DialogResult.OK) { return; }
            CultureNetwork net;
            try
            {
                net = CultureNetwork.Load(dialog.FileName);
                if (net.Rows != Rows || net.Cols != Cols) { throw new InvalidDataException($"The culture is on {net.Rows}×{net.Cols} electrodes; the game needs {Rows}×{Cols}."); }
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException or ArgumentException)
            {
                MessageBox.Show(this, ex.Message, "Load culture", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            CultureSettings s = net.Settings;
            _layers.Value = Math.Clamp(s.Layers, (int)_layers.Minimum, (int)_layers.Maximum);
            _seed.Value = Math.Clamp(s.Seed, (int)_seed.Minimum, (int)_seed.Maximum);
            _plasticity.SelectedIndex = s.Plasticity switch
            {
                PlasticityRule.None => 0,
                PlasticityRule.RewardedStdp => 3,
                _ => s.StdpAmplitude < 0.1 ? 2 : 1,
            };
            _planted.Value = 0;
            Restart(run: true, loaded: net);
        }

        /// <summary>
        /// Save the session so far as NWB: the spikes the electrodes saw, the pulses and what each
        /// was for, the ball, paddle and motor signal tick by tick, the hits and rallies.
        /// </summary>
        private async Task SaveSessionAsync()
        {
            NwbFormat.NwbClosedLoopSession? content = null;
            bool any = false;
            Locked(() => any = _session != null && _net != null);
            if (!any) { MessageBox.Show(this, "No session yet: press Start.", "Save session"); return; }
            bool wasPaused = _paused;
            _paused = true;
            try
            {
                using var dialog = new SaveFileDialog { Filter = "Neurodata Without Borders (*.nwb)|*.nwb", FileName = "pong.nwb" };
                if (dialog.ShowDialog(this) != DialogResult.OK) { return; }
                NwbFormat.NwbInfo info = _nwbInfo ?? new NwbFormat.NwbInfo
                {
                    SessionDescription = "Pong played by a simulated culture",
                    DeviceName = "simulated array",
                    Location = "simulated culture",
                };
                info.Identifier = "";
                info.SessionStart = DateTimeOffset.Now;
                if (!NwbFormat.NwbInfoDialog.Edit(this, info)) { return; }
                _nwbInfo = info;
                Locked(() =>
                {
                    if (_session != null && _net != null) { content = _session.ToNwb(_settings, _playing, _net.Settings); }
                });
                if (content is not { } session) { return; }
                string file = dialog.FileName;
                UseWaitCursor = true;
                await Task.Run(() => NwbFormat.NwbExport.ExportSession(session, file, info));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
            {
                MessageBox.Show(this, ex.Message, "Save session", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                UseWaitCursor = false;
                _paused = wasPaused;
            }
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
            PongCondition condition = Enum.Parse<PongCondition>((string)_condition.SelectedItem!);
            double planted = (double)_planted.Value;
            bool wrong = _wrongWay.Checked;
            bool throughSignal = _throughSignal.Checked;
            int seed = (int)_seed.Value;
            Locked(() =>
            {
                _net = null; _game = null; _loop = null; _session = null; _live = null;
                _minuteTracking.Clear();
                Array.Clear(_minuteSums);
                _status = "Making the culture…";
            });
            Array.Clear(_activity);
            Array.Clear(_ring);
            _paused = !run;
            _start.Text = run ? "Pause" : "Continue";
            var cancel = new CancellationTokenSource();
            _cancel = cancel;
            _task = Task.Run(() => Simulate(culture, loaded, condition, planted, wrong, throughSignal, seed, cancel.Token));
        }

        private void Simulate(CultureSettings culture, CultureNetwork? loaded, PongCondition condition, double planted, bool wrong, bool throughSignal,
            int seed, CancellationToken cancel)
        {
            StreamLoop? live = null;
            try
            {
                PongSettings settings = PongSettings.For(Rows, Cols) with { Seed = seed };
                CultureNetwork net;
                if (loaded != null)
                {
                    // A saved culture goes on as it was: nothing planted, no settling.
                    net = loaded;
                }
                else
                {
                    net = new CultureNetwork(culture);
                    if (planted > 0) { PongExperiment.Plant(planted, wrong)(net, settings); }
                    lock (_lock) { _status = "Letting it settle…"; }
                    net.Advance(SettleMs);
                }
                IClosedLoop played = net;
                if (throughSignal)
                {
                    // The culture as a device would show it: its signal made millisecond by millisecond, spikes found in it.
                    var signal = new SimulatorSettings { DurationS = 7 * 24 * 3600.0, Seed = seed, SpikeAmplitudeUv = 150 };
                    var stream = new CultureStream(signal, net, speed: 0, chunkMs: 1, keep: false);
                    var rms = RmsSettings.FromUserUnits(5, windowMs: 3, blockWindows: 100, prePostRatio: 0.5, stream.Format.SamplingRate, cutoffHz: 300);
                    live = new StreamLoop(stream, new OnlineRmsDetector(rms, stream.Format), cancel: cancel);
                    played = live;
                }
                // The session keeps everything from here on, for an NWB file.
                var session = new PongLog(played);
                if (live != null) { session.SpikeSource = () => live.Description; }
                var loop = new RecordingLoop(session);
                var game = new PongGame(loop, settings, condition);
                session.Attach(game);
                double sxy = 0, sxx = 0, syy = 0;
                long minuteEnd = net.TimeMs + 60000;
                game.Ticked += (_, y, signal) =>
                {
                    // Under _lock: Tick runs in it.
                    _signal = 0.8 * _signal + 0.2 * signal;
                    double a = 0.5 - y;
                    sxy += a * signal; sxx += a * a; syy += signal * signal;
                    if (net.TimeMs >= minuteEnd)
                    {
                        _minuteTracking.Add(sxx > 0 && syy > 0 ? sxy / Math.Sqrt(sxx * syy) : double.NaN);
                        sxy = sxx = syy = 0;
                        minuteEnd += 60000;
                    }
                };
                lock (_lock)
                {
                    _net = net; _loop = loop; _game = game; _session = session; _live = live; _playing = condition; _settings = settings; _playFrom = net.TimeMs;
                    _status = "";
                }

                var clock = Stopwatch.StartNew();
                double simulated = 0;
                while (!cancel.IsCancellationRequested)
                {
                    if (_paused) { Thread.Sleep(20); clock.Restart(); simulated = 0; continue; }
                    double speed = Speed;
                    if (!double.IsInfinity(speed) && simulated / speed > clock.Elapsed.TotalMilliseconds)
                    {
                        Thread.Sleep(1);
                        continue;
                    }
                    if (Volatile.Read(ref _windowWaiting) > 0)
                    {
                        var spin = new SpinWait();
                        // No Sleep(1) while spinning: on Windows it can last 15 ms, some 30 times a second.
                        while (Volatile.Read(ref _windowWaiting) > 0 && !cancel.IsCancellationRequested) { spin.SpinOnce(sleep1Threshold: -1); }
                    }
                    lock (_lock) { game.Tick(); }
                    simulated += settings.TickMs;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                lock (_lock) { _status = "Failed: " + ex.Message; _game = null; }
            }
            finally
            {
                lock (_lock) { live?.Dispose(); }
            }
        }

        /// <summary>Take what the culture did since the last frame and draw it.</summary>
        private void Refresh_()
        {
            Snapshot view;
            using (WindowTurn())
            lock (_lock)
            {
                if (_game == null || _loop == null || _net == null)
                {
                    view = new Snapshot { Text = _status };
                    _frameMs = 0;
                    _lastFrameAt = -1;
                }
                else
                {
                    _loop.Take(_spikes, _pulses);
                    long now = _net.TimeMs;
                    _frameMs = _lastFrameAt < 0 || now < _lastFrameAt ? 0 : now - _lastFrameAt;
                    _lastFrameAt = now;
                    PongResult r = _game.Result;
                    int minutes = (int)((now - _playFrom) / 60000);
                    double[] minuteHits = Enumerable.Range(Math.Max(0, minutes - 30), Math.Min(minutes, 30))
                        .Select(m => r.HitShare(_playFrom + m * 60000L, _playFrom + (m + 1) * 60000L)).ToArray();
                    double lastTracking = _minuteTracking.Count == 0 ? double.NaN : _minuteTracking[^1];
                    double meanTracking = _minuteTracking.Where(x => !double.IsNaN(x)).DefaultIfEmpty(double.NaN).Average();
                    double rate = _net.TotalSpikes / (now / 1000.0) / _net.NeuronCount;
                    long lastHit = r.HitTimes.Count == 0 ? long.MinValue : r.HitTimes[^1];
                    view = new Snapshot
                    {
                        Ready = true,
                        BallX = _game.Ball.X, BallY = _game.Ball.Y, Paddle = _game.Paddle, PaddleHeight = _settings.PaddleHeight,
                        Waiting = _game.Waiting, HitFlash = now - lastHit < 300, Signal = _signal, MinuteHits = minuteHits,
                        Text = string.Format(CultureInfo.InvariantCulture,
                            "played {0:0.0} min   hits {1}   misses {2}   hit share: last 2 min {3:0.00}, all {4:0.00}   mean rally {5:0.00}\n" +
                            "tracking (motor signal vs ball height): last minute {6:+0.000;-0.000}, mean {7:+0.000;-0.000}   rate {8:0.0} Hz   {9}",
                            (now - _playFrom) / 60000.0, r.HitTimes.Count, r.Rallies.Count,
                            r.HitShare(now - 120000, now), r.HitShare(_playFrom, now), r.MeanRally(_playFrom, now),
                            lastTracking, meanTracking, rate, _paused ? "(paused)" : "")
                            + (_live == null ? "" : string.Format(CultureInfo.InvariantCulture,
                                "\nthrough the signal: {0:N0} spikes found, {1:N0} dropped as artifacts; spike to game {2:0.0} ms (at most {3:0.0}), pulse delivered after {4:0.0} ms",
                                _live.SpikesFound, _live.SpikesBlanked, _live.MeanLatencyMs, _live.MaxLatencyMs, _live.MeanPulseDelayMs)),
                    };
                }
            }
            // Rate of each electrode, Hz, smoothed over some 100 ms of the culture's time, whatever the speed.
            if (_frameMs > 0)
            {
                double keep = Math.Exp(-_frameMs / 100.0);
                for (int ch = 0; ch < _activity.Length; ++ch)
                {
                    _activity[ch] = keep * _activity[ch] + (1 - keep) * _spikes[ch] * 1000.0 / _frameMs;
                    _ring[ch] = _pulses[ch] > 0 ? 1 : 0.8 * _ring[ch];
                }
            }
            Array.Clear(_spikes);
            Array.Clear(_pulses);
            _view = view;
            _stats.Text = view.Text;
            _field.Invalidate();
            _array.Invalidate();
        }

        private void DrawField(Graphics g, Rectangle bounds)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.FromArgb(24, 24, 28));
            Snapshot v = _view;
            int size = Math.Max(10, Math.Min(bounds.Width - 60, bounds.Height - 70));
            var field = new RectangleF(30, 10, size, size);
            Color back = v.Waiting ? Color.FromArgb(70, 25, 25) : v.HitFlash ? Color.FromArgb(25, 70, 35) : Color.FromArgb(10, 10, 12);
            using (var b = new SolidBrush(back)) { g.FillRectangle(b, field); }
            g.DrawRectangle(Pens.Gray, field.X, field.Y, field.Width, field.Height);
            if (!v.Ready) { return; }

            // Paddle on the left edge, ball inside; y = 0 at the top.
            float ph = (float)(v.PaddleHeight * size);
            var paddle = new RectangleF(field.X - 8, field.Y + (float)(v.Paddle * size) - ph / 2, 8, ph);
            g.FillRectangle(Brushes.White, paddle);
            float r = Math.Max(4, size / 60f);
            float bx = field.X + (float)(v.BallX * size), by = field.Y + (float)(v.BallY * size);
            g.FillEllipse(Brushes.Orange, bx - r, by - r, 2 * r, 2 * r);

            // Motor signal: up above the middle, down below.
            float mid = field.Y + size / 2f, len = (float)Math.Clamp(v.Signal * size / 4, -size / 2.0, size / 2.0);
            using (var b = new SolidBrush(v.Signal > 0 ? Color.SteelBlue : Color.IndianRed))
            {
                g.FillRectangle(b, field.Right + 8, len > 0 ? mid - len : mid, 10, Math.Abs(len));
            }
            g.DrawLine(Pens.Gray, field.Right + 6, mid, field.Right + 20, mid);

            // Hit share minute by minute; the dashed line is chance for this paddle.
            var chart = new RectangleF(field.X, field.Bottom + 8, size, Math.Max(20, bounds.Height - field.Bottom - 14));
            g.DrawRectangle(Pens.DimGray, chart.X, chart.Y, chart.Width, chart.Height);
            using (var dash = new Pen(Color.DimGray) { DashStyle = DashStyle.Dash })
            {
                float cy = chart.Bottom - (float)(v.PaddleHeight * chart.Height);
                g.DrawLine(dash, chart.X, cy, chart.Right, cy);
            }
            float w = chart.Width / 30f;
            for (int k = 0; k < v.MinuteHits.Length; ++k)
            {
                if (double.IsNaN(v.MinuteHits[k])) { continue; }
                float h = (float)(v.MinuteHits[k] * chart.Height);
                g.FillRectangle(Brushes.SeaGreen, chart.X + k * w + 1, chart.Bottom - h, w - 2, h);
            }
            g.DrawString("hit share per minute", Font, Brushes.Gray, chart.X + 2, chart.Y + 2);
        }

        private void DrawArray(Graphics g, Rectangle bounds)
        {
            g.Clear(Color.FromArgb(24, 24, 28));
            PongSettings s = _settings;
            var sensory = new HashSet<int>(s.SensoryChannels);
            var up = new HashSet<int>(s.UpChannels);
            var down = new HashSet<int>(s.DownChannels);
            float cell = Math.Max(4, Math.Min((bounds.Width - 20) / (float)Cols, (bounds.Height - 100) / (float)Rows));
            float x0 = 10, y0 = 10;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            for (int ch = 0; ch < Rows * Cols; ++ch)
            {
                int r = ch / Cols, c = ch % Cols;
                var rect = new RectangleF(x0 + c * cell + 1, y0 + r * cell + 1, cell - 2, cell - 2);
                Color baseColor = sensory.Contains(ch) ? Color.FromArgb(90, 80, 20)
                    : up.Contains(ch) ? Color.FromArgb(25, 40, 75)
                    : down.Contains(ch) ? Color.FromArgb(75, 25, 30)
                    : Color.FromArgb(40, 40, 44);
                // Spikes flash and fade: white at 40 Hz on the electrode.
                double a = Math.Min(1, _activity[ch] / 40);
                Color fill = Blend(baseColor, Color.White, a);
                using (var b = new SolidBrush(fill)) { g.FillRectangle(b, rect); }
                if (_ring[ch] > 0.05)
                {
                    using var pen = new Pen(Color.FromArgb((int)(255 * _ring[ch]), Color.Gold), Math.Max(2, cell / 8));
                    g.DrawEllipse(pen, rect.X - 2, rect.Y - 2, rect.Width + 4, rect.Height + 4);
                }
            }
            float ly = y0 + Rows * cell + 8;
            g.DrawString("blue: moves the paddle up\nred: moves it down\ngold: the ball's electrodes\nwhite: spikes (40 Hz on an electrode)\nyellow rings: pulses",
                Font, Brushes.Gray, x0, ly);
        }

        private static Color Blend(Color a, Color b, double t) => Color.FromArgb(
            (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));

        /// <summary>
        /// The stats, new text some 30 times a second: drawn off screen and shown whole, or the screen
        /// catches it half drawn.
        /// </summary>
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
