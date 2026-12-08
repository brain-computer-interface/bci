using System.Globalization;
using NeuroInterfaces;

namespace BrainComputer
{
    /// <summary>
    /// Live recording from a streaming device: its parameters, an online spike detector (with
    /// the parameters of its own window), Start and Stop, and while it runs the spike rate of
    /// each electrode over the last second and a raster of the last seconds. Stop (or the end
    /// of the stream) closes it with OK: <see cref="Recording"/> holds what was recorded and
    /// <see cref="Channels"/>, <see cref="Peaks"/> the spikes found.
    /// </summary>
    internal sealed class LiveForm : Form
    {
        private readonly string _name;
        private readonly Control _parameters;
        private readonly Func<IBrainStream> _open;
        private readonly IReadOnlyList<IDetectedSpikes> _detectors;
        private readonly ComboBox _detector = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 160 };
        private readonly Button _start = new() { Text = "Start", AutoSize = true };
        private readonly Button _stop = new() { Text = "Stop", AutoSize = true, Enabled = false };
        private readonly Button _cancel = new() { Text = "Close", AutoSize = true };
        private readonly Label _status = new() { AutoSize = true, Text = "Not started." };
        private readonly LiveView _view = new() { Dock = DockStyle.Fill, MinimumSize = new Size(600, 300) };
        private readonly System.Windows.Forms.Timer _timer = new() { Interval = 100 };
        private CancellationTokenSource? _cts;
        private LiveSession? _session;
        private int _taken;
        private bool _closeRequested;

        public LiveForm(IStreamingDevice device, IEnumerable<IDetectedSpikes> detectors)
            : this(device.Name, device.ParametersControl, device.OpenStream, detectors,
                "Stop opens the recording with the spikes found, in the detector's window: then reconstruct the morphology as for any recording.")
        {
        }

        /// <summary>A window for any stream.</summary>
        /// <param name="name">what streams, for the title and messages</param>
        /// <param name="parameters">its parameters, read by <paramref name="open"/></param>
        /// <param name="open">opens the stream (on the UI thread); its exception's message is shown</param>
        /// <param name="detectors">detector plugins; those that detect online are offered</param>
        /// <param name="note">what Stop does, under the buttons</param>
        public LiveForm(string name, Control parameters, Func<IBrainStream> open, IEnumerable<IDetectedSpikes> detectors, string note)
        {
            _name = name;
            _parameters = parameters;
            _open = open;
            _detectors = detectors.Where(d => d is IOnlineDetection).ToArray();
            Text = name + " - live";
            Icon = ControlsUI.AppIcon.Icon;
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(1100, 760);

            _detector.Items.Add("(none)");
            foreach (IDetectedSpikes d in _detectors) { _detector.Items.Add(d.MethodName); }
            _detector.SelectedIndex = _detectors.Count > 0 ? 1 : 0;
            // As wide as its longest name on this screen: a width in pixels cuts it off on a screen scaled up.
            _detector.Width = _detector.Items.Cast<object>().Max(i => TextRenderer.MeasureText(i.ToString(), _detector.Font).Width)
                + SystemInformation.VerticalScrollBarWidth + 12;

            parameters.Dock = DockStyle.None;
            var scroll = new Panel { AutoScroll = true, Dock = DockStyle.Fill };
            scroll.Controls.Add(parameters);

            var side = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, Dock = DockStyle.Fill, WrapContents = false, Padding = new Padding(6) };
            side.Controls.Add(new Label { AutoSize = true, Text = "Online detector (parameters of its window):" });
            side.Controls.Add(_detector);
            var buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            buttons.Controls.Add(_start);
            buttons.Controls.Add(_stop);
            buttons.Controls.Add(_cancel);
            side.Controls.Add(buttons);
            side.Controls.Add(_status);
            side.Controls.Add(new Label
            {
                AutoSize = true,
                MaximumSize = new Size(320, 0),
                Text = note,
            });

            var top = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2 };
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            top.Controls.Add(scroll, 0, 0);
            top.Controls.Add(side, 1, 0);

            var split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, SplitterDistance = 300 };
            split.Panel1.Controls.Add(top);
            split.Panel2.Controls.Add(_view);
            Controls.Add(split);

            // From the top: scrolled to the control that took the focus, the first parameters (duration among them) were out of sight.
            Shown += (s, e) => { _start.Focus(); scroll.AutoScrollPosition = Point.Empty; };
            _start.Click += Start_Click;
            _stop.Click += (s, e) => _cts?.Cancel();
            _cancel.Click += (s, e) => Close();
            _timer.Tick += (s, e) => ShowProgress(final: false);
            FormClosing += (s, e) =>
            {
                if (_cts != null)
                {
                    // Close once the stream has stopped; what it recorded is dropped.
                    _closeRequested = true;
                    _cts.Cancel();
                    e.Cancel = true;
                    return;
                }
                _timer.Dispose();
                // The device's control outlives the window: take it out before the window is disposed.
                scroll.Controls.Remove(parameters);
            };
        }

        /// <summary>What was recorded, once the window has closed with OK.</summary>
        public IBrainRawData? Recording { get; private set; }

        /// <summary>The detector whose window gets the spikes found; null for none.</summary>
        public IDetectedSpikes? Detector { get; private set; }

        /// <summary>Channel of each spike found.</summary>
        public int[] Channels { get; private set; } = Array.Empty<int>();

        /// <summary>Peak sample of each spike found, from the stream's start.</summary>
        public long[] Peaks { get; private set; } = Array.Empty<long>();

        /// <summary>Sample of <see cref="Recording"/> the stream started at: a peak p lies at From + p in it.</summary>
        public long From { get; private set; }

        private async void Start_Click(object? sender, EventArgs e)
        {
            IBrainStream stream;
            IOnlineSpikeDetector? online = null;
            IDetectedSpikes? detector = _detector.SelectedIndex > 0 ? _detectors[_detector.SelectedIndex - 1] : null;
            try
            {
                stream = _open();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, _name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            try
            {
                online = detector is IOnlineDetection d ? d.CreateOnline(stream.Format) : null;
            }
            catch (Exception ex)
            {
                stream.Dispose();
                MessageBox.Show(this, ex.Message, detector!.MethodName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            var session = new LiveSession(stream, online);
            using var cts = new CancellationTokenSource();
            _cts = cts;
            _session = session;
            _taken = 0;
            _view.Start(stream.Format);
            _start.Enabled = false;
            _detector.Enabled = false;
            _parameters.Enabled = false;
            _stop.Enabled = true;
            _timer.Start();
            bool ok = false;
            try
            {
                await Task.Run(() => session.Run(cts.Token));
                ok = true;
            }
            catch (Exception ex)
            {
                Logging.Logging.Instance.LogError($"{_name} live: {ex}");
                MessageBox.Show(this, ex.Message, _name, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                _timer.Stop();
                _cts = null;
                _stop.Enabled = false;
                _start.Enabled = true;
                _detector.Enabled = true;
                _parameters.Enabled = true;
            }
            ShowProgress(final: true);

            try
            {
                if (ok && !_closeRequested && session.Position > 0)
                {
                    Recording = stream.Recorded();
                    From = stream is RecordingStream replay ? replay.From : 0;
                    Detector = online != null ? detector : null;
                    (Channels, Peaks) = session.Found();
                    DialogResult = DialogResult.OK;
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, _name, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                stream.Dispose();
            }
            if (_closeRequested && DialogResult != DialogResult.OK) { DialogResult = DialogResult.Cancel; }
        }

        private void ShowProgress(bool final)
        {
            LiveSession? s = _session;
            if (s == null) { return; }
            OnlineSpike[] fresh = s.SpikesFrom(_taken);
            _taken += fresh.Length;
            _view.Add(fresh, s.Position);
            double seconds = s.Seconds, elapsed = s.Elapsed;
            string delay = s.Detector != null
                ? string.Format(CultureInfo.CurrentCulture, ", each reported ≤ {0:0.#} ms after its peak", 1000.0 * s.Detector.DelaySamples / s.Stream.Format.SamplingRate)
                : ", no detector";
            _status.Text = string.Format(CultureInfo.CurrentCulture, "{0}{1:0.0} s recorded, {2:N0} spikes ({3:0} per s){4}\n{5:0.00}× real time",
                final ? (s.Ended ? "Ended: " : "Stopped: ") : "", seconds, _taken, seconds > 0 ? _taken / seconds : 0, delay,
                elapsed > 0 ? seconds / elapsed : 0);
        }
    }

    /// <summary>
    /// Spikes as they come: left, the rate of each electrode over the last second; right, a
    /// raster of the last <see cref="RasterSeconds"/> s, electrode by electrode.
    /// </summary>
    internal sealed class LiveView : Control
    {
        public const double RasterSeconds = 5;

        private readonly Queue<OnlineSpike> _recent = new();
        private StreamFormat? _format;
        private long _now;

        public LiveView()
        {
            DoubleBuffered = true;
            BackColor = Color.Black;
            ResizeRedraw = true;
        }

        public void Start(StreamFormat format)
        {
            _format = format;
            _recent.Clear();
            _now = 0;
            Invalidate();
        }

        public void Add(IEnumerable<OnlineSpike> spikes, long now)
        {
            if (_format == null) { return; }
            foreach (OnlineSpike s in spikes) { _recent.Enqueue(s); }
            _now = now;
            long keep = now - (long)(RasterSeconds * _format.SamplingRate);
            while (_recent.Count > 0 && _recent.Peek().Peak < keep) { _recent.Dequeue(); }
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            StreamFormat? f = _format;
            if (f == null || f.Channels == 0) { return; }
            Graphics g = e.Graphics;
            int rows = f.Rows, cols = f.Cols;
            float mapSize = Math.Min(Height - 20, Width * 0.4f);
            float cell = Math.Max(1, mapSize / Math.Max(rows, cols));

            // Rates over the last second.
            var counts = new int[f.Channels];
            long second = _now - (long)f.SamplingRate;
            foreach (OnlineSpike s in _recent) { if (s.Peak >= second) { ++counts[s.Channel]; } }
            int max = Math.Max(5, counts.Max());
            for (int ch = 0; ch < counts.Length; ++ch)
            {
                double v = (double)counts[ch] / max;
                using var brush = new SolidBrush(Heat(v));
                g.FillRectangle(brush, 10 + ch % cols * cell, 10 + ch / cols * cell, Math.Max(1, cell - (cell > 4 ? 1 : 0)), Math.Max(1, cell - (cell > 4 ? 1 : 0)));
            }
            using var text = new SolidBrush(Color.Gainsboro);
            g.DrawString($"spikes/s, last second (full scale {max})", Font, text, 10, 12 + rows * cell);

            // Raster.
            float left = 20 + cols * cell + 20, top = 10, width = Width - left - 10, height = Height - 30;
            if (width < 20 || height < 20) { return; }
            using var frame = new Pen(Color.DimGray);
            g.DrawRectangle(frame, left, top, width, height);
            double span = RasterSeconds * f.SamplingRate;
            float perCh = height / f.Channels;
            using var dot = new SolidBrush(Color.Orange);
            foreach (OnlineSpike s in _recent)
            {
                float x = left + (float)((s.Peak - (_now - span)) / span * width);
                float y = top + s.Channel * perCh;
                g.FillRectangle(dot, x, y, 2, Math.Max(1, perCh));
            }
            g.DrawString($"last {RasterSeconds:0} s, electrodes top to bottom", Font, text, left, top + height + 2);
        }

        private static Color Heat(double v)
        {
            v = Math.Clamp(v, 0, 1);
            // Black → red → yellow → white.
            int r = (int)(255 * Math.Min(1, v * 3)), gr = (int)(255 * Math.Clamp(v * 3 - 1, 0, 1)), b = (int)(255 * Math.Clamp(v * 3 - 2, 0, 1));
            return Color.FromArgb(r, gr, b);
        }
    }
}
