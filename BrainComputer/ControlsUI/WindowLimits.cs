namespace ControlsUI
{
    /// <summary>Minimum window sizes, so that shrinking a window does not hide its controls.</summary>
    public static class WindowLimits
    {
        /// <summary>
        /// Makes a window's minimum size give its client area at least <paramref name="client"/> pixels,
        /// though never more than the screen holds.
        /// </summary>
        public static void SetMinimumClient(Form form, Size client)
        {
            if (form.WindowState == FormWindowState.Minimized || form.IsDisposed) { return; }
            Size border = form.Size - form.ClientSize;
            Rectangle screen = Screen.FromControl(form).WorkingArea;
            var minimum = new Size(Math.Min(client.Width + border.Width, screen.Width),
                                   Math.Min(client.Height + border.Height, screen.Height));
            if (form.MinimumSize != minimum) { form.MinimumSize = minimum; }
        }

        /// <summary>
        /// The same, for a control that fills its window: does nothing when it is not in one.
        /// </summary>
        public static void SetMinimumOfWindow(Control content, Size client)
        {
            if (content.Parent is Form form && content.Dock == DockStyle.Fill)
            {
                SetMinimumClient(form, client);
            }
        }
    }
}
