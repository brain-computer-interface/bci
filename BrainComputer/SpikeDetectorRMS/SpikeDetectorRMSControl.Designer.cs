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
            splcSD = new SplitContainer();
            lbxDetectedSpikes = new ListBox();
            lbSummary = new Label();
            tcResults = new TabControl();
            tpChannels = new TabPage();
            tpBursts = new TabPage();
            pnBurstParams = new Panel();
            lbBurstPercent = new Label();
            ntbBurstPercent = new ControlsUI.NumTextBox();
            lbxBursts = new ListBox();
            btPlay = new Button();
            btStepBack = new Button();
            btStepForward = new Button();
            cbSpeed = new ComboBox();
            btLoad = new Button();
            btSave = new Button();
            btCalculate = new Button();
            lbBlockSize = new Label();
            lbWindowSize = new Label();
            lbRMS = new Label();
            ntbBlockWindows = new ControlsUI.NumTextBox();
            ntbWindowMs = new ControlsUI.NumTextBox();
            ntbRMS = new ControlsUI.NumTextBox();
            panel1 = new Panel();
            trbTime = new TrackBar();
            pnCharts = new Panel();
            chartsControl1 = new ControlsUI.ChartsControl();
            ((System.ComponentModel.ISupportInitialize)splcSD).BeginInit();
            splcSD.Panel1.SuspendLayout();
            splcSD.Panel2.SuspendLayout();
            splcSD.SuspendLayout();
            panel1.SuspendLayout();
            ((System.ComponentModel.ISupportInitialize)trbTime).BeginInit();
            pnCharts.SuspendLayout();
            SuspendLayout();
            // 
            // splcSD
            // 
            splcSD.Dock = DockStyle.Fill;
            splcSD.Location = new Point(0, 0);
            splcSD.Name = "splcSD";
            // 
            // splcSD.Panel1
            // 
            splcSD.Panel1.Controls.Add(lbSummary);
            splcSD.Panel1.Controls.Add(tcResults);
            splcSD.Panel1.Controls.Add(btLoad);
            splcSD.Panel1.Controls.Add(btSave);
            splcSD.Panel1.Controls.Add(btCalculate);
            splcSD.Panel1.Controls.Add(lbBlockSize);
            splcSD.Panel1.Controls.Add(lbWindowSize);
            splcSD.Panel1.Controls.Add(lbRMS);
            splcSD.Panel1.Controls.Add(ntbBlockWindows);
            splcSD.Panel1.Controls.Add(ntbWindowMs);
            splcSD.Panel1.Controls.Add(ntbRMS);
            splcSD.Panel1MinSize = 200;
            // 
            // splcSD.Panel2
            // 
            splcSD.Panel2.Controls.Add(panel1);
            splcSD.Panel2.Controls.Add(pnCharts);
            splcSD.Size = new Size(1205, 724);
            splcSD.SplitterDistance = 329;
            splcSD.TabIndex = 0;
            // 
            // lbxDetectedSpikes
            // 
            lbxDetectedSpikes.Dock = DockStyle.Fill;
            lbxDetectedSpikes.FormattingEnabled = true;
            lbxDetectedSpikes.IntegralHeight = false;
            lbxDetectedSpikes.Name = "lbxDetectedSpikes";
            lbxDetectedSpikes.TabIndex = 0;
            lbxDetectedSpikes.SelectedIndexChanged += lbxDetectedSpikes_SelectedIndexChanged;
            //
            // tcResults
            //
            tcResults.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            tcResults.Controls.Add(tpChannels);
            tcResults.Controls.Add(tpBursts);
            tcResults.Location = new Point(10, 244);
            tcResults.Name = "tcResults";
            tcResults.SelectedIndex = 0;
            tcResults.Size = new Size(304, 404);
            tcResults.TabIndex = 9;
            //
            // tpChannels
            //
            tpChannels.Controls.Add(lbxDetectedSpikes);
            tpChannels.Name = "tpChannels";
            tpChannels.Text = "Channels";
            tpChannels.UseVisualStyleBackColor = true;
            //
            // tpBursts
            //
            tpBursts.Controls.Add(lbxBursts);
            tpBursts.Controls.Add(pnBurstParams);
            tpBursts.Name = "tpBursts";
            tpBursts.Text = "Bursts";
            tpBursts.UseVisualStyleBackColor = true;
            //
            // pnBurstParams
            //
            pnBurstParams.Controls.Add(ntbBurstPercent);
            pnBurstParams.Controls.Add(lbBurstPercent);
            pnBurstParams.Dock = DockStyle.Top;
            pnBurstParams.Name = "pnBurstParams";
            pnBurstParams.Size = new Size(296, 36);
            pnBurstParams.TabIndex = 0;
            //
            // lbBurstPercent
            //
            lbBurstPercent.AutoSize = true;
            lbBurstPercent.Location = new Point(3, 8);
            lbBurstPercent.Name = "lbBurstPercent";
            lbBurstPercent.Text = "Min active channels, %";
            //
            // ntbBurstPercent
            //
            ntbBurstPercent.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            ntbBurstPercent.Location = new Point(180, 5);
            ntbBurstPercent.Mode = ControlsUI.NumTextBox.MODE.DEC;
            ntbBurstPercent.Name = "ntbBurstPercent";
            ntbBurstPercent.Size = new Size(110, 27);
            ntbBurstPercent.TabIndex = 0;
            //
            // lbxBursts
            //
            lbxBursts.Dock = DockStyle.Fill;
            lbxBursts.FormattingEnabled = true;
            lbxBursts.IntegralHeight = false;
            lbxBursts.Name = "lbxBursts";
            lbxBursts.TabIndex = 1;
            // 
            // btLoad
            // 
            btLoad.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            btLoad.Location = new Point(10, 692);
            btLoad.Name = "btLoad";
            btLoad.Size = new Size(304, 29);
            btLoad.TabIndex = 8;
            btLoad.Text = "Load";
            btLoad.UseVisualStyleBackColor = true;
            btLoad.Click += btLoad_Click;
            // 
            // btSave
            // 
            btSave.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            btSave.Location = new Point(10, 657);
            btSave.Name = "btSave";
            btSave.Size = new Size(304, 29);
            btSave.TabIndex = 7;
            btSave.Text = "Save";
            btSave.UseVisualStyleBackColor = true;
            btSave.Click += btSave_Click;
            // 
            // btCalculate
            // 
            btCalculate.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            btCalculate.Location = new Point(10, 176);
            btCalculate.Name = "btCalculate";
            btCalculate.Size = new Size(304, 29);
            btCalculate.TabIndex = 6;
            btCalculate.Text = "Calculate";
            btCalculate.UseVisualStyleBackColor = true;
            btCalculate.Click += btCalculate_Click;
            // 
            // lbBlockSize
            // 
            lbBlockSize.AutoSize = true;
            lbBlockSize.Location = new Point(15, 119);
            lbBlockSize.Name = "lbBlockSize";
            lbBlockSize.Size = new Size(144, 20);
            lbBlockSize.TabIndex = 5;
            lbBlockSize.Text = "Block size, windows";
            //
            // lbSummary
            //
            lbSummary.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            lbSummary.AutoEllipsis = true;
            lbSummary.Location = new Point(13, 214);
            lbSummary.Name = "lbSummary";
            lbSummary.Size = new Size(301, 24);
            lbSummary.TabIndex = 10;
            lbSummary.Text = "";
            // 
            // lbWindowSize
            // 
            lbWindowSize.AutoSize = true;
            lbWindowSize.Location = new Point(15, 73);
            lbWindowSize.Name = "lbWindowSize";
            lbWindowSize.Size = new Size(121, 20);
            lbWindowSize.TabIndex = 4;
            lbWindowSize.Text = "Window Size, ms";
            // 
            // lbRMS
            // 
            lbRMS.AutoSize = true;
            lbRMS.Location = new Point(15, 26);
            lbRMS.Name = "lbRMS";
            lbRMS.Size = new Size(115, 20);
            lbRMS.TabIndex = 3;
            lbRMS.Text = "Threshold, ×RMS";
            // 
            // ntbBlockWindows
            // 
            ntbBlockWindows.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            ntbBlockWindows.Location = new Point(165, 116);
            ntbBlockWindows.MaxValue = 0L;
            ntbBlockWindows.MinValue = 0L;
            ntbBlockWindows.Mode = ControlsUI.NumTextBox.MODE.DEC;
            ntbBlockWindows.Name = "ntbBlockWindows";
            ntbBlockWindows.Size = new Size(149, 27);
            ntbBlockWindows.TabIndex = 2;
            ntbBlockWindows.Value = 0L;
            // 
            // ntbWindowMs
            // 
            ntbWindowMs.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            ntbWindowMs.Location = new Point(142, 70);
            ntbWindowMs.MaxValue = 0L;
            ntbWindowMs.MinValue = 0L;
            ntbWindowMs.Mode = ControlsUI.NumTextBox.MODE.DEC;
            ntbWindowMs.Name = "ntbWindowMs";
            ntbWindowMs.Size = new Size(172, 27);
            ntbWindowMs.TabIndex = 1;
            ntbWindowMs.Value = 0L;
            // 
            // ntbRMS
            // 
            ntbRMS.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            ntbRMS.Location = new Point(142, 23);
            ntbRMS.MaxValue = 0L;
            ntbRMS.MinValue = 0L;
            ntbRMS.Mode = ControlsUI.NumTextBox.MODE.DEC;
            ntbRMS.Name = "ntbRMS";
            ntbRMS.Size = new Size(172, 27);
            ntbRMS.TabIndex = 0;
            ntbRMS.Value = 0L;
            // 
            // panel1
            // 
            panel1.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            panel1.Controls.Add(trbTime);
            panel1.Controls.Add(cbSpeed);
            panel1.Controls.Add(btStepForward);
            panel1.Controls.Add(btPlay);
            panel1.Controls.Add(btStepBack);
            panel1.Location = new Point(3, 676);
            panel1.Name = "panel1";
            panel1.Size = new Size(866, 45);
            panel1.TabIndex = 1;
            //
            // btStepBack
            //
            btStepBack.Dock = DockStyle.Left;
            btStepBack.Name = "btStepBack";
            btStepBack.Size = new Size(40, 45);
            btStepBack.TabIndex = 1;
            btStepBack.Text = "◀|";
            btStepBack.UseVisualStyleBackColor = true;
            //
            // btPlay
            //
            btPlay.Dock = DockStyle.Left;
            btPlay.Name = "btPlay";
            btPlay.Size = new Size(48, 45);
            btPlay.TabIndex = 2;
            btPlay.Text = "▶";
            btPlay.UseVisualStyleBackColor = true;
            //
            // btStepForward
            //
            btStepForward.Dock = DockStyle.Left;
            btStepForward.Name = "btStepForward";
            btStepForward.Size = new Size(40, 45);
            btStepForward.TabIndex = 3;
            btStepForward.Text = "|▶";
            btStepForward.UseVisualStyleBackColor = true;
            //
            // cbSpeed
            //
            cbSpeed.Dock = DockStyle.Left;
            cbSpeed.DropDownStyle = ComboBoxStyle.DropDownList;
            cbSpeed.Name = "cbSpeed";
            cbSpeed.Size = new Size(90, 28);
            cbSpeed.TabIndex = 4;
            // 
            // trbTime
            // 
            trbTime.Dock = DockStyle.Fill;
            trbTime.Location = new Point(0, 0);
            trbTime.Name = "trbTime";
            trbTime.Size = new Size(866, 45);
            trbTime.TabIndex = 0;
            // 
            // pnCharts
            // 
            pnCharts.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            pnCharts.Controls.Add(chartsControl1);
            pnCharts.Location = new Point(3, 3);
            pnCharts.Name = "pnCharts";
            pnCharts.Size = new Size(866, 657);
            pnCharts.TabIndex = 0;
            // 
            // chartsControl1
            // 
            chartsControl1.Dock = DockStyle.Fill;
            chartsControl1.Location = new Point(0, 0);
            chartsControl1.Name = "chartsControl1";
            chartsControl1.Size = new Size(866, 657);
            chartsControl1.TabIndex = 0;
            // 
            // SpikeDetectorRMSControl
            // 
            AutoScaleDimensions = new SizeF(8F, 20F);
            AutoScaleMode = AutoScaleMode.Font;
            Controls.Add(splcSD);
            Name = "SpikeDetectorRMSControl";
            Size = new Size(1205, 724);
            splcSD.Panel1.ResumeLayout(false);
            splcSD.Panel1.PerformLayout();
            splcSD.Panel2.ResumeLayout(false);
            ((System.ComponentModel.ISupportInitialize)splcSD).EndInit();
            splcSD.ResumeLayout(false);
            panel1.ResumeLayout(false);
            panel1.PerformLayout();
            ((System.ComponentModel.ISupportInitialize)trbTime).EndInit();
            pnCharts.ResumeLayout(false);
            ResumeLayout(false);
        }

        #endregion

        private SplitContainer splcSD;
        private ControlsUI.ChartsControl chartsControl1;
        private Panel pnCharts;
        private Panel panel1;
        private TrackBar trbTime;
        private Label lbBlockSize;
        private Label lbWindowSize;
        private Label lbRMS;
        private ControlsUI.NumTextBox ntbBlockWindows;
        private ControlsUI.NumTextBox ntbWindowMs;
        private ControlsUI.NumTextBox ntbRMS;
        private ListBox lbxDetectedSpikes;
        private Label lbSummary;
        private TabControl tcResults;
        private TabPage tpChannels;
        private TabPage tpBursts;
        private Panel pnBurstParams;
        private Label lbBurstPercent;
        private ControlsUI.NumTextBox ntbBurstPercent;
        private ListBox lbxBursts;
        private Button btPlay;
        private Button btStepBack;
        private Button btStepForward;
        private ComboBox cbSpeed;
        private Button btLoad;
        private Button btSave;
        private Button btCalculate;
    }
}
