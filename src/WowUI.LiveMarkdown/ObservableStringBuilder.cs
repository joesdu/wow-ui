using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Text;

namespace WowUI.LiveMarkdown;

/// <summary>Categorizes a mutation reported by <see cref="ObservableStringBuilder"/>.</summary>
public enum ObservableStringChangeKind : byte
{
    /// <summary>Characters were appended to the end of the buffer (hot path for LLM token streaming).</summary>
    Append = 0,
    /// <summary>Characters were inserted inside the buffer.</summary>
    Insert = 1,
    /// <summary>Characters were removed from the buffer.</summary>
    Remove = 2,
    /// <summary>A range or substring was replaced.</summary>
    Replace = 3,
    /// <summary>The entire buffer was cleared or reset.</summary>
    Clear = 4
}

/// <summary>
/// Event payload describing an incremental mutation of an <see cref="ObservableStringBuilder"/>,
/// API-aligned with <c>LiveMarkdown.Avalonia.ObservableStringBuilderChangedEventArgs</c>.
/// </summary>
[SuppressMessage("Naming", "CA1711:Identifiers should not have incorrect suffix", Justification = "Zero-allocation value-type event args aligned with LiveMarkdown.Avalonia public API.")]
public readonly record struct ObservableStringBuilderChangedEventArgs
{
    private readonly string? _eagerNewString;
    private readonly IReadOnlyList<string>? _chunkLog;
    private readonly int _chunkStartIndex;
    private readonly int _chunkCount;
    private readonly int _totalLength;

    /// <summary>Initializes event arguments with an explicit materialized <paramref name="NewString"/>.</summary>
    public ObservableStringBuilderChangedEventArgs(
        string NewString,
        int StartIndex,
        int Length,
        ObservableStringChangeKind ChangeKind = ObservableStringChangeKind.Append)
    {
        _eagerNewString = NewString ?? string.Empty;
        _totalLength = _eagerNewString.Length;
        this.StartIndex = StartIndex;
        this.Length = Length;
        this.ChangeKind = ChangeKind;
    }

    internal ObservableStringBuilderChangedEventArgs(
        IReadOnlyList<string> chunkLog,
        int chunkStartIndex,
        int chunkCount,
        int totalLength,
        int startIndex,
        int length,
        ObservableStringChangeKind changeKind,
        string? cachedString = null)
    {
        _eagerNewString = cachedString;
        _chunkLog = chunkLog;
        _chunkStartIndex = chunkStartIndex;
        _chunkCount = chunkCount;
        _totalLength = totalLength;
        StartIndex = startIndex;
        Length = length;
        ChangeKind = changeKind;
    }

    /// <summary>Full updated string snapshot (lazily materialized on demand during token streaming).</summary>
    public string NewString => _eagerNewString ?? MarkdownDocument.MaterializeChunkPrefix(_chunkLog, _chunkCount, _totalLength);

    /// <summary>UTF-16 start offset of the mutation.</summary>
    public int StartIndex { get; init; }

    /// <summary>Number of UTF-16 characters affected by the mutation.</summary>
    public int Length { get; init; }

    /// <summary>Kind of mutation performed on the builder.</summary>
    public ObservableStringChangeKind ChangeKind { get; init; }

    /// <summary>Total UTF-16 length of the updated string without forcing <see cref="NewString"/> materialization.</summary>
    public int TotalLength => _eagerNewString?.Length ?? _totalLength;

    /// <summary>Alias for <see cref="StartIndex"/> matching change-offset conventions.</summary>
    public int Offset => StartIndex;

    internal bool HasChunkDelta => _chunkLog is not null && _chunkCount > _chunkStartIndex;
    internal IReadOnlyList<string>? ChunkLog => _chunkLog;
    internal int ChunkStartIndex => _chunkStartIndex;
    internal int ChunkEndExclusive => _chunkCount;
    internal string? CachedMaterializedString => _eagerNewString;

    /// <summary>Deconstructs this event payload into its positional components.</summary>
    public void Deconstruct(out string NewString, out int StartIndex, out int Length, out ObservableStringChangeKind ChangeKind)
    {
        NewString = this.NewString;
        StartIndex = this.StartIndex;
        Length = this.Length;
        ChangeKind = this.ChangeKind;
    }

    /// <inheritdoc />
    public bool Equals(ObservableStringBuilderChangedEventArgs other)
        => StartIndex == other.StartIndex
           && Length == other.Length
           && ChangeKind == other.ChangeKind
           && TotalLength == other.TotalLength
           && string.Equals(NewString, other.NewString, StringComparison.Ordinal);

    /// <inheritdoc />
    public override int GetHashCode()
        => HashCode.Combine(StartIndex, Length, ChangeKind, TotalLength);
}

/// <summary>Delegate invoked when an <see cref="ObservableStringBuilder"/> mutates its text.</summary>
[SuppressMessage("Naming", "CA1711:Identifiers should not have incorrect suffix", Justification = "Zero-allocation by-ref event handler aligned with LiveMarkdown.Avalonia public API.")]
public delegate void ObservableStringBuilderChangedEventHandler(in ObservableStringBuilderChangedEventArgs e);

/// <summary>
/// Reactive string builder engineered for real-time AI/LLM token streaming into <see cref="MarkdownRenderer"/>,
/// API-aligned with <c>LiveMarkdown.Avalonia.ObservableStringBuilder</c>.
/// <para>
/// Not thread-safe: stream chunks from background tasks should be dispatched onto the UI thread
/// before calling <see cref="Append(string?)"/> or <see cref="Clear"/>.
/// </para>
/// </summary>
public sealed class ObservableStringBuilder : INotifyPropertyChanged
{
    private static readonly PropertyChangedEventArgs LengthChangedArgs = new(nameof(Length));
    private static readonly PropertyChangedEventArgs TextChangedArgs = new(nameof(Text));

    private readonly StringBuilder _builder;
    private List<string>? _appendChunks;
    private string? _cachedString;
    private int _batchDepth;
    private bool _batchDirty;
    private int _batchStartIndex;
    private int _batchEndIndex;
    private int _batchStartChunkIndex;
    private ObservableStringChangeKind _batchKind;

    /// <summary>Initializes an empty <see cref="ObservableStringBuilder"/>.</summary>
    public ObservableStringBuilder()
    {
        _builder = new StringBuilder();
        _appendChunks = [];
        _cachedString = string.Empty;
    }

    /// <summary>Initializes an <see cref="ObservableStringBuilder"/> with the requested initial capacity.</summary>
    public ObservableStringBuilder(int capacity)
    {
        _builder = new StringBuilder(capacity);
        _appendChunks = [];
        _cachedString = string.Empty;
    }

    /// <summary>Initializes an <see cref="ObservableStringBuilder"/> with initial text.</summary>
    public ObservableStringBuilder(string? initialText)
    {
        _builder = string.IsNullOrEmpty(initialText) ? new StringBuilder() : new StringBuilder(initialText);
        _appendChunks = string.IsNullOrEmpty(initialText) ? [] : [initialText];
        _cachedString = initialText ?? string.Empty;
    }

    /// <summary>Raised whenever content is appended, modified, or cleared.</summary>
    public event ObservableStringBuilderChangedEventHandler? Changed;

    /// <inheritdoc />
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Current UTF-16 character count.</summary>
    public int Length => _builder.Length;

    /// <summary>Monotonically increasing mutation version counter.</summary>
    public long Version { get; private set; }

    /// <summary>Current string content (cached until the next mutation).</summary>
    public string Text => ToString();

    /// <summary>Gets the UTF-16 character at <paramref name="index"/>.</summary>
    public char this[int index] => _builder[index];

    /// <summary>Appends <paramref name="value"/> to the end of the buffer and raises <see cref="Changed"/>.</summary>
    public ObservableStringBuilder Append(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return this;
        }

        var start = _builder.Length;
        _builder.Append(value);
        var chunkStart = RecordAppendedChunk(value);
        if (start == 0)
        {
            _cachedString = value;
            NotifyChanged(0, value.Length, ObservableStringChangeKind.Append, preserveCached: true, appendChunkStart: chunkStart);
        }
        else
        {
            NotifyChanged(start, value.Length, ObservableStringChangeKind.Append, appendChunkStart: chunkStart);
        }
        return this;
    }

    /// <summary>Appends a character span to the end of the buffer and raises <see cref="Changed"/>.</summary>
    public ObservableStringBuilder Append(ReadOnlySpan<char> value)
    {
        if (value.IsEmpty)
        {
            return this;
        }

        var start = _builder.Length;
        _builder.Append(value);
        var chunkStr = value.ToString();
        var chunkStart = RecordAppendedChunk(chunkStr);
        if (start == 0)
        {
            _cachedString = chunkStr;
            NotifyChanged(0, value.Length, ObservableStringChangeKind.Append, preserveCached: true, appendChunkStart: chunkStart);
        }
        else
        {
            NotifyChanged(start, value.Length, ObservableStringChangeKind.Append, appendChunkStart: chunkStart);
        }
        return this;
    }

    /// <summary>Appends a single character and raises <see cref="Changed"/>.</summary>
    public ObservableStringBuilder Append(char value)
    {
        var start = _builder.Length;
        _builder.Append(value);
        var chunkStart = RecordAppendedChunk(value.ToString());
        NotifyChanged(start, 1, ObservableStringChangeKind.Append, appendChunkStart: chunkStart);
        return this;
    }

    /// <summary>Appends a newline (<c>\n</c>) and raises <see cref="Changed"/>.</summary>
    public ObservableStringBuilder AppendLine()
    {
        var start = _builder.Length;
        _builder.Append('\n');
        var chunkStart = RecordAppendedChunk("\n");
        NotifyChanged(start, 1, ObservableStringChangeKind.Append, appendChunkStart: chunkStart);
        return this;
    }

    /// <summary>Appends <paramref name="value"/> followed by a newline (<c>\n</c>) and raises <see cref="Changed"/>.</summary>
    public ObservableStringBuilder AppendLine(string? value)
    {
        var start = _builder.Length;
        var chunkStart = _appendChunks?.Count ?? -1;
        if (!string.IsNullOrEmpty(value))
        {
            _builder.Append(value);
            _ = RecordAppendedChunk(value);
        }
        _builder.Append('\n');
        var nlIdx = RecordAppendedChunk("\n");
        if (chunkStart < 0) chunkStart = nlIdx;
        NotifyChanged(start, _builder.Length - start, ObservableStringChangeKind.Append, appendChunkStart: chunkStart);
        return this;
    }

    /// <summary>Inserts <paramref name="value"/> at <paramref name="index"/> and raises <see cref="Changed"/>.</summary>
    public ObservableStringBuilder Insert(int index, string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return this;
        }

        _builder.Insert(index, value);
        NotifyChanged(index, value.Length, ObservableStringChangeKind.Insert);
        return this;
    }

    /// <summary>Inserts a character span at <paramref name="index"/> and raises <see cref="Changed"/>.</summary>
    public ObservableStringBuilder Insert(int index, ReadOnlySpan<char> value)
    {
        if (value.IsEmpty)
        {
            return this;
        }

        _builder.Insert(index, value);
        NotifyChanged(index, value.Length, ObservableStringChangeKind.Insert);
        return this;
    }

    /// <summary>Removes <paramref name="length"/> characters starting at <paramref name="startIndex"/>.</summary>
    public ObservableStringBuilder Remove(int startIndex, int length)
    {
        if (length == 0)
        {
            return this;
        }

        _builder.Remove(startIndex, length);
        NotifyChanged(startIndex, length, ObservableStringChangeKind.Remove);
        return this;
    }

    /// <summary>Replaces a specific range <c>[startIndex, startIndex + length)</c> with <paramref name="replacement"/>.</summary>
    public ObservableStringBuilder ReplaceRange(int startIndex, int length, ReadOnlySpan<char> replacement)
    {
        if (length == 0 && replacement.IsEmpty)
        {
            return this;
        }
        if (length > 0)
        {
            _builder.Remove(startIndex, length);
        }
        if (!replacement.IsEmpty)
        {
            _builder.Insert(startIndex, replacement);
        }
        NotifyChanged(startIndex, replacement.Length, ObservableStringChangeKind.Replace);
        return this;
    }

    /// <summary>Replaces all occurrences of <paramref name="oldValue"/> with <paramref name="newValue"/>.</summary>
    public ObservableStringBuilder Replace(string oldValue, string? newValue)
    {
        ArgumentException.ThrowIfNullOrEmpty(oldValue);
        var before = ToString();
        var firstIdx = before.IndexOf(oldValue, StringComparison.Ordinal);
        if (firstIdx < 0)
        {
            return this;
        }

        _builder.Replace(oldValue, newValue ?? string.Empty);
        NotifyChanged(firstIdx, Math.Max(0, _builder.Length - firstIdx), ObservableStringChangeKind.Replace);
        return this;
    }

    /// <summary>
    /// Replaces the buffer with <paramref name="value"/> in a single notification, automatically taking the
    /// O(1) incremental <see cref="ObservableStringChangeKind.Append"/> fast path when <paramref name="value"/>
    /// extends the existing content by a non-empty suffix.
    /// </summary>
    public ObservableStringBuilder SetText(string? value)
    {
        var next = value ?? string.Empty;
        var prevLen = _builder.Length;

        if (next.Length == prevLen)
        {
            if (prevLen == 0 || (_cachedString is not null
                    ? string.Equals(_cachedString, next, StringComparison.Ordinal)
                    : MatchesBuilderPrefix(next.AsSpan())))
            {
                _cachedString ??= next;
                return this;
            }
        }
        else if (prevLen > 0 && next.Length > prevLen && MatchesBuilderPrefix(next.AsSpan(0, prevLen)))
        {
            var appendLen = next.Length - prevLen;
            var suffix = next.Substring(prevLen, appendLen);
            _builder.Append(suffix);
            var chunkStart = RecordAppendedChunk(suffix);
            _cachedString = next;
            NotifyChanged(prevLen, appendLen, ObservableStringChangeKind.Append, preserveCached: true, appendChunkStart: chunkStart);
            return this;
        }

        if (next.Length == 0)
        {
            return Clear();
        }

        _builder.Clear();
        _builder.Append(next);
        _appendChunks = [next];
        _cachedString = next;
        NotifyChanged(0, next.Length, ObservableStringChangeKind.Replace, preserveCached: true);
        return this;
    }

    /// <summary>Clears all characters from the buffer and raises <see cref="Changed"/>.</summary>
    public ObservableStringBuilder Clear()
    {
        if (_builder.Length == 0)
        {
            return this;
        }

        var oldLength = _builder.Length;
        _builder.Clear();
        _appendChunks = [];
        _cachedString = string.Empty;
        NotifyChanged(0, oldLength, ObservableStringChangeKind.Clear, preserveCached: true);
        return this;
    }

    /// <summary>
    /// Suspends intermediate <see cref="Changed"/> notifications until the returned scope is disposed,
    /// coalescing multiple streaming chunks into a single notification.
    /// </summary>
    public BatchScope BeginBatch()
    {
        if (_batchDepth == 0)
        {
            _batchDirty = false;
            _batchStartIndex = int.MaxValue;
            _batchEndIndex = 0;
            _batchStartChunkIndex = _appendChunks?.Count ?? -1;
            _batchKind = ObservableStringChangeKind.Append;
        }
        _batchDepth++;
        return new BatchScope(this);
    }

    /// <inheritdoc />
    public override string ToString()
    {
        _cachedString ??= _builder.ToString();
        return _cachedString;
    }

    internal bool MatchesBuilderPrefix(ReadOnlySpan<char> prefix)
    {
        if (prefix.Length > _builder.Length)
        {
            return false;
        }
        if (_cachedString is not null)
        {
            return _cachedString.AsSpan(0, prefix.Length).SequenceEqual(prefix);
        }

        var offset = 0;
        foreach (var chunk in _builder.GetChunks())
        {
            var span = chunk.Span;
            var remaining = prefix.Length - offset;
            if (remaining <= 0)
            {
                break;
            }
            var compareLen = Math.Min(span.Length, remaining);
            if (!span[..compareLen].SequenceEqual(prefix.Slice(offset, compareLen)))
            {
                return false;
            }
            offset += compareLen;
        }
        return offset == prefix.Length;
    }

    private int RecordAppendedChunk(string chunk)
    {
        if (_appendChunks is null)
        {
            return -1;
        }
        var idx = _appendChunks.Count;
        _appendChunks.Add(chunk);
        return idx;
    }

    private void NotifyChanged(
        int startIndex,
        int length,
        ObservableStringChangeKind kind,
        bool preserveCached = false,
        int appendChunkStart = -1)
    {
        if (!preserveCached)
        {
            _cachedString = null;
        }

        if (kind is not ObservableStringChangeKind.Append and not ObservableStringChangeKind.Clear)
        {
            if (kind != ObservableStringChangeKind.Replace || !preserveCached)
            {
                _appendChunks = null;
            }
        }

        Version++;

        if (_batchDepth > 0)
        {
            if (!_batchDirty)
            {
                _batchDirty = true;
                _batchStartIndex = startIndex;
                _batchEndIndex = startIndex + length;
                _batchStartChunkIndex = appendChunkStart;
                _batchKind = kind;
            }
            else
            {
                _batchStartIndex = Math.Min(_batchStartIndex, startIndex);
                _batchEndIndex = Math.Max(_batchEndIndex, startIndex + length);
                if (kind == ObservableStringChangeKind.Clear && _builder.Length == 0)
                {
                    _batchStartIndex = 0;
                    _batchStartChunkIndex = 0;
                    _batchKind = ObservableStringChangeKind.Clear;
                }
                else if (_batchKind != ObservableStringChangeKind.Append || kind != ObservableStringChangeKind.Append)
                {
                    _batchKind = ObservableStringChangeKind.Replace;
                    _batchStartChunkIndex = -1;
                }
            }
            return;
        }

        RaiseNotifications(startIndex, length, kind, appendChunkStart);
    }

    private void EndBatch()
    {
        if (_batchDepth <= 0)
        {
            return;
        }

        _batchDepth--;
        if (_batchDepth == 0 && _batchDirty)
        {
            _batchDirty = false;
            var currentLen = _builder.Length;
            var start = _batchStartIndex == int.MaxValue ? 0 : Math.Clamp(_batchStartIndex, 0, currentLen);
            int length;
            if (_batchKind is ObservableStringChangeKind.Clear or ObservableStringChangeKind.Remove)
            {
                length = Math.Max(0, _batchEndIndex - start);
            }
            else
            {
                length = Math.Clamp(_batchEndIndex - start, 0, Math.Max(0, currentLen - start));
            }
            RaiseNotifications(start, length, _batchKind, _batchKind == ObservableStringChangeKind.Append ? _batchStartChunkIndex : -1);
        }
    }

    private void RaiseNotifications(int startIndex, int length, ObservableStringChangeKind kind, int appendChunkStart)
    {
        if (Changed is not null)
        {
            ObservableStringBuilderChangedEventArgs args;
            if (kind == ObservableStringChangeKind.Append
                && _appendChunks is not null
                && appendChunkStart >= 0
                && appendChunkStart <= _appendChunks.Count)
            {
                args = new ObservableStringBuilderChangedEventArgs(
                    _appendChunks,
                    appendChunkStart,
                    _appendChunks.Count,
                    _builder.Length,
                    startIndex,
                    length,
                    kind,
                    _cachedString);
            }
            else
            {
                args = new ObservableStringBuilderChangedEventArgs(ToString(), startIndex, length, kind);
            }
            Changed.Invoke(in args);
        }

        if (PropertyChanged is not null)
        {
            PropertyChanged.Invoke(this, LengthChangedArgs);
            PropertyChanged.Invoke(this, TextChangedArgs);
        }
    }

    /// <summary>RAII scope returned by <see cref="BeginBatch"/>.</summary>
    public struct BatchScope : IDisposable
    {
        private ObservableStringBuilder? _owner;

        internal BatchScope(ObservableStringBuilder owner) => _owner = owner;

        /// <summary>Completes the batch and emits a coalesced change notification if mutations occurred.</summary>
        public void Dispose()
        {
            var owner = _owner;
            if (owner is not null)
            {
                _owner = null;
                owner.EndBatch();
            }
        }
    }
}
