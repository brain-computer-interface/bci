namespace BrainComputer.BrainRaw.Nwb
{
    /// <summary>Asks for what an NWB file should say about the session, device and electrodes.</summary>
    internal static class NwbInfoDialog
    {
        /// <summary>Client size at 96 dpi; scaled to the screen's.</summary>
        private const int Width96 = 480, Height96 = 560;

        /// <summary>The window, not shown; for <see cref="Edit"/> and tests.</summary>
        internal static Form Create(NwbInfo info)
        {
            var form = new Form
            {
                Text = "NWB: session, device, electrodes",
                Icon = ControlsUI.AppIcon.Icon,
                StartPosition = FormStartPosition.CenterParent,
                FormBorderStyle = FormBorderStyle.FixedDialog,
                MinimizeBox = false,
                MaximizeBox = false,
                ShowInTaskbar = false,
            };
            float scale = form.DeviceDpi / 96f;
            form.ClientSize = new Size((int)(Width96 * scale), (int)(Height96 * scale));

            var note = new Label
            {
                AutoSize = true,
                Dock = DockStyle.Fill,
                Margin = new Padding(3, 3, 3, 6),
                Text = "Only what is entered here is written to the file; empty fields are left out.",
            };
            var grid = new PropertyGrid
            {
                Dock = DockStyle.Fill,
                SelectedObject = info,
                ToolbarVisible = false,
                PropertySort = PropertySort.Categorized,
            };
            var ok = new Button { Name = "Save", Text = "Save", DialogResult = DialogResult.OK, AutoSize = true, MinimumSize = new Size((int)(90 * scale), 0) };
            var cancel = new Button { Name = "Cancel", Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true, MinimumSize = new Size((int)(90 * scale), 0) };
            var buttons = new FlowLayoutPanel
            {
                AutoSize = true,
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.RightToLeft,
                Margin = new Padding(0, 6, 0, 0),
            };
            buttons.Controls.Add(cancel);
            buttons.Controls.Add(ok);

            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding((int)(8 * scale)) };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.Controls.Add(note, 0, 0);
            layout.Controls.Add(grid, 0, 1);
            layout.Controls.Add(buttons, 0, 2);
            form.Controls.Add(layout);
            // The note wraps within the window.
            note.MaximumSize = new Size(form.ClientSize.Width - layout.Padding.Horizontal - note.Margin.Horizontal, 0);

            form.AcceptButton = ok;
            form.CancelButton = cancel;
            form.FormClosing += (_, e) =>
            {
                if (form.DialogResult == DialogResult.OK && string.IsNullOrWhiteSpace(info.SessionDescription))
                {
                    MessageBox.Show(form, "NWB needs a session description.", form.Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    e.Cancel = true;
                }
            };
            return form;
        }

        /// <summary>Lets the user edit <paramref name="info"/>; true on Save.</summary>
        public static bool Edit(IWin32Window? owner, NwbInfo info)
        {
            using Form form = Create(info);
            return form.ShowDialog(owner) == DialogResult.OK;
        }
    }
}
