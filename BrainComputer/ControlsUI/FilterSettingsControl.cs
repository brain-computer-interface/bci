using SignalFilters;

namespace ControlsUI
{
    /// <summary>
    /// The high-pass of a spike detector: on or off, cutoff, family (Butterworth, Bessel, FIR),
    /// order or taps, FIR window, zero-phase. Rows match the detector panels: labels at x 5,
    /// boxes at x 165, 40 pixels apart.
    /// </summary>
    public sealed class FilterSettingsControl : UserControl
    {
        private readonly CheckBox cbHighPass = new();
        private readonly NumericUpDown nudCutoffHz = new();
        private readonly Label lbFamily = new();
        private readonly ComboBox cbFamily = new();
        private readonly Label lbOrder = new();
        private readonly NumericUpDown nudOrder = new();
        private readonly Label lbWindow = new();
        private readonly ComboBox cbWindow = new();
        private readonly CheckBox cbZeroPhase = new();

        private bool _loading;
        private int _iirOrder = FilterSpec.DefaultOrder(FilterFamily.Butterworth);
        private int _firTaps;
        private bool _iirZeroPhase;
        private double _kaiserBeta = new FilterSpec(FilterFamily.Fir, FilterBand.HighPass, 1, 0, 0).KaiserBeta;

        /// <summary>Constructor</summary>
        public FilterSettingsControl()
        {
            SuspendLayout();
            int row = 0;
            Point LabelAt() => new(5, 9 + 40 * row);
            Point BoxAt() => new(165, 6 + 40 * row);

            cbHighPass.AutoSize = true;
            cbHighPass.Location = new Point(5, 8);
            cbHighPass.Name = "cbHighPass";
            cbHighPass.Text = "High-pass, Hz";
            cbHighPass.TabIndex = 0;
            SetUpBox(nudCutoffHz, BoxAt(), "nudCutoffHz", 1);
            nudCutoffHz.Increment = 10M;
            nudCutoffHz.DecimalPlaces = 1;
            nudCutoffHz.Minimum = 0.1M;
            nudCutoffHz.Maximum = 100000;

            ++row;
            SetUpLabel(lbFamily, LabelAt(), "lbFamily", "Filter");
            SetUpCombo(cbFamily, BoxAt(), "cbFamily", 2);
            cbFamily.Items.AddRange(new object[] { "Butterworth", "Bessel", "FIR (windowed sinc)" });

            ++row;
            SetUpLabel(lbOrder, LabelAt(), "lbOrder", "Order");
            SetUpBox(nudOrder, BoxAt(), "nudOrder", 3);

            ++row;
            SetUpLabel(lbWindow, LabelAt(), "lbWindow", "FIR window");
            SetUpCombo(cbWindow, BoxAt(), "cbWindow", 4);
            cbWindow.Items.AddRange(Enum.GetNames<FirWindow>());

            ++row;
            cbZeroPhase.AutoSize = true;
            cbZeroPhase.Location = new Point(5, 8 + 40 * row);
            cbZeroPhase.Name = "cbZeroPhase";
            cbZeroPhase.Text = "Zero-phase (forward and backward)";
            cbZeroPhase.TabIndex = 5;

            // Scaled with the panel it sits in: scaling itself as well would widen its boxes twice.
            AutoScaleMode = AutoScaleMode.Inherit;
            Controls.AddRange(new Control[] { cbHighPass, nudCutoffHz, lbFamily, cbFamily, lbOrder, nudOrder, lbWindow, cbWindow, cbZeroPhase });
            Name = "FilterSettingsControl";
            Size = new Size(309, 40 * (row + 1) - 4);
            ResumeLayout(false);
            PerformLayout();

            SetFilter(true, FilterSpec.HighPass(100));
            cbHighPass.CheckedChanged += (s, e) => UpdateEnabled();
            cbFamily.SelectedIndexChanged += (s, e) => FamilyChanged();
        }

        private static void SetUpLabel(Label label, Point at, string name, string text)
        {
            label.AutoSize = true;
            label.Location = at;
            label.Name = name;
            label.Text = text;
        }

        private static void SetUpBox(NumericUpDown box, Point at, string name, int tab)
        {
            box.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            box.Location = at;
            box.Name = name;
            box.Size = new Size(144, 27);
            box.TabIndex = tab;
        }

        private static void SetUpCombo(ComboBox combo, Point at, string name, int tab)
        {
            combo.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            combo.DropDownStyle = ComboBoxStyle.DropDownList;
            combo.Location = at;
            combo.Name = name;
            combo.Size = new Size(144, 28);
            combo.TabIndex = tab;
        }

        /// <summary>Whether the high-pass is on.</summary>
        public bool FilterEnabled => cbHighPass.Checked;

        private FilterFamily SelectedFamily => (FilterFamily)Math.Max(0, cbFamily.SelectedIndex);

        /// <summary>The high-pass the boxes describe (also when it is off).</summary>
        public FilterSpec Filter
        {
            get
            {
                FilterFamily family = SelectedFamily;
                int value = (int)nudOrder.Value;
                if (family == FilterFamily.Fir)
                {
                    // Taps are odd (linear phase with a centre tap); 0 chooses them.
                    int taps = value > 0 && value % 2 == 0 ? value + 1 : value;
                    return FilterSpec.HighPass((double)nudCutoffHz.Value, family, Math.Max(0, taps - 1), FilterPhase.ZeroPhase,
                        (FirWindow)Math.Max(0, cbWindow.SelectedIndex)) with { KaiserBeta = _kaiserBeta };
                }
                return FilterSpec.HighPass((double)nudCutoffHz.Value, family, value,
                    cbZeroPhase.Checked ? FilterPhase.ZeroPhase : FilterPhase.Causal);
            }
        }

        /// <summary>Show a filter. Only its cutoff (<see cref="FilterSpec.LowHz"/>) is shown of a band.</summary>
        public void SetFilter(bool enabled, FilterSpec spec)
        {
            _loading = true;
            cbHighPass.Checked = enabled;
            nudCutoffHz.Value = (decimal)Math.Clamp(Math.Round(spec.Band == FilterBand.LowPass ? spec.HighHz : spec.LowHz, 1), 0.1, 100000);
            cbWindow.SelectedIndex = (int)spec.Window;
            _kaiserBeta = spec.KaiserBeta;
            if (spec.IsIir)
            {
                _iirOrder = spec.Order;
                _iirZeroPhase = spec.Phase == FilterPhase.ZeroPhase;
            }
            else
            {
                _firTaps = spec.Order > 0 ? spec.Order + 1 : 0;
            }
            cbFamily.SelectedIndex = (int)spec.Family;
            ShowFamily(spec.Family);
            _loading = false;
            UpdateEnabled();
        }

        private void FamilyChanged()
        {
            if (_loading) { return; }
            // Keep each kind's own order and phase while switching between them.
            if (nudOrder.Tag is FilterFamily previous)
            {
                if (previous == FilterFamily.Fir) { _firTaps = (int)nudOrder.Value; }
                else
                {
                    _iirOrder = (int)nudOrder.Value;
                    _iirZeroPhase = cbZeroPhase.Checked;
                }
            }
            ShowFamily(SelectedFamily);
            UpdateEnabled();
        }

        private void ShowFamily(FilterFamily family)
        {
            bool fir = family == FilterFamily.Fir;
            nudOrder.Tag = family;
            if (fir)
            {
                lbOrder.Text = "Taps (0 = auto)";
                nudOrder.Minimum = 0;
                nudOrder.Maximum = FilterSpec.MaxFirTaps;
                nudOrder.Increment = 2;
                nudOrder.Value = Math.Clamp(_firTaps, 0, FilterSpec.MaxFirTaps);
                cbZeroPhase.Checked = true;
            }
            else
            {
                lbOrder.Text = "Order";
                nudOrder.Minimum = 1;
                nudOrder.Maximum = FilterSpec.MaxIirOrder;
                nudOrder.Increment = 1;
                nudOrder.Value = Math.Clamp(_iirOrder, 1, FilterSpec.MaxIirOrder);
                cbZeroPhase.Checked = _iirZeroPhase;
            }
        }

        private void UpdateEnabled()
        {
            bool on = cbHighPass.Checked;
            bool fir = SelectedFamily == FilterFamily.Fir;
            nudCutoffHz.Enabled = on;
            cbFamily.Enabled = on;
            nudOrder.Enabled = on;
            cbWindow.Enabled = on && fir;
            // An FIR filter is always applied centred: its delay would move the peaks.
            cbZeroPhase.Enabled = on && !fir;
        }
    }
}
