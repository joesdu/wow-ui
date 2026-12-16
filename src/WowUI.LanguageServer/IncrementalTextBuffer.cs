using System.Text;

namespace WowUI.LanguageServer;

/// <summary>
/// Indexed UTF-16 document buffer supporting LSP incremental synchronization (<c>textDocumentSync: 2</c>)
/// with exact line/column mapping across LF (<c>\n</c>), CRLF (<c>\r\n</c>), and lone CR (<c>\r</c>) line endings.
/// </summary>
public sealed class IncrementalTextBuffer
{
    private string _text;
    private int[] _lineStarts;

    /// <summary>Current document version reported by the LSP client.</summary>
    public int Version { get; private set; }

    /// <summary>Current full UTF-16 document text.</summary>
    public string Text => _text;

    /// <summary>Total UTF-16 code unit length of the document.</summary>
    public int Length => _text.Length;

    /// <summary>Total number of lines in the document (always &gt;= 1).</summary>
    public int LineCount => _lineStarts.Length;

    /// <summary>Initializes a new buffer with <paramref name="initialText"/> and <paramref name="version"/>.</summary>
    public IncrementalTextBuffer(string initialText, int version = 0)
    {
        _text = initialText ?? string.Empty;
        Version = version;
        _lineStarts = BuildLineStarts(_text);
    }

    /// <summary>Replaces the entire document text and updates the line index.</summary>
    public void SetText(string newText, int? version = null)
    {
        _text = newText ?? string.Empty;
        Version = version ?? (Version + 1);
        _lineStarts = BuildLineStarts(_text);
    }

    /// <summary>Applies a single incremental or full LSP <see cref="LspTextDocumentContentChangeEvent"/>.</summary>
    public void ApplyChange(LspTextDocumentContentChangeEvent change)
    {
        ArgumentNullException.ThrowIfNull(change);
        var replacement = change.Text ?? string.Empty;
        if (change.Range is null)
        {
            _text = replacement;
            _lineStarts = BuildLineStarts(_text);
            return;
        }

        var start = GetOffset(change.Range.Start);
        var end = GetOffset(change.Range.End);
        if (end < start)
        {
            end = start;
        }

        var newLen = start + replacement.Length + (_text.Length - end);
        var sb = new StringBuilder(newLen);
        if (start > 0)
        {
            sb.Append(_text, 0, start);
        }
        if (replacement.Length > 0)
        {
            sb.Append(replacement);
        }
        if (end < _text.Length)
        {
            sb.Append(_text, end, _text.Length - end);
        }

        _text = sb.ToString();
        _lineStarts = BuildLineStarts(_text);
    }

    /// <summary>Applies a sequence of LSP content changes in order and advances <see cref="Version"/>.</summary>
    public void ApplyChanges(IReadOnlyList<LspTextDocumentContentChangeEvent> changes, int? version = null)
    {
        ArgumentNullException.ThrowIfNull(changes);
        for (var i = 0; i < changes.Count; i++)
        {
            ApplyChange(changes[i]);
        }
        Version = version ?? (Version + 1);
    }

    /// <summary>Converts a 0-based LSP UTF-16 <see cref="LspPosition"/> to a clamped 0-based UTF-16 character offset.</summary>
    public int GetOffset(LspPosition position)
    {
        ArgumentNullException.ThrowIfNull(position);
        if (position.Line < 0)
        {
            return 0;
        }
        if (position.Line >= _lineStarts.Length)
        {
            return _text.Length;
        }

        var lineStart = _lineStarts[position.Line];
        var lineContentLen = GetLineLength(position.Line);
        var col = position.Character < 0 ? 0 : Math.Min(position.Character, lineContentLen);
        return lineStart + col;
    }

    /// <summary>Converts a 0-based UTF-16 character offset into a 0-based LSP <see cref="LspPosition"/>.</summary>
    public LspPosition GetPosition(int offset)
    {
        var clamped = offset < 0 ? 0 : (offset > _text.Length ? _text.Length : offset);
        var idx = Array.BinarySearch(_lineStarts, clamped);
        if (idx < 0)
        {
            idx = ~idx - 1;
            if (idx < 0) idx = 0;
        }

        var col = clamped - _lineStarts[idx];
        var maxCol = GetLineLength(idx);
        if (col > maxCol)
        {
            col = maxCol;
        }
        return new LspPosition(idx, col);
    }

    /// <summary>Converts a 0-based UTF-16 character span into an LSP <see cref="LspRange"/>.</summary>
    public LspRange GetRange(int startOffset, int length)
    {
        var start = startOffset < 0 ? 0 : Math.Min(startOffset, _text.Length);
        var end = length <= 0 ? start : Math.Min(start + length, _text.Length);
        return new LspRange(GetPosition(start), GetPosition(end));
    }

    /// <summary>Returns the 0-based UTF-16 start offset of <paramref name="line"/>.</summary>
    public int GetLineStartOffset(int line)
    {
        if (line <= 0) return 0;
        if (line >= _lineStarts.Length) return _text.Length;
        return _lineStarts[line];
    }

    /// <summary>Returns the UTF-16 length of <paramref name="line"/> excluding its line terminator.</summary>
    public int GetLineLength(int line)
    {
        if (line < 0 || line >= _lineStarts.Length)
        {
            return 0;
        }

        var start = _lineStarts[line];
        var end = line + 1 < _lineStarts.Length ? _lineStarts[line + 1] : _text.Length;
        if (end > start && _text[end - 1] == '\n')
        {
            end--;
        }
        if (end > start && _text[end - 1] == '\r')
        {
            end--;
        }
        return end - start;
    }

    /// <summary>Returns the text of 0-based <paramref name="line"/> without trailing <c>\r</c> or <c>\n</c>.</summary>
    public string GetLineText(int line)
    {
        if (line < 0 || line >= _lineStarts.Length)
        {
            return string.Empty;
        }

        var start = _lineStarts[line];
        var len = GetLineLength(line);
        return len == 0 ? string.Empty : _text.Substring(start, len);
    }

    private static int[] BuildLineStarts(string text)
    {
        var starts = new List<int>(Math.Max(16, text.Length / 32)) { 0 };
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '\r')
            {
                if (i + 1 < text.Length && text[i + 1] == '\n')
                {
                    i++;
                }
                starts.Add(i + 1);
            }
            else if (c == '\n')
            {
                starts.Add(i + 1);
            }
        }
        return starts.ToArray();
    }
}
