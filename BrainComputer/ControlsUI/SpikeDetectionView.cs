using System.Globalization;
using NeuroInterfaces;

namespace ControlsUI
{
    /// <summary>
    /// Window of a spike detector: its parameters, run, and the results — channel list, bursts,
    /// charts, playback, Save/Load. The detector supplies only its parameters and detection
    /// through <see cref="ISpikeDetectorPanel"/>.
    /// </summary>
    public partial class SpikeDetectionView : UserControl
    {
        private readonly ISpikeDetectorPanel _panel;
        private readonly IDetectedSpikes _detector;
        private CancellationTokenSource? _cts;

        /// <summary>Playback speeds, fraction of real time.</summary>
        private static readonly (string Name, double Rate)[] Speeds =
        {
            ("1/1000×", 0.001),
            ("1/100×", 0.01),
            ("1/10×", 0.1),
            ("1×", 1),
        };

        /// <summary>The slider is moved back this much before a selected burst, ms.</summary>
        private const double BurstLeadMs = 20;

        private readonly System.Windows.Forms.Timer _playTimer = new() { Interval = 40 };
        private readonly System.Diagnostics.Stopwatch _playClock = new();
        private double _playPos;

        private sealed record ChannelItem(int Channel, string Text)
        {
            public override string ToString() => Text;
        }

        private sealed record BurstItem(Burst Burst, string Text)
        {
            public override string ToString() => Text;
        }

        /// <summary>The detector's parameters and detection shown in this view.</summary>
        public ISpikeDetectorPanel Panel => _panel;

        /// <summary>
        /// Constructor
        /// </summary>
        /// <param name="panel">detector's parameters and detection</param>
        public SpikeDetectionView(ISpikeDetectorPanel panel)
        {
            _panel = panel;
            _detector = panel.Spikes;
            InitializeComponent();

            Control parameters = panel.ParametersControl;
            parameters.Location = new Point(0, 0);
            parameters.Width = pnParameters.ClientSize.Width;
            parameters.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            pnParameters.Controls.Add(parameters);

            // The parameters keep their width when the window is resized; the charts take the rest.
            splcSD.FixedPanel = FixedPanel.Panel1;
            // The parameters change height with the filter chosen: the window's minimum follows.
            splcSD.Panel1.Layout += (s, e) => UpdateMinimumSize();
            ParentChanged += (s, e) => UpdateMinimumSize();

            ntbBurstPercent.MinValue = 1;
            ntbBurstPercent.MaxValue = 100;
            ntbBurstPercent.Value = 10;
            ntbBurstPercent.Text = ntbBurstPercent.Value.ToString(CultureInfo.InvariantCulture);

            trbTime.Scroll += (s, e) =>
            {
                _playPos = trbTime.Value;
                chartsControl1.Position = trbTime.Value;
            };

            cbSpeed.Items.AddRange(Speeds.Select(sp => (object)sp.Name).ToArray());
            cbSpeed.SelectedIndex = 1;
            btPlay.Click += (s, e) => TogglePlay();
            btStepBack.Click += (s, e) => Step(-1);
            btStepForward.Click += (s, e) => Step(+1);
            _playTimer.Tick += (s, e) => PlayTick();
            Disposed += (s, e) => _playTimer.Dispose();

            ntbBurstPercent.LostFocus += (s, e) => ShowBursts();
            lbxBursts.SelectedIndexChanged += lbxBursts_SelectedIndexChanged;

            _panel.RecordingChanged += (s, e) =>
            {
                _cts?.Cancel();
                StopPlay();
            };
            _detector.OnDetectedSpikes += s =>
            {
                if (IsDisposed) { return; }
                if (InvokeRequired) { BeginInvoke(ShowResult); } else { ShowResult(); }
            };
            ShowResult();
        }

        /// <summary>
        /// Room for every parameter and button on the left, a few lines of the result list, and
        /// the charts with the playback controls on the right.
        /// </summary>
        private void UpdateMinimumSize()
        {
            Padding pad = splcSD.Panel1.Padding;
            int left = pad.Vertical + pnParameters.Height + btCalculate.Height + lbSummary.Height
                + btSave.Height + btLoad.Height + btCompare.Height + LogicalToDeviceUnits(140);
            int right = pnPlayback.Height + LogicalToDeviceUnits(240);
            int width = splcSD.SplitterDistance + splcSD.SplitterWidth + LogicalToDeviceUnits(420);
            WindowLimits.SetMinimumOfWindow(this, new Size(width, Math.Max(left, right)));
        }

        private IBrainRawData RequireRecording()
        {
            return _detector.BrainRawData ?? throw new InvalidOperationException("Open a recording first: File → Open.");
        }

        private async void btCalculate_Click(object? sender, EventArgs e)
        {
            if (_cts != null)
            {
                _cts.Cancel();
                return;
            }

            try
            {
                IBrainRawData raw = RequireRecording();
                var detect = _panel.PrepareDetection(raw);
                int generation = _panel.Generation;

                using var cts = new CancellationTokenSource();
                _cts = cts;
                btCalculate.Text = "Stop";
                btSave.Enabled = btLoad.Enabled = btCompare.Enabled = false;
                var progress = new Progress<int>(p =>
                {
                    if (_cts == cts) { btCalculate.Text = $"Stop ({p}%)"; }
                });
                try
                {
                    Action apply = await Task.Run(() => detect(progress, cts.Token));
                    // The recording may have been replaced while the detection ran.
                    if (generation == _panel.Generation)
                    {
                        apply();
                    }
                }
                catch (OperationCanceledException)
                {
                }
                finally
                {
                    _cts = null;
                    btCalculate.Text = "Calculate";
                    btSave.Enabled = btLoad.Enabled = btCompare.Enabled = true;
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, _panel.Title, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void ShowResult()
        {
            IBrainRawData? raw = _detector.BrainRawData;

            int frames = raw == null ? 0 : (int)Math.Min(int.MaxValue, raw.SamplesCnt);
            trbTime.Minimum = 0;
            trbTime.Maximum = Math.Max(0, frames - 1);
            trbTime.Value = Math.Min(trbTime.Value, trbTime.Maximum);
            trbTime.SmallChange = Math.Max(1, frames / 1000);
            trbTime.LargeChange = Math.Max(1, frames / 20);
            trbTime.TickFrequency = Math.Max(1, frames / 50);
            trbTime.Enabled = frames > 1;

            var counts = new Dictionary<int, int>();
            foreach (int ch in _detector.ChannelIdx)
            {
                counts[ch] = counts.GetValueOrDefault(ch) + 1;
            }

            double seconds = raw != null && raw.SamplingRate > 0 ? raw.SamplesCnt / raw.SamplingRate : 0;
            int cols = raw == null ? 1 : (int)Math.Max(1, raw.C);
            lbxDetectedSpikes.BeginUpdate();
            lbxDetectedSpikes.Items.Clear();
            foreach (var (ch, n) in counts.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key))
            {
                string text = $"R:{ch / cols} C:{ch % cols}   {n} spikes";
                if (seconds > 0) { text += $", {n / seconds:0.##} Hz"; }
                text += _panel.ChannelDetails(ch);
                lbxDetectedSpikes.Items.Add(new ChannelItem(ch, text));
            }
            lbxDetectedSpikes.EndUpdate();

            lbSummary.Text = raw == null
                ? "No recording is open"
                : _detector.Channels.Length == 0
                    ? "Press Calculate to detect spikes"
                    : $"{_detector.PeakTimes.Length} spikes on {counts.Count} of {_detector.Channels.Length} channels";

            // Position first: SetData draws everything with it.
            chartsControl1.Position = trbTime.Value;
            chartsControl1.SetData(raw, raw == null ? null : _detector);
            ShowBursts();
        }

        #region Bursts
        private void ShowBursts()
        {
            IBrainRawData? raw = _detector.BrainRawData;
            lbxBursts.BeginUpdate();
            lbxBursts.Items.Clear();
            if (raw != null && raw.SamplingRate > 0 && _detector.Channels.Length > 0)
            {
                double fs = raw.SamplingRate;
                int total = _detector.Channels.Length;
                var bursts = Bursts.Detect(_detector.ChannelIdx, _detector.PeakTimes, total,
                    raw.SamplesCnt, fs, ntbBurstPercent.Value);
                foreach (var b in bursts)
                {
                    string text = $"{b.Start / fs:0.000} s   {(b.End - b.Start) * 1000 / fs:0} ms   "
                        + $"{b.Channels} ch ({100.0 * b.Channels / total:0}%)";
                    lbxBursts.Items.Add(new BurstItem(b, text));
                }
            }
            lbxBursts.EndUpdate();
            tpBursts.Text = $"Bursts ({lbxBursts.Items.Count})";
            chartsControl1.SetBurst(null);
        }

        private void lbxBursts_SelectedIndexChanged(object? sender, EventArgs e)
        {
            IBrainRawData? raw = _detector.BrainRawData;
            if (lbxBursts.SelectedItem is not BurstItem item || raw == null) { return; }

            StopPlay();
            if (chartsControl1.Mode != ChartsControl.HotmapMode.Voltage)
            {
                chartsControl1.Mode = ChartsControl.HotmapMode.Latency;
            }
            chartsControl1.SetBurst((item.Burst.Start, item.Burst.End));
            // A little before the burst, so playing it shows the wave from its start.
            long lead = (long)Math.Round(BurstLeadMs * raw.SamplingRate / 1000);
            SetPosition((int)Math.Max(0, item.Burst.Start - lead));
        }
        #endregion

        #region Playback
        private void SetPosition(int pos)
        {
            pos = Math.Clamp(pos, trbTime.Minimum, trbTime.Maximum);
            trbTime.Value = pos;
            _playPos = pos;
            chartsControl1.Position = pos;
            chartsControl1.RenderPositionDependent();
        }

        private void TogglePlay()
        {
            if (_playTimer.Enabled)
            {
                StopPlay();
                return;
            }
            if (_detector.BrainRawData == null || !trbTime.Enabled) { return; }
            if (trbTime.Value >= trbTime.Maximum) { SetPosition(0); }
            _playPos = trbTime.Value;
            _playClock.Restart();
            _playTimer.Start();
            btPlay.Text = "⏸";
        }

        private void StopPlay()
        {
            _playTimer.Stop();
            btPlay.Text = "▶";
        }

        private void PlayTick()
        {
            IBrainRawData? raw = _detector.BrainRawData;
            if (raw == null || raw.SamplingRate <= 0)
            {
                StopPlay();
                return;
            }
            // Advance by the real time elapsed: a slow redraw lowers the frame rate, not the speed.
            double rate = Speeds[Math.Max(0, cbSpeed.SelectedIndex)].Rate;
            _playPos += _playClock.Elapsed.TotalSeconds * rate * raw.SamplingRate;
            _playClock.Restart();
            int pos = (int)Math.Min(_playPos, trbTime.Maximum);
            double keep = _playPos;
            SetPosition(pos);
            _playPos = keep; // keep the fraction of a sample between ticks
            if (pos >= trbTime.Maximum) { StopPlay(); }
        }

        /// <summary>
        /// Move the slider by one millisecond.
        /// </summary>
        private void Step(int direction)
        {
            IBrainRawData? raw = _detector.BrainRawData;
            if (raw == null || raw.SamplingRate <= 0) { return; }
            StopPlay();
            int step = Math.Max(1, (int)Math.Round(raw.SamplingRate / 1000));
            SetPosition(trbTime.Value + direction * step);
        }
        #endregion

        private void lbxDetectedSpikes_SelectedIndexChanged(object? sender, EventArgs e)
        {
            if (lbxDetectedSpikes.SelectedItem is ChannelItem item)
            {
                chartsControl1.SelectChannels(new[] { item.Channel });
            }
        }

        #region Load/Save
        private void btSave_Click(object? sender, EventArgs e)
        {
            try
            {
                IBrainRawData raw = RequireRecording();
                if (_detector.PeakTimes.Length == 0)
                {
                    MessageBox.Show("No spikes to save.", _panel.Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                using var sfd = new SaveFileDialog { Filter = "CSV files (*.csv)|*.csv", FileName = "spikes.csv" };
                if (sfd.ShowDialog() != DialogResult.OK) { return; }

                string comment = _panel.SaveComment(raw);
                using var writer = new StreamWriter(sfd.FileName);
                SpikeCsv.Write(writer, comment, (int)raw.C, raw.SamplingRate, _detector.ChannelIdx, _detector.PeakTimes);
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "Save", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void btLoad_Click(object? sender, EventArgs e)
        {
            try
            {
                IBrainRawData raw = RequireRecording();
                using var ofd = new OpenFileDialog { Filter = "CSV files (*.csv)|*.csv|All files (*.*)|*.*" };
                if (ofd.ShowDialog() != DialogResult.OK) { return; }

                int[] channels;
                long[] peaks;
                using (var reader = File.OpenText(ofd.FileName))
                {
                    (channels, peaks) = SpikeCsv.Read(reader);
                }
                _panel.ApplySpikeTimes(raw, channels, peaks);
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "Load", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        /// <summary>
        /// Compare the detected spikes with true ones from a spike file (e.g. a simulator's ground truth),
        /// on the channels the detector processed.
        /// </summary>
        private void btCompare_Click(object? sender, EventArgs e)
        {
            try
            {
                IBrainRawData raw = RequireRecording();
                if (_detector.Channels.Length == 0)
                {
                    MessageBox.Show("Press Calculate first: there are no detected spikes to compare.", _panel.Title,
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                using var ofd = new OpenFileDialog { Filter = "CSV files (*.csv)|*.csv|All files (*.*)|*.*", Title = "True spikes" };
                if (ofd.ShowDialog() != DialogResult.OK) { return; }

                int[] truthChannels;
                long[] truthPeaks;
                using (var reader = File.OpenText(ofd.FileName))
                {
                    (truthChannels, truthPeaks) = SpikeCsv.Read(reader);
                }
                long chips = (long)raw.R * raw.C;
                if (truthChannels.Any(ch => ch < 0 || ch >= chips) || truthPeaks.Any(p => p < 0 || p >= raw.SamplesCnt))
                {
                    throw new InvalidDataException("The file has spikes outside this recording: it belongs to another one.");
                }

                // Copies: the comparison is redone when the tolerance changes, the detector may change meanwhile.
                int[] channels = (int[])_detector.ChannelIdx.Clone();
                long[] peaks = (long[])_detector.PeakTimes.Clone();
                int[] processed = (int[])_detector.Channels.Clone();
                using var form = new SpikeComparisonForm($"{_panel.Title}: compared with {Path.GetFileName(ofd.FileName)}",
                    tol => SpikeComparison.Compare(truthChannels, truthPeaks, channels, peaks, tol, processed),
                    raw.SamplingRate, (int)raw.C);
                form.ShowDialog(this);
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "Compare", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
        #endregion
    }
}
