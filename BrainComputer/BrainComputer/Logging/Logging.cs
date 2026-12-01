using System.Diagnostics;
using Microsoft.Extensions.Logging;

namespace BrainComputer.Logging
{
    /// <summary>
    /// Logger class
    /// </summary>
    internal class Logging
    {
        private static readonly Lazy<Logging> _instance = new Lazy<Logging>(() => new Logging());

        // The factory must outlive the logger: disposing it stops the console provider.
        private readonly ILoggerFactory _factory;
        private readonly ILogger _logger;

        private Logging()
        {
            _factory = LoggerFactory.Create(builder => builder.AddConsole());
            _logger = _factory.CreateLogger("BC_Program");
        }

        /// <summary>
        /// Instance
        /// </summary>
        public static Logging Instance => _instance.Value;

        /// <summary>
        /// Trace
        /// </summary>
        /// <param name="trace">trace</param>
        public void LogTrace(string trace) => Write(LogLevel.Trace, trace);

        /// <summary>
        /// Info
        /// </summary>
        /// <param name="info">info</param>
        public void LogInfo(string info) => Write(LogLevel.Information, info);

        /// <summary>
        /// Warning
        /// </summary>
        /// <param name="warn">Warning</param>
        public void LogWarning(string warn) => Write(LogLevel.Warning, warn);

        /// <summary>
        /// Error
        /// </summary>
        /// <param name="error">error</param>
        public void LogError(string error) => Write(LogLevel.Error, error);

        private void Write(LogLevel level, string message)
        {
            string str = $"[{DateTime.Now}][{message}]";
            _logger.Log(level, "{Message}", str);
            // WinExe has no console: mirror to the debugger output window.
            Debug.WriteLine($"{level}: {str}");
        }
    }
}
