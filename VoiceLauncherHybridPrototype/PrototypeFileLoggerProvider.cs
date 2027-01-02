using Microsoft.Extensions.Logging;

namespace VoiceLauncherHybridPrototype;

internal sealed class PrototypeFileLoggerProvider : ILoggerProvider
{
    private readonly string _path;
    private readonly object _gate = new();
    public PrototypeFileLoggerProvider(string path) => _path = path;
    public ILogger CreateLogger(string categoryName) => new FileLogger(categoryName, _path, _gate);
    public void Dispose() { }

    private sealed class FileLogger(string category, string path, object gate) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Debug;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel)) return;
            try
            {
                lock (gate)
                    File.AppendAllText(path, $"{DateTimeOffset.Now:O} [{logLevel}] {category} ({eventId.Id}): {formatter(state, exception)}{Environment.NewLine}{exception}{Environment.NewLine}");
            }
            catch { }
        }
    }
}
