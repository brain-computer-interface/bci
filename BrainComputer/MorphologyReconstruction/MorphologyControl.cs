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
        private readonly ComboBox cbUnits = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
        private readonly ComboBox cbMethod = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
        private readonly NumericUpDown nudChance = Number(0, 100, 2, 0.05m);
        private readonly NumericUpDown nudStep = Number(0.05m, 10, 2, 0.5m);
        private readonly NumericUpDown nudNeighbours = Number(1, 10, 0, 1);
        private readonly NumericUpDown nudReach = Number(1, 100, 0, 50);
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
        private readonly Button btTruth = new() { Text = "Compare with truth...", AutoSize = true, Enabled = false };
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
        private MorphologyTruth? _truth;
        private MorphologyScore? _score;

        /// <summary>The last reconstruction; null when none, or when its detector's spikes changed.</summary>
        internal ReconstructionResult? Result => _result;

        /// <summary>The detector <see cref="Result"/> was reconstructed from.</summary>
        internal IDetectedSpikes? ResultDetector => _resultDetector;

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
            Row(Caption("Units on each electrode"));
            Row(cbUnits);
            tips.SetToolTip(cbUnits, "All its spikes: one unit per electrode, so neurons seen by the same electrode are one.\nBy the classification: the groups of the detector's spikes (Classification window).\nSorted here: each electrode's spikes sorted by their waveforms (PCA, k-means, up to 4 units by silhouette) just before reconstruction.");
            Row(Caption("Method"));
            Row(cbMethod);
            Field("Window before, ms", "Footprint window before the trigger spike: the soma may fire before an axon spike a detector caught.", nudBefore);
            Field("Window after, ms", "Footprint window after the trigger spike: how far along the axon the spike is followed.", nudAfter);
            Field("High-pass, Hz", "Zero-phase high-pass of the signal averaged; 0: none.", nudHighPass);
            Field("Threshold, σ", "Footprint: an electrode belongs to it when its average exceeds this many noise levels of the average; the axon's threshold rises above it on large arrays unless 'Chance axon electrodes' is 0.\n" +
                "Search on each spike: a neighbour joins when its signal exceeds this many noise levels of that electrode.", nudThreshold);
            Field("Chance axon electrodes", "Footprint: electrodes per neuron taken for axon by chance that are accepted, on average. The more electrodes searched, the higher the axon's threshold has to be for that, so on a large array it is well above 'Threshold'. 0: the threshold stays 'Threshold' however large the array, and more noise passes for axon.", nudChance);
            Field("Step, ms", "Search on each spike: a neighbour joins when it exceeds the threshold within this time of the electrode it is reached from, either side.", nudStep);
            Field("Neighbours, electrodes", "Search on each spike: electrodes within this many rows and columns are neighbours (1: the 8 around).", nudNeighbours);
            Field("Reached on, % of spikes", "Search on each spike: an electrode belongs to the neuron when the search reaches it on at least this share of the unit's spikes. Low values let other neurons firing at the same time (network bursts) in.", nudReach);
            Field("Fewest spikes", "Units with fewer spikes are not reconstructed.", nudMinSpikes);
            Field("Most spikes averaged", "At most this many spikes of a unit are averaged, spread over the recording.", nudMaxSpikes);
            Field("Radius, electrodes", "Footprints are averaged within this many electrodes of the unit's own; 0: the whole array.", nudRadius);
            Field("Axon gap, electrodes", "An axon electrode farther than this from the soma and from every other axon electrode is taken for noise; 0: any gap. On a coarse array set 0.", nudGap);
            Field("Block rows", "Rows of a block of electrodes holding a culture of its own (separate wells): no neuron is followed into another block; 0: one culture.", nudBlockRows);
            Field("Block columns", "Columns of such a block; 0: one culture.", nudBlockCols);
            Field("Pitch, µm", "Distance between neighbouring electrodes, to show lengths in µm and velocities in m/s; 0: unknown, electrode units only.", nudPitch);
            var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = false };
            buttons.Controls.AddRange(new Control[] { btRun, btCancel, btSave });
            Row(buttons);
            Row(btTruth);
            tips.SetToolTip(btTruth, "Load the true morphology the simulator saved ('Save morphology...'): how far the reconstruction is from it; the true somata and axons are drawn in gray.");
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

            cbMap.Items.AddRange(new object[] { "Amplitude (log)", "Latency", "Reached, % of spikes" });
            cbMap.SelectedIndex = 0;
            cbUnits.Items.AddRange(new object[] { "All its spikes as one unit", "By the detector's classification", "Sorted here (PCA, k-means)" });
            cbUnits.SelectedIndex = SortedHere;
            cbUnits.SelectedIndexChanged += (s, e) => GroupsAvailable();
            cbMethod.Items.AddRange(new object[] { "Spike-triggered footprint", "Search on each spike (breadth-first)" });
            cbMethod.SelectedIndex = 0;
            cbMethod.SelectedIndexChanged += (s, e) => MethodFields();
            MethodFields();
            cbMap.SelectedIndexChanged += (s, e) => ShowNeuron();
            nudPitch.ValueChanged += (s, e) => { if (_result != null) { ShowResult(keepSelection: true); } };
            cbDetector.SelectedIndexChanged += (s, e) => GroupsAvailable();
            btRun.Click += async (s, e) => await RunAsync();
            btCancel.Click += (s, e) => _cts?.Cancel();
            btSave.Click += (s, e) => Save();
            btTruth.Click += (s, e) => LoadTruth();
            lbxNeurons.SelectedIndexChanged += (s, e) => ShowNeuron();
            ShowNeuron();
        }

        private bool Propagation => cbMethod.SelectedIndex == 1;

        /// <summary>Only the fields of the method chosen are open.</summary>
        private void MethodFields()
        {
            nudChance.Increment = 0.05m;
            nudChance.Enabled = nudGap.Enabled = !Propagation;
            nudStep.Enabled = nudNeighbours.Enabled = nudReach.Enabled = Propagation;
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

        private const int OneUnit = 0, ByClassification = 1, SortedHere = 2;

        private bool _classified;

        /// <summary>
        /// The classification can split units only when the detector's spikes have one: it is
        /// chosen when they get one, and sorting here when they lose it.
        /// </summary>
        private void GroupsAvailable()
        {
            bool classified = cbDetector.SelectedItem is DetectorItem { Detector.SpikesClustered: not null };
            if (classified && !_classified && cbUnits.SelectedIndex == SortedHere) { cbUnits.SelectedIndex = ByClassification; }
            if (!classified && cbUnits.SelectedIndex == ByClassification) { cbUnits.SelectedIndex = SortedHere; }
            _classified = classified;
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
                btSave.Enabled = btTruth.Enabled = false;
                _score = null;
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
            UseGroups = cbUnits.SelectedIndex != OneUnit,
            FalseAxonElectrodes = (double)nudChance.Value,
            Method = Propagation ? ReconstructionMethod.Propagation : ReconstructionMethod.Footprint,
            StepMs = (double)nudStep.Value,
            NeighbourElectrodes = (int)nudNeighbours.Value,
            ReachShare = (double)nudReach.Value / 100,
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
                bool sort = cbUnits.SelectedIndex == SortedHere;
                string? sorted = null;
                _result = await Task.Run(() =>
                {
                    if (!sort) { return Reconstructor.Reconstruct(input, settings, progress, token); }
                    // A fifth of the bar for the sorting.
                    IProgress<int> bar = progress;
                    SortResult sorting = MorphologyReconstructor.Sorted(input,
                        null, new SyncProgress(p => bar.Report(p / 5)), token);
                    sorted = string.Format(CultureInfo.CurrentCulture, "Spikes sorted into {0} units on {1} electrodes. ",
                        sorting.Units, sorting.Electrodes);
                    return Reconstructor.Reconstruct(sorting.Input, settings with { Sorting = sorting.Description },
                        new SyncProgress(p => bar.Report(20 + p * 4 / 5)), token);
                }, token);
                _resultDetector = detector;
                // A recording that knows its neurons (a simulator's, or an NWB file that saved
                // them) is scored against them without loading them from a file.
                if (raw is ISimulationTruth { TrueMorphology: { } known })
                {
                    _truth = known;
                }
                btRun.Enabled = true;
                btCancel.Enabled = false;
                ShowResult(keepSelection: false);
                if (sorted != null) { lbInfo.Text = sorted + lbInfo.Text; }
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

        /// <summary>Progress reported as it comes, on the thread that reports it.</summary>
        private sealed class SyncProgress(Action<int> report) : IProgress<int>
        {
            public void Report(int value) => report(value);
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
            double[] thresholds = r.Morphologies.Select(n => n.AxonThresholdSigma).Where(double.IsFinite).ToArray();
            if (r.Settings.Method == ReconstructionMethod.Footprint && thresholds.Length > 0 && thresholds.Max() > r.Settings.ThresholdSigma + 0.05)
            {
                info.AppendFormat(CultureInfo.CurrentCulture,
                    " The axon's threshold was {0:0.0}–{1:0.0}σ, raised above {2:0.#}σ for the electrodes searched ('Chance axon electrodes' 0 keeps it at {2:0.#}σ).",
                    thresholds.Min(), thresholds.Max(), r.Settings.ThresholdSigma);
            }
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
            if (_truth != null && (_truth.Rows != r.Rows || _truth.Cols != r.Cols)) { _truth = null; }
            _score = _truth == null ? null : MorphologyScore.Compare(_truth, r.Neurons);
            if (_score != null) { info.Append(Environment.NewLine).Append("Against the truth: ").Append(_score.Summary); }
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
            btSave.Enabled = btTruth.Enabled = true;
        }

        /// <summary>Load a true morphology and compare the reconstruction with it.</summary>
        private void LoadTruth()
        {
            if (_result is not { } r) { return; }
            try
            {
                using var ofd = new OpenFileDialog { Filter = "Morphology (*.json)|*.json|All files (*.*)|*.*" };
                if (ofd.ShowDialog(this) != DialogResult.OK) { return; }
                MorphologyTruth truth;
                using (FileStream stream = File.OpenRead(ofd.FileName)) { truth = MorphologyTruth.Load(stream); }
                if (truth.Rows != r.Rows || truth.Cols != r.Cols)
                {
                    MessageBox.Show(this, $"The morphology is of a {truth.Rows}×{truth.Cols} array, the recording {r.Rows}×{r.Cols}.", "Compare with truth",
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }
                _truth = truth;
                if (truth.PitchUm > 0 && nudPitch.Value == 0) { nudPitch.Value = Math.Min(nudPitch.Maximum, (decimal)truth.PitchUm); }
                ShowResult(keepSelection: true);
                MessageBox.Show(this, _score!.ToString(), "Compare with truth", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Compare with truth", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        /// <summary>A true neuron in gray: its axon and dendrites as lines, its soma as an open circle.</summary>
        private static void DrawTrue(ScottPlot.Plot plot, TrueNeuron t)
        {
            void Tree(TreePoints tree, float width)
            {
                int i = 0;
                while (i < tree.Count)
                {
                    // A chain: points each growing from the one before.
                    var xs = new List<double>();
                    var ys = new List<double>();
                    int p = tree.Parents[i];
                    if (p < 0) { xs.Add(t.SomaCol); ys.Add(t.SomaRow); } else { xs.Add(tree.Cols[p]); ys.Add(tree.Rows[p]); }
                    do { xs.Add(tree.Cols[i]); ys.Add(tree.Rows[i]); ++i; } while (i < tree.Count && tree.Parents[i] == i - 1);
                    var line = plot.Add.ScatterLine(xs.ToArray(), ys.ToArray());
                    line.Color = ScottPlot.Colors.Gray.WithAlpha(0.8);
                    line.LineWidth = width;
                }
            }
            Tree(t.Axon, 1.5f);
            Tree(t.Dendrites, 1);
            var soma = plot.Add.Marker(t.SomaCol, t.SomaRow, ScottPlot.MarkerShape.OpenCircle, 14);
            soma.Color = ScottPlot.Colors.Gray;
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
                // Reach: every electrode the search reached at all, the neuron's and the rest.
                bool reach = cbMap.SelectedIndex == 2 && n.Reached != null;
                var values = new double[r.Rows, r.Cols];
                bool any = false;
                for (int ch = 0; ch < values.Length; ++ch)
                {
                    double v = double.NaN;
                    if (reach) { if (n.Reached![ch] > 0) { v = 100 * n.Reached[ch]; } }
                    else if (fp.Significant[ch]) { v = latency ? fp.LatencyMs[ch] - fp.LatencyMs[n.SomaChannel] : Math.Log10(fp.Amplitude[ch]); }
                    values[ch / r.Cols, ch % r.Cols] = v;
                    any |= double.IsFinite(v);
                }
                if (any)
                {
                    var hm = map.Add.Heatmap(values);
                    hm.FlipVertically = true;
                    hm.Colormap = new ScottPlot.Colormaps.Turbo();
                    _colorBar = map.Add.ColorBar(hm);
                    _colorBar.Label = reach ? "Reached, % of spikes" : latency ? "Latency after the soma, ms" : "log₁₀ amplitude, µV";
                }
                if (_truth != null)
                {
                    TrueNeuron? near = _truth.Neurons.MinBy(t => Math.Pow(t.SomaRow - n.SomaRow, 2) + Math.Pow(t.SomaCol - n.SomaCol, 2));
                    if (near != null && Math.Sqrt(Math.Pow(near.SomaRow - n.SomaRow, 2) + Math.Pow(near.SomaCol - n.SomaCol, 2)) <= MorphologyScore.SomaMatch)
                    {
                        DrawTrue(map, near);
                    }
                }
                DrawNeuron(map, r, n, ScottPlot.Colors.Black, 2);
                map.Title(r.Settings.Method == ReconstructionMethod.Propagation
                    ? string.Format(CultureInfo.CurrentCulture, "Search: soma R {0:0.0} C {1:0.0}, electrodes above {2:0.#}σ on {3:P0} of spikes",
                        n.SomaRow, n.SomaCol, r.Settings.ThresholdSigma, r.Settings.ReachShare)
                    : string.Format(CultureInfo.CurrentCulture, "Footprint: soma R {0:0.0} C {1:0.0}, electrodes above {2:0.#}σ, axon above {3:0.#}σ",
                        n.SomaRow, n.SomaCol, r.Settings.ThresholdSigma, n.AxonThresholdSigma));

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
                foreach (TrueNeuron t in _truth?.Neurons ?? Array.Empty<TrueNeuron>()) { DrawTrue(map, t); }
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
