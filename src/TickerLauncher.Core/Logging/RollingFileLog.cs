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
    private readonly object _gate = new();
    private bool _disposed;

    public RollingFileLog(string path, long maxBytes = 1024 * 1024, int maxFiles = 5)
    {
        if (string.IsNullOrWhiteSpace(path))
            throw new ArgumentException("Log path is required.", nameof(path));
        _path = path;
        _maxBytes = Math.Max(256, maxBytes);
        _maxFiles = Math.Max(1, maxFiles);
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
                // Another process (a second instance, antivirus) holds the file. Keep appending.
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
        if (!File.Exists(_path))
            return;

        var length = new FileInfo(_path).Length;
        if (length + incoming < _maxBytes)
            return;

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

        File.Move(_path, _path + ".1", overwrite: true);
    }
}
