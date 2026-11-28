using System.Text.Json;

namespace TickerLauncher.Core.History;

public sealed record HistoryEntry(string Symbol, string Name, string Exchange);

public sealed class TickerHistory
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private readonly string? _path;
    private readonly List<HistoryEntry> _items = [];
    private int _capacity;
    private bool _unreadable;

    public TickerHistory(int capacity, string? path = null)
    {
        _capacity = Math.Clamp(capacity, 1, 200);
        _path = path;
        Load();
    }

    public IReadOnlyList<string> Items => _items.Select(item => item.Symbol).ToList();

    public HistoryEntry? Find(string symbol)
    {
        if (string.IsNullOrWhiteSpace(symbol))
            return null;

        var normalized = Ticker.TickerParser.NormalizeSymbol(symbol);
        return _items.FirstOrDefault(item => string.Equals(item.Symbol, normalized, StringComparison.OrdinalIgnoreCase));
    }

    public void SetCapacity(int capacity)
    {
        _capacity = Math.Clamp(capacity, 1, 200);
        Trim();
        Save();
    }

    public void Remember(string symbol, string? name = null, string? exchange = null)
    {
        if (string.IsNullOrWhiteSpace(symbol))
            return;

        var normalized = Ticker.TickerParser.NormalizeSymbol(symbol);
        var known = Find(normalized);
        _items.RemoveAll(item => string.Equals(item.Symbol, normalized, StringComparison.OrdinalIgnoreCase));
        _items.Insert(0, new HistoryEntry(
            normalized,
            string.IsNullOrWhiteSpace(name) ? known?.Name ?? "" : name.Trim(),
            string.IsNullOrWhiteSpace(exchange) ? known?.Exchange ?? "" : exchange.Trim()));
        Trim();
        Save();
    }

    public IReadOnlyList<string> Suggest(string? prefix, int limit)
    {
        if (limit <= 0)
            return [];

        var compactPrefix = Compact(prefix);
        IEnumerable<string> query = _items.Select(item => item.Symbol);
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
            using var document = JsonDocument.Parse(File.ReadAllText(_path));
            if (document.RootElement.ValueKind != JsonValueKind.Array)
                return;

            foreach (var element in document.RootElement.EnumerateArray())
            {
                // A bare string is the legacy format: a ticker without a name.
                var symbol = element.ValueKind == JsonValueKind.String ? element.GetString() : ReadText(element, "symbol");
                if (string.IsNullOrWhiteSpace(symbol))
                    continue;
                var normalized = Ticker.TickerParser.NormalizeSymbol(symbol);
                if (_items.Exists(existing => string.Equals(existing.Symbol, normalized, StringComparison.OrdinalIgnoreCase)))
                    continue;
                _items.Add(new HistoryEntry(normalized, ReadText(element, "name"), ReadText(element, "exchange")));
            }

            Trim();
        }
        catch (UnauthorizedAccessException)
        {
            // History is a convenience: a file the app may not read starts it empty. It is not written
            // over either, so the old history is back once its access is fixed.
            _items.Clear();
            _unreadable = true;
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidOperationException)
        {
            // A damaged file starts the history empty.
            _items.Clear();
        }
    }

    private static string ReadText(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object
        && element.TryGetProperty(property, out var value)
        && value.ValueKind == JsonValueKind.String
            ? value.GetString()?.Trim() ?? ""
            : "";

    /// <summary>The last error from writing the history file, or null after a successful write.</summary>
    public Exception? LastSaveError { get; private set; }

    private void Save()
    {
        if (string.IsNullOrEmpty(_path) || _unreadable)
            return;

        // History is a convenience. A locked or read-only file (OneDrive sync, antivirus)
        // must not turn a successful ticker switch into an error for the user.
        try
        {
            var directory = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            var temporary = _path + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(
                _items.Select(item => new { symbol = item.Symbol, name = item.Name, exchange = item.Exchange }),
                Json));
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
