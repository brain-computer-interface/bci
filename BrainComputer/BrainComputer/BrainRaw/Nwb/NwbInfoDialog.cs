namespace BrainComputer.BrainRaw.Nwb
{
    /// <summary>Asks for what an NWB file should say about the session, device and electrodes.</summary>
    internal static class NwbInfoDialog
    {
        /// <summary>Lets the user edit <paramref name="info"/>; true on OK.</summary>
        public static bool Edit(IWin32Window? owner, NwbInfo info)
        {
            using var form = new Form
            {
                Text = "NWB: session, device, electrodes",
                StartPosition = FormStartPosition.CenterParent,
                Size = new Size(520, 560),
                MinimizeBox = false,
                MaximizeBox = false,
                ShowInTaskbar = false,
            };
            var grid = new PropertyGrid { Dock = DockStyle.Fill, SelectedObject = info, ToolbarVisible = false, PropertySort = PropertySort.Categorized };
            var note = new Label
            {
                Dock = DockStyle.Top,
                Height = 36,
                Padding = new Padding(6, 6, 6, 0),
                Text = "Only what is entered here is written. Empty fields are left out.",
            };
            var ok = new Button { Text = "Save", DialogResult = DialogResult.OK, Width = 90 };
            var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Width = 90 };
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = 40, Padding = new Padding(6) };
            buttons.Controls.Add(cancel);
            buttons.Controls.Add(ok);
            form.Controls.Add(grid);
            form.Controls.Add(note);
            form.Controls.Add(buttons);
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
            return form.ShowDialog(owner) == DialogResult.OK;
        }
    }
}
