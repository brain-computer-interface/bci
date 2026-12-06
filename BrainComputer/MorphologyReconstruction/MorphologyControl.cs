using System.Globalization;
using System.Text;
using NeuroInterfaces;
using ScottPlot.WinForms;

namespace MorphologyReconstruction
{
    /// <summary>
    /// Window of the reconstruction: which detector's spikes and the parameters; the neurons
    /// found, the footprint of the one chosen (or all somata and axons), and the delay along
    /// its axon.
    /// </summary>
    internal sealed class MorphologyControl : UserControl
    {
        /// <summary>Conduction velocities a pitch is estimated for when it is unknown, m/s.</summary>
        private const double SlowMps = 0.3, FastMps = 0.5;

        private readonly ComboBox cbDetector = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
        private readonly CheckBox cbGroups = new() { Text = "Split electrodes by the classification", AutoSize = true, Checked = true };
        private readonly NumericUpDown nudBefore = Number(0, 20, 1, 2);
        private readonly NumericUpDown nudAfter = Number(0.5m, 30, 1, 5);
        private readonly NumericUpDown nudHighPass = Number(0, 5000, 0, 300);
        private readonly NumericUpDown nudThreshold = Number(1, 50, 1, 5);
        private readonly NumericUpDown nudMinSpikes = Number(2, 100000, 0, 30);
        private readonly NumericUpDown nudMaxSpikes = Number(2, 100000, 0, 300);
        private readonly NumericUpDown nudRadius = Number(0, 1000, 0, 0);
        private readonly NumericUpDown nudGap = Number(0, 1000, 1, 3);
        private readonly NumericUpDown nudBlockRows = Number(0, 1000, 0, 0);
        private readonly NumericUpDown nudBlockCols = Number(0, 1000, 0, 0);
        private readonly NumericUpDown nudPitch = Number(0, 10000, 1, 0);
        private readonly ComboBox cbMap = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
        private readonly Button btRun = new() { Text = "Reconstruct", AutoSize = true };
        private readonly Button btCancel = new() { Text = "Cancel", AutoSize = true, Enabled = false };
        private readonly Button btSave = new() { Text = "Save neurons...", AutoSize = true, Enabled = false };
        private readonly ProgressBar pbProgress = new() { Dock = DockStyle.Fill, Height = 16 };
        private readonly Label lbInfo = new() { AutoSize = true, MaximumSize = new Size(320, 0) };
        private readonly ListBox lbxNeurons = new() { Dock = DockStyle.Fill, IntegralHeight = false };
        private readonly FormsPlot fpMap = new() { Dock = DockStyle.Fill };
        private readonly FormsPlot fpDelay = new() { Dock = DockStyle.Fill };

        private IReadOnlyList<IDetectedSpikes> _detectors = Array.Empty<IDetectedSpikes>();
        private CancellationTokenSource? _cts;
        private ReconstructionResult? _result;
        private IDetectedSpikes? _resultDetector;
        private ScottPlot.Panels.ColorBar? _colorBar;

        public MorphologyControl()
        {
            var left = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding(4), AutoScroll = true };
            // Captions take what the numbers leave; the numbers get a column of their own width,
            // so long captions can no longer squeeze them out of sight.
            left.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            left.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 90));
            void Row(Control a, Control? b = null)
            {
                left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                left.Controls.Add(a);
                if (b == null) { left.SetColumnSpan(a, 2); } else { left.Controls.Add(b); }
            }
            var tips = new ToolTip { AutoPopDelay = 20000 };
            void Field(string caption, string tip, Control box)
            {
                Label label = Caption(caption);
                tips.SetToolTip(label, tip);
                tips.SetToolTip(box, tip);
                Row(label, box);
            }

            Row(Caption("Spikes of"));
            Row(cbDetector);
            Row(cbGroups);
            Field("Window before, ms", "Footprint window before the trigger spike: the soma may fire before an axon spike a detector caught.", nudBefore);
            Field("Window after, ms", "Footprint window after the trigger spike: how far along the axon the spike is followed.", nudAfter);
            Field("High-pass, Hz", "Zero-phase high-pass of the signal averaged; 0: none.", nudHighPass);
            Field("Threshold, σ", "An electrode belongs to the footprint when its average exceeds this many noise levels of the average. The axon's threshold rises above it on large arrays.", nudThreshold);
            Field("Fewest spikes", "Units with fewer spikes are not reconstructed.", nudMinSpikes);
            Field("Most spikes averaged", "At most this many spikes of a unit are averaged, spread over the recording.", nudMaxSpikes);
            Field("Radius, electrodes", "Footprints are averaged within this many electrodes of the unit's own; 0: the whole array.", nudRadius);
            Field("Axon gap, electrodes", "An axon electrode farther than this from all reached before is taken for noise; 0: any gap. On a coarse array set 0.", nudGap);
            Field("Block rows", "Rows of a block of electrodes holding a culture of its own (separate wells): no neuron is followed into another block; 0: one culture.", nudBlockRows);
            Field("Block columns", "Columns of such a block; 0: one culture.", nudBlockCols);
            Field("Pitch, µm", "Distance between neighbouring electrodes, to show lengths in µm and velocities in m/s; 0: unknown, electrode units only.", nudPitch);
            var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = false };
            buttons.Controls.AddRange(new Control[] { btRun, btCancel, btSave });
            Row(buttons);
            Row(pbProgress);
            Row(lbInfo);
            Row(Caption("Map shows"));
            Row(cbMap);
            left.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            left.Controls.Add(lbxNeurons);
            left.SetColumnSpan(lbxNeurons, 2);

            var plots = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 1 };
            plots.RowStyles.Add(new RowStyle(SizeType.Percent, 65));
            plots.RowStyles.Add(new RowStyle(SizeType.Percent, 35));
            plots.Controls.Add(fpMap, 0, 0);
            plots.Controls.Add(fpDelay, 0, 1);

            var split = new SplitContainer { Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel1 };
            split.Panel1.Controls.Add(left);
            split.Panel2.Controls.Add(plots);
            Controls.Add(split);
            Size = new Size(1000, 700);
            split.SplitterDistance = 360;
            // Widths scaled to the screen once shown, as in the classifier's window.
            Load += (s, e) =>
            {
                left.ColumnStyles[1].Width = LogicalToDeviceUnits(90);
                int captions = left.Controls.OfType<Label>().Where(l => left.GetColumnSpan(l) == 1).Max(l => l.PreferredWidth + l.Margin.Horizontal);
                int needed = captions + LogicalToDeviceUnits(90) + left.Padding.Horizontal + SystemInformation.VerticalScrollBarWidth;
                split.SplitterDistance = Math.Min(Math.Max(LogicalToDeviceUnits(340), needed), Math.Max(split.Panel1MinSize, split.Width * 3 / 5));
                lbInfo.MaximumSize = new Size(split.SplitterDistance - left.Padding.Horizontal - SystemInformation.VerticalScrollBarWidth, 0);
                UpdateMinimumSize();
            };
            left.Layout += (s, e) => UpdateMinimumSize();
            void UpdateMinimumSize()
            {
                if (!IsHandleCreated) { return; }
                int[] rows = left.GetRowHeights();
                int height = rows.Take(rows.Length - 1).Sum() + left.Padding.Vertical + LogicalToDeviceUnits(100);
                int width = split.SplitterDistance + split.SplitterWidth + LogicalToDeviceUnits(360);
                ControlsUI.WindowLimits.SetMinimumOfWindow(this, new Size(width, height));
            }

            cbMap.Items.AddRange(new object[] { "Amplitude (log)", "Latency" });
            cbMap.SelectedIndex = 0;
            cbMap.SelectedIndexChanged += (s, e) => ShowNeuron();
            nudPitch.ValueChanged += (s, e) => { if (_result != null) { ShowResult(keepSelection: true); } };
            cbDetector.SelectedIndexChanged += (s, e) => GroupsAvailable();
            btRun.Click += async (s, e) => await RunAsync();
            btCancel.Click += (s, e) => _cts?.Cancel();
            btSave.Click += (s, e) => Save();
            lbxNeurons.SelectedIndexChanged += (s, e) => ShowNeuron();
            ShowNeuron();
        }

        /// <summary>Detectors to choose from.</summary>
        public void SetDetectors(IReadOnlyList<IDetectedSpikes> detectors)
        {
            foreach (IDetectedSpikes d in _detectors) { d.OnDetectedSpikes -= Detector_OnDetectedSpikes; }
            _detectors = detectors;
            foreach (IDetectedSpikes d in _detectors) { d.OnDetectedSpikes += Detector_OnDetectedSpikes; }
            RefreshDetectors();
        }

        /// <inheritdoc />
        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (Visible) { RefreshDetectors(); }
        }

        private void RefreshDetectors()
        {
            IDetectedSpikes? selected = cbDetector.SelectedItem is DetectorItem item ? item.Detector : null;
            cbDetector.Items.Clear();
            foreach (IDetectedSpikes d in _detectors) { cbDetector.Items.Add(new DetectorItem(d)); }
            int index = _detectors.ToList().FindIndex(d => d == selected);
            if (index < 0) { index = _detectors.ToList().FindIndex(d => d.PeakTimes.Length > 0); }
            if (cbDetector.Items.Count > 0) { cbDetector.SelectedIndex = Math.Max(0, index); }
            GroupsAvailable();
        }

        /// <summary>The classification can split units only when the detector's spikes have one.</summary>
        private void GroupsAvailable()
        {
            cbGroups.Enabled = cbDetector.SelectedItem is DetectorItem { Detector.SpikesClustered: not null };
        }

        private sealed record DetectorItem(IDetectedSpikes Detector)
        {
            public override string ToString() => string.Format(CultureInfo.CurrentCulture, "{0} ({1:N0} spikes{2})",
                Detector.MethodName, Detector.PeakTimes.Length, Detector.SpikesClustered != null ? ", classified" : "");
        }

        /// <summary>The detector found new spikes: an older reconstruction from them no longer fits.</summary>
        private void Detector_OnDetectedSpikes(object sender)
        {
            if (IsDisposed) { return; }
            if (InvokeRequired)
            {
                if (IsHandleCreated) { BeginInvoke(() => Detector_OnDetectedSpikes(sender)); }
                return;
            }
            if (sender == _resultDetector && _result != null)
            {
                _result = null;
                _resultDetector = null;
                lbxNeurons.Items.Clear();
                btSave.Enabled = false;
                lbInfo.Text = "The detector's spikes changed: reconstruct again.";
                ShowNeuron();
            }
            RefreshDetectors();
        }

        private ReconstructionSettings ReadSettings() => new()
        {
            BeforeMs = (double)nudBefore.Value,
            AfterMs = (double)nudAfter.Value,
            HighPassHz = (double)nudHighPass.Value,
            ThresholdSigma = (double)nudThreshold.Value,
            MinSpikes = (int)nudMinSpikes.Value,
            MaxSpikes = (int)nudMaxSpikes.Value,
            RadiusElectrodes = (int)nudRadius.Value,
            MaxGapElectrodes = (double)nudGap.Value,
            BlockRows = (int)nudBlockRows.Value,
            BlockCols = (int)nudBlockCols.Value,
            UseGroups = cbGroups.Enabled && cbGroups.Checked,
        };

        private async Task RunAsync()
        {
            if (cbDetector.SelectedItem is not DetectorItem { Detector: var detector }) { return; }
            IBrainRawData? raw = detector.BrainRawData;
            if (raw == null || detector.PeakTimes.Length == 0)
            {
                MessageBox.Show(this, $"{detector.MethodName} has no spikes: detect them first.", "Reconstruct",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            ReconstructionSettings settings;
            SpikeInput input;
            try
            {
                settings = ReadSettings();
                settings.Validate();
                input = MorphologyReconstructor.InputOf(detector, raw, settings);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Reconstruct", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            _cts = new CancellationTokenSource();
            btRun.Enabled = false;
            btCancel.Enabled = true;
            pbProgress.Value = 0;
            var progress = new Progress<int>(p => pbProgress.Value = Math.Clamp(p, 0, 100));
            try
            {
                CancellationToken token = _cts.Token;
                _result = await Task.Run(() => Reconstructor.Reconstruct(input, settings, progress, token), token);
                _resultDetector = detector;
                btRun.Enabled = true;
                btCancel.Enabled = false;
                ShowResult(keepSelection: false);
            }
            catch (OperationCanceledException)
            {
                lbInfo.Text = "Cancelled.";
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Reconstruct", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                btRun.Enabled = true;
                btCancel.Enabled = false;
                _cts.Dispose();
                _cts = null;
            }
        }

        private double Pitch => (double)nudPitch.Value;

        /// <summary>Electrodes per ms as text, with m/s when the pitch is known.</summary>
        private string VelocityText(double v)
        {
            if (!double.IsFinite(v)) { return "no velocity"; }
            string text = string.Format(CultureInfo.CurrentCulture, "{0:0.0} el/ms", v);
            return Pitch > 0 ? text + string.Format(CultureInfo.CurrentCulture, " ({0:0.00} m/s)", v * Pitch / 1000) : text;
        }

        /// <summary>Electrodes as text, with µm when the pitch is known.</summary>
        private string LengthText(double electrodes) => Pitch > 0
            ? string.Format(CultureInfo.CurrentCulture, "{0:0.0} el ({1:0} µm)", electrodes, electrodes * Pitch)
            : string.Format(CultureInfo.CurrentCulture, "{0:0.0} el", electrodes);

        private void ShowResult(bool keepSelection)
        {
            ReconstructionResult r = _result!;
            int selected = lbxNeurons.SelectedIndex;
            var info = new StringBuilder();
            info.AppendFormat(CultureInfo.CurrentCulture, "{0} neurons from {1} units ({2} without a footprint above the threshold).",
                r.Morphologies.Count, r.Units, r.Silent);
            int withAxon = r.Morphologies.Count(n => n.AxonChannels.Length > 0);
            int withVelocity = r.Morphologies.Count(n => double.IsFinite(n.VelocityElectrodesPerMs));
            info.AppendFormat(CultureInfo.CurrentCulture, " Axon seen in {0}, velocity measured in {1}.", withAxon, withVelocity);
            double median = r.MedianVelocity;
            if (double.IsFinite(median))
            {
                info.AppendFormat(CultureInfo.CurrentCulture, " Median velocity {0}.", VelocityText(median));
                if (Pitch <= 0)
                {
                    info.AppendFormat(CultureInfo.CurrentCulture, " At {0:0.0}–{1:0.0} m/s that would make the pitch {2:0}–{3:0} µm.",
                        SlowMps, FastMps, ReconstructionResult.PitchFor(SlowMps, median), ReconstructionResult.PitchFor(FastMps, median));
                }
            }
            lbInfo.Text = info.ToString();

            lbxNeurons.Items.Clear();
            lbxNeurons.Items.Add("All neurons");
            for (int i = 0; i < r.Morphologies.Count; ++i)
            {
                NeuronMorphology n = r.Morphologies[i];
                lbxNeurons.Items.Add(new NeuronItem(n, string.Format(CultureInfo.CurrentCulture,
                    "#{0}: R {1:0.0} C {2:0.0}, {3:0} µV, {4:N0} spikes, axon {5}, {6}",
                    i + 1, n.SomaRow, n.SomaCol, n.AmplitudeUv, n.Spikes, LengthText(n.AxonLength), VelocityText(n.VelocityElectrodesPerMs))));
            }
            lbxNeurons.SelectedIndex = keepSelection && selected >= 0 && selected < lbxNeurons.Items.Count ? selected : 0;
            btSave.Enabled = true;
        }

        private sealed record NeuronItem(NeuronMorphology Neuron, string Text)
        {
            public override string ToString() => Text;
        }

        private void ShowNeuron()
        {
            ScottPlot.Plot map = fpMap.Plot, delay = fpDelay.Plot;
            map.Clear();
            delay.Clear();
            if (_colorBar != null)
            {
                map.Axes.Remove(_colorBar);
                _colorBar = null;
            }
            if (_result is not { } r)
            {
                map.Add.Annotation("Detect spikes, then press Reconstruct");
                fpMap.Refresh();
                fpDelay.Refresh();
                return;
            }
            var palette = new ScottPlot.Palettes.Category10();
            if (lbxNeurons.SelectedItem is NeuronItem { Neuron: var n })
            {
                Footprint fp = n.Footprint;
                bool latency = cbMap.SelectedIndex == 1;
                var values = new double[r.Rows, r.Cols];
                bool any = false;
                for (int ch = 0; ch < values.Length; ++ch)
                {
                    double v = double.NaN;
                    if (fp.Significant[ch]) { v = latency ? fp.LatencyMs[ch] - fp.LatencyMs[n.SomaChannel] : Math.Log10(fp.Amplitude[ch]); }
                    values[ch / r.Cols, ch % r.Cols] = v;
                    any |= double.IsFinite(v);
                }
                if (any)
                {
                    var hm = map.Add.Heatmap(values);
                    hm.FlipVertically = true;
                    hm.Colormap = new ScottPlot.Colormaps.Turbo();
                    _colorBar = map.Add.ColorBar(hm);
                    _colorBar.Label = latency ? "Latency after the soma, ms" : "log₁₀ amplitude, µV";
                }
                DrawNeuron(map, r, n, ScottPlot.Colors.Black, 2);
                map.Title(string.Format(CultureInfo.CurrentCulture, "Footprint: soma R {0:0.0} C {1:0.0}, electrodes above {2:0.#}σ",
                    n.SomaRow, n.SomaCol, r.Settings.ThresholdSigma));

                if (n.AxonChannels.Length > 0)
                {
                    var marks = delay.Add.Scatter(n.AxonPath, n.AxonDelayMs);
                    marks.LineWidth = 0;
                    marks.MarkerSize = 7;
                    marks.LegendText = "Axon electrodes";
                    double v = n.VelocityElectrodesPerMs;
                    if (double.IsFinite(v))
                    {
                        double offset = n.AxonPath.Zip(n.AxonDelayMs).Select(p => p.Second - p.First / v).Order().ElementAt(n.AxonPath.Length / 2);
                        double x1 = n.AxonPath.Max();
                        var fit = delay.Add.Line(0, offset, x1, offset + x1 / v);
                        fit.LegendText = VelocityText(v);
                        fit.LineWidth = 2;
                    }
                    delay.ShowLegend();
                }
                else
                {
                    delay.Add.Annotation("No axon above the threshold");
                }
                delay.XLabel("Path from the soma, electrodes");
                delay.YLabel("Delay after the soma, ms");
                delay.Title("Spike along the axon");
            }
            else
            {
                for (int i = 0; i < r.Morphologies.Count; ++i) { DrawNeuron(map, r, r.Morphologies[i], palette.GetColor(i % 10), 2); }
                map.Title(string.Format(CultureInfo.CurrentCulture, "{0} neurons: somata and axons", r.Morphologies.Count));
                double[] v = r.Morphologies.Select(m => m.VelocityElectrodesPerMs).Where(double.IsFinite).ToArray();
                if (v.Length > 0)
                {
                    int bins = Math.Clamp(v.Length, 5, 30);
                    double lo = v.Min() * 0.9, size = (v.Max() * 1.1 - lo) / bins;
                    if (!(size > 0)) { size = 1; }
                    var counts = new double[bins];
                    foreach (double x in v) { ++counts[Math.Clamp((int)((x - lo) / size), 0, bins - 1)]; }
                    int[] full = Enumerable.Range(0, bins).Where(i => counts[i] > 0).ToArray();
                    var bars = delay.Add.Bars(full.Select(i => lo + (i + 0.5) * size).ToArray(), full.Select(i => counts[i]).ToArray());
                    foreach (var bar in bars.Bars) { bar.Size = size * 0.9; }
                    delay.XLabel("Conduction velocity, electrodes per ms");
                    delay.YLabel("Neurons");
                    delay.Title("Conduction velocities");
                }
                else
                {
                    delay.Add.Annotation("No axon long enough for a velocity");
                }
            }
            DrawArray(map, r);
            map.Axes.SetLimitsX(left: -0.5, right: r.Cols - 0.5);
            map.Axes.SetLimitsY(bottom: -0.5, top: r.Rows - 0.5);
            map.XLabel("Column");
            map.YLabel("Row");
            delay.Axes.AutoScale();
            fpMap.Refresh();
            fpDelay.Refresh();
        }

        /// <summary>Soma (a cross) and axon (lines from electrode to electrode) of a neuron.</summary>
        private static void DrawNeuron(ScottPlot.Plot plot, ReconstructionResult r, NeuronMorphology n, ScottPlot.Color color, float width)
        {
            for (int k = 0; k < n.AxonChannels.Length; ++k)
            {
                int ch = n.AxonChannels[k], p = n.AxonParents[k];
                (double x0, double y0) = p == n.SomaChannel ? (n.SomaCol, n.SomaRow) : (p % r.Cols, p / r.Cols);
                var line = plot.Add.Line(x0, y0, ch % r.Cols, ch / r.Cols);
                line.Color = color;
                line.LineWidth = width;
            }
            var soma = plot.Add.Marker(n.SomaCol, n.SomaRow, ScottPlot.MarkerShape.FilledCircle, 10);
            soma.Color = color;
        }

        /// <summary>Outline of the array and of its culture blocks.</summary>
        private static void DrawArray(ScottPlot.Plot plot, ReconstructionResult r)
        {
            var outline = plot.Add.Rectangle(-0.5, r.Cols - 0.5, -0.5, r.Rows - 0.5);
            outline.FillColor = ScottPlot.Colors.Transparent;
            outline.LineStyle.Color = ScottPlot.Colors.Gray;
            int br = r.Settings.BlockRows, bc = r.Settings.BlockCols;
            if (br <= 0 || bc <= 0) { return; }
            for (int row = br; row < r.Rows; row += br) { plot.Add.HorizontalLine(row - 0.5, 1, ScottPlot.Colors.Gray, ScottPlot.LinePattern.Dashed); }
            for (int col = bc; col < r.Cols; col += bc) { plot.Add.VerticalLine(col - 0.5, 1, ScottPlot.Colors.Gray, ScottPlot.LinePattern.Dashed); }
        }

        /// <summary>The neurons to a CSV file: soma, amplitude, axon length and velocity, in electrode units (and µm with a pitch).</summary>
        private void Save()
        {
            if (_result is not { } r) { return; }
            try
            {
                using var sfd = new SaveFileDialog { Filter = "CSV files (*.csv)|*.csv", FileName = "neurons.csv" };
                if (sfd.ShowDialog(this) != DialogResult.OK) { return; }
                using var w = new StreamWriter(sfd.FileName);
                CultureInfo inv = CultureInfo.InvariantCulture;
                w.WriteLine("# " + r.AlgorithmInfo);
                w.WriteLine("neuron,soma_row,soma_col,soma_channel,amplitude_uv,snr,spikes,axon_electrodes,axon_length_el,velocity_el_per_ms" +
                    (Pitch > 0 ? ",axon_length_um,velocity_m_per_s" : "") + ",merged_from");
                for (int i = 0; i < r.Morphologies.Count; ++i)
                {
                    NeuronMorphology n = r.Morphologies[i];
                    string line = string.Format(inv, "{0},{1:0.###},{2:0.###},{3},{4:0.##},{5:0.#},{6},{7},{8:0.###},{9:0.###}",
                        i + 1, n.SomaRow, n.SomaCol, n.SomaChannel, n.AmplitudeUv, n.Snr, n.Spikes, n.AxonChannels.Length, n.AxonLength,
                        n.VelocityElectrodesPerMs);
                    if (Pitch > 0)
                    {
                        line += string.Format(inv, ",{0:0.#},{1:0.###}", n.AxonLength * Pitch, n.VelocityElectrodesPerMs * Pitch / 1000);
                    }
                    w.WriteLine(line + "," + string.Join(" ", n.MergedHomes));
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Save neurons", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private static Label Caption(string text) => new() { Text = text, AutoSize = true, Anchor = AnchorStyles.Left };

        private static NumericUpDown Number(decimal min, decimal max, int decimals, decimal value) => new()
        {
            Minimum = min, Maximum = max, DecimalPlaces = decimals, Value = value, Anchor = AnchorStyles.Left | AnchorStyles.Right, TextAlign = HorizontalAlignment.Right,
            Increment = decimals > 0 ? 0.5m : 1,
        };

        /// <inheritdoc />
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                foreach (IDetectedSpikes d in _detectors) { d.OnDetectedSpikes -= Detector_OnDetectedSpikes; }
                _cts?.Cancel();
            }
            base.Dispose(disposing);
        }
    }
}
