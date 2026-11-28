namespace TickerLauncher.Core.Logging;

public static class LogLocation
{
    public static string DirectoryPath()
    {
        var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(root))
            root = Path.GetTempPath();
        return Path.Combine(root, "TickerLauncher", "logs");
    }

    public static string FilePath() => Path.Combine(DirectoryPath(), "ticker-launcher.log");
}

public sealed class RollingFileLog : IDisposable
{
    private readonly string _path;
    private readonly long _maxBytes;
    private readonly int _maxFiles;
    private readonly long _rollRetryMs;
    private readonly object _gate = new();
    private bool _disposed;
    private long _nextRollAt;

    /// <param name="rollRetry">How long to wait after a failed roll before the next try (one minute by default).
    /// Every failed try can push the oldest file out, so a file held for a long time costs one file per wait, not per line.</param>
    public RollingFileLog(string path, long maxBytes = 1024 * 1024, int maxFiles = 5, TimeSpan? rollRetry = null)
    {
        if (string.IsNullOrWhiteSpace(path))
            throw new ArgumentException("Log path is required.", nameof(path));
        _path = path;
        _maxBytes = Math.Max(256, maxBytes);
        _maxFiles = Math.Max(1, maxFiles);
        _rollRetryMs = (long)(rollRetry ?? TimeSpan.FromMinutes(1)).TotalMilliseconds;
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
    }

    public void Info(string message) => Write("INFO", message);

    public void Error(string message) => Write("ERROR", message);

    public void Write(string level, string message)
    {
        var line = $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff} {level} {message}{Environment.NewLine}";
        lock (_gate)
        {
            if (_disposed)
                return;

            // Callers include the TWS pump thread, where an exception ends the process.
            // A lost log line is acceptable; a crash because the file is locked is not.
            try
            {
                RollIfNeeded(line.Length);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Another process (a second instance, antivirus, a viewer) holds a file. Keep appending.
                _nextRollAt = Environment.TickCount64 + _rollRetryMs;
            }

            try
            {
                using var stream = new FileStream(_path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                using var writer = new StreamWriter(stream);
                writer.Write(line);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                WriteFailures++;
            }
        }
    }

    /// <summary>Lines dropped because the file could not be written.</summary>
    public int WriteFailures { get; private set; }

    public void Dispose()
    {
        lock (_gate)
            _disposed = true;
    }

    private void RollIfNeeded(int incoming)
    {
        if (Environment.TickCount64 < _nextRollAt || !File.Exists(_path))
            return;

        var length = new FileInfo(_path).Length;
        if (length + incoming < _maxBytes)
            return;

        // A roll that stopped after moving the full file aside left it here. Finish that one first:
        // moving the current file over it would lose it.
        var aside = _path + ".rolling";
        if (File.Exists(aside))
            ShiftIn(aside);

        // The full file moves aside first. If another process holds it open, this throws before any
        // older file is shifted or deleted.
        File.Move(_path, aside);
        ShiftIn(aside);
    }

    /// <summary>Shifts .1 … .N up by one, dropping the oldest, and moves <paramref name="newest"/> to .1.</summary>
    private void ShiftIn(string newest)
    {
        var oldest = _path + "." + _maxFiles;
        if (File.Exists(oldest))
            File.Delete(oldest);

        for (var index = _maxFiles - 1; index >= 1; index--)
        {
            var source = _path + "." + index;
            var destination = _path + "." + (index + 1);
            if (File.Exists(source))
                File.Move(source, destination, overwrite: true);
        }

        File.Move(newest, _path + ".1", overwrite: true);
    }
}
