using System;
using System.Collections.Generic;

namespace WowUI.Compiler.Core;

/// <summary>
/// Exact 0-based UTF-16 character span and 1-based line/column range within a <c>.wowui</c> source file.
/// </summary>
public readonly struct WowSourceSpan : IEquatable<WowSourceSpan>
{
    public static readonly WowSourceSpan Empty = new WowSourceSpan(0, 0, 1, 1, 1, 1);

    public int StartOffset { get; }
    public int Length { get; }
    public int StartLine { get; }
    public int StartColumn { get; }
    public int EndLine { get; }
    public int EndColumn { get; }

    public int EndOffset => StartOffset + Length;
    public bool IsEmpty => Length == 0;

    public WowSourceSpan(int startOffset, int length, int startLine, int startColumn, int endLine, int endColumn)
    {
        StartOffset = startOffset < 0 ? 0 : startOffset;
        Length = length < 0 ? 0 : length;
        StartLine = startLine < 1 ? 1 : startLine;
        StartColumn = startColumn < 1 ? 1 : startColumn;
        EndLine = endLine < StartLine ? StartLine : endLine;
        EndColumn = endLine == StartLine && endColumn < StartColumn
            ? StartColumn
            : (endColumn < 1 ? 1 : endColumn);
    }

    public bool Equals(WowSourceSpan other)
        => StartOffset == other.StartOffset &&
           Length == other.Length &&
           StartLine == other.StartLine &&
           StartColumn == other.StartColumn &&
           EndLine == other.EndLine &&
           EndColumn == other.EndColumn;

    public override bool Equals(object? obj) => obj is WowSourceSpan other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            var hash = StartOffset;
            hash = (hash * 397) ^ Length;
            hash = (hash * 397) ^ StartLine;
            hash = (hash * 397) ^ StartColumn;
            hash = (hash * 397) ^ EndLine;
            hash = (hash * 397) ^ EndColumn;
            return hash;
        }
    }

    public static bool operator ==(WowSourceSpan left, WowSourceSpan right) => left.Equals(right);
    public static bool operator !=(WowSourceSpan left, WowSourceSpan right) => !left.Equals(right);

    public override string ToString()
        => $"({StartLine},{StartColumn})-({EndLine},{EndColumn}) [{StartOffset}..{EndOffset}]";
}

/// <summary>
/// Line-start offset index over the unmodified original source text so UTF-16 offsets and 1-based line/column
/// positions match Roslyn <c>SourceText</c> and LSP coordinates accurately on both LF and CRLF files.
/// </summary>
internal sealed class SourceLineMap
{
    private readonly int _sourceLength;
    private readonly int[] _lineStarts;

    public SourceLineMap(string source)
    {
        _sourceLength = source.Length;
        var starts = new List<int>(32) { 0 };
        for (var i = 0; i < source.Length; i++)
        {
            var c = source[i];
            if (c == '\r')
            {
                if (i + 1 < source.Length && source[i + 1] == '\n')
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
        _lineStarts = starts.ToArray();
    }

    public int SourceLength => _sourceLength;

    public void GetLineAndColumn(int offset, out int line, out int column)
    {
        var clamped = ClampOffset(offset);
        var idx = Array.BinarySearch(_lineStarts, clamped);
        if (idx < 0)
        {
            idx = ~idx - 1;
            if (idx < 0) idx = 0;
        }

        line = idx + 1;
        column = (clamped - _lineStarts[idx]) + 1;
    }

    public WowSourceSpan GetSpan(int startOffset, int length)
    {
        var clampedStart = ClampOffset(startOffset);
        var clampedLength = length < 0 ? 0 : Math.Min(length, _sourceLength - clampedStart);
        var endOffset = clampedStart + clampedLength;

        GetLineAndColumn(clampedStart, out var startLine, out var startCol);
        GetLineAndColumn(endOffset, out var endLine, out var endCol);
        return new WowSourceSpan(clampedStart, clampedLength, startLine, startCol, endLine, endCol);
    }

    public WowSourceSpan GetTrimmedSpan(string source, int startOffset, int length)
    {
        var clampedStart = ClampOffset(startOffset);
        var clampedEnd = ClampOffset(clampedStart + Math.Max(0, length));
        while (clampedStart < clampedEnd && char.IsWhiteSpace(source[clampedStart])) clampedStart++;
        while (clampedEnd > clampedStart && char.IsWhiteSpace(source[clampedEnd - 1])) clampedEnd--;
        return GetSpan(clampedStart, clampedEnd - clampedStart);
    }

    public WowSourceSpan GetUnwrappedBraceExpressionSpan(string source, int startOffset, int length)
    {
        var clampedStart = ClampOffset(startOffset);
        var clampedEnd = ClampOffset(clampedStart + Math.Max(0, length));
        while (clampedStart < clampedEnd && char.IsWhiteSpace(source[clampedStart])) clampedStart++;
        while (clampedEnd > clampedStart && char.IsWhiteSpace(source[clampedEnd - 1])) clampedEnd--;

        if (clampedEnd - clampedStart >= 2 && source[clampedStart] == '{' && source[clampedEnd - 1] == '}')
        {
            clampedStart++;
            clampedEnd--;
            while (clampedStart < clampedEnd && char.IsWhiteSpace(source[clampedStart])) clampedStart++;
            while (clampedEnd > clampedStart && char.IsWhiteSpace(source[clampedEnd - 1])) clampedEnd--;
        }

        return GetSpan(clampedStart, clampedEnd - clampedStart);
    }

    private int ClampOffset(int offset)
    {
        if (offset < 0) return 0;
        if (offset > _sourceLength) return _sourceLength;
        return offset;
    }
}
