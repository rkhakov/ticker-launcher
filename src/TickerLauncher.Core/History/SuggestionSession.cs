using TickerLauncher.Core.Ticker;

namespace TickerLauncher.Core.History;

/// <summary>
/// Keyboard state for the popup. Arrow keys move the highlight. Tab completes.
/// Enter uses the highlight only after the user has moved to it.
/// </summary>
public sealed class SuggestionSession
{
    private readonly TickerHistory _history;
    private readonly int _defaultGroup;

    public SuggestionSession(TickerHistory history, int defaultGroup)
    {
        _history = history;
        _defaultGroup = defaultGroup;
    }

    public string Text { get; private set; } = "";

    public IReadOnlyList<string> Items { get; private set; } = [];

    public int SelectedIndex { get; private set; } = -1;

    public void SetText(string? text)
    {
        Text = text ?? "";
        SelectedIndex = -1;
        Refresh();
    }

    public void Move(int delta)
    {
        if (Items.Count == 0 || delta == 0)
            return;

        if (SelectedIndex < 0)
            SelectedIndex = delta > 0 ? 0 : Items.Count - 1;
        else
            SelectedIndex = Math.Clamp(SelectedIndex + delta, 0, Items.Count - 1);
    }

    public string Complete()
    {
        if (Items.Count == 0)
            return Text;

        var index = SelectedIndex >= 0 ? SelectedIndex : 0;
        Text = Compose(Items[index]);
        SelectedIndex = -1;
        Refresh();
        return Text;
    }

    public string TextForEnter()
    {
        if (SelectedIndex >= 0 && SelectedIndex < Items.Count)
            return Compose(Items[SelectedIndex]);
        return Text;
    }

    private void Refresh()
    {
        var prefix = TickerParser.SymbolPrefix(Text);
        Items = _history.Suggest(prefix, 8);
        if (SelectedIndex >= Items.Count)
            SelectedIndex = Items.Count == 0 ? -1 : Items.Count - 1;
    }

    private string Compose(string symbol)
    {
        var specified = false;
        var group = _defaultGroup;
        if (TickerParser.TryParse(Text, _defaultGroup, out var parsed, out _) && parsed.GroupSpecified)
        {
            specified = true;
            group = parsed.DisplayGroup;
        }
        else
        {
            var leading = Text.Trim();
            if (leading.Length > 0 && leading[0] is >= '1' and <= '7' && (leading.Contains(' ') || leading.Contains(':')))
            {
                specified = true;
                group = leading[0] - '0';
            }
        }

        return TickerParser.WithGroupPrefix(group, specified, symbol);
    }
}
