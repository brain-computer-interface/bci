using System.Globalization;
using ControlsUI;
using NeuroInterfaces;

namespace SpikeDetectorRMS
{
    /// <summary>
    /// Parameters of the RMS spike detector; shown in a <see cref="SpikeDetectionView"/>.
    /// </summary>
    public partial class SpikeDetectorRMSControl : UserControl, ISpikeDetectorPanel
    {
        private readonly SpikeDetectorRMS _detector;

        /// <summary>
        /// Constructor
        /// </summary>
        /// <param name="detector">detector whose parameters this control edits</param>
        public SpikeDetectorRMSControl(SpikeDetectorRMS detector)
        {
            _detector = detector;
            InitializeComponent();

            SetUp(ntbRMS, 1, 100, (long)Math.Round(detector.Threshold));
            SetUp(ntbWindowMs, 1, 100, (long)Math.Round(detector.WindowMs));
            SetUp(ntbBlockWindows, 1, 1_000_000, detector.BlockWindows);
            nudCutoffHz.Minimum = 1;
            nudCutoffHz.Maximum = 100000;
            nudCutoffHz.Value = (decimal)Math.Clamp(detector.CutoffHz, 1, 100000);
            cbHighPass.Checked = detector.HighPassEnabled;
            nudCutoffHz.Enabled = cbHighPass.Checked;
            cbHighPass.CheckedChanged += (s, e) => nudCutoffHz.Enabled = cbHighPass.Checked;
        }

        private static void SetUp(NumTextBox box, long min, long max, long value)
        {
            box.MinValue = min;
            box.MaxValue = max;
            box.Value = Math.Clamp(value, min, max);
            box.Text = box.Value.ToString(CultureInfo.InvariantCulture);
        }

        private RmsSettings ReadSettings(IBrainRawData raw)
        {
            _detector.Threshold = ntbRMS.Value;
            _detector.WindowMs = ntbWindowMs.Value;
            _detector.BlockWindows = (int)ntbBlockWindows.Value;
            _detector.CutoffHz = (double)nudCutoffHz.Value;
            _detector.HighPassEnabled = cbHighPass.Checked;
            return _detector.CurrentSettings(raw);
        }

        #region ISpikeDetectorPanel
        /// <inheritdoc />
        public string Title => "RMS";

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
            RmsSettings settings = ReadSettings(raw);
            return (progress, cancel) =>
            {
                RmsResult result = SpikeDetectorRMS.Detect(raw, settings, null, progress, cancel);
                return () => _detector.Apply(result);
            };
        }

        /// <inheritdoc />
        public string SaveComment(IBrainRawData raw)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "RMS spike detection: threshold {0} RMS, window {1} ms, block {2} windows, high-pass {3}, sampling rate {4} Hz",
                _detector.Threshold, _detector.WindowMs, _detector.BlockWindows,
                _detector.HighPassEnabled ? string.Format(CultureInfo.InvariantCulture, "{0} Hz", _detector.CutoffHz) : "off",
                raw.SamplingRate);
        }

        /// <inheritdoc />
        public void ApplySpikeTimes(IBrainRawData raw, int[] channels, long[] peaks)
        {
            // Waveforms are cut with the current window settings.
            _detector.Apply(SpikeDetectorRMS.FromSpikeTimes(raw, ReadSettings(raw), channels, peaks));
        }

        /// <inheritdoc />
        public string ChannelDetails(int ch)
        {
            int i = Array.IndexOf(_detector.Channels, ch);
            if (i < 0 || i >= _detector.ChannelRms.Length) { return ""; }
            double rms = _detector.ChannelRms[i];
            return double.IsFinite(rms) ? $", RMS {rms:0.#} µV" : "";
        }
        #endregion
    }
}
