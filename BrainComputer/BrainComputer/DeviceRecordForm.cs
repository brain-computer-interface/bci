using NeuroInterfaces;

namespace BrainComputer
{
    /// <summary>
    /// Window of a device: its parameters, Record and Cancel, and progress. When the recording
    /// is done the window closes with OK and <see cref="Recording"/> holds it.
    /// </summary>
    internal sealed class DeviceRecordForm : Form
    {
        private readonly IBrainDevice _device;
        private readonly Button _record = new() { Text = "Record", AutoSize = true };
        private readonly Button _cancel = new() { Text = "Cancel", AutoSize = true };
        private readonly ProgressBar _progress = new() { Dock = DockStyle.Fill, Visible = false };
        private CancellationTokenSource? _cts;
        private bool _closeRequested;

        public DeviceRecordForm(IBrainDevice device)
        {
            _device = device;
            Text = device.Name;
            Icon = ControlsUI.AppIcon.Icon;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;

            var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
            buttons.Controls.Add(_cancel);
            buttons.Controls.Add(_record);

            var layout = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Dock = DockStyle.Fill, Padding = new Padding(6) };
            Control parameters = device.ParametersControl;
            parameters.Dock = DockStyle.None;
            layout.Controls.Add(parameters);
            layout.Controls.Add(_progress);
            layout.Controls.Add(buttons);
            Controls.Add(layout);

            AcceptButton = _record;
            _record.Click += Record_Click;
            _cancel.Click += (s, e) =>
            {
                if (_cts != null) { _cts.Cancel(); }
                else { DialogResult = DialogResult.Cancel; }
            };
            FormClosing += (s, e) =>
            {
                // The device's control outlives the window: take it out before the window is disposed.
                if (_cts != null)
                {
                    // Close once the recording has stopped.
                    _closeRequested = true;
                    _cts.Cancel();
                    e.Cancel = true;
                    return;
                }
                layout.Controls.Remove(parameters);
            };
        }

        /// <summary>The recording, once the window has closed with OK.</summary>
        public IBrainRawData? Recording { get; private set; }

        private async void Record_Click(object? sender, EventArgs e)
        {
            Func<IProgress<int>, CancellationToken, IBrainRawData> job;
            try
            {
                job = _device.PrepareRecording();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, _device.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            using var cts = new CancellationTokenSource();
            _cts = cts;
            _record.Enabled = false;
            _device.ParametersControl.Enabled = false;
            _progress.Value = 0;
            _progress.Visible = true;
            var progress = new Progress<int>(p => _progress.Value = Math.Clamp(p, 0, 100));
            try
            {
                IBrainRawData raw = await Task.Run(() => job(progress, cts.Token));
                _cts = null;
                Recording = raw;
                DialogResult = DialogResult.OK;
            }
            catch (OperationCanceledException)
            {
                // Cancelled by the user: keep the window open.
            }
            catch (Exception ex)
            {
                Logging.Logging.Instance.LogError($"{_device.Name}: {ex}");
                MessageBox.Show(this, ex.Message, _device.Name, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                _cts = null;
                _record.Enabled = true;
                _device.ParametersControl.Enabled = true;
                _progress.Visible = false;
            }
            if (_closeRequested && DialogResult != DialogResult.OK)
            {
                DialogResult = DialogResult.Cancel;
            }
        }
    }
}
