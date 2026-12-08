using BrainComputer.BrainRaw;
using NwbFormat;
using BrainComputer.Collections;
using NeuroInterfaces;
using ScottPlot;
using System.Collections;

namespace BrainComputer
{
    /// <summary>
    /// Brain Computer Form class
    /// </summary>
    public partial class BrainComputerForm : Form
    {
        private IBrainRawData? brainRawData = null;
        private readonly BrainRawImportBRW brainRawImportBRW = new BrainRawImportBRW();
        /// <summary>The recording shown: its source, channels, sampling rate and length.</summary>
        private readonly System.Windows.Forms.Label lbRecording = new() { Name = "lbRecording", AutoEllipsis = true, UseMnemonic = false };
        /// <summary>EDF or BDF file shown, if one is.</summary>
        private EdfRecording? _edf;
        /// <summary>NWB file shown, if one is.</summary>
        private NwbRecording? _nwb;
        /// <summary>What the user entered for the last NWB file saved.</summary>
        private NwbInfo? _nwbInfo;
        /// <summary>Morphology reconstruction plugins, whose results go into an NWB file.</summary>
        private readonly List<IMorphologyReconstructor> _reconstructors = new();
        /// <summary>BRW file being imported or opened by <see cref="brainRawImportBRW"/>.</summary>
        private string? _importFile;
        private CancellationTokenSource? _exportCts;
        private bool _closeAfterExport;
        private bool[,]? _selection;
        private int _selection_cnt = 0;
        private readonly ScottPlot.IColormap _turbo = new ScottPlot.Colormaps.Turbo();
        private ScottPlot.Panels.ColorBar? _turbo_cb;
        private const int _min_signal_points_count = 30000;

        private Hashtable _tableIAdaptee = new Hashtable();
        private SpikeDetectorCollection _spikeDetectors = new SpikeDetectorCollection();
        private readonly SpikeDetectionForm _spikeDetectionForm = new SpikeDetectionForm();

        /// <summary>
        /// Brain Computer Form
        /// </summary>
        public BrainComputerForm()
        {
            InitializeComponent();
            Icon = ControlsUI.AppIcon.Icon;
            Controls.Add(lbRecording);
            // Placed once the window is scaled to the screen: the recording where the info was,
            // the info two lines lower.
            Load += (s, e) =>
            {
                int line = lbInfo.Font.Height;
                lbRecording.Font = lbInfo.Font;
                lbRecording.Bounds = new Rectangle(lbInfo.Left, lbInfo.Top, pnCharts.Left - lbInfo.Left - line / 2, 3 * line + 2);
                lbInfo.Top += 3 * line + line / 2;
            };
            Load += (s, e) => UpdateMinimumSize();
            DpiChanged += (s, e) => BeginInvoke(UpdateMinimumSize);
            LoadModules();

            brainRawImportBRW.OnProgress += BrainRawImportBRW_OnProgress;
            brainRawImportBRW.OnError += BrainRawImportBRW_OnError;
            FormClosing += (s, e) =>
            {
                // The recording being saved must stay open: stop saving first, then close.
                if (_exportCts != null)
                {
                    _closeAfterExport = true;
                    _exportCts.Cancel();
                    e.Cancel = true;
                }
            };
            FormClosed += (s, e) =>
            {
                brainRawImportBRW.Dispose();
                CloseEdf();
            };

            fpHotMap.UserInputProcessor.IsEnabled = true;
            fpHotMap.UserInputProcessor.UserActionResponses.Clear();

            var pixelSelectButton = ScottPlot.Interactivity.StandardMouseButtons.Left;
            Action<ScottPlot.IPlotControl, ScottPlot.Pixel> pixelSelectAction = (plotControl, pixel) => PixelSelectAction(plotControl, pixel);
            var pixelSelectResponse = new ScottPlot.Interactivity.UserActionResponses.SingleClickResponse(pixelSelectButton, pixelSelectAction);
            fpHotMap.UserInputProcessor.UserActionResponses.Add(pixelSelectResponse);
            fpHotMap.MouseMove += FpHeatMap_MouseMove;
        }

        /// <summary>
        /// The window keeps its left column (heat map, progress, two lines of info) above the
        /// time line, and room for the charts beside it.
        /// </summary>
        private void UpdateMinimumSize()
        {
            int width = pnCharts.Left + LogicalToDeviceUnits(360);
            int left = Math.Max(pbProgress.Bottom, lbInfo.Top + 2 * lbInfo.Font.Height);
            int height = Math.Max(left, pnCharts.Top + LogicalToDeviceUnits(200)) + LogicalToDeviceUnits(8) + pnTimeLine.Height;
            ControlsUI.WindowLimits.SetMinimumClient(this, new Size(width, height));
        }

        private void LoadModules()
        {
            // Spike Detectors
            _tableIAdaptee = new Hashtable();
            _spikeDetectors = new SpikeDetectorCollection();
            _spikeDetectors.Load(AppDomain.CurrentDomain.BaseDirectory, ref _tableIAdaptee);
            AddSpikeDetectorMenuItems(_spikeDetectors);
            // Spike Clustering
            AddClustererMenuItems(PluginLoader.Load<ISpikeClusterer>(AppDomain.CurrentDomain.BaseDirectory)
                .OrderBy(c => c.Name, StringComparer.Ordinal));

            // Morphology reconstruction
            AddMorphologyMenuItems(PluginLoader.Load<IMorphologyReconstructor>(AppDomain.CurrentDomain.BaseDirectory)
                .OrderBy(m => m.Name, StringComparer.Ordinal));

            // Programs run on a culture (closed-loop training)
            AddProgramMenuItems(PluginLoader.Load<IBrainProgram>(AppDomain.CurrentDomain.BaseDirectory)
                .OrderBy(p => p.Name, StringComparer.Ordinal));

            // Brain Interface Device
            AddDeviceMenuItems(PluginLoader.Load<IBrainDevice>(AppDomain.CurrentDomain.BaseDirectory)
                .OrderBy(d => d.Name, StringComparer.Ordinal));
        }

        private static void ShowError(string title, Exception ex)
        {
            Logging.Logging.Instance.LogError($"{title}: {ex}");
            MessageBox.Show(ex.Message, title, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        #region UI Events

        private void BrainRawImportBRW_OnProgress(object sender, int progress)
        {
            if (InvokeRequired)
            {
                BeginInvoke(BrainRawImportBRW_OnProgress, sender, progress);
                return;
            }

            pbProgress.Value = progress;
            if (progress == 100)
            {
                OpenRecording(brainRawImportBRW, $"{Path.GetFileName(_importFile)} ({brainRawImportBRW.Format})");
                pbProgress.Visible = false;
            }
        }

        /// <summary>
        /// Show a recording (opened from a file or recorded by a device) and give it to the detectors.
        /// </summary>
        /// <param name="data">recording</param>
        /// <param name="source">where it comes from: file name and format, or the device</param>
        private void OpenRecording(IBrainRawData data, string source)
        {
            brainRawData = data;
            lbRecording.Text = source + Environment.NewLine + Summary(data);
            // The slider covers every frame (the heat map shows one frame);
            // the signal window is clamped in RenderChannels.
            int frames = (int)Math.Min(int.MaxValue, brainRawData.SamplesCnt);
            tbrTimeLine.Minimum = 0;
            tbrTimeLine.Value = 0;
            tbrTimeLine.Maximum = Math.Max(0, frames - 1);
            tbrTimeLine.SmallChange = Math.Max(1, frames / 1000);
            tbrTimeLine.LargeChange = Math.Max(1, frames / 20);
            tbrTimeLine.TickFrequency = Math.Max(1, frames / 50);
            tbrTimeLine.Enabled = frames > 1;
            _selection = new bool[brainRawData.R, brainRawData.C];
            _selection_cnt = 0;
            SetSpikeDetectorsData(brainRawData);
            // A recording from a device or another file replaces an open file: close it, now nothing reads it.
            if (_edf != null && data != _edf) { _edf.Dispose(); _edf = null; }
            if (_nwb != null && data != _nwb) { _nwb.Dispose(); _nwb = null; }
            tmRender.Enabled = true;
        }

        /// <summary>
        /// Channels (recorded ones, and the grid), sampling rate and length of a recording,
        /// on two lines, e.g. "32 channels (6×6) · 250 Hz" and "5:21.000 (80 250 samples)".
        /// </summary>
        internal static string Summary(IBrainRawData data)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            long grid = (long)data.R * data.C;
            int channels = data switch
            {
                EdfRecording edf => edf.Labels.Count,
                NwbRecording nwb => nwb.RecordedChannels,
                BrainRawImportBRW brw => brw.RecordedChannels,
                _ => (int)grid,
            };
            string text = channels == 1 ? "1 channel" : $"{channels} channels";
            if (data.R > 1 && data.C > 1) { text += $" ({data.R}×{data.C})"; }

            double rate = data.SamplingRate;
            text += rate >= 1000 ? string.Format(inv, " · {0:0.###} kHz", rate / 1000) : string.Format(inv, " · {0:0.###} Hz", rate);
            if (rate > 0)
            {
                var length = TimeSpan.FromSeconds(data.SamplesCnt / rate);
                string time = length.TotalHours >= 1
                    ? string.Format(inv, "{0}:{1:mm\\:ss\\.fff}", (int)length.TotalHours, length)
                    : length.ToString(@"m\:ss\.fff", inv);
                text += Environment.NewLine + time;
            }
            return text + string.Format(inv, " ({0:#,0} samples)", data.SamplesCnt).Replace(',', ' ');
        }

        private void BrainRawImportBRW_OnError(object sender, Exception error)
        {
            if (InvokeRequired)
            {
                BeginInvoke(BrainRawImportBRW_OnError, sender, error);
                return;
            }

            pbProgress.Visible = false;
            brainRawData = null;
            lbRecording.Text = "";
            SetSpikeDetectorsData(null);
            ShowError("Cannot open file", error);
        }

        private void BrainComputerForm_Load(object sender, EventArgs e)
        {

        }

        private void tbrTimeLine_Scroll(object sender, EventArgs e)
        {
            string tip = tbrTimeLine.Value.ToString();
            if (brainRawData != null && brainRawData.SamplingRate > 0)
            {
                tip += $" ({tbrTimeLine.Value / brainRawData.SamplingRate:F3} s)";
            }
            ttSampleNum.SetToolTip(tbrTimeLine, tip);
            tmRender.Enabled = true;
        }

        private void FpHeatMap_MouseMove(object? sender, MouseEventArgs e)
        {
            string text = "";
            if (brainRawData != null)
            {
                Coordinates coordinates = fpHotMap.Plot.GetCoordinates(e.X, e.Y);
                int r = (int)(coordinates.Y + 0.5);
                int c = (int)(coordinates.X + 0.5);

                if (r >= 0 && r < brainRawData.R && c >= 0 && c < brainRawData.C)
                {
                    text = String.Format("R:{0} C:{1}", r, c);
                }
            }
            lbInfo.Text = text;
        }

        public void PixelSelectAction(ScottPlot.IPlotControl plotControl, ScottPlot.Pixel pixel)
        {
            if (_selection == null)
            {
                return;
            }
            Coordinates coordinates = plotControl.Plot.GetCoordinates(pixel.X, pixel.Y);
            int r = (int)(coordinates.Y + 0.5);
            int c = (int)(coordinates.X + 0.5);

            if (r < 0 || c < 0 || r >= _selection.GetLength(0) || c >= _selection.GetLength(1))
            {
                return;
            }

            _selection[r, c] = !_selection[r, c];
            _selection_cnt += _selection[r, c] ? 1 : -1;

            tmRender.Enabled = true;
        }
        #endregion

        #region Task
        private void tmRender_Tick(object sender, EventArgs e)
        {
            tmRender.Enabled = false;
            try
            {
                RenderHeatMap(tbrTimeLine.Value);
                RenderChannels(tbrTimeLine.Value);
            }
            catch (Exception ex)
            {
                ShowError("Render failed", ex);
            }
        }

        #endregion

        #region MENU

        #region File
        private async void openToolStripMenuItem_Click(object sender, EventArgs e)
        {
            try
            {
                using OpenFileDialog ofd = new OpenFileDialog();
                ofd.Filter = "Recordings (*.brw, *.nwb, *.edf, *.bdf)|*.brw;*.nwb;*.edf;*.bdf|brain wave files (*.brw)|*.brw"
                    + "|Neurodata Without Borders (*.nwb)|*.nwb|European Data Format (*.edf, *.bdf)|*.edf;*.bdf|All files (*.*)|*.*";
                if (ofd.ShowDialog() == DialogResult.OK)
                {
                    var extension = Path.GetExtension(ofd.FileName);
                    if (extension.Equals(".brw", StringComparison.OrdinalIgnoreCase))
                    {
                        brainRawData = null;
                        lbRecording.Text = "";
                        // Detectors must not read the file while it is being replaced.
                        SetSpikeDetectorsData(null);
                        CloseEdf();
                        pbProgress.Value = 0;
                        pbProgress.Visible = true;
                        _importFile = Path.GetFullPath(ofd.FileName);
                        brainRawImportBRW.Import(ofd.FileName);
                    }
                    else if (extension.Equals(".edf", StringComparison.OrdinalIgnoreCase)
                        || extension.Equals(".bdf", StringComparison.OrdinalIgnoreCase))
                    {
                        await OpenEdfAsync(ofd.FileName);
                    }
                    else if (extension.Equals(".nwb", StringComparison.OrdinalIgnoreCase))
                    {
                        await OpenNwbAsync(ofd.FileName);
                    }
                    else
                    {
                        MessageBox.Show($"Unsupported file type: {extension}", "Open",
                            MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }
                }
            }
            catch (Exception ex)
            {
                ShowError("Open failed", ex);
            }
        }

        /// <summary>
        /// Opens an EDF or BDF file in the background (BDF and signals of different ranges are read
        /// once for their range) and shows it; tells what was left out on reading.
        /// </summary>
        private async Task OpenEdfAsync(string fileName)
        {
            brainRawData = null;
            lbRecording.Text = "";
            SetSpikeDetectorsData(null);
            CloseEdf();
            fileToolStripMenuItem.Enabled = false;
            pbProgress.Value = 0;
            pbProgress.Visible = true;
            var progress = new Progress<int>(p => pbProgress.Value = Math.Clamp(p, 0, 100));
            try
            {
                EdfRecording edf = await Task.Run(() => EdfRecording.Open(fileName, progress));
                _edf = edf;
                OpenRecording(edf, $"{Path.GetFileName(fileName)} ({edf.Format})");
                Logging.Logging.Instance.LogInfo(
                    $"Opened {edf.Format}: {edf.Labels.Count} signals, {edf.SamplesCnt} samples @ {edf.SamplingRate} Hz: {fileName}");
                if (edf.Notes.Count > 0)
                {
                    MessageBox.Show(this, string.Join(Environment.NewLine + Environment.NewLine, edf.Notes),
                        Path.GetFileName(fileName), MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
            catch (Exception ex)
            {
                SetSpikeDetectorsData(null);
                ShowError("Cannot open file", ex);
            }
            finally
            {
                pbProgress.Visible = false;
                fileToolStripMenuItem.Enabled = true;
            }
        }

        /// <summary>Opens an NWB file in the background and shows its first ElectricalSeries.</summary>
        private async Task OpenNwbAsync(string fileName)
        {
            brainRawData = null;
            lbRecording.Text = "";
            SetSpikeDetectorsData(null);
            CloseEdf();
            fileToolStripMenuItem.Enabled = false;
            try
            {
                NwbRecording nwb = await Task.Run(() => NwbRecording.Open(fileName));
                _nwb = nwb;
                OpenRecording(nwb, $"{Path.GetFileName(fileName)} ({nwb.Format}, {nwb.SeriesName})");
                ApplyDetections(nwb);
                Logging.Logging.Instance.LogInfo(
                    $"Opened {nwb.Format}: {nwb.RecordedChannels} channels, {nwb.SamplesCnt} samples @ {nwb.SamplingRate} Hz: {fileName}");
                if (nwb.Notes.Count > 0)
                {
                    MessageBox.Show(this, string.Join(Environment.NewLine + Environment.NewLine, nwb.Notes),
                        Path.GetFileName(fileName), MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
            catch (Exception ex)
            {
                SetSpikeDetectorsData(null);
                ShowError("Cannot open file", ex);
            }
            finally
            {
                fileToolStripMenuItem.Enabled = true;
            }
        }

        /// <summary>
        /// The spikes of each detector that has some for <paramref name="data"/>, with its parameters
        /// and, when classified, the cluster of each spike.
        /// </summary>
        private List<NwbDetections> CollectDetections(IBrainRawData data)
        {
            var result = new List<NwbDetections>();
            foreach (IDetectedSpikes d in _spikeDetectors)
            {
                if (d.BrainRawData != data || d.PeakTimes.Length == 0 || d.ChannelIdx.Length != d.PeakTimes.Length) { continue; }
                string description = d.MethodName;
                try
                {
                    if (d.Control is ControlsUI.SpikeDetectionView view) { description = view.Panel.SaveComment(data); }
                }
                catch (Exception ex)
                {
                    Logging.Logging.Instance.LogWarning($"{d.MethodName}: {ex.Message}");
                }
                int[]? clusters = null;
                string[]? names = null;
                if (d.SpikesClustered is ISpikesClustered c && c.SpikesGroup.Length == d.PeakTimes.Length)
                {
                    clusters = c.SpikesGroup.Select(g => g == byte.MaxValue ? -1 : (int)g).ToArray();
                    names = c.SpikesGroupsNames;
                }
                result.Add(new NwbDetections(d.MethodName, description, (int[])d.ChannelIdx.Clone(), (long[])d.PeakTimes.Clone(),
                    (int[])d.Channels.Clone(), clusters, names));
            }
            return result;
        }

        /// <summary>Gives the spikes saved in an NWB file back to the detectors they came from.</summary>
        private void ApplyDetections(NwbRecording nwb)
        {
            foreach (NwbDetections saved in nwb.Detections)
            {
                IDetectedSpikes? d = _spikeDetectors.Cast<IDetectedSpikes>().FirstOrDefault(x => x.MethodName == saved.Method);
                if (d == null || d.BrainRawData != nwb)
                {
                    Logging.Logging.Instance.LogWarning($"NWB: no detector {saved.Method} for its {saved.Peaks.Length} spikes.");
                    continue;
                }
                try
                {
                    if (d.Control is ControlsUI.SpikeDetectionView view)
                    {
                        view.Panel.ApplySpikeTimes(nwb, saved.Channels, saved.Peaks);
                        Logging.Logging.Instance.LogInfo($"NWB: {saved.Peaks.Length} spikes given back to {saved.Method}.");
                    }
                }
                catch (Exception ex)
                {
                    Logging.Logging.Instance.LogWarning($"NWB: {saved.Method}: {ex.Message}");
                }
            }
        }

        /// <summary>Closes the EDF or NWB file shown, if any; the detectors must be off it already.</summary>
        private void CloseEdf()
        {
            _edf?.Dispose();
            _edf = null;
            _nwb?.Dispose();
            _nwb = null;
        }

        private async void saveToolStripMenuItem_Click(object sender, EventArgs e)
        {
            IBrainRawData? data = brainRawData;
            if (data == null)
            {
                MessageBox.Show("Nothing to save: open a recording or record one from a device.", "Save",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            string fileName;
            using (SaveFileDialog sfd = new SaveFileDialog
            {
                Filter = "brain wave files (*.brw)|*.brw|Neurodata Without Borders (*.nwb)|*.nwb",
                DefaultExt = "brw",
            })
            {
                if (sfd.ShowDialog() != DialogResult.OK) { return; }
                fileName = Path.GetFullPath(sfd.FileName);
            }
            if ((data == brainRawImportBRW && string.Equals(fileName, _importFile, StringComparison.OrdinalIgnoreCase))
                || (data is EdfRecording edf && string.Equals(fileName, edf.FileName, StringComparison.OrdinalIgnoreCase))
                || (data is NwbRecording open && string.Equals(fileName, open.FileName, StringComparison.OrdinalIgnoreCase)))
            {
                MessageBox.Show("The recording is read from this file: save it under another name.", "Save",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            NwbInfo? nwbInfo = null;
            if (Path.GetExtension(fileName).Equals(".nwb", StringComparison.OrdinalIgnoreCase))
            {
                // What the user entered last time stays; identifier and start are this recording's.
                nwbInfo = _nwbInfo ?? new NwbInfo();
                nwbInfo.Identifier = "";
                nwbInfo.SessionStart = data is NwbRecording source && source.SessionStart is DateTimeOffset start
                    ? start : DateTimeOffset.Now;
                if (!NwbInfoDialog.Edit(this, nwbInfo)) { return; }
                _nwbInfo = nwbInfo;
            }
            // Spikes of the detectors and their clusters go into the NWB file with the recording.
            IReadOnlyList<NwbDetections> detections = nwbInfo != null ? CollectDetections(data) : Array.Empty<NwbDetections>();
            IReadOnlyList<NwbMorphology> morphologies = nwbInfo != null
                ? _reconstructors
                    .Where(r => r.Result != null && r.ResultDetector?.BrainRawData == data)
                    .Select(r => new NwbMorphology(r.ResultDetector!.MethodName, r.Result!.AlgorithmInfo, r.Result.Neurons))
                    .ToList()
                : Array.Empty<NwbMorphology>();

            using var cts = new CancellationTokenSource();
            _exportCts = cts;
            fileToolStripMenuItem.Enabled = false;
            deviceToolStripMenuItem.Enabled = false;
            pbProgress.Value = 0;
            pbProgress.Visible = true;
            var progress = new Progress<int>(p => pbProgress.Value = Math.Clamp(p, 0, 100));
            try
            {
                if (nwbInfo != null)
                {
                    await Task.Run(() => NwbExport.Export(data, fileName, nwbInfo, progress, cts.Token, detections, morphologies));
                    Logging.Logging.Instance.LogInfo($"Saved NWB {NwbExport.NwbVersion}: {fileName}"
                        + string.Concat(detections.Select(d => $"; {d.Method}: {d.Peaks.Length} spikes{(d.Clusters != null ? ", classified" : "")}")));
                }
                else
                {
                    await Task.Run(() => BrainRawExportBRW.Export(data, fileName, progress, cts.Token));
                    Logging.Logging.Instance.LogInfo($"Saved BRW 3.x: {fileName}");
                }
            }
            catch (OperationCanceledException)
            {
                // Saving stopped because the window is closing.
            }
            catch (Exception ex)
            {
                ShowError("Save failed", ex);
            }
            finally
            {
                _exportCts = null;
                fileToolStripMenuItem.Enabled = true;
                deviceToolStripMenuItem.Enabled = true;
                pbProgress.Visible = false;
            }
            if (_closeAfterExport)
            {
                Close();
            }
        }

        private void exitToolStripMenuItem_Click(object sender, EventArgs e)
        {
            Close();
        }
        #endregion

        #region Device

        private void AddDeviceMenuItems(IEnumerable<IBrainDevice> devices)
        {
            foreach (IBrainDevice device in devices)
            {
                var item = new ToolStripMenuItem { Name = device.Name, Text = device.Name + "...", Tag = device };
                item.Click += DeviceToolStripMenuItem_Click;
                deviceToolStripMenuItem.DropDownItems.Add(item);
                if (device is IStreamingDevice streaming)
                {
                    var live = new ToolStripMenuItem { Name = device.Name + "Live", Text = device.Name + " live...", Tag = streaming };
                    live.Click += LiveToolStripMenuItem_Click;
                    deviceToolStripMenuItem.DropDownItems.Add(live);
                }
            }
            deviceToolStripMenuItem.DropDownItems.Add(new ToolStripSeparator());
            var replay = new ToolStripMenuItem { Name = "ReplayLive", Text = "Replay the open recording live..." };
            replay.Click += ReplayToolStripMenuItem_Click;
            deviceToolStripMenuItem.DropDownItems.Add(replay);
        }

        /// <summary>
        /// The open recording played back as a stream, through an online detector, as if it
        /// were being recorded: the spikes found go to that detector's window.
        /// </summary>
        private void ReplayToolStripMenuItem_Click(object? sender, EventArgs e)
        {
            IBrainRawData? raw = brainRawData;
            const string title = "Replay";
            if (raw == null) { MessageBox.Show(this, "Open a recording first.", title); return; }
            try
            {
                using var parameters = new ReplayControl(raw, tbrTimeLine.Value);
                using var form = new LiveForm(title + ": " + lbRecording.Text.Split(Environment.NewLine)[0], parameters,
                    () => new RecordingStream(raw, parameters.Speed, from: parameters.FromSample), _spikeDetectors.Cast<IDetectedSpikes>(),
                    "Stop gives the spikes found to the detector's window, as if it had found them in the recording.");
                if (form.ShowDialog(this) != DialogResult.OK || form.Recording != raw || brainRawData != raw) { return; }
                if (form.Detector is { Control: ControlsUI.SpikeDetectionView view } d && d.BrainRawData == raw)
                {
                    long[] peaks = form.Peaks.Select(p => p + form.From).ToArray();
                    view.Panel.ApplySpikeTimes(raw, form.Channels, peaks);
                    Logging.Logging.Instance.LogInfo($"Replay: {peaks.Length} spikes found online given to {d.MethodName}.");
                }
            }
            catch (Exception ex)
            {
                ShowError(title, ex);
            }
        }

        /// <summary>
        /// Live recording: the recording is opened as a recorded one, and the spikes found while
        /// it ran go to the detector that found them, as if loaded from a file.
        /// </summary>
        private void LiveToolStripMenuItem_Click(object? sender, EventArgs e)
        {
            if (sender is not ToolStripMenuItem { Tag: IStreamingDevice device }) { return; }
            try
            {
                using var form = new LiveForm(device, _spikeDetectors.Cast<IDetectedSpikes>());
                if (form.ShowDialog(this) != DialogResult.OK || form.Recording == null) { return; }
                IBrainRawData raw = form.Recording;
                OpenRecording(raw, "Recorded live: " + device.Name);
                device.Recorded(raw);
                if (form.Detector is { Control: ControlsUI.SpikeDetectionView view } d && d.BrainRawData == raw)
                {
                    view.Panel.ApplySpikeTimes(raw, form.Channels, form.Peaks);
                    Logging.Logging.Instance.LogInfo($"Live: {form.Peaks.Length} spikes found online given to {d.MethodName}.");
                }
            }
            catch (Exception ex)
            {
                ShowError(device.Name, ex);
            }
        }

        private void DeviceToolStripMenuItem_Click(object? sender, EventArgs e)
        {
            if (sender is not ToolStripMenuItem { Tag: IBrainDevice device }) { return; }
            try
            {
                using var form = new DeviceRecordForm(device);
                if (form.ShowDialog(this) == DialogResult.OK && form.Recording != null)
                {
                    OpenRecording(form.Recording, "Recorded: " + device.Name);
                    device.Recorded(form.Recording);
                }
            }
            catch (Exception ex)
            {
                ShowError(device.Name, ex);
            }
        }

        #endregion

        #region Analisys


        private void AddSpikeDetectorMenuItems(SpikeDetectorCollection spikeDetectors)
        {
            List<ToolStripItem> ts = new List<ToolStripItem>();
            foreach (IDetectedSpikes spikeDetector in spikeDetectors)
            {
                ToolStripMenuItem toolStripMenuItem = new ToolStripMenuItem();
                toolStripMenuItem.Name = spikeDetector.MethodName;
                toolStripMenuItem.Size = new Size(224, 26);
                toolStripMenuItem.Text = spikeDetector.MethodName;
                toolStripMenuItem.Tag = spikeDetector;
                toolStripMenuItem.Click += SpikeDetectorToolStripMenuItem_Click;
                ts.Add(toolStripMenuItem);
            }
            spikesDetectionToolStripMenuItem.DropDownItems.AddRange(ts.ToArray());
        }

        private void SetSpikeDetectorsData(IBrainRawData? data)
        {
            foreach (IDetectedSpikes spikeDetector in _spikeDetectors)
            {
                try
                {
                    spikeDetector.BrainRawData = data;
                }
                catch (Exception ex)
                {
                    Logging.Logging.Instance.LogWarning($"{spikeDetector.MethodName}: {ex.Message}");
                }
            }
        }

        /// <summary>A menu item per classifier; each opens its window, given every detector's spikes.</summary>
        private void AddClustererMenuItems(IEnumerable<ISpikeClusterer> clusterers)
        {
            foreach (ISpikeClusterer clusterer in clusterers)
            {
                var item = new ToolStripMenuItem { Text = clusterer.Name, Tag = clusterer };
                item.Click += (s, e) =>
                {
                    try
                    {
                        clusterer.Detectors = _spikeDetectors.Cast<IDetectedSpikes>().ToList();
                        ShowPluginWindow(clusterer, clusterer.Name, () => clusterer.Control);
                    }
                    catch (Exception ex)
                    {
                        ShowError(clusterer.Name, ex);
                    }
                };
                spikesClusteringToolStripMenuItem.DropDownItems.Add(item);
            }
        }

        /// <summary>A menu item per reconstruction plugin; each opens its window, given every detector's spikes.</summary>
        private void AddMorphologyMenuItems(IEnumerable<IMorphologyReconstructor> reconstructors)
        {
            foreach (IMorphologyReconstructor reconstructor in reconstructors)
            {
                _reconstructors.Add(reconstructor);
                var item = new ToolStripMenuItem { Text = reconstructor.Name, Tag = reconstructor };
                item.Click += (s, e) =>
                {
                    try
                    {
                        reconstructor.Detectors = _spikeDetectors.Cast<IDetectedSpikes>().ToList();
                        ShowPluginWindow(reconstructor, reconstructor.Name, () => reconstructor.Control);
                    }
                    catch (Exception ex)
                    {
                        ShowError(reconstructor.Name, ex);
                    }
                };
                morphologyReconstructionToolStripMenuItem.DropDownItems.Add(item);
            }
        }

        private void AddProgramMenuItems(IEnumerable<IBrainProgram> programs)
        {
            foreach (IBrainProgram program in programs)
            {
                var item = new ToolStripMenuItem { Text = program.Name, Tag = program };
                item.Click += (s, e) =>
                {
                    try
                    {
                        ShowPluginWindow(program, program.Name, () => program.Control);
                    }
                    catch (Exception ex)
                    {
                        ShowError(program.Name, ex);
                    }
                };
                programToolStripMenuItem.DropDownItems.Add(item);
            }
        }

        /// <summary>
        /// Show a plugin's window, made on first use. Closing hides it, so its result stays for
        /// the next opening.
        /// </summary>
        private void ShowPluginWindow(object plugin, string title, Func<Control> control)
        {
            if (!_pluginForms.TryGetValue(plugin, out Form? form) || form.IsDisposed)
            {
                form = new Form { Text = title, Icon = ControlsUI.AppIcon.Icon, Size = new Size(1200, 800), StartPosition = FormStartPosition.CenterScreen };
                Control content = control();
                content.Dock = DockStyle.Fill;
                form.Controls.Add(content);
                form.FormClosing += (fs, fe) =>
                {
                    if (fe.CloseReason == CloseReason.UserClosing) { fe.Cancel = true; ((Form)fs!).Hide(); }
                };
                _pluginForms[plugin] = form;
            }
            form.Show();
            form.Activate();
        }

        private readonly Dictionary<object, Form> _pluginForms = new();

        private void SpikeDetectorToolStripMenuItem_Click(object? sender, EventArgs e)
        {
            if (sender is ToolStripMenuItem { Tag: IDetectedSpikes spikeDetector })
            {
                _spikeDetectionForm.SetSpikeDetector(spikeDetector);
                _spikeDetectionForm.Show();
            }
        }


        #region Spike Detection

        #endregion

        #endregion

        #endregion

        #region Render

        private void RenderHeatMap(int pos)
        {
            var plot = fpHotMap.Plot;
            plot.Clear();
            if (_turbo_cb != null)
            {
                plot.Remove(_turbo_cb);
                _turbo_cb = null;
            }
            if (brainRawData != null)
            {
                var brw = brainRawData.GetHeatMap(pos);
                // ScottPlot's Heatmap.Update throws on a map with no finite value (even with a
                // ManualRange), so such a frame (nothing recorded or readable) is not drawn.
                if (ControlsUI.HeatMapScale.Robust(brw) is var (min, max))
                {
                    var hm = plot.Add.Heatmap(brw);
                    hm.ManualRange = new ScottPlot.Range(min, max);
                    hm.FlipVertically = true;
                    hm.Colormap = _turbo;
                    _turbo_cb = plot.Add.ColorBar(hm);
                }
                else
                {
                    plot.Add.Annotation("No recorded electrodes in this frame");
                }

                plot.Axes.SetLimitsY(bottom: -0.5, top: brainRawData.R - 0.5);
                plot.Axes.SetLimitsX(left: -0.5, right: brainRawData.C - 0.5);

                if (_selection != null)
                {
                    for (int r = 0; r < _selection.GetLength(0); ++r)
                    {
                        for (int c = 0; c < _selection.GetLength(1); ++c)
                        {
                            if (_selection[r, c])
                            {
                                // Heat map cells are centred on integer coordinates.
                                var rc = plot.Add.Rectangle(c - 0.5, c + 0.5, r - 0.5, r + 0.5);
                                rc.FillColor = Colors.White;
                                rc.LineStyle.Color = Colors.Black;
                            }
                        }
                    }
                }

            }
            fpHotMap.Refresh();
        }

        private void RenderChannels(int pos)
        {
            var plot = fpCharts.Plot;
            plot.Clear();
            if (brainRawData == null)
            {
                plot.Add.Annotation("Open a recording: File → Open");
            }
            else if (_selection_cnt <= 0)
            {
                plot.Add.Annotation("Click electrodes on the heat map to show their signals");
            }
            if (brainRawData != null && _selection != null && brainRawData.SamplesCnt > 0)
            {
                // Keep a full window: near the end of the recording, shift it back instead of shrinking it.
                int cnt = (int)Math.Min(_min_signal_points_count, brainRawData.SamplesCnt);
                pos = (int)Math.Max(0, Math.Min(pos, (long)brainRawData.SamplesCnt - cnt));
                for (int r = 0; r < brainRawData.R; ++r)
                {
                    for (int c = 0; c < brainRawData.C; ++c)
                    {
                        if (!_selection[r, c]) { continue; }
                        double[]? values = brainRawData.GetValue(r, c, pos, cnt);
                        if (values == null) { continue; }
                        var signal = plot.Add.Signal(values);
                        signal.LegendText = String.Format("R:{0} C:{1}", r, c);
                        signal.Data.Period = 1 / brainRawData.SamplingRate;
                        // X axis is in seconds: offset must be converted from samples.
                        signal.Data.XOffset = pos / brainRawData.SamplingRate;
                    }
                }
                plot.Axes.AutoScale();
            }
            fpCharts.Refresh();
        }
        #endregion

    }
}
