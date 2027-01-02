using System.Buffers;
using System.Globalization;

namespace WowUI.Layout;

/// <summary>CSS <c>display</c> layout container algorithm.</summary>
public enum LayoutDisplayMode : byte
{
    /// <summary>CSS Flexible Box Layout Level 1 (default).</summary>
    Flex = 0,

    /// <summary>CSS Grid Layout Level 1 subset.</summary>
    Grid = 1,

    /// <summary>CSS <c>display: none</c>: removes the element and its entire subtree from layout, hit-testing, and painting.</summary>
    None = 2
}

/// <summary>CSS <c>grid-auto-flow</c> placement direction and packing mode for auto-placed grid items.</summary>
public enum GridAutoFlow : byte
{
    /// <summary>Places auto-placed items row by row, adding implicit rows as needed (default).</summary>
    Row = 0,

    /// <summary>Places auto-placed items column by column, adding implicit columns as needed.</summary>
    Column = 1,

    /// <summary>Row-major dense packing that back-fills earlier empty grid cells.</summary>
    RowDense = 2,

    /// <summary>Column-major dense packing that back-fills earlier empty grid cells.</summary>
    ColumnDense = 3
}

/// <summary>Auto-repeat expansion mode for CSS Grid <c>repeat(auto-fill | auto-fit, ...)</c>.</summary>
public enum GridAutoRepeatMode : byte
{
    None = 0,
    AutoFill = 1,
    AutoFit = 2
}

/// <summary>Immutable parsed CSS <c>grid-template-areas</c> named area map.</summary>
public sealed class GridTemplateAreas : IEquatable<GridTemplateAreas>
{
    private readonly Dictionary<string, GridPlacement> _areas;

    private GridTemplateAreas(int rowCount, int columnCount, Dictionary<string, GridPlacement> areas)
    {
        RowCount = rowCount;
        ColumnCount = columnCount;
        _areas = areas;
    }

    public int RowCount { get; }
    public int ColumnCount { get; }

    public bool TryGetArea(string? name, out GridPlacement placement)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            placement = default;
            return false;
        }
        return _areas.TryGetValue(name.Trim(), out placement);
    }

    public static GridTemplateAreas Parse(string cssAreas)
    {
        if (!TryParse(cssAreas, out var parsed) || parsed is null)
            throw new FormatException($"Invalid CSS grid-template-areas: '{cssAreas}'.");
        return parsed;
    }

    /// <summary>Parses quoted row strings like <c>"header header" "nav main"</c> into rectangular named grid areas.</summary>
    public static bool TryParse(string? raw, out GridTemplateAreas? result)
    {
        result = null;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        var s = raw.Trim();
        if (s.Equals("none", StringComparison.OrdinalIgnoreCase)) return true;

        var rows = new List<string[]>(4);
        var i = 0;
        var colCount = -1;
        while (i < s.Length)
        {
            while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
            if (i >= s.Length) break;
            if (s[i] is not ('"' or '\'')) return false;
            var quote = s[i++];
            var start = i;
            while (i < s.Length && s[i] != quote) i++;
            if (i >= s.Length) return false;
            var rowText = s[start..i].Trim();
            i++;
            var cells = rowText.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (cells.Length == 0) return false;
            if (colCount < 0) colCount = cells.Length;
            else if (cells.Length != colCount) return false;
            rows.Add(cells);
        }

        if (rows.Count == 0 || colCount <= 0) return false;

        var bounds = new Dictionary<string, (int MinR, int MaxR, int MinC, int MaxC, int Count)>(StringComparer.Ordinal);
        for (var r = 0; r < rows.Count; r++)
        {
            var cells = rows[r];
            for (var c = 0; c < cells.Length; c++)
            {
                var cell = cells[c];
                if (IsDotCell(cell)) continue;
                if (bounds.TryGetValue(cell, out var b))
                {
                    bounds[cell] = (Math.Min(b.MinR, r), Math.Max(b.MaxR, r), Math.Min(b.MinC, c), Math.Max(b.MaxC, c), b.Count + 1);
                }
                else
                {
                    bounds[cell] = (r, r, c, c, 1);
                }
            }
        }

        var map = new Dictionary<string, GridPlacement>(bounds.Count, StringComparer.Ordinal);
        foreach (var kv in bounds)
        {
            var b = kv.Value;
            var expectedCells = (b.MaxR - b.MinR + 1) * (b.MaxC - b.MinC + 1);
            if (b.Count != expectedCells) return false;
            map[kv.Key] = GridPlacement.Area(b.MinR + 1, b.MinC + 1, b.MaxR - b.MinR + 1, b.MaxC - b.MinC + 1);
        }

        result = new GridTemplateAreas(rows.Count, colCount, map);
        return true;
    }

    private static bool IsDotCell(string token)
    {
        for (var i = 0; i < token.Length; i++)
        {
            if (token[i] != '.') return false;
        }
        return token.Length > 0;
    }

    /// <inheritdoc />
    public bool Equals(GridTemplateAreas? other)
    {
        if (ReferenceEquals(this, other)) return true;
        if (other is null
            || RowCount != other.RowCount
            || ColumnCount != other.ColumnCount
            || _areas.Count != other._areas.Count)
        {
            return false;
        }

        foreach (var kv in _areas)
        {
            if (!other._areas.TryGetValue(kv.Key, out var otherPlacement) || kv.Value != otherPlacement)
            {
                return false;
            }
        }

        return true;
    }

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is GridTemplateAreas other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        var areaHash = 0;
        foreach (var kv in _areas)
        {
            areaHash ^= HashCode.Combine(StringComparer.Ordinal.GetHashCode(kv.Key), kv.Value);
        }
        return HashCode.Combine(RowCount, ColumnCount, _areas.Count, areaHash);
    }

    public static bool operator ==(GridTemplateAreas? left, GridTemplateAreas? right) => Equals(left, right);
    public static bool operator !=(GridTemplateAreas? left, GridTemplateAreas? right) => !Equals(left, right);
}

/// <summary>Unit discriminant for CSS Grid track sizing functions.</summary>
public enum GridTrackSizeKind : byte
{
    /// <summary>Intrinsic content-based track sizing (<c>auto</c>).</summary>
    Auto = 0,

    /// <summary>Fixed track length in logical pixels (<c>px</c>).</summary>
    Px = 1,

    /// <summary>Percentage of the grid container's inner axis size (<c>%</c>).</summary>
    Percent = 2,

    /// <summary>Flexible fraction of remaining free space (<c>fr</c>).</summary>
    Fr = 3,

    /// <summary>Bounded track sizing range (<c>minmax(min, max)</c>).</summary>
    MinMax = 4
}

/// <summary>Zero-boxing CSS Grid track breadth value used as <c>minmax()</c> min/max bounds.</summary>
public readonly record struct GridTrackBreadth(GridTrackSizeKind Kind, float Value)
{
    /// <summary>Represents CSS <c>auto</c>.</summary>
    public static GridTrackBreadth Auto => new(GridTrackSizeKind.Auto, 0f);

    /// <summary>Creates a fixed pixel breadth.</summary>
    public static GridTrackBreadth Px(float pixels) => new(GridTrackSizeKind.Px, SanitizeNonNegative(pixels));

    /// <summary>Creates a percentage breadth where <paramref name="percent"/> = <c>50f</c> means <c>50%</c>.</summary>
    public static GridTrackBreadth Percent(float percent) => new(GridTrackSizeKind.Percent, SanitizeNonNegative(percent));

    /// <summary>Creates a flexible fraction breadth (<c>fr</c>).</summary>
    public static GridTrackBreadth Fr(float weight) => new(GridTrackSizeKind.Fr, SanitizeNonNegative(weight));

    private static float SanitizeNonNegative(float v) => float.IsFinite(v) && v > 0f ? v : 0f;

    /// <summary>True when this breadth is <c>auto</c>.</summary>
    public bool IsAuto => Kind == GridTrackSizeKind.Auto;

    /// <summary>True when this breadth is a fixed pixel value.</summary>
    public bool IsPx => Kind == GridTrackSizeKind.Px;

    /// <summary>True when this breadth is a percentage value.</summary>
    public bool IsPercent => Kind == GridTrackSizeKind.Percent;

    /// <summary>True when this breadth is a flexible <c>fr</c> factor.</summary>
    public bool IsFr => Kind == GridTrackSizeKind.Fr;
}

/// <summary>
/// Zero-boxing CSS Grid track sizing function supporting <c>auto</c>, <c>px</c>, <c>%</c>, <c>fr</c>,
/// and <c>minmax(min, max)</c>. Default value (<c>default</c>) equals <see cref="Auto"/>.
/// </summary>
public readonly record struct GridTrackSize(
    GridTrackSizeKind Kind,
    float Value,
    GridTrackBreadth MinBound = default,
    GridTrackBreadth MaxBound = default)
{
    /// <summary>Represents CSS <c>auto</c> track sizing.</summary>
    public static GridTrackSize Auto => new(GridTrackSizeKind.Auto, 0f);

    /// <summary>Creates a fixed pixel track size (e.g. <c>120px</c>).</summary>
    public static GridTrackSize Px(float pixels) => new(GridTrackSizeKind.Px, SanitizeNonNegative(pixels));

    /// <summary>Creates a percentage track size where <paramref name="percent"/> = <c>25f</c> means <c>25%</c>.</summary>
    public static GridTrackSize Percent(float percent) => new(GridTrackSizeKind.Percent, SanitizeNonNegative(percent));

    /// <summary>Creates a flexible track size (e.g. <c>1fr</c>, <c>2.5fr</c>).</summary>
    public static GridTrackSize Fr(float weight) => new(GridTrackSizeKind.Fr, SanitizeNonNegative(weight));

    private static float SanitizeNonNegative(float v) => float.IsFinite(v) && v > 0f ? v : 0f;

    /// <summary>Creates a <c>minmax(min, max)</c> track sizing function.</summary>
    public static GridTrackSize MinMax(GridTrackBreadth min, GridTrackBreadth max)
    {
        // Per W3C CSS Grid L1 §7.2.1, a flex (fr) value is invalid as a minmax() minimum; fall back to auto.
        var safeMin = min.Kind is GridTrackSizeKind.Fr or GridTrackSizeKind.MinMax
            ? GridTrackBreadth.Auto
            : min;
        var safeMax = max.Kind == GridTrackSizeKind.MinMax
            ? GridTrackBreadth.Auto
            : max;
        return new(GridTrackSizeKind.MinMax, 0f, safeMin, safeMax);
    }

    /// <summary>Creates a <c>minmax(min, max)</c> track sizing function from two simple track sizes.</summary>
    public static GridTrackSize MinMax(GridTrackSize min, GridTrackSize max)
        => MinMax(
            new GridTrackBreadth(min.Kind == GridTrackSizeKind.MinMax ? GridTrackSizeKind.Auto : min.Kind, min.Value),
            new GridTrackBreadth(max.Kind == GridTrackSizeKind.MinMax ? GridTrackSizeKind.Auto : max.Kind, max.Value));

    /// <summary>True when this track is <c>auto</c>.</summary>
    public bool IsAuto => Kind == GridTrackSizeKind.Auto;

    /// <summary>True when this track is a fixed pixel size.</summary>
    public bool IsPx => Kind == GridTrackSizeKind.Px;

    /// <summary>True when this track is a percentage size.</summary>
    public bool IsPercent => Kind == GridTrackSizeKind.Percent;

    /// <summary>True when this track has a flexible <c>fr</c> maximum (either direct <c>fr</c> or <c>minmax(min, Xfr)</c>).</summary>
    public bool IsFr => Kind == GridTrackSizeKind.Fr || (Kind == GridTrackSizeKind.MinMax && MaxBound.IsFr);

    /// <summary>Flexible <c>fr</c> weight of this track (<c>0</c> if non-flexible).</summary>
    public float FlexFactor => Kind == GridTrackSizeKind.Fr
        ? Value
        : (Kind == GridTrackSizeKind.MinMax && MaxBound.IsFr ? MaxBound.Value : 0f);
}

/// <summary>
/// Immutable CSS Grid template track list supporting <c>px</c>, <c>%</c>, <c>fr</c>, <c>auto</c>,
/// <c>minmax(min, max)</c>, and <c>repeat(count, tracks...)</c> expansion with a zero-reflection AOT-safe CSS parser.
/// </summary>
public readonly struct GridTemplateTracks : IEquatable<GridTemplateTracks>
{
    private const int MaxRepeatExpansion = 4096;

    private readonly GridTrackSize[]? _tracks;
    private readonly int _autoRepeatInsertIndex;
    private readonly GridTrackSize[]? _autoRepeatPattern;

    private GridTemplateTracks(
        GridTrackSize[]? tracks,
        GridAutoRepeatMode autoRepeatMode = GridAutoRepeatMode.None,
        int autoRepeatInsertIndex = 0,
        GridTrackSize[]? autoRepeatPattern = null)
    {
        _tracks = tracks;
        AutoRepeatMode = autoRepeatMode;
        _autoRepeatInsertIndex = autoRepeatInsertIndex;
        _autoRepeatPattern = autoRepeatPattern;
    }

    /// <summary>True when this track list uses <c>repeat(auto-fill, ...)</c> or <c>repeat(auto-fit, ...)</c>.</summary>
    public bool HasAutoRepeat => AutoRepeatMode != GridAutoRepeatMode.None && _autoRepeatPattern is { Length: > 0 };

    /// <summary>Auto-repeat mode (<c>None</c>, <c>AutoFill</c>, or <c>AutoFit</c>).</summary>
    public GridAutoRepeatMode AutoRepeatMode { get; }

    /// <summary>
    /// Expands <c>repeat(auto-fill | auto-fit, ...)</c> against <paramref name="containerContentSize"/> and
    /// <paramref name="gap"/> per W3C CSS Grid L1 §7.2.3.2. Returns <c>this</c> unchanged when no auto-repeat is present.
    /// </summary>
    public GridTemplateTracks ResolveForContainer(float containerContentSize, float gap, out int autoRepeatStart, out int autoRepeatEnd)
    {
        autoRepeatStart = 0;
        autoRepeatEnd = 0;
        if (!HasAutoRepeat) return this;

        var fixedTracks = _tracks ?? [];
        var pattern = _autoRepeatPattern!;
        var patternLen = pattern.Length;

        var fixedUsed = 0f;
        for (var i = 0; i < fixedTracks.Length; i++)
        {
            fixedUsed += EstimateTrackMinPx(fixedTracks[i], containerContentSize);
        }

        var patternUnitSize = 0f;
        for (var i = 0; i < patternLen; i++)
        {
            patternUnitSize += MathF.Max(1f, EstimateTrackMinPx(pattern[i], containerContentSize));
        }
        var patternStride = patternUnitSize + (gap * patternLen);

        var repeats = 1;
        if (float.IsFinite(containerContentSize) && containerContentSize > 0f && patternStride > 0.001f)
        {
            var availForRepeat = containerContentSize - fixedUsed - (gap * Math.Max(0, fixedTracks.Length));
            var fit = (int)MathF.Floor((availForRepeat + gap) / patternStride);
            repeats = Math.Clamp(fit, 1, MaxRepeatExpansion / Math.Max(1, patternLen));
        }

        var total = fixedTracks.Length + (repeats * patternLen);
        var expanded = new GridTrackSize[total];
        var insertAt = Math.Clamp(_autoRepeatInsertIndex, 0, fixedTracks.Length);
        if (insertAt > 0) Array.Copy(fixedTracks, 0, expanded, 0, insertAt);
        autoRepeatStart = insertAt;
        var dst = insertAt;
        for (var r = 0; r < repeats; r++)
        {
            for (var p = 0; p < patternLen; p++)
            {
                expanded[dst++] = pattern[p];
            }
        }
        autoRepeatEnd = dst;
        if (insertAt < fixedTracks.Length) Array.Copy(fixedTracks, insertAt, expanded, dst, fixedTracks.Length - insertAt);

        return new GridTemplateTracks(expanded);
    }

    private static float EstimateTrackMinPx(GridTrackSize t, float containerSize) => t.Kind switch
    {
        GridTrackSizeKind.Px => t.Value,
        GridTrackSizeKind.Percent => float.IsFinite(containerSize) ? containerSize * t.Value * 0.01f : 0f,
        GridTrackSizeKind.MinMax => t.MinBound.Kind switch
        {
            GridTrackSizeKind.Px => t.MinBound.Value,
            GridTrackSizeKind.Percent => float.IsFinite(containerSize) ? containerSize * t.MinBound.Value * 0.01f : 0f,
            _ => t.MaxBound.Kind == GridTrackSizeKind.Px ? t.MaxBound.Value : 0f
        },
        _ => 0f
    };

    /// <summary>Empty track list (<c>grid-template-*: none</c>).</summary>
    public static GridTemplateTracks Empty => default;

    /// <summary>Number of expanded explicit tracks in this template.</summary>
    public int Count => _tracks?.Length ?? 0;

    /// <summary>True when no explicit tracks are defined.</summary>
    public bool IsEmpty => Count == 0;

    /// <summary>Returns a zero-allocation read-only span over the expanded tracks.</summary>
    public ReadOnlySpan<GridTrackSize> AsSpan() => _tracks is null ? ReadOnlySpan<GridTrackSize>.Empty : _tracks.AsSpan();

    /// <summary>Returns the track size at 0-based <paramref name="index"/>.</summary>
    public GridTrackSize this[int index] => _tracks![index];

    /// <summary>Creates a template track list from an explicit sequence of track sizes.</summary>
    public static GridTemplateTracks From(params ReadOnlySpan<GridTrackSize> tracks)
    {
        if (tracks.IsEmpty) return Empty;
        var copy = new GridTrackSize[tracks.Length];
        tracks.CopyTo(copy);
        return new GridTemplateTracks(copy);
    }

    /// <summary>Creates a template by repeating a single <paramref name="track"/> <paramref name="count"/> times (<c>repeat(count, track)</c>).</summary>
    public static GridTemplateTracks Repeat(int count, GridTrackSize track)
    {
        if (count is < 1 or > MaxRepeatExpansion)
        {
            throw new ArgumentOutOfRangeException(nameof(count), $"Repeat count must be in [1, {MaxRepeatExpansion}].");
        }

        var expanded = new GridTrackSize[count];
        expanded.AsSpan().Fill(track);
        return new GridTemplateTracks(expanded);
    }

    /// <summary>Creates a template by repeating a multi-track <paramref name="pattern"/> <paramref name="count"/> times.</summary>
    public static GridTemplateTracks Repeat(int count, params ReadOnlySpan<GridTrackSize> pattern)
    {
        if (pattern.IsEmpty)
        {
            throw new ArgumentException("Repeat track pattern must not be empty.", nameof(pattern));
        }

        if (count < 1 || (long)count * pattern.Length > MaxRepeatExpansion)
        {
            throw new ArgumentOutOfRangeException(nameof(count), $"Expanded repeat track count must be in [1, {MaxRepeatExpansion}].");
        }

        var expanded = new GridTrackSize[count * pattern.Length];
        for (var r = 0; r < count; r++)
        {
            pattern.CopyTo(expanded.AsSpan(r * pattern.Length, pattern.Length));
        }
        return new GridTemplateTracks(expanded);
    }

    /// <summary>
    /// Parses a CSS Grid track list string (e.g. <c>"120px 1fr repeat(2, 2fr) minmax(80px, 1fr) auto"</c>)
    /// or throws <see cref="FormatException"/> on invalid syntax.
    /// </summary>
    public static GridTemplateTracks Parse(string cssTrackList)
    {
        ArgumentNullException.ThrowIfNull(cssTrackList);
        if (!TryParseTrackList(cssTrackList.AsSpan(), out var result))
        {
            throw new FormatException($"Invalid CSS Grid track list: '{cssTrackList}'.");
        }
        return result;
    }

    /// <summary>
    /// Attempts to parse a CSS Grid track list string supporting <c>px</c>, <c>%</c>, <c>fr</c>, <c>auto</c>,
    /// <c>minmax(min, max)</c>, <c>repeat(count, tracks...)</c>, and <c>none</c>.
    /// </summary>
    public static bool TryParseTrackList(ReadOnlySpan<char> input, out GridTemplateTracks result)
    {
        result = Empty;
        var trimmed = input.Trim();
        if (trimmed.IsEmpty)
        {
            return false;
        }

        if (trimmed.Equals("none", StringComparison.OrdinalIgnoreCase))
        {
            result = Empty;
            return true;
        }

        var rented = ArrayPool<GridTrackSize>.Shared.Rent(16);
        var count = 0;
        var autoMode = GridAutoRepeatMode.None;
        var autoInsertIdx = 0;
        GridTrackSize[]? autoPattern = null;
        try
        {
            var pos = 0;
            while (pos < trimmed.Length)
            {
                SkipWhitespace(trimmed, ref pos);
                if (pos >= trimmed.Length) break;

                if (!ReadTopLevelToken(trimmed, ref pos, out var token))
                {
                    return false;
                }

                if (StartsWithFunction(token, "repeat"))
                {
                    if (!TryParseRepeat(token, ref rented, ref count, ref autoMode, ref autoInsertIdx, ref autoPattern))
                    {
                        return false;
                    }
                }
                else
                {
                    if (!TryParseSingleTrack(token, out var track))
                    {
                        return false;
                    }
                    AppendTrack(ref rented, ref count, track);
                    if (count > MaxRepeatExpansion)
                    {
                        return false;
                    }
                }
            }

            if (count == 0 && autoMode == GridAutoRepeatMode.None)
            {
                return false;
            }

            var finalTracks = count > 0 ? new GridTrackSize[count] : null;
            if (finalTracks is not null)
            {
                rented.AsSpan(0, count).CopyTo(finalTracks);
            }
            result = new GridTemplateTracks(finalTracks, autoMode, autoInsertIdx, autoPattern);
            return true;
        }
        finally
        {
            ArrayPool<GridTrackSize>.Shared.Return(rented, clearArray: false);
        }
    }

    /// <summary>Attempts to parse a single CSS Grid track size token (e.g. <c>"120px"</c>, <c>"1.5fr"</c>, <c>"auto"</c>, <c>"minmax(60px, 1fr)"</c>).</summary>
    public static bool TryParseSingleTrack(ReadOnlySpan<char> token, out GridTrackSize track)
    {
        track = default;
        var span = token.Trim();
        if (span.IsEmpty) return false;

        if (StartsWithFunction(span, "minmax"))
        {
            return TryParseMinMax(span, out track);
        }

        if (!TryParseBreadth(span, allowFr: true, out var breadth))
        {
            return false;
        }

        track = new GridTrackSize(breadth.Kind, breadth.Value);
        return true;
    }

    /// <inheritdoc />
    public bool Equals(GridTemplateTracks other)
    {
        if (AutoRepeatMode != other.AutoRepeatMode || _autoRepeatInsertIndex != other._autoRepeatInsertIndex) return false;
        if ((_autoRepeatPattern?.Length ?? 0) != (other._autoRepeatPattern?.Length ?? 0)) return false;
        if (_autoRepeatPattern is not null && other._autoRepeatPattern is not null)
        {
            for (var i = 0; i < _autoRepeatPattern.Length; i++)
            {
                if (_autoRepeatPattern[i] != other._autoRepeatPattern[i]) return false;
            }
        }
        if (ReferenceEquals(_tracks, other._tracks)) return true;
        if (Count != other.Count) return false;
        var a = AsSpan();
        var b = other.AsSpan();
        for (var i = 0; i < a.Length; i++)
        {
            if (a[i] != b[i]) return false;
        }
        return true;
    }

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is GridTemplateTracks other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        var hash = new HashCode();
        var span = AsSpan();
        hash.Add(span.Length);
        for (var i = 0; i < span.Length; i++)
        {
            hash.Add(span[i]);
        }
        return hash.ToHashCode();
    }

    public static bool operator ==(GridTemplateTracks left, GridTemplateTracks right) => left.Equals(right);
    public static bool operator !=(GridTemplateTracks left, GridTemplateTracks right) => !left.Equals(right);

    private static bool TryParseRepeat(
        ReadOnlySpan<char> token,
        ref GridTrackSize[] buffer,
        ref int count,
        ref GridAutoRepeatMode autoMode,
        ref int autoInsertIdx,
        ref GridTrackSize[]? autoPattern)
    {
        var openIdx = token.IndexOf('(');
        if (openIdx < 0 || token[^1] != ')') return false;
        var inner = token.Slice(openIdx + 1, token.Length - openIdx - 2).Trim();

        var commaIdx = FindTopLevelChar(inner, ',');
        if (commaIdx <= 0 || commaIdx >= inner.Length - 1) return false;

        var countSpan = inner[..commaIdx].Trim();
        var isAutoFill = countSpan.Equals("auto-fill", StringComparison.OrdinalIgnoreCase);
        var isAutoFit = countSpan.Equals("auto-fit", StringComparison.OrdinalIgnoreCase);
        var repeatCount = 0;
        if (isAutoFill || isAutoFit)
        {
            if (autoMode != GridAutoRepeatMode.None) return false;
        }
        else if (!int.TryParse(countSpan, NumberStyles.Integer, CultureInfo.InvariantCulture, out repeatCount)
            || repeatCount < 1
            || repeatCount > MaxRepeatExpansion)
        {
            return false;
        }

        var patternSpan = inner[(commaIdx + 1)..].Trim();
        if (patternSpan.IsEmpty) return false;

        var patternBuf = ArrayPool<GridTrackSize>.Shared.Rent(8);
        var patternCount = 0;
        try
        {
            var pos = 0;
            while (pos < patternSpan.Length)
            {
                SkipWhitespace(patternSpan, ref pos);
                if (pos >= patternSpan.Length) break;

                if (!ReadTopLevelToken(patternSpan, ref pos, out var subToken))
                {
                    return false;
                }

                if (StartsWithFunction(subToken, "repeat") || !TryParseSingleTrack(subToken, out var subTrack))
                {
                    return false;
                }

                AppendTrack(ref patternBuf, ref patternCount, subTrack);
            }

            if (patternCount == 0) return false;

            if (isAutoFill || isAutoFit)
            {
                autoMode = isAutoFit ? GridAutoRepeatMode.AutoFit : GridAutoRepeatMode.AutoFill;
                autoInsertIdx = count;
                autoPattern = new GridTrackSize[patternCount];
                Array.Copy(patternBuf, autoPattern, patternCount);
                return true;
            }

            if ((long)count + ((long)repeatCount * patternCount) > MaxRepeatExpansion)
            {
                return false;
            }

            for (var r = 0; r < repeatCount; r++)
            {
                for (var p = 0; p < patternCount; p++)
                {
                    AppendTrack(ref buffer, ref count, patternBuf[p]);
                }
            }

            return true;
        }
        finally
        {
            ArrayPool<GridTrackSize>.Shared.Return(patternBuf, clearArray: false);
        }
    }

    private static bool TryParseMinMax(ReadOnlySpan<char> token, out GridTrackSize track)
    {
        track = default;
        var openIdx = token.IndexOf('(');
        if (openIdx < 0 || token[^1] != ')') return false;
        var inner = token.Slice(openIdx + 1, token.Length - openIdx - 2).Trim();

        var commaIdx = FindTopLevelChar(inner, ',');
        if (commaIdx <= 0 || commaIdx >= inner.Length - 1) return false;

        var minSpan = inner[..commaIdx].Trim();
        var maxSpan = inner[(commaIdx + 1)..].Trim();

        // Per CSS Grid L1 §7.2.1, fr is not valid as the minimum of minmax().
        if (!TryParseBreadth(minSpan, allowFr: false, out var minBreadth)
            || !TryParseBreadth(maxSpan, allowFr: true, out var maxBreadth))
        {
            return false;
        }

        track = GridTrackSize.MinMax(minBreadth, maxBreadth);
        return true;
    }

    private static bool TryParseBreadth(ReadOnlySpan<char> span, bool allowFr, out GridTrackBreadth breadth)
    {
        breadth = default;
        if (span.IsEmpty) return false;

        if (span.Equals("auto", StringComparison.OrdinalIgnoreCase))
        {
            breadth = GridTrackBreadth.Auto;
            return true;
        }

        if (span.EndsWith("px", StringComparison.OrdinalIgnoreCase))
        {
            var num = span[..^2].Trim();
            if (float.TryParse(num, NumberStyles.Float, CultureInfo.InvariantCulture, out var px)
                && float.IsFinite(px)
                && px >= 0f)
            {
                breadth = GridTrackBreadth.Px(px);
                return true;
            }
            return false;
        }

        if (span.EndsWith("fr", StringComparison.OrdinalIgnoreCase))
        {
            if (!allowFr) return false;
            var num = span[..^2].Trim();
            if (float.TryParse(num, NumberStyles.Float, CultureInfo.InvariantCulture, out var fr)
                && float.IsFinite(fr)
                && fr >= 0f)
            {
                breadth = GridTrackBreadth.Fr(fr);
                return true;
            }
            return false;
        }

        if (span[^1] == '%')
        {
            var num = span[..^1].Trim();
            if (float.TryParse(num, NumberStyles.Float, CultureInfo.InvariantCulture, out var pct)
                && float.IsFinite(pct)
                && pct >= 0f)
            {
                breadth = GridTrackBreadth.Percent(pct);
                return true;
            }
            return false;
        }

        // Unitless 0 is valid CSS length (0px).
        if (float.TryParse(span, NumberStyles.Float, CultureInfo.InvariantCulture, out var raw) && raw == 0f)
        {
            breadth = GridTrackBreadth.Px(0f);
            return true;
        }

        return false;
    }

    private static bool StartsWithFunction(ReadOnlySpan<char> token, string functionName)
    {
        if (token.Length <= functionName.Length + 1) return false;
        if (!token[..functionName.Length].Equals(functionName.AsSpan(), StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        return token[functionName.Length] == '(';
    }

    private static int FindTopLevelChar(ReadOnlySpan<char> span, char target)
    {
        var depth = 0;
        for (var i = 0; i < span.Length; i++)
        {
            var ch = span[i];
            if (ch == '(') depth++;
            else if (ch == ')')
            {
                depth--;
                if (depth < 0) return -1;
            }
            else if (ch == target && depth == 0)
            {
                return i;
            }
        }
        return -1;
    }

    private static bool ReadTopLevelToken(ReadOnlySpan<char> span, ref int pos, out ReadOnlySpan<char> token)
    {
        token = default;
        var start = pos;
        var depth = 0;
        while (pos < span.Length)
        {
            var ch = span[pos];
            if (ch == '(')
            {
                depth++;
                pos++;
            }
            else if (ch == ')')
            {
                depth--;
                if (depth < 0) return false;
                pos++;
            }
            else if (char.IsWhiteSpace(ch) && depth == 0)
            {
                break;
            }
            else
            {
                pos++;
            }
        }

        if (depth != 0 || pos == start) return false;
        token = span[start..pos];
        return true;
    }

    private static void SkipWhitespace(ReadOnlySpan<char> span, ref int pos)
    {
        while (pos < span.Length && char.IsWhiteSpace(span[pos]))
        {
            pos++;
        }
    }

    private static void AppendTrack(ref GridTrackSize[] buffer, ref int count, GridTrackSize track)
    {
        if (count >= buffer.Length)
        {
            var next = ArrayPool<GridTrackSize>.Shared.Rent(buffer.Length * 2);
            buffer.AsSpan(0, count).CopyTo(next);
            ArrayPool<GridTrackSize>.Shared.Return(buffer, clearArray: false);
            buffer = next;
        }
        buffer[count++] = track;
    }
}

/// <summary>Kind of a CSS Grid line placement value (<c>auto</c>, explicit line index, or <c>span N</c>).</summary>
public enum GridLineKind : byte
{
    /// <summary>Automatic placement (<c>auto</c>).</summary>
    Auto = 0,

    /// <summary>Explicit 1-based positive line (<c>1..N+1</c>) or negative line (<c>-1..-N-1</c> from explicit grid end).</summary>
    Line = 1,

    /// <summary>Relative track span (<c>span N</c>, where <c>N &gt;= 1</c>).</summary>
    Span = 2
}

/// <summary>Zero-boxing CSS Grid start/end line placement value.</summary>
public readonly record struct GridLinePlacement(GridLineKind Kind, int Value)
{
    /// <summary>Represents CSS <c>auto</c>.</summary>
    public static GridLinePlacement Auto => new(GridLineKind.Auto, 0);

    /// <summary>Creates an explicit 1-based positive or negative grid line (0 is invalid per CSS Grid L1).</summary>
    public static GridLinePlacement Line(int line)
    {
        if (line == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(line), "CSS Grid line numbers are 1-based (positive or negative) and cannot be 0.");
        }
        return new(GridLineKind.Line, line);
    }

    /// <summary>Creates a positive track span (<c>span N</c>, <c>N &gt;= 1</c>).</summary>
    public static GridLinePlacement Span(int count)
    {
        if (count < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(count), "CSS Grid span count must be >= 1.");
        }
        return new(GridLineKind.Span, count);
    }

    /// <summary>True when this line placement is <c>auto</c>.</summary>
    public bool IsAuto => Kind == GridLineKind.Auto;

    /// <summary>True when this line placement is an explicit 1-based positive/negative line number.</summary>
    public bool IsLine => Kind == GridLineKind.Line;

    /// <summary>True when this line placement is a relative <c>span N</c>.</summary>
    public bool IsSpan => Kind == GridLineKind.Span;

    /// <summary>Attempts to parse a single CSS Grid line token (<c>"auto"</c>, <c>"2"</c>, <c>"-1"</c>, <c>"span 2"</c>).</summary>
    public static bool TryParse(ReadOnlySpan<char> input, out GridLinePlacement placement)
    {
        placement = Auto;
        var span = input.Trim();
        if (span.IsEmpty) return false;

        if (span.Equals("auto", StringComparison.OrdinalIgnoreCase))
        {
            placement = Auto;
            return true;
        }

        if (span.Length > 4
            && span[..4].Equals("span", StringComparison.OrdinalIgnoreCase)
            && char.IsWhiteSpace(span[4]))
        {
            var countSpan = span[4..].Trim();
            if (int.TryParse(countSpan, NumberStyles.Integer, CultureInfo.InvariantCulture, out var spanCount) && spanCount >= 1)
            {
                placement = new(GridLineKind.Span, spanCount);
                return true;
            }
            return false;
        }

        if (int.TryParse(span, NumberStyles.Integer, CultureInfo.InvariantCulture, out var line) && line != 0)
        {
            placement = new(GridLineKind.Line, line);
            return true;
        }

        return false;
    }
}

/// <summary>
/// Zero-boxing CSS Grid item placement (<c>grid-row-start/end</c> and <c>grid-column-start/end</c>).
/// Default value auto-places the item into a 1×1 cell.
/// </summary>
public struct GridPlacement : IEquatable<GridPlacement>
{
    /// <summary>CSS <c>grid-row-start</c> placement.</summary>
    public GridLinePlacement RowStart;

    /// <summary>CSS <c>grid-row-end</c> placement.</summary>
    public GridLinePlacement RowEnd;

    /// <summary>CSS <c>grid-column-start</c> placement.</summary>
    public GridLinePlacement ColumnStart;

    /// <summary>CSS <c>grid-column-end</c> placement.</summary>
    public GridLinePlacement ColumnEnd;

    /// <summary>Default automatic 1×1 placement.</summary>
    public static GridPlacement Auto => default;

    /// <summary>True when all four line placements are <c>auto</c>.</summary>
    public readonly bool IsAllAuto => RowStart.IsAuto && RowEnd.IsAuto && ColumnStart.IsAuto && ColumnEnd.IsAuto;

    /// <summary>Places an item at 1-based (<paramref name="row"/>, <paramref name="column"/>) spanning (<paramref name="rowSpan"/> × <paramref name="columnSpan"/>) tracks.</summary>
    public static GridPlacement Area(int row, int column, int rowSpan = 1, int columnSpan = 1) => new()
    {
        RowStart = GridLinePlacement.Line(row),
        RowEnd = rowSpan > 1 ? GridLinePlacement.Span(rowSpan) : GridLinePlacement.Auto,
        ColumnStart = GridLinePlacement.Line(column),
        ColumnEnd = columnSpan > 1 ? GridLinePlacement.Span(columnSpan) : GridLinePlacement.Auto
    };

    /// <summary>Sets <c>grid-row: start / end</c>.</summary>
    public void SetRow(GridLinePlacement start, GridLinePlacement end = default)
    {
        RowStart = start;
        RowEnd = end;
    }

    /// <summary>Sets <c>grid-column: start / end</c>.</summary>
    public void SetColumn(GridLinePlacement start, GridLinePlacement end = default)
    {
        ColumnStart = start;
        ColumnEnd = end;
    }

    /// <summary>Sets <c>grid-row</c> from a CSS shorthand string (e.g. <c>"2 / 4"</c>, <c>"1 / span 2"</c>, <c>"1 / -1"</c>).</summary>
    public void SetRow(string cssShorthand)
    {
        ArgumentNullException.ThrowIfNull(cssShorthand);
        if (!TryParseAxisShorthand(cssShorthand.AsSpan(), out var start, out var end))
        {
            throw new FormatException($"Invalid CSS grid-row shorthand: '{cssShorthand}'.");
        }
        RowStart = start;
        RowEnd = end;
    }

    /// <summary>Sets <c>grid-column</c> from a CSS shorthand string (e.g. <c>"1 / span 2"</c>, <c>"2 / -1"</c>, <c>"span 3"</c>).</summary>
    public void SetColumn(string cssShorthand)
    {
        ArgumentNullException.ThrowIfNull(cssShorthand);
        if (!TryParseAxisShorthand(cssShorthand.AsSpan(), out var start, out var end))
        {
            throw new FormatException($"Invalid CSS grid-column shorthand: '{cssShorthand}'.");
        }
        ColumnStart = start;
        ColumnEnd = end;
    }

    /// <summary>Attempts to parse a CSS <c>grid-row</c> or <c>grid-column</c> shorthand (e.g. <c>"2 / 4"</c>, <c>"1 / span 2"</c>, <c>"1 / -1"</c>, <c>"span 2"</c>).</summary>
    public static bool TryParseAxisShorthand(ReadOnlySpan<char> input, out GridLinePlacement start, out GridLinePlacement end)
    {
        start = GridLinePlacement.Auto;
        end = GridLinePlacement.Auto;
        var trimmed = input.Trim();
        if (trimmed.IsEmpty) return false;

        var slashIdx = trimmed.IndexOf('/');
        if (slashIdx < 0)
        {
            return GridLinePlacement.TryParse(trimmed, out start);
        }

        // Reject multiple slashes
        if (trimmed[(slashIdx + 1)..].IndexOf('/') >= 0) return false;

        return GridLinePlacement.TryParse(trimmed[..slashIdx], out start)
            && GridLinePlacement.TryParse(trimmed[(slashIdx + 1)..], out end);
    }

    /// <inheritdoc />
    public readonly bool Equals(GridPlacement other)
        => RowStart == other.RowStart
            && RowEnd == other.RowEnd
            && ColumnStart == other.ColumnStart
            && ColumnEnd == other.ColumnEnd;

    /// <inheritdoc />
    public override readonly bool Equals(object? obj) => obj is GridPlacement other && Equals(other);

    /// <inheritdoc />
    public override readonly int GetHashCode() => HashCode.Combine(RowStart, RowEnd, ColumnStart, ColumnEnd);

    public static bool operator ==(GridPlacement left, GridPlacement right) => left.Equals(right);
    public static bool operator !=(GridPlacement left, GridPlacement right) => !left.Equals(right);
}
