using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;

namespace NotchFlow.Infrastructure.Logging;

/// <summary>
/// Minimal local diagnostic log: one file per day, background writer, bounded retention.
/// Logs stay on this machine. Callers must never log cursor positions, keystrokes or media titles.
/// </summary>
public sealed class FileLoggerProvider : ILoggerProvider
{
    private readonly string _directory;
    private readonly int _retainDays;
    private readonly long _maxBytesPerFile;
    private readonly LogLevel _minimum;
    private readonly BlockingCollection<string> _queue = new(boundedCapacity: 4096);
    private readonly Thread _writer;
    private readonly ConcurrentDictionary<string, FileLogger> _loggers = new();

    public FileLoggerProvider(string directory, LogLevel minimum = LogLevel.Information, int retainDays = 7, long maxBytesPerFile = 5 * 1024 * 1024)
    {
        _directory = directory;
        _minimum = minimum;
        _retainDays = retainDays;
        _maxBytesPerFile = maxBytesPerFile;
        Directory.CreateDirectory(directory);
        PruneOldFiles();
        _writer = new Thread(WriteLoop) { IsBackground = true, Name = "NotchFlow log writer", Priority = ThreadPriority.BelowNormal };
        _writer.Start();
    }

    public ILogger CreateLogger(string categoryName) => _loggers.GetOrAdd(categoryName, n => new FileLogger(n, this));

    public void Dispose()
    {
        _queue.CompleteAdding();
        _writer.Join(TimeSpan.FromSeconds(2));
        _queue.Dispose();
    }

    internal void PruneOldFiles()
    {
        var cutoff = DateTime.UtcNow.AddDays(-_retainDays);
        foreach (var file in Directory.EnumerateFiles(_directory, "notchflow-*.log"))
        {
            try
            {
                if (File.GetLastWriteTimeUtc(file) < cutoff)
                {
                    File.Delete(file);
                }
            }
            catch (IOException)
            {
                // Locked by another instance; try next start.
            }
        }
    }

    private void Enqueue(string line)
    {
        // Never block the caller (often the UI thread): drop when the queue is full.
        _ = _queue.TryAdd(line);
    }

    private void WriteLoop()
    {
        try
        {
            foreach (var line in _queue.GetConsumingEnumerable())
            {
                var path = Path.Combine(_directory, $"notchflow-{DateTime.UtcNow:yyyyMMdd}.log");
                try
                {
                    var info = new FileInfo(path);
                    if (info.Exists && info.Length > _maxBytesPerFile)
                    {
                        continue; // daily cap reached
                    }
                    File.AppendAllText(path, line, Encoding.UTF8);
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            }
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private sealed class FileLogger(string category, FileLoggerProvider owner) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= owner._minimum && logLevel != LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
            {
                return;
            }
            var sb = new StringBuilder(160);
            sb.Append(DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz", CultureInfo.InvariantCulture))
              .Append(" [").Append(logLevel.ToString()[..3].ToUpperInvariant()).Append("] ")
              .Append(category).Append(": ").Append(formatter(state, exception));
            if (exception is not null)
            {
                sb.AppendLine().Append(exception);
            }
            sb.AppendLine();
            owner.Enqueue(sb.ToString());
        }
    }
}
