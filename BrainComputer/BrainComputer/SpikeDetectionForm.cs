using BrainComputer.Collections;
using NeuroInterfaces;

namespace BrainComputer
{
    /// <summary>
    /// Form for spike detectors
    /// </summary>
    internal partial class SpikeDetectionForm : Form
    {
        IDetectedSpikes? _spikeDetector = null;

        /// <summary>
        /// Constructor
        /// </summary>
        public SpikeDetectionForm()
        {
            InitializeComponent();
            Icon = ControlsUI.AppIcon.Icon;
            this.FormClosing += SpikeDetectionForm_FormClosing;
        }

        public new void Show()
        {
            if (_spikeDetector != null)
            {
                // Replace the previous detector's control instead of stacking controls.
                this.Controls.Clear();
                _spikeDetector.Control.Dock = DockStyle.Fill;
                this.Controls.Add(_spikeDetector.Control);
                this.Text = _spikeDetector.MethodName;
                base.Show();
            }
        }

        public void SetSpikeDetector(IDetectedSpikes spikeDetector)
        {
            _spikeDetector = spikeDetector;
        }

        private void SpikeDetectionForm_FormClosing(object? sender, FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                _spikeDetector = null;
                Hide();
            }
        }


    }
}
