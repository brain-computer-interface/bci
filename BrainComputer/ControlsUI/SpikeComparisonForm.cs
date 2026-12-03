namespace ControlsUI
{
    /// <summary>
    /// Report of <see cref="SpikeComparison"/>, recomputed when the tolerance changes.
    /// </summary>
    internal sealed class SpikeComparisonForm : Form
    {
        /// <summary>Default tolerance, ms.</summary>
        public const decimal DefaultToleranceMs = 0.5m;

        private readonly NumericUpDown _tolerance = new()
        {
            Minimum = 0, Maximum = 10, DecimalPlaces = 2, Increment = 0.1m, Value = DefaultToleranceMs, Width = 80,
        };

        private readonly TextBox _report = new()
        {
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Both,
            WordWrap = false,
            Dock = DockStyle.Fill,
            Font = new Font(FontFamily.GenericMonospace, 9f),
        };

        /// <param name="title">caption</param>
        /// <param name="compare">comparison for a tolerance in samples</param>
        /// <param name="samplingRate">sampling rate, Hz</param>
        /// <param name="cols">electrode columns (C)</param>
        public SpikeComparisonForm(string title, Func<long, SpikeComparison> compare, double samplingRate, int cols)
        {
            Text = title;
            Icon = AppIcon.Icon;
            Size = new Size(820, 480);
            StartPosition = FormStartPosition.CenterParent;

            var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(3) };
            top.Controls.Add(new Label { Text = "Tolerance, ms", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 6, 3, 3) });
            top.Controls.Add(_tolerance);
            Controls.Add(_report);
            Controls.Add(top);

            void Recompute()
            {
                long tol = (long)Math.Round((double)_tolerance.Value * samplingRate / 1000);
                _report.Text = compare(tol).Report(samplingRate, cols);
                _report.Select(0, 0);
            }
            _tolerance.ValueChanged += (s, e) => Recompute();
            Recompute();
            // The tolerance on one line, and a few lines of the report under it.
            Load += (s, e) =>
            {
                Size row = top.GetPreferredSize(new Size(int.MaxValue, 0));
                WindowLimits.SetMinimumClient(this, new Size(Math.Max(row.Width, LogicalToDeviceUnits(320)), row.Height + LogicalToDeviceUnits(120)));
            };
            // Focus the tolerance: a focused report would show all its text selected.
            Shown += (s, e) => _tolerance.Focus();
        }
    }
}
