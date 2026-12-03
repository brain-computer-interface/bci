using System.Globalization;
using ControlsUI;
using NeuroInterfaces;
using ScottPlot.WinForms;

namespace SpikeClustering
{
    /// <summary>
    /// Window of the classifier: which detector's spikes, features, grouping; the mean waveform
    /// of each group and the spikes in the plane of the first two features.
    /// </summary>
    internal sealed class SpikeClusteringControl : UserControl
    {
        private const int MaxPointsPerGroup = 3000;

        private readonly ComboBox cbDetector = Combo();
        private readonly ComboBox cbFeatures = Combo("Principal components (PCA)", "Haar wavelet (Wave_clus)");
        private readonly Label lbCount = Caption("Components");
        private readonly NumericUpDown nudCount = Number(1, 30, 3);
        private readonly ComboBox cbScope = Combo("All electrodes together", "Each electrode apart");
        private readonly CheckBox cbNormalize = new() { Text = "Normalize amplitude (group by shape)", AutoSize = true, Checked = true };
        private readonly NumericUpDown nudGroups = Number(0, ClassifierSettings.MaxGroupsLimit, 0);
        private readonly NumericUpDown nudMaxGroups = Number(1, ClassifierSettings.MaxGroupsLimit, 6);
        private readonly Button btClassify = new() { Text = "Classify", AutoSize = true };
        private readonly Button btCancel = new() { Text = "Cancel", AutoSize = true, Enabled = false };
        private readonly Button btCompare = new() { Text = "Compare with true labels...", AutoSize = true, Enabled = false };
        private readonly ProgressBar pbProgress = new() { Dock = DockStyle.Fill, Height = 16 };
        private readonly Label lbInfo = new() { AutoSize = true, MaximumSize = new Size(320, 0) };
        private readonly ListBox lbxSets = new() { Dock = DockStyle.Fill, IntegralHeight = false };
        private readonly FormsPlot fpWaveforms = new() { Dock = DockStyle.Fill };
        private readonly FormsPlot fpFeatures = new() { Dock = DockStyle.Fill };

        private IReadOnlyList<IDetectedSpikes> _detectors = Array.Empty<IDetectedSpikes>();
        private CancellationTokenSource? _cts;
        private ClassifierResult? _result;
        private IDetectedSpikes? _resultDetector;
        private SpikeSet? _resultSpikes;
        private double _resultRate;
        private int _pcaComponents = 3, _waveletCoefficients = 10;

        public SpikeClusteringControl()
        {
            var left = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding(4), AutoScroll = true };
            left.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            left.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            void Row(Control a, Control? b = null)
            {
                left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                if (b == null)
                {
                    left.Controls.Add(a);
                    left.SetColumnSpan(a, 2);
                }
                else
                {
                    left.Controls.Add(a);
                    left.Controls.Add(b);
                }
            }
            Row(Caption("Spikes of"), cbDetector);
            Row(Caption("Features"), cbFeatures);
            Row(lbCount, nudCount);
            Row(Caption("Grouping"), cbScope);
            Row(cbNormalize);
            Row(Caption("Groups (0 = choose)"), nudGroups);
            Row(Caption("At most, when choosing"), nudMaxGroups);
            var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = false };
            buttons.Controls.AddRange(new Control[] { btClassify, btCancel });
            Row(buttons);
            Row(pbProgress);
            Row(lbInfo);
            Row(btCompare);
            left.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            left.Controls.Add(lbxSets);
            left.SetColumnSpan(lbxSets, 2);

            var plots = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 1 };
            plots.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            plots.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            plots.Controls.Add(fpWaveforms, 0, 0);
            plots.Controls.Add(fpFeatures, 0, 1);

            var split = new SplitContainer { Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel1 };
            split.Panel1.Controls.Add(left);
            split.Panel2.Controls.Add(plots);
            Controls.Add(split);
            Size = new Size(1000, 700);
            split.SplitterDistance = 340;
            // Pixel widths are scaled to the screen once shown: the fonts already are, and a
            // fixed 340 px leaves the fields no room beside their captions on a high-DPI screen.
            Load += (s, e) =>
            {
                lbInfo.MaximumSize = new Size(LogicalToDeviceUnits(360), 0);
                left.PerformLayout();
                int needed = left.GetColumnWidths()[0] + LogicalToDeviceUnits(180) + left.Padding.Horizontal
                    + SystemInformation.VerticalScrollBarWidth;
                split.SplitterDistance = Math.Min(Math.Max(LogicalToDeviceUnits(380), needed), Math.Max(split.Panel1MinSize, split.Width / 2));
                UpdateMinimumSize();
            };
            // The info grows after a classification: the window's minimum follows.
            left.Layout += (s, e) => UpdateMinimumSize();

            // Every row of settings and a few lines of the list on the left, the plots on the right.
            void UpdateMinimumSize()
            {
                if (!IsHandleCreated) { return; }
                int[] rows = left.GetRowHeights();
                int height = rows.Take(rows.Length - 1).Sum() + left.Padding.Vertical + LogicalToDeviceUnits(100);
                int width = split.SplitterDistance + split.SplitterWidth + LogicalToDeviceUnits(360);
                ControlsUI.WindowLimits.SetMinimumOfWindow(this, new Size(width, height));
            }

            cbFeatures.SelectedIndex = 0;
            cbScope.SelectedIndex = 0;
            cbFeatures.SelectedIndexChanged += (s, e) => FeaturesChanged();
            cbScope.SelectedIndexChanged += (s, e) => ScopeChanged();
            btClassify.Click += async (s, e) => await ClassifyAsync();
            btCancel.Click += (s, e) => _cts?.Cancel();
            btCompare.Click += (s, e) => Compare();
            lbxSets.SelectedIndexChanged += (s, e) => ShowSet();
            ShowSet();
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
        }

        private sealed record DetectorItem(IDetectedSpikes Detector)
        {
            public override string ToString() => string.Format(CultureInfo.CurrentCulture, "{0} ({1:N0} spikes)",
                Detector.MethodName, Detector.PeakTimes.Length);
        }

        /// <summary>The detector found new spikes: an older classification of them no longer fits.</summary>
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
                _resultDetector.SpikesClustered = null;
                ClearResult("The detector's spikes changed: classify them again.");
            }
            RefreshDetectors();
        }

        private void FeaturesChanged()
        {
            bool pca = cbFeatures.SelectedIndex == 0;
            if (pca)
            {
                _waveletCoefficients = (int)nudCount.Value;
                lbCount.Text = "Components";
                nudCount.Value = _pcaComponents;
            }
            else
            {
                _pcaComponents = (int)nudCount.Value;
                lbCount.Text = "Wavelet coefficients";
                nudCount.Value = _waveletCoefficients;
            }
        }

        private void ScopeChanged()
        {
            ClassifierSettings d = ClassifierSettings.For(SelectedScope);
            cbNormalize.Checked = d.Normalize;
            nudMaxGroups.Value = d.MaxGroups;
        }

        private ClusteringScope SelectedScope => cbScope.SelectedIndex == 1 ? ClusteringScope.PerChannel : ClusteringScope.AllTogether;

        private ClassifierSettings ReadSettings()
        {
            bool pca = cbFeatures.SelectedIndex == 0;
            ClassifierSettings d = ClassifierSettings.For(SelectedScope);
            return d with
            {
                Features = pca ? SpikeFeatures.Pca : SpikeFeatures.Wavelet,
                Components = pca ? (int)nudCount.Value : d.Components,
                Coefficients = pca ? d.Coefficients : (int)nudCount.Value,
                Normalize = cbNormalize.Checked,
                Groups = (int)nudGroups.Value,
                MaxGroups = (int)nudMaxGroups.Value,
            };
        }

        private async Task ClassifyAsync()
        {
            if (cbDetector.SelectedItem is not DetectorItem { Detector: var detector }) { return; }
            IBrainRawData? raw = detector.BrainRawData;
            if (raw == null || detector.PeakTimes.Length == 0)
            {
                MessageBox.Show(this, $"{detector.MethodName} has no spikes: detect them first.", "Classify",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            ClassifierSettings settings;
            SpikeSet spikes;
            try
            {
                settings = ReadSettings();
                settings.Validate();
                spikes = SpikeClusterer.SpikesOf(detector, raw);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Classify", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            _cts = new CancellationTokenSource();
            btClassify.Enabled = false;
            btCancel.Enabled = true;
            pbProgress.Value = 0;
            var progress = new Progress<int>(p => pbProgress.Value = Math.Clamp(p, 0, 100));
            try
            {
                CancellationToken token = _cts.Token;
                ClassifierResult result = await Task.Run(() => SpikeClassifier.Classify(spikes, settings, progress, token), token);
                _result = result;
                _resultDetector = detector;
                _resultSpikes = spikes;
                _resultRate = raw.SamplingRate;
                detector.SpikesClustered = result;
                ShowResult((int)raw.C);
            }
            catch (OperationCanceledException)
            {
                lbInfo.Text = "Cancelled.";
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Classify", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                btClassify.Enabled = true;
                btCancel.Enabled = false;
                _cts.Dispose();
                _cts = null;
            }
        }

        private void ClearResult(string message)
        {
            _result = null;
            _resultDetector = null;
            _resultSpikes = null;
            lbxSets.Items.Clear();
            btCompare.Enabled = false;
            lbInfo.Text = message;
            ShowSet();
        }

        private void ShowResult(int cols)
        {
            ClassifierResult r = _result!;
            int classified = r.Labels.Count(l => l >= 0);
            string sizes(ClusterSet s) => string.Join(" / ", Enumerable.Range(0, s.Groups).Select(g => s.Labels.Count(l => l == g)));
            if (r.Settings.Scope == ClusteringScope.AllTogether)
            {
                ClusterSet s = r.Sets.Count > 0 ? r.Sets[0] : null!;
                lbInfo.Text = s == null ? "No waveform could be read." : string.Format(CultureInfo.CurrentCulture,
                    "{0:N0} of {1:N0} spikes in {2} groups ({3}); silhouette {4:0.00}.",
                    classified, r.Labels.Length, s.Groups, sizes(s), s.Silhouette);
            }
            else
            {
                var hist = r.Sets.GroupBy(s => s.Groups).OrderBy(g => g.Key).Select(g => $"{g.Count()} with {g.Key}");
                lbInfo.Text = string.Format(CultureInfo.CurrentCulture, "{0:N0} of {1:N0} spikes on {2} electrodes; neurons per electrode: {3}.",
                    classified, r.Labels.Length, r.Sets.Count, string.Join(", ", hist));
            }
            lbxSets.Items.Clear();
            foreach (ClusterSet s in r.Sets)
            {
                string where = s.Channel < 0 ? "All electrodes" : $"R:{s.Channel / cols} C:{s.Channel % cols}";
                lbxSets.Items.Add(new SetItem(s, string.Format(CultureInfo.CurrentCulture, "{0}: {1} groups, {2:N0} spikes", where, s.Groups, s.Spikes.Length)));
            }
            if (lbxSets.Items.Count > 0) { lbxSets.SelectedIndex = 0; }
            btCompare.Enabled = true;
        }

        private sealed record SetItem(ClusterSet Set, string Text)
        {
            public override string ToString() => Text;
        }

        private void ShowSet()
        {
            var wp = fpWaveforms.Plot;
            var fp = fpFeatures.Plot;
            wp.Clear();
            fp.Clear();
            if (lbxSets.SelectedItem is SetItem { Set: var set } && _resultSpikes != null)
            {
                var palette = new ScottPlot.Palettes.Category10();
                double[] xs = Enumerable.Range(0, set.MeanWaveforms[0].Length)
                    .Select(j => (j - _resultSpikes.PreSamples) * 1000.0 / _resultRate).ToArray();
                string unit = _result!.Settings.Scope == ClusteringScope.AllTogether ? "Group" : "Unit";
                for (int g = 0; g < set.Groups; ++g)
                {
                    int count = set.Labels.Count(l => l == g);
                    var line = wp.Add.ScatterLine(xs, set.MeanWaveforms[g]);
                    line.Color = palette.GetColor(g);
                    line.LineWidth = 3;
                    line.LegendText = $"{unit} {g + 1} ({count:N0})";

                    int[] members = Enumerable.Range(0, set.Labels.Length).Where(i => set.Labels[i] == g).ToArray();
                    int step = Math.Max(1, members.Length / MaxPointsPerGroup);
                    double[] px = members.Where((_, k) => k % step == 0).Select(i => set.Points[i][0]).ToArray();
                    double[] py = members.Where((_, k) => k % step == 0).Select(i => set.Points[i].Length > 1 ? set.Points[i][1] : 0).ToArray();
                    var marks = fp.Add.Scatter(px, py);
                    marks.LineWidth = 0;
                    marks.MarkerSize = 3;
                    marks.Color = palette.GetColor(g);
                    marks.LegendText = $"{unit} {g + 1}";
                }
                wp.XLabel("Time from peak, ms");
                wp.YLabel(_result.Settings.Normalize ? "Normalized" : "µV");
                wp.Title("Mean waveform of each group");
                wp.ShowLegend();
                fp.XLabel(set.FeatureNames.ElementAtOrDefault(0) ?? "");
                fp.YLabel(set.FeatureNames.ElementAtOrDefault(1) ?? "");
                fp.Title("Spikes in the plane of the first two features");
            }
            else
            {
                wp.Add.Annotation("Choose a detector with spikes and press Classify");
            }
            wp.Axes.AutoScale();
            fp.Axes.AutoScale();
            fpWaveforms.Refresh();
            fpFeatures.Refresh();
        }

        /// <summary>
        /// Compare the groups with true labels from a simulator's ground truth: its neuron kinds
        /// when all electrodes were grouped together, its neurons when each was grouped apart.
        /// </summary>
        private void Compare()
        {
            if (_result == null || _resultSpikes == null) { return; }
            try
            {
                using var ofd = new OpenFileDialog { Filter = "CSV files (*.csv)|*.csv|All files (*.*)|*.*", Title = "Ground truth with neurons and kinds" };
                if (ofd.ShowDialog(this) != DialogResult.OK) { return; }
                SpikeTable truth;
                using (var reader = File.OpenText(ofd.FileName)) { truth = SpikeCsv.ReadTable(reader); }
                if (truth.Units == null || truth.Kinds == null)
                {
                    throw new InvalidDataException("The file has no neurons and kinds: save the ground truth from the simulator.");
                }
                bool together = _result.Settings.Scope == ClusteringScope.AllTogether;
                if (together && truth.Kinds.All(k => k < 0))
                {
                    throw new InvalidDataException("The recording was simulated without neuron kinds: set \"Neuron kinds\" in the simulator.");
                }
                long tolerance = (long)Math.Round(0.0005 * _resultRate);
                int[] channels = _resultSpikes.Channels;
                int[] labels = together ? truth.Kinds : truth.Channels.Select((ch, i) => ch * 100 + truth.Units[i]).ToArray();
                int[] matched = TruthLabels.Match(channels, _resultSpikes.Peaks, truth.Channels, truth.Peaks, labels, tolerance);
                int[] found = together ? _result.Labels : _result.Labels.Select((l, i) => l < 0 ? -1 : channels[i] * 100 + l).ToArray();
                ClusterAgreement a = ClusterAgreement.Compare(found, matched);

                var text = new System.Text.StringBuilder();
                text.AppendLine(string.Format(CultureInfo.CurrentCulture,
                    "{0:N0} classified spikes matched a true spike (within 0.5 ms) of {1:N0}.", a.Spikes, _result.Labels.Count(l => l >= 0)));
                text.AppendLine(string.Format(CultureInfo.CurrentCulture, "In the group paired with their true {0}: {1:P1}; adjusted Rand index {2:0.00}.",
                    together ? "kind" : "neuron", a.Accuracy, a.AdjustedRand));
                if (together)
                {
                    text.AppendLine();
                    text.AppendLine("Spikes per true kind (rows) and group (columns):");
                    text.Append("kind      ");
                    for (int f = 0; f < a.Table.GetLength(1); ++f) { text.Append($"{"G" + (f + 1),8}"); }
                    text.AppendLine();
                    for (int t = 0; t < a.Table.GetLength(0); ++t)
                    {
                        text.Append($"{t,-10}");
                        for (int f = 0; f < a.Table.GetLength(1); ++f) { text.Append($"{a.Table[t, f],8}"); }
                        text.AppendLine();
                    }
                }
                using var form = new Form
                {
                    Text = "Classification compared with " + Path.GetFileName(ofd.FileName),
                    Icon = ControlsUI.AppIcon.Icon,
                    Size = LogicalToDeviceUnits(new Size(720, 420)),
                    MinimumSize = LogicalToDeviceUnits(new Size(320, 200)),
                    StartPosition = FormStartPosition.CenterParent,
                };
                var box = new TextBox
                {
                    Multiline = true, ReadOnly = true, Dock = DockStyle.Fill, ScrollBars = ScrollBars.Both, WordWrap = false,
                    Font = new Font(FontFamily.GenericMonospace, 10), Text = text.ToString(),
                };
                form.Controls.Add(box);
                form.Shown += (s, e) => box.Select(0, 0);
                form.ShowDialog(this);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Compare", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private static ComboBox Combo(params string[] items)
        {
            var c = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
            c.Items.AddRange(items);
            return c;
        }

        private static Label Caption(string text) => new() { Text = text, AutoSize = true, Anchor = AnchorStyles.Left };

        private static NumericUpDown Number(int min, int max, int value) => new()
        {
            Minimum = min, Maximum = max, Value = value, Dock = DockStyle.Fill, TextAlign = HorizontalAlignment.Right,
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
