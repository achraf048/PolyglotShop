using System.Collections.Concurrent;

namespace PolyglotShop.Logging;

/// <summary>
/// Lightweight file logger provider that persists structured ILogger output
/// (MongoDB operations, Neo4j graph sync events, and Cypher queries) to logs/app-sync.log.
/// </summary>
public sealed class FileLoggerProvider : ILoggerProvider
{
    private readonly string _filePath;
    private readonly LogLevel _minLevel;
    private readonly object _writeLock = new();
    private readonly ConcurrentDictionary<string, FileLogger> _loggers = new(StringComparer.OrdinalIgnoreCase);

    public FileLoggerProvider(string filePath, LogLevel minLevel = LogLevel.Information)
    {
        _filePath = filePath;
        _minLevel = minLevel;

        var directory = Path.GetDirectoryName(Path.GetFullPath(_filePath));
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }
    }

    public ILogger CreateLogger(string categoryName) =>
        _loggers.GetOrAdd(categoryName, name => new FileLogger(name, _filePath, _minLevel, _writeLock));

    public void Dispose() => _loggers.Clear();

    private sealed class FileLogger : ILogger
    {
        private readonly string _categoryName;
        private readonly string _filePath;
        private readonly LogLevel _minLevel;
        private readonly object _writeLock;

        public FileLogger(string categoryName, string filePath, LogLevel minLevel, object writeLock)
        {
            _categoryName = categoryName;
            _filePath = filePath;
            _minLevel = minLevel;
            _writeLock = writeLock;
        }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= _minLevel;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
            {
                return;
            }

            // Keep the sync log focused on application events and warnings/errors from the framework
            if (!_categoryName.StartsWith("PolyglotShop", StringComparison.OrdinalIgnoreCase) &&
                logLevel < LogLevel.Warning)
            {
                return;
            }

            var message = formatter(state, exception);
            var timestamp = DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss.fff 'UTC'");
            var line = $"[{timestamp}] [{logLevel,-11}] [{_categoryName}] {message}";

            if (exception is not null)
            {
                line += Environment.NewLine + exception;
            }

            lock (_writeLock)
            {
                try
                {
                    File.AppendAllText(_filePath, line + Environment.NewLine);
                }
                catch
                {
                    // Never allow file logging I/O issues to crash an HTTP request.
                }
            }
        }
    }
}
