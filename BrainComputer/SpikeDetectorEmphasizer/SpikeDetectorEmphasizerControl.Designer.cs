namespace SpikeDetectorEmphasizer
{
    partial class SpikeDetectorEmphasizerControl
    {
        /// <summary>
        /// Required designer variable.
        /// </summary>
        private System.ComponentModel.IContainer components = null;

        /// <summary>
        /// Clean up any resources being used.
        /// </summary>
        /// <param name="disposing">true if managed resources should be disposed; otherwise, false.</param>
        protected override void Dispose(bool disposing)
        {
            if (disposing && (components != null))
            {
                components.Dispose();
            }
            base.Dispose(disposing);
        }

        #region Component Designer generated code

        /// <summary>
        /// Required method for Designer support - do not modify
        /// the contents of this method with the code editor.
        /// </summary>
        private void InitializeComponent()
        {
            lbOperator = new Label();
            cbOperator = new ComboBox();
            lbMethod = new Label();
            cbMethod = new ComboBox();
            lbMultiplier = new Label();
            nudMultiplier = new NumericUpDown();
            lbThresholdMs = new Label();
            nudThresholdMs = new NumericUpDown();
            filterSettings = new ControlsUI.FilterSettingsControl();
            lbWindowMs = new Label();
            nudWindowMs = new NumericUpDown();
            lbRefractoryMs = new Label();
            nudRefractoryMs = new NumericUpDown();
            lbThresholdSamples = new Label();
            ((System.ComponentModel.ISupportInitialize)nudMultiplier).BeginInit();
            ((System.ComponentModel.ISupportInitialize)nudThresholdMs).BeginInit();
            ((System.ComponentModel.ISupportInitialize)nudWindowMs).BeginInit();
            ((System.ComponentModel.ISupportInitialize)nudRefractoryMs).BeginInit();
            SuspendLayout();
            //
            // lbOperator
            //
            lbOperator.AutoSize = true;
            lbOperator.Location = new Point(5, 9);
            lbOperator.Name = "lbOperator";
            lbOperator.Text = "Emphasizer";
            //
            // cbOperator
            //
            cbOperator.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            cbOperator.DropDownStyle = ComboBoxStyle.DropDownList;
            cbOperator.Location = new Point(165, 6);
            cbOperator.Name = "cbOperator";
            cbOperator.Size = new Size(144, 28);
            cbOperator.TabIndex = 0;
            //
            // lbMethod
            //
            lbMethod.AutoSize = true;
            lbMethod.Location = new Point(5, 49);
            lbMethod.Name = "lbMethod";
            lbMethod.Text = "Threshold";
            //
            // cbMethod
            //
            cbMethod.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            cbMethod.DropDownStyle = ComboBoxStyle.DropDownList;
            cbMethod.Location = new Point(165, 46);
            cbMethod.Name = "cbMethod";
            cbMethod.Size = new Size(144, 28);
            cbMethod.TabIndex = 1;
            //
            // lbMultiplier
            //
            lbMultiplier.AutoSize = true;
            lbMultiplier.Location = new Point(5, 89);
            lbMultiplier.Name = "lbMultiplier";
            lbMultiplier.Text = "Multiplier p";
            //
            // nudMultiplier
            //
            nudMultiplier.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            nudMultiplier.DecimalPlaces = 1;
            nudMultiplier.Location = new Point(165, 86);
            nudMultiplier.Name = "nudMultiplier";
            nudMultiplier.Size = new Size(144, 27);
            nudMultiplier.TabIndex = 2;
            //
            // lbThresholdMs
            //
            lbThresholdMs.AutoSize = true;
            lbThresholdMs.Location = new Point(5, 129);
            lbThresholdMs.Name = "lbThresholdMs";
            lbThresholdMs.Text = "Threshold window, ms";
            //
            // nudThresholdMs
            //
            nudThresholdMs.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            nudThresholdMs.DecimalPlaces = 1;
            nudThresholdMs.Increment = 0.1M;
            nudThresholdMs.Location = new Point(165, 126);
            nudThresholdMs.Name = "nudThresholdMs";
            nudThresholdMs.Size = new Size(144, 27);
            nudThresholdMs.TabIndex = 3;
            //
            // lbWindowMs
            //
            lbWindowMs.AutoSize = true;
            lbWindowMs.Location = new Point(5, 369);
            lbWindowMs.Name = "lbWindowMs";
            lbWindowMs.Text = "Window Size, ms";
            //
            // nudWindowMs
            //
            nudWindowMs.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            nudWindowMs.DecimalPlaces = 1;
            nudWindowMs.Location = new Point(165, 366);
            nudWindowMs.Name = "nudWindowMs";
            nudWindowMs.Size = new Size(144, 27);
            nudWindowMs.TabIndex = 5;
            //
            // lbRefractoryMs
            //
            lbRefractoryMs.AutoSize = true;
            lbRefractoryMs.Location = new Point(5, 409);
            lbRefractoryMs.Name = "lbRefractoryMs";
            lbRefractoryMs.Text = "Refractory, ms";
            //
            // nudRefractoryMs
            //
            nudRefractoryMs.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            nudRefractoryMs.DecimalPlaces = 1;
            nudRefractoryMs.Increment = 0.1M;
            nudRefractoryMs.Location = new Point(165, 406);
            nudRefractoryMs.Name = "nudRefractoryMs";
            nudRefractoryMs.Size = new Size(144, 27);
            nudRefractoryMs.TabIndex = 6;
            //
            // lbThresholdSamples
            //
            lbThresholdSamples.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            lbThresholdSamples.AutoEllipsis = true;
            lbThresholdSamples.ForeColor = SystemColors.GrayText;
            lbThresholdSamples.Location = new Point(5, 444);
            lbThresholdSamples.Name = "lbThresholdSamples";
            lbThresholdSamples.Size = new Size(304, 24);
            lbThresholdSamples.Text = "";
            //
            // filterSettings
            //
            filterSettings.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            filterSettings.Location = new Point(0, 160);
            filterSettings.Name = "filterSettings";
            filterSettings.Size = new Size(309, 196);
            filterSettings.TabIndex = 4;
            //
            // SpikeDetectorEmphasizerControl
            //
            AutoScaleDimensions = new SizeF(8F, 20F);
            AutoScaleMode = AutoScaleMode.Font;
            Controls.Add(lbOperator);
            Controls.Add(cbOperator);
            Controls.Add(lbMethod);
            Controls.Add(cbMethod);
            Controls.Add(lbMultiplier);
            Controls.Add(nudMultiplier);
            Controls.Add(lbThresholdMs);
            Controls.Add(nudThresholdMs);
            Controls.Add(filterSettings);
            Controls.Add(lbWindowMs);
            Controls.Add(nudWindowMs);
            Controls.Add(lbRefractoryMs);
            Controls.Add(nudRefractoryMs);
            Controls.Add(lbThresholdSamples);
            Name = "SpikeDetectorEmphasizerControl";
            Size = new Size(309, 472);
            ((System.ComponentModel.ISupportInitialize)nudMultiplier).EndInit();
            ((System.ComponentModel.ISupportInitialize)nudThresholdMs).EndInit();
            ((System.ComponentModel.ISupportInitialize)nudWindowMs).EndInit();
            ((System.ComponentModel.ISupportInitialize)nudRefractoryMs).EndInit();
            ResumeLayout(false);
            PerformLayout();
        }

        #endregion

        private Label lbOperator;
        private ComboBox cbOperator;
        private Label lbMethod;
        private ComboBox cbMethod;
        private Label lbMultiplier;
        private NumericUpDown nudMultiplier;
        private Label lbThresholdMs;
        private NumericUpDown nudThresholdMs;
        private ControlsUI.FilterSettingsControl filterSettings;
        private Label lbWindowMs;
        private NumericUpDown nudWindowMs;
        private Label lbRefractoryMs;
        private NumericUpDown nudRefractoryMs;
        private Label lbThresholdSamples;
    }
}
