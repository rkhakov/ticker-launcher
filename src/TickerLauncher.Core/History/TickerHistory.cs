using System.Text.Json;

namespace TickerLauncher.Core.History;

public sealed class TickerHistory
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private readonly string? _path;
    private readonly List<string> _items = [];
    private int _capacity;

    public TickerHistory(int capacity, string? path = null)
    {
        _capacity = Math.Clamp(capacity, 1, 200);
        _path = path;
        Load();
    }

    public IReadOnlyList<string> Items => _items;

    public void SetCapacity(int capacity)
    {
        _capacity = Math.Clamp(capacity, 1, 200);
        Trim();
        Save();
    }

    public void Remember(string symbol)
    {
        if (string.IsNullOrWhiteSpace(symbol))
            return;

        var normalized = Ticker.TickerParser.NormalizeSymbol(symbol);
        _items.RemoveAll(item => string.Equals(item, normalized, StringComparison.OrdinalIgnoreCase));
        _items.Insert(0, normalized);
        Trim();
        Save();
    }

    public IReadOnlyList<string> Suggest(string? prefix, int limit)
    {
        if (limit <= 0)
            return [];

        var compactPrefix = Compact(prefix);
        IEnumerable<string> query = _items;
        if (compactPrefix.Length > 0)
            query = query.Where(item => Compact(item).StartsWith(compactPrefix, StringComparison.Ordinal));

        return query.Take(limit).ToList();
    }

    private void Trim()
    {
        while (_items.Count > _capacity)
            _items.RemoveAt(_items.Count - 1);
    }

    private void Load()
    {
        if (string.IsNullOrEmpty(_path) || !File.Exists(_path))
            return;

        try
        {
            var loaded = JsonSerializer.Deserialize<List<string>>(File.ReadAllText(_path), Json);
            if (loaded == null)
                return;

            foreach (var item in loaded)
            {
                if (string.IsNullOrWhiteSpace(item))
                    continue;
                var normalized = Ticker.TickerParser.NormalizeSymbol(item);
                if (_items.Exists(existing => string.Equals(existing, normalized, StringComparison.OrdinalIgnoreCase)))
                    continue;
                _items.Add(normalized);
            }

            Trim();
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            _items.Clear();
        }
    }

    /// <summary>The last error from writing the history file, or null after a successful write.</summary>
    public Exception? LastSaveError { get; private set; }

    private void Save()
    {
        if (string.IsNullOrEmpty(_path))
            return;

        // History is a convenience. A locked or read-only file (OneDrive sync, antivirus)
        // must not turn a successful ticker switch into an error for the user.
        try
        {
            var directory = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            var temporary = _path + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(_items, Json));
            File.Move(temporary, _path, overwrite: true);
            LastSaveError = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LastSaveError = ex;
        }
    }

    private static string Compact(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return "";
        return value.Trim().Replace(" ", "", StringComparison.Ordinal).Replace(".", "", StringComparison.Ordinal).ToUpperInvariant();
    }
}
