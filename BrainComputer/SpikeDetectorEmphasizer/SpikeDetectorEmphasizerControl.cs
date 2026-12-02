using System.Globalization;
using ControlsUI;
using NeuroInterfaces;

namespace SpikeDetectorEmphasizer
{
    /// <summary>
    /// Parameters of the Emphasizer spike detector; shown in a <see cref="SpikeDetectionView"/>.
    /// </summary>
    public partial class SpikeDetectorEmphasizerControl : UserControl, ISpikeDetectorPanel
    {
        private readonly SpikeDetectorEmphasizer _detector;
        private bool _loading;

        /// <summary>
        /// Constructor
        /// </summary>
        /// <param name="detector">detector whose parameters this control edits</param>
        public SpikeDetectorEmphasizerControl(SpikeDetectorEmphasizer detector)
        {
            _detector = detector;
            InitializeComponent();

            _loading = true;
            cbOperator.Items.AddRange(Enum.GetNames<EmphasizerOperator>());
            cbMethod.Items.AddRange(Enum.GetNames<ThresholdMethod>());
            cbOperator.SelectedIndex = (int)detector.Operator;
            _lastOperator = detector.Operator;
            cbMethod.SelectedIndex = (int)detector.Method;
            SetUp(nudMultiplier, 0.1, 10000, detector.Multiplier);
            SetUp(nudThresholdMs, 0.1, 1000, detector.ThresholdMs);
            SetUp(nudCutoffHz, 1, 100000, detector.CutoffHz);
            cbHighPass.Checked = detector.HighPassEnabled;
            nudCutoffHz.Enabled = cbHighPass.Checked;
            nudThresholdMs.Enabled = detector.Method != ThresholdMethod.Block;
            SetUp(nudWindowMs, 0.2, 100, detector.WindowMs);
            SetUp(nudRefractoryMs, 0, 100, detector.RefractoryMs);
            _loading = false;

            cbMethod.SelectedIndexChanged += (s, e) => MethodChanged();
            cbOperator.SelectedIndexChanged += (s, e) => OperatorChanged();
            cbHighPass.CheckedChanged += (s, e) => nudCutoffHz.Enabled = cbHighPass.Checked;
            nudThresholdMs.ValueChanged += (s, e) => ShowThresholdSamples();
            _detector.OnDetectedSpikes += s =>
            {
                if (IsDisposed || !IsHandleCreated) { return; }
                if (InvokeRequired) { BeginInvoke(ShowThresholdSamples); } else { ShowThresholdSamples(); }
            };
            ShowThresholdSamples();
        }

        private static void SetUp(NumericUpDown box, double min, double max, double value)
        {
            box.Minimum = (decimal)min;
            box.Maximum = (decimal)max;
            box.Value = (decimal)Math.Clamp(Math.Round(value, box.DecimalPlaces), min, max);
        }

        private ThresholdMethod SelectedMethod => (ThresholdMethod)Math.Max(0, cbMethod.SelectedIndex);

        private EmphasizerOperator SelectedOperator => (EmphasizerOperator)Math.Max(0, cbOperator.SelectedIndex);

        /// <summary>
        /// Emphasizers differ in scale: switch to the new one's default multiplier if it differs
        /// from the old one's (a multiplier tuned for the old one would not suit it).
        /// </summary>
        private void OperatorChanged()
        {
            if (_loading) { return; }
            double before = SpikeDetectorEmphasizer.DefaultMultiplier(_lastOperator, SelectedMethod);
            _lastOperator = SelectedOperator;
            double after = SpikeDetectorEmphasizer.DefaultMultiplier(SelectedOperator, SelectedMethod);
            if (after != before) { nudMultiplier.Value = (decimal)after; }
        }
        private EmphasizerOperator _lastOperator;

        /// <summary>
        /// The mean and the median need different spans and multipliers: switch to the other's defaults.
        /// </summary>
        private void MethodChanged()
        {
            if (_loading) { return; }
            ThresholdMethod m = SelectedMethod;
            nudMultiplier.Value = (decimal)SpikeDetectorEmphasizer.DefaultMultiplier(SelectedOperator, m);
            nudThresholdMs.Value = (decimal)Math.Round(SpikeDetectorEmphasizer.DefaultThresholdMs(m), nudThresholdMs.DecimalPlaces);
            nudThresholdMs.Enabled = m != ThresholdMethod.Block;
            ShowThresholdSamples();
        }

        /// <summary>
        /// The span of the threshold statistic in samples of the open recording.
        /// </summary>
        private void ShowThresholdSamples()
        {
            double fs = _detector.BrainRawData?.SamplingRate ?? 0;
            if (SelectedMethod == ThresholdMethod.Block)
            {
                lbThresholdSamples.Text = fs > 0
                    ? string.Format(CultureInfo.InvariantCulture, "Threshold over blocks of {0} samples = {1:0.#} s",
                        SpikeDetectorEmphasizer.BlockSamples, SpikeDetectorEmphasizer.BlockSamples / fs)
                    : "Threshold over blocks of the recording";
                return;
            }
            double samples = (double)nudThresholdMs.Value * fs / 1000;
            if (!(fs > 0) || samples < 0.5)
            {
                lbThresholdSamples.Text = "";
                return;
            }
            int n = SelectedMethod == ThresholdMethod.Median
                ? EmphasizerSettings.NearestPowerOf5(samples)
                : (int)Math.Round(samples);
            lbThresholdSamples.Text = string.Format(CultureInfo.InvariantCulture,
                "Threshold over {0} samples = {1:0.##} ms at {2:0.#} kHz", n, n * 1000 / fs, fs / 1000);
        }

        private EmphasizerSettings ReadSettings(IBrainRawData raw)
        {
            _detector.Operator = SelectedOperator;
            _detector.Method = SelectedMethod;
            _detector.Multiplier = (double)nudMultiplier.Value;
            _detector.ThresholdMs = (double)nudThresholdMs.Value;
            _detector.CutoffHz = (double)nudCutoffHz.Value;
            _detector.HighPassEnabled = cbHighPass.Checked;
            _detector.WindowMs = (double)nudWindowMs.Value;
            _detector.RefractoryMs = (double)nudRefractoryMs.Value;
            return _detector.CurrentSettings(raw);
        }

        #region ISpikeDetectorPanel
        /// <inheritdoc />
        public string Title => "Emphasizer";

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
            EmphasizerSettings settings = ReadSettings(raw);
            return (progress, cancel) =>
            {
                EmphasizerResult result = SpikeDetectorEmphasizer.Detect(raw, settings, null, progress, cancel);
                return () => _detector.Apply(result);
            };
        }

        /// <inheritdoc />
        public string SaveComment(IBrainRawData raw)
        {
            // The settings the spikes were found (or loaded) with, not what the boxes show now.
            EmphasizerSettings s = _detector.AppliedSettings ?? ReadSettings(raw);
            return string.Format(CultureInfo.InvariantCulture,
                "Emphasizer spike detection: {0}, threshold {1} x {2}, {3}, "
                + "window {4} samples, refractory {5} samples, sampling rate {6} Hz",
                s.Operator, s.Multiplier,
                s.Method == ThresholdMethod.Block
                    ? string.Format(CultureInfo.InvariantCulture, "median of blocks of {0} samples", SpikeDetectorEmphasizer.BlockSamples)
                    : string.Format(CultureInfo.InvariantCulture, "{0} over {1} samples", s.Method.ToString().ToLowerInvariant(), s.ThresholdSamples),
                s.HighPass ? string.Format(CultureInfo.InvariantCulture, "high-pass {0} Hz", s.CutoffHz) : "no filter (offset removed)",
                s.WindowSamples, s.RefractorySamples, s.SamplingRate);
        }

        /// <inheritdoc />
        public void ApplySpikeTimes(IBrainRawData raw, int[] channels, long[] peaks)
        {
            // Waveforms are cut with the current window settings.
            _detector.Apply(SpikeDetectorEmphasizer.FromSpikeTimes(raw, ReadSettings(raw), channels, peaks));
        }

        /// <inheritdoc />
        public string ChannelDetails(int ch) => "";
        #endregion
    }
}
