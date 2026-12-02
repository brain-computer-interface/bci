namespace SpikeDetectorFIR
{
    partial class SpikeDetectorFIRControl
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
            lbTemplateMs = new Label();
            nudTemplateMs = new NumericUpDown();
            lbTrainingS = new Label();
            nudTrainingS = new NumericUpDown();
            lbRefinements = new Label();
            nudRefinements = new NumericUpDown();
            lbMteo = new Label();
            nudMteo = new NumericUpDown();
            lbMinSnr = new Label();
            nudMinSnr = new NumericUpDown();
            cbFixedThreshold = new CheckBox();
            nudThreshold = new NumericUpDown();
            cbHighPass = new CheckBox();
            nudCutoffHz = new NumericUpDown();
            lbWindowMs = new Label();
            nudWindowMs = new NumericUpDown();
            lbRefractoryMs = new Label();
            nudRefractoryMs = new NumericUpDown();
            lbInfo = new Label();
            ((System.ComponentModel.ISupportInitialize)nudTemplateMs).BeginInit();
            ((System.ComponentModel.ISupportInitialize)nudTrainingS).BeginInit();
            ((System.ComponentModel.ISupportInitialize)nudRefinements).BeginInit();
            ((System.ComponentModel.ISupportInitialize)nudMteo).BeginInit();
            ((System.ComponentModel.ISupportInitialize)nudMinSnr).BeginInit();
            ((System.ComponentModel.ISupportInitialize)nudThreshold).BeginInit();
            ((System.ComponentModel.ISupportInitialize)nudCutoffHz).BeginInit();
            ((System.ComponentModel.ISupportInitialize)nudWindowMs).BeginInit();
            ((System.ComponentModel.ISupportInitialize)nudRefractoryMs).BeginInit();
            SuspendLayout();
            //
            // lbTemplateMs
            //
            lbTemplateMs.AutoSize = true;
            lbTemplateMs.Location = new Point(5, 9);
            lbTemplateMs.Name = "lbTemplateMs";
            lbTemplateMs.Text = "Template, ms";
            //
            // nudTemplateMs
            //
            nudTemplateMs.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            nudTemplateMs.DecimalPlaces = 2;
            nudTemplateMs.Increment = 0.1M;
            nudTemplateMs.Location = new Point(165, 6);
            nudTemplateMs.Name = "nudTemplateMs";
            nudTemplateMs.Size = new Size(144, 27);
            nudTemplateMs.TabIndex = 0;
            //
            // lbTrainingS
            //
            lbTrainingS.AutoSize = true;
            lbTrainingS.Location = new Point(5, 49);
            lbTrainingS.Name = "lbTrainingS";
            lbTrainingS.Text = "Training, s";
            //
            // nudTrainingS
            //
            nudTrainingS.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            nudTrainingS.DecimalPlaces = 1;
            nudTrainingS.Location = new Point(165, 46);
            nudTrainingS.Name = "nudTrainingS";
            nudTrainingS.Size = new Size(144, 27);
            nudTrainingS.TabIndex = 1;
            //
            // lbRefinements
            //
            lbRefinements.AutoSize = true;
            lbRefinements.Location = new Point(5, 89);
            lbRefinements.Name = "lbRefinements";
            lbRefinements.Text = "Refinements";
            //
            // nudRefinements
            //
            nudRefinements.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            nudRefinements.Location = new Point(165, 86);
            nudRefinements.Name = "nudRefinements";
            nudRefinements.Size = new Size(144, 27);
            nudRefinements.TabIndex = 2;
            //
            // lbMteo
            //
            lbMteo.AutoSize = true;
            lbMteo.Location = new Point(5, 129);
            lbMteo.Name = "lbMteo";
            lbMteo.Text = "Training threshold";
            //
            // nudMteo
            //
            nudMteo.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            nudMteo.DecimalPlaces = 1;
            nudMteo.Increment = 0.5M;
            nudMteo.Location = new Point(165, 126);
            nudMteo.Name = "nudMteo";
            nudMteo.Size = new Size(144, 27);
            nudMteo.TabIndex = 3;
            //
            // lbMinSnr
            //
            lbMinSnr.AutoSize = true;
            lbMinSnr.Location = new Point(5, 169);
            lbMinSnr.Name = "lbMinSnr";
            lbMinSnr.Text = "Min SNR";
            //
            // nudMinSnr
            //
            nudMinSnr.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            nudMinSnr.DecimalPlaces = 2;
            nudMinSnr.Increment = 0.05M;
            nudMinSnr.Location = new Point(165, 166);
            nudMinSnr.Name = "nudMinSnr";
            nudMinSnr.Size = new Size(144, 27);
            nudMinSnr.TabIndex = 4;
            //
            // cbFixedThreshold
            //
            cbFixedThreshold.AutoSize = true;
            cbFixedThreshold.Location = new Point(5, 208);
            cbFixedThreshold.Name = "cbFixedThreshold";
            cbFixedThreshold.TabIndex = 10;
            cbFixedThreshold.Text = "Fixed threshold";
            cbFixedThreshold.UseVisualStyleBackColor = true;
            //
            // nudThreshold
            //
            nudThreshold.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            nudThreshold.DecimalPlaces = 2;
            nudThreshold.Increment = 0.05M;
            nudThreshold.Location = new Point(165, 206);
            nudThreshold.Name = "nudThreshold";
            nudThreshold.Size = new Size(144, 27);
            nudThreshold.TabIndex = 5;
            //
            // cbHighPass
            //
            cbHighPass.AutoSize = true;
            cbHighPass.Checked = true;
            cbHighPass.CheckState = CheckState.Checked;
            cbHighPass.Location = new Point(5, 248);
            cbHighPass.Name = "cbHighPass";
            cbHighPass.TabIndex = 11;
            cbHighPass.Text = "High-pass, Hz";
            cbHighPass.UseVisualStyleBackColor = true;
            //
            // nudCutoffHz
            //
            nudCutoffHz.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            nudCutoffHz.Increment = 10M;
            nudCutoffHz.Location = new Point(165, 246);
            nudCutoffHz.Name = "nudCutoffHz";
            nudCutoffHz.Size = new Size(144, 27);
            nudCutoffHz.TabIndex = 6;
            //
            // lbWindowMs
            //
            lbWindowMs.AutoSize = true;
            lbWindowMs.Location = new Point(5, 289);
            lbWindowMs.Name = "lbWindowMs";
            lbWindowMs.Text = "Window Size, ms";
            //
            // nudWindowMs
            //
            nudWindowMs.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            nudWindowMs.DecimalPlaces = 1;
            nudWindowMs.Location = new Point(165, 286);
            nudWindowMs.Name = "nudWindowMs";
            nudWindowMs.Size = new Size(144, 27);
            nudWindowMs.TabIndex = 7;
            //
            // lbRefractoryMs
            //
            lbRefractoryMs.AutoSize = true;
            lbRefractoryMs.Location = new Point(5, 329);
            lbRefractoryMs.Name = "lbRefractoryMs";
            lbRefractoryMs.Text = "Refractory, ms";
            //
            // nudRefractoryMs
            //
            nudRefractoryMs.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            nudRefractoryMs.DecimalPlaces = 1;
            nudRefractoryMs.Increment = 0.1M;
            nudRefractoryMs.Location = new Point(165, 326);
            nudRefractoryMs.Name = "nudRefractoryMs";
            nudRefractoryMs.Size = new Size(144, 27);
            nudRefractoryMs.TabIndex = 8;
            //
            // lbInfo
            //
            lbInfo.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            lbInfo.AutoEllipsis = true;
            lbInfo.ForeColor = SystemColors.GrayText;
            lbInfo.Location = new Point(5, 364);
            lbInfo.Name = "lbInfo";
            lbInfo.Size = new Size(304, 24);
            lbInfo.Text = "";
            //
            // SpikeDetectorFIRControl
            //
            AutoScaleDimensions = new SizeF(8F, 20F);
            AutoScaleMode = AutoScaleMode.Font;
            Controls.Add(lbTemplateMs);
            Controls.Add(nudTemplateMs);
            Controls.Add(lbTrainingS);
            Controls.Add(nudTrainingS);
            Controls.Add(lbRefinements);
            Controls.Add(nudRefinements);
            Controls.Add(lbMteo);
            Controls.Add(nudMteo);
            Controls.Add(lbMinSnr);
            Controls.Add(nudMinSnr);
            Controls.Add(cbFixedThreshold);
            Controls.Add(nudThreshold);
            Controls.Add(cbHighPass);
            Controls.Add(nudCutoffHz);
            Controls.Add(lbWindowMs);
            Controls.Add(nudWindowMs);
            Controls.Add(lbRefractoryMs);
            Controls.Add(nudRefractoryMs);
            Controls.Add(lbInfo);
            Name = "SpikeDetectorFIRControl";
            Size = new Size(309, 392);
            ((System.ComponentModel.ISupportInitialize)nudTemplateMs).EndInit();
            ((System.ComponentModel.ISupportInitialize)nudTrainingS).EndInit();
            ((System.ComponentModel.ISupportInitialize)nudRefinements).EndInit();
            ((System.ComponentModel.ISupportInitialize)nudMteo).EndInit();
            ((System.ComponentModel.ISupportInitialize)nudMinSnr).EndInit();
            ((System.ComponentModel.ISupportInitialize)nudThreshold).EndInit();
            ((System.ComponentModel.ISupportInitialize)nudCutoffHz).EndInit();
            ((System.ComponentModel.ISupportInitialize)nudWindowMs).EndInit();
            ((System.ComponentModel.ISupportInitialize)nudRefractoryMs).EndInit();
            ResumeLayout(false);
            PerformLayout();
        }

        #endregion

        private Label lbTemplateMs;
        private NumericUpDown nudTemplateMs;
        private Label lbTrainingS;
        private NumericUpDown nudTrainingS;
        private Label lbRefinements;
        private NumericUpDown nudRefinements;
        private Label lbMteo;
        private NumericUpDown nudMteo;
        private Label lbMinSnr;
        private NumericUpDown nudMinSnr;
        private CheckBox cbFixedThreshold;
        private NumericUpDown nudThreshold;
        private CheckBox cbHighPass;
        private NumericUpDown nudCutoffHz;
        private Label lbWindowMs;
        private NumericUpDown nudWindowMs;
        private Label lbRefractoryMs;
        private NumericUpDown nudRefractoryMs;
        private Label lbInfo;
    }
}
