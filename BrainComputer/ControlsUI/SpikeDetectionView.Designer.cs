namespace ControlsUI
{
    partial class SpikeDetectionView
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
            pnParameters = new Panel();
            btCalculate = new Button();
            lbSummary = new Label();
            tcResults = new TabControl();
            tpChannels = new TabPage();
            lbxDetectedSpikes = new ListBox();
            tpBursts = new TabPage();
            lbxBursts = new ListBox();
            pnBurstParams = new Panel();
            ntbBurstPercent = new NumTextBox();
            lbBurstPercent = new Label();
            btSave = new Button();
            btLoad = new Button();
            btCompare = new Button();
            pnCharts = new Panel();
            chartsControl1 = new ChartsControl();
            pnPlayback = new Panel();
            trbTime = new TrackBar();
            cbSpeed = new ComboBox();
            btStepForward = new Button();
            btPlay = new Button();
            btStepBack = new Button();
            ((System.ComponentModel.ISupportInitialize)splcSD).BeginInit();
            splcSD.Panel1.SuspendLayout();
            splcSD.Panel2.SuspendLayout();
            splcSD.SuspendLayout();
            tcResults.SuspendLayout();
            tpChannels.SuspendLayout();
            tpBursts.SuspendLayout();
            pnBurstParams.SuspendLayout();
            pnCharts.SuspendLayout();
            pnPlayback.SuspendLayout();
            ((System.ComponentModel.ISupportInitialize)trbTime).BeginInit();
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
            // Docked from the last added: Load and Save at the bottom, parameters, Calculate
            // and the summary at the top, the result tabs fill the rest.
            splcSD.Panel1.Controls.Add(tcResults);
            splcSD.Panel1.Controls.Add(lbSummary);
            splcSD.Panel1.Controls.Add(btCalculate);
            splcSD.Panel1.Controls.Add(pnParameters);
            splcSD.Panel1.Controls.Add(btSave);
            splcSD.Panel1.Controls.Add(btLoad);
            splcSD.Panel1.Controls.Add(btCompare);
            splcSD.Panel1.Padding = new Padding(10, 10, 10, 6);
            splcSD.Panel1MinSize = 200;
            //
            // splcSD.Panel2
            //
            splcSD.Panel2.Controls.Add(pnCharts);
            splcSD.Panel2.Controls.Add(pnPlayback);
            splcSD.Size = new Size(1205, 724);
            splcSD.SplitterDistance = 329;
            splcSD.TabIndex = 0;
            //
            // pnParameters
            //
            pnParameters.AutoSize = true;
            pnParameters.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            pnParameters.Dock = DockStyle.Top;
            pnParameters.Name = "pnParameters";
            pnParameters.Padding = new Padding(0, 0, 0, 6);
            pnParameters.Size = new Size(309, 6);
            pnParameters.TabIndex = 0;
            //
            // btCalculate
            //
            btCalculate.Dock = DockStyle.Top;
            btCalculate.Name = "btCalculate";
            btCalculate.Size = new Size(309, 29);
            btCalculate.TabIndex = 1;
            btCalculate.Text = "Calculate";
            btCalculate.UseVisualStyleBackColor = true;
            btCalculate.Click += btCalculate_Click;
            //
            // lbSummary
            //
            lbSummary.AutoEllipsis = true;
            lbSummary.Dock = DockStyle.Top;
            lbSummary.Name = "lbSummary";
            lbSummary.Size = new Size(309, 30);
            lbSummary.TabIndex = 2;
            lbSummary.Text = "";
            lbSummary.TextAlign = ContentAlignment.MiddleLeft;
            //
            // tcResults
            //
            tcResults.Controls.Add(tpChannels);
            tcResults.Controls.Add(tpBursts);
            tcResults.Dock = DockStyle.Fill;
            tcResults.Name = "tcResults";
            tcResults.SelectedIndex = 0;
            tcResults.TabIndex = 3;
            //
            // tpChannels
            //
            tpChannels.Controls.Add(lbxDetectedSpikes);
            tpChannels.Name = "tpChannels";
            tpChannels.Text = "Channels";
            tpChannels.UseVisualStyleBackColor = true;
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
            ntbBurstPercent.Mode = NumTextBox.MODE.DEC;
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
            // btSave
            //
            btSave.Dock = DockStyle.Bottom;
            btSave.Name = "btSave";
            btSave.Size = new Size(309, 29);
            btSave.TabIndex = 4;
            btSave.Text = "Save";
            btSave.UseVisualStyleBackColor = true;
            btSave.Click += btSave_Click;
            //
            // btLoad
            //
            btLoad.Dock = DockStyle.Bottom;
            btLoad.Name = "btLoad";
            btLoad.Size = new Size(309, 29);
            btLoad.TabIndex = 5;
            btLoad.Text = "Load";
            btLoad.UseVisualStyleBackColor = true;
            btLoad.Click += btLoad_Click;
            //
            // btCompare
            //
            btCompare.Dock = DockStyle.Bottom;
            btCompare.Name = "btCompare";
            btCompare.Size = new Size(309, 29);
            btCompare.TabIndex = 6;
            btCompare.Text = "Compare with true spikes...";
            btCompare.UseVisualStyleBackColor = true;
            btCompare.Click += btCompare_Click;
            //
            // pnCharts
            //
            pnCharts.Controls.Add(chartsControl1);
            pnCharts.Dock = DockStyle.Fill;
            pnCharts.Name = "pnCharts";
            pnCharts.Padding = new Padding(3);
            pnCharts.TabIndex = 0;
            //
            // chartsControl1
            //
            chartsControl1.Dock = DockStyle.Fill;
            chartsControl1.Name = "chartsControl1";
            chartsControl1.TabIndex = 0;
            //
            // pnPlayback
            //
            pnPlayback.Controls.Add(trbTime);
            pnPlayback.Controls.Add(cbSpeed);
            pnPlayback.Controls.Add(btStepForward);
            pnPlayback.Controls.Add(btPlay);
            pnPlayback.Controls.Add(btStepBack);
            pnPlayback.Dock = DockStyle.Bottom;
            pnPlayback.Name = "pnPlayback";
            pnPlayback.Size = new Size(872, 45);
            pnPlayback.TabIndex = 1;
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
            trbTime.Name = "trbTime";
            trbTime.TabIndex = 0;
            //
            // SpikeDetectionView
            //
            AutoScaleDimensions = new SizeF(8F, 20F);
            AutoScaleMode = AutoScaleMode.Font;
            Controls.Add(splcSD);
            Name = "SpikeDetectionView";
            Size = new Size(1205, 724);
            splcSD.Panel1.ResumeLayout(false);
            splcSD.Panel1.PerformLayout();
            splcSD.Panel2.ResumeLayout(false);
            ((System.ComponentModel.ISupportInitialize)splcSD).EndInit();
            splcSD.ResumeLayout(false);
            tcResults.ResumeLayout(false);
            tpChannels.ResumeLayout(false);
            tpBursts.ResumeLayout(false);
            pnBurstParams.ResumeLayout(false);
            pnBurstParams.PerformLayout();
            pnCharts.ResumeLayout(false);
            pnPlayback.ResumeLayout(false);
            pnPlayback.PerformLayout();
            ((System.ComponentModel.ISupportInitialize)trbTime).EndInit();
            ResumeLayout(false);
        }

        #endregion

        private SplitContainer splcSD;
        private Panel pnParameters;
        private Button btCalculate;
        private Label lbSummary;
        private TabControl tcResults;
        private TabPage tpChannels;
        private ListBox lbxDetectedSpikes;
        private TabPage tpBursts;
        private ListBox lbxBursts;
        private Panel pnBurstParams;
        private NumTextBox ntbBurstPercent;
        private Label lbBurstPercent;
        private Button btSave;
        private Button btLoad;
        private Button btCompare;
        private Panel pnCharts;
        private ChartsControl chartsControl1;
        private Panel pnPlayback;
        private TrackBar trbTime;
        private ComboBox cbSpeed;
        private Button btStepForward;
        private Button btPlay;
        private Button btStepBack;
    }
}
