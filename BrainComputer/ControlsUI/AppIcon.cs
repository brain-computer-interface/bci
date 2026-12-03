namespace ControlsUI
{
    /// <summary>The project logo, for the windows of the application and its plugins.</summary>
    public static class AppIcon
    {
        private static Icon? _icon;

        /// <summary>The logo icon (every size in it).</summary>
        public static Icon Icon
        {
            get
            {
                if (_icon == null)
                {
                    using Stream stream = typeof(AppIcon).Assembly.GetManifestResourceStream("ControlsUI.logo.ico")
                        ?? throw new InvalidOperationException("The logo is not embedded.");
                    _icon = new Icon(stream);
                }
                return _icon;
            }
        }
    }
}
