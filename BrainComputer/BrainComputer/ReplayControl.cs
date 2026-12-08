using NeuroInterfaces;

namespace BrainComputer
{
    /// <summary>Parameters of a replay: how fast, and from where in the recording.</summary>
    internal sealed class ReplayControl : UserControl
    {
        private readonly NumericUpDown _speed = new() { Minimum = 0, Maximum = 1000, DecimalPlaces = 1, Increment = 0.5m, Value = 1, Width = 80 };
        private readonly NumericUpDown _from = new() { Minimum = 0, DecimalPlaces = 3, Increment = 1, Width = 100 };
        private readonly double _fs;
        private readonly long _samples;

        /// <param name="raw">the recording</param>
        /// <param name="at">sample to start at by default</param>
        public ReplayControl(IBrainRawData raw, long at)
        {
            _fs = raw.SamplingRate;
            _samples = raw.SamplesCnt;
            double seconds = _samples / _fs;
            _from.Maximum = (decimal)Math.Max(0, seconds);
            _from.Value = (decimal)Math.Clamp(at / _fs, 0, seconds);

            var table = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Fill, Padding = new Padding(6) };
            void Add(string label, Control box, string tip)
            {
                var l = new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left };
                var tt = new ToolTip();
                tt.SetToolTip(l, tip);
                tt.SetToolTip(box, tip);
                table.Controls.Add(l);
                table.Controls.Add(box);
            }
            Add("Speed, × real time", _speed, "How fast the recording plays: 1 as it was recorded, 0 as fast as it can be read and detected.");
            Add("Start at, s", _from, "Where in the recording the replay starts (the time line's position by default).");
            table.Controls.Add(new Label
            {
                AutoSize = true,
                MaximumSize = new Size(360, 0),
                Text = $"{raw.R}×{raw.C} electrodes, {_fs:0.###} Hz, {seconds:0.###} s. The recording is read as a device would give it, chunk by chunk.",
            });
            table.SetColumnSpan(table.Controls[^1], 2);
            Controls.Add(table);
            AutoSize = true;
        }

        /// <summary>Real time times this; 0: as fast as it can.</summary>
        public double Speed => (double)_speed.Value;

        /// <summary>The sample the replay starts at.</summary>
        public long FromSample => Math.Clamp((long)Math.Round((double)_from.Value * _fs), 0, Math.Max(0, _samples - 1));
    }
}
