namespace SpikeDetectorRMS
{
    partial class SpikeDetectorRMSControl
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
            lbRMS = new Label();
            ntbRMS = new ControlsUI.NumTextBox();
            lbWindowSize = new Label();
            ntbWindowMs = new ControlsUI.NumTextBox();
            lbBlockSize = new Label();
            ntbBlockWindows = new ControlsUI.NumTextBox();
            cbHighPass = new CheckBox();
            nudCutoffHz = new NumericUpDown();
            ((System.ComponentModel.ISupportInitialize)nudCutoffHz).BeginInit();
            SuspendLayout();
            //
            // lbRMS
            //
            lbRMS.AutoSize = true;
            lbRMS.Location = new Point(5, 9);
            lbRMS.Name = "lbRMS";
            lbRMS.Size = new Size(115, 20);
            lbRMS.TabIndex = 3;
            lbRMS.Text = "Threshold, ×RMS";
            //
            // ntbRMS
            //
            ntbRMS.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            ntbRMS.Location = new Point(165, 6);
            ntbRMS.MaxValue = 0L;
            ntbRMS.MinValue = 0L;
            ntbRMS.Mode = ControlsUI.NumTextBox.MODE.DEC;
            ntbRMS.Name = "ntbRMS";
            ntbRMS.Size = new Size(144, 27);
            ntbRMS.TabIndex = 0;
            ntbRMS.Value = 0L;
            //
            // lbWindowSize
            //
            lbWindowSize.AutoSize = true;
            lbWindowSize.Location = new Point(5, 49);
            lbWindowSize.Name = "lbWindowSize";
            lbWindowSize.Size = new Size(121, 20);
            lbWindowSize.TabIndex = 4;
            lbWindowSize.Text = "Window Size, ms";
            //
            // ntbWindowMs
            //
            ntbWindowMs.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            ntbWindowMs.Location = new Point(165, 46);
            ntbWindowMs.MaxValue = 0L;
            ntbWindowMs.MinValue = 0L;
            ntbWindowMs.Mode = ControlsUI.NumTextBox.MODE.DEC;
            ntbWindowMs.Name = "ntbWindowMs";
            ntbWindowMs.Size = new Size(144, 27);
            ntbWindowMs.TabIndex = 1;
            ntbWindowMs.Value = 0L;
            //
            // lbBlockSize
            //
            lbBlockSize.AutoSize = true;
            lbBlockSize.Location = new Point(5, 89);
            lbBlockSize.Name = "lbBlockSize";
            lbBlockSize.Size = new Size(144, 20);
            lbBlockSize.TabIndex = 5;
            lbBlockSize.Text = "Block size, windows";
            //
            // ntbBlockWindows
            //
            ntbBlockWindows.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            ntbBlockWindows.Location = new Point(165, 86);
            ntbBlockWindows.MaxValue = 0L;
            ntbBlockWindows.MinValue = 0L;
            ntbBlockWindows.Mode = ControlsUI.NumTextBox.MODE.DEC;
            ntbBlockWindows.Name = "ntbBlockWindows";
            ntbBlockWindows.Size = new Size(144, 27);
            ntbBlockWindows.TabIndex = 2;
            ntbBlockWindows.Value = 0L;
            //
            // cbHighPass
            //
            cbHighPass.AutoSize = true;
            cbHighPass.Checked = true;
            cbHighPass.CheckState = CheckState.Checked;
            cbHighPass.Location = new Point(5, 128);
            cbHighPass.Name = "cbHighPass";
            cbHighPass.TabIndex = 6;
            cbHighPass.Text = "High-pass, Hz";
            cbHighPass.UseVisualStyleBackColor = true;
            //
            // nudCutoffHz
            //
            nudCutoffHz.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            nudCutoffHz.Increment = 10M;
            nudCutoffHz.Location = new Point(165, 126);
            nudCutoffHz.Name = "nudCutoffHz";
            nudCutoffHz.Size = new Size(144, 27);
            nudCutoffHz.TabIndex = 7;
            //
            // SpikeDetectorRMSControl
            //
            AutoScaleDimensions = new SizeF(8F, 20F);
            AutoScaleMode = AutoScaleMode.Font;
            Controls.Add(lbRMS);
            Controls.Add(ntbRMS);
            Controls.Add(lbWindowSize);
            Controls.Add(ntbWindowMs);
            Controls.Add(lbBlockSize);
            Controls.Add(ntbBlockWindows);
            Controls.Add(cbHighPass);
            Controls.Add(nudCutoffHz);
            Name = "SpikeDetectorRMSControl";
            Size = new Size(309, 160);
            ((System.ComponentModel.ISupportInitialize)nudCutoffHz).EndInit();
            ResumeLayout(false);
            PerformLayout();
        }

        #endregion

        private Label lbRMS;
        private ControlsUI.NumTextBox ntbRMS;
        private Label lbWindowSize;
        private ControlsUI.NumTextBox ntbWindowMs;
        private Label lbBlockSize;
        private ControlsUI.NumTextBox ntbBlockWindows;
        private CheckBox cbHighPass;
        private NumericUpDown nudCutoffHz;
    }
}
