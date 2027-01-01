namespace BenchAutoClicker;

/// <summary>
/// One step back or forward: replace <paramref name="Length"/> characters at <paramref name="Start"/>
/// by <paramref name="Text"/>, then show the lines from <paramref name="FirstLine"/> to <paramref name="LastLine"/>.
/// </summary>
internal sealed record ScriptEdit(int Start, int Length, string Text, int FirstLine, int LastLine);

/// <summary>The changes made to one macro while the editor is open. Only the changed part of the text is kept.</summary>
internal sealed class ScriptHistory(string text)
{
    /// <summary>About 20 MB: only replacing a very long recording again and again gets there.</summary>
    internal const int MaximumCharacters = 10_000_000;

    private sealed record Change(int Start, string Removed, string Inserted, (int First, int Last)? Before, (int First, int Last)? After)
    {
        public int Characters => Removed.Length + Inserted.Length;
    }

    private readonly List<Change> _changes = [];
    /// <summary>The changes before this index can be undone, the others can be redone.</summary>
    private int _position;
    private long _characters;

    public string Text { get; private set; } = text;
    public bool CanUndo => _position > 0;
    public bool CanRedo => _position < _changes.Count;

    /// <summary>Remembers the step from the last known text to <paramref name="text"/>. The same text is not a change.</summary>
    /// <param name="before">The lines to select after undo; the changed ones when not given.</param>
    /// <param name="after">The lines to select after redo; the changed ones when not given.</param>
    public void Record(string text, (int First, int Last)? before = null, (int First, int Last)? after = null)
    {
        if (text == Text) return;
        var shorter = Math.Min(text.Length, Text.Length);
        var start = 0;
        while (start < shorter && text[start] == Text[start]) start++;
        var end = 0;
        while (end < shorter - start && text[^(end + 1)] == Text[^(end + 1)]) end++;
        // A line break or an emoji is two characters that the text box cannot replace one by one.
        if (start > 0 && (text[start - 1] == '\r' || char.IsHighSurrogate(text[start - 1]))) start--;
        if (end > 0 && (text[^end] == '\n' || char.IsLowSurrogate(text[^end]))) end--;

        foreach (var change in _changes.Skip(_position)) _characters -= change.Characters;
        _changes.RemoveRange(_position, _changes.Count - _position);
        var added = new Change(start, Text[start..^end], text[start..^end], before, after);
        _changes.Add(added);
        _characters += added.Characters;
        while (_characters > MaximumCharacters && _changes.Count > 1)
        {
            _characters -= _changes[0].Characters;
            _changes.RemoveAt(0);
        }
        _position = _changes.Count;
        Text = text;
    }

    public ScriptEdit? Undo()
    {
        if (!CanUndo) return null;
        var change = _changes[--_position];
        return Apply(change.Start, change.Inserted.Length, change.Removed, change.Before);
    }

    public ScriptEdit? Redo()
    {
        if (!CanRedo) return null;
        var change = _changes[_position++];
        return Apply(change.Start, change.Removed.Length, change.Inserted, change.After);
    }

    /// <summary>Makes the last two changes one: they came from a single action.</summary>
    public void Join()
    {
        if (_position < 2 || CanRedo) return;
        var (text, after) = (Text, _changes[^1].After);
        Undo();
        Undo();
        Record(text, _changes[_position].Before, after);
    }

    private ScriptEdit Apply(int start, int length, string replacement, (int First, int Last)? lines)
    {
        Text = string.Concat(Text.AsSpan(0, start), replacement, Text.AsSpan(start + length));
        // Line breaks at the ends of the part belong to the lines around it.
        var leading = replacement.Length - replacement.AsSpan().TrimStart("\r\n").Length;
        var first = Text.AsSpan(0, start + leading).Count('\n');
        var shown = lines ?? (first, first + replacement.AsSpan(leading).TrimEnd("\r\n").Count('\n'));
        return new ScriptEdit(start, length, replacement, shown.First, shown.Last);
    }
}
