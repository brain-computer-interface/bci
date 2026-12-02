using System.Globalization;
using ControlsUI;
using NeuroInterfaces;

namespace SpikeDetectorFIR
{
    /// <summary>
    /// Parameters of the FIR spike detector; shown in a <see cref="SpikeDetectionView"/>.
    /// </summary>
    public partial class SpikeDetectorFIRControl : UserControl, ISpikeDetectorPanel
    {
        private readonly SpikeDetectorFIR _detector;

        /// <summary>
        /// Constructor
        /// </summary>
        /// <param name="detector">detector whose parameters this control edits</param>
        public SpikeDetectorFIRControl(SpikeDetectorFIR detector)
        {
            _detector = detector;
            InitializeComponent();

            SetUp(nudTemplateMs, 0.1, 20, detector.TemplateMs);
            SetUp(nudTrainingS, 0.1, 3600, detector.TrainingS);
            SetUp(nudRefinements, 0, 20, detector.Refinements);
            SetUp(nudMteo, 0.5, 1000, detector.MteoMultiplier);
            SetUp(nudMinSnr, 0, 100, detector.MinSnr);
            SetUp(nudThreshold, 0.01, 10, detector.FixedThreshold);
            cbFixedThreshold.Checked = detector.FixedThresholdEnabled;
            nudThreshold.Enabled = cbFixedThreshold.Checked;
            SetUp(nudCutoffHz, 1, 100000, detector.CutoffHz);
            cbHighPass.Checked = detector.HighPassEnabled;
            nudCutoffHz.Enabled = cbHighPass.Checked;
            SetUp(nudWindowMs, 0.2, 100, detector.WindowMs);
            SetUp(nudRefractoryMs, 0, 100, detector.RefractoryMs);

            cbFixedThreshold.CheckedChanged += (s, e) => nudThreshold.Enabled = cbFixedThreshold.Checked;
            cbHighPass.CheckedChanged += (s, e) => nudCutoffHz.Enabled = cbHighPass.Checked;
            nudTemplateMs.ValueChanged += (s, e) => ShowInfo();
            _detector.OnDetectedSpikes += s =>
            {
                if (IsDisposed || !IsHandleCreated) { return; }
                if (InvokeRequired) { BeginInvoke(ShowInfo); } else { ShowInfo(); }
            };
            ShowInfo();
        }

        private static void SetUp(NumericUpDown box, double min, double max, double value)
        {
            box.Minimum = (decimal)min;
            box.Maximum = (decimal)max;
            box.Value = (decimal)Math.Clamp(Math.Round(value, box.DecimalPlaces), min, max);
        }

        /// <summary>
        /// The template length in samples of the open recording, and after a detection the
        /// number of channels that got a filter.
        /// </summary>
        private void ShowInfo()
        {
            double fs = _detector.BrainRawData?.SamplingRate ?? 0;
            if (!(fs > 0))
            {
                lbInfo.Text = "";
                return;
            }
            int tf = (int)Math.Round((double)nudTemplateMs.Value * fs / 1000);
            string text = string.Format(CultureInfo.InvariantCulture, "Template {0} samples at {1:0.#} kHz", tf, fs / 1000);
            if (_detector.Models.Count > 0)
            {
                text += $"; filters on {_detector.Models.Values.Count(m => m.Usable)} of {_detector.Models.Count} ch";
            }
            lbInfo.Text = text;
        }

        private FirSettings ReadSettings(IBrainRawData raw)
        {
            _detector.TemplateMs = (double)nudTemplateMs.Value;
            _detector.TrainingS = (double)nudTrainingS.Value;
            _detector.Refinements = (int)nudRefinements.Value;
            _detector.MteoMultiplier = (double)nudMteo.Value;
            _detector.MinSnr = (double)nudMinSnr.Value;
            _detector.FixedThresholdEnabled = cbFixedThreshold.Checked;
            _detector.FixedThreshold = (double)nudThreshold.Value;
            _detector.CutoffHz = (double)nudCutoffHz.Value;
            _detector.HighPassEnabled = cbHighPass.Checked;
            _detector.WindowMs = (double)nudWindowMs.Value;
            _detector.RefractoryMs = (double)nudRefractoryMs.Value;
            return _detector.CurrentSettings(raw);
        }

        #region ISpikeDetectorPanel
        /// <inheritdoc />
        public string Title => "FIR";

        /// <inheritdoc />
        public IDetectedSpikes Spikes => _detector;

        /// <inheritdoc />
        public int Generation => _detector.Generation;

        /// <inheritdoc />
        public event EventHandler? RecordingChanged
        {
            add => _detector.RecordingChanged += value;
            remove => _detector.RecordingChanged -= value;
        }

        /// <inheritdoc />
        public Control ParametersControl => this;

        /// <inheritdoc />
        public Func<IProgress<int>, CancellationToken, Action> PrepareDetection(IBrainRawData raw)
        {
            FirSettings settings = ReadSettings(raw);
            return (progress, cancel) =>
            {
                FirResult result = SpikeDetectorFIR.Detect(raw, settings, null, progress, cancel);
                return () => _detector.Apply(result);
            };
        }

        /// <inheritdoc />
        public string SaveComment(IBrainRawData raw)
        {
            // The settings the spikes were found (or loaded) with, not what the boxes show now.
            FirSettings s = _detector.AppliedSettings ?? ReadSettings(raw);
            return string.Format(CultureInfo.InvariantCulture,
                "FIR spike detection (Franke et al. 2010): template {0} samples, training {1} samples, {2} refinements, "
                + "training MTEO threshold {9} x median, min SNR {3}, threshold {4}, {5}, window {6} samples, refractory {7} samples, "
                + "sampling rate {8} Hz",
                s.TemplateSamples, s.TrainingSamples, s.Refinements, s.MinSnr,
                s.AutoThreshold ? "optimal per channel" : s.FixedThreshold.ToString(CultureInfo.InvariantCulture),
                s.HighPass ? string.Format(CultureInfo.InvariantCulture, "high-pass {0} Hz", s.CutoffHz) : "no filter (offset removed)",
                s.WindowSamples, s.RefractorySamples, s.SamplingRate, s.MteoMultiplier);
        }

        /// <inheritdoc />
        public void ApplySpikeTimes(IBrainRawData raw, int[] channels, long[] peaks)
        {
            // Waveforms are cut with the current window settings.
            _detector.Apply(SpikeDetectorFIR.FromSpikeTimes(raw, ReadSettings(raw), channels, peaks));
        }

        /// <inheritdoc />
        public string ChannelDetails(int ch)
        {
            if (!_detector.Models.TryGetValue(ch, out FirModel? m) || m.Filter.Length == 0) { return ""; }
            return string.Format(CultureInfo.InvariantCulture, ", SNR {0:0.00}, threshold {1:0.00}", m.Snr, m.Threshold);
        }
        #endregion
    }
}
