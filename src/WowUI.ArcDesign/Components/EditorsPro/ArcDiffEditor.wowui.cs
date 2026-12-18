using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Classification of a single line entry produced by <see cref="ArcDiffEditor"/>.</summary>
public enum ArcDiffLineKind : byte
{
    Unchanged = 0,
    Added = 1,
    Removed = 2,
    Empty = 3
}

/// <summary>Single unified diff line entry computed by LCS comparison in <see cref="ArcDiffEditor"/>.</summary>
public sealed record ArcDiffLine(
    int? OriginalLineNumber,
    int? ModifiedLineNumber,
    ArcDiffLineKind Kind,
    string Text);

/// <summary>
/// Side-by-side and unified inline LCS code diff viewer (<c>ArcDiffEditor.wowui</c> + <c>ArcDiffEditor.wowui.cs</c>)
/// backed by <see cref="ArcSyntaxHighlighter"/> with crisp green/red diff tints and compact density support.
/// </summary>
public partial class ArcDiffEditor
{
    internal sealed record DiffSyntaxSpan(string SpanKey, ArcSyntaxTokenKind Kind, string Text);

    internal sealed record RenderedInlineRow(
        string RowKey,
        string OldNumberText,
        string NewNumberText,
        string Marker,
        ArcDiffLineKind Kind,
        IReadOnlyList<DiffSyntaxSpan> Spans);

    internal sealed record RenderedSplitRow(
        string RowKey,
        string LeftNumberText,
        string LeftMarker,
        ArcDiffLineKind LeftKind,
        IReadOnlyList<DiffSyntaxSpan> LeftSpans,
        string RightNumberText,
        string RightMarker,
        ArcDiffLineKind RightKind,
        IReadOnlyList<DiffSyntaxSpan> RightSpans);

    private sealed record ComputedDiffSnapshot(
        string Original,
        string Modified,
        IReadOnlyList<ArcDiffLine> Lines,
        int AddedCount,
        int RemovedCount,
        int UnchangedCount);

    private ComputedDiffSnapshot? _cachedDiff;

    /// <summary>Total number of added lines in <see cref="ModifiedCode"/> relative to <see cref="OriginalCode"/>.</summary>
    public int AddedCount => GetSnapshot().AddedCount;

    /// <summary>Total number of removed lines from <see cref="OriginalCode"/> relative to <see cref="ModifiedCode"/>.</summary>
    public int RemovedCount => GetSnapshot().RemovedCount;

    /// <summary>Total number of unchanged lines common to both documents.</summary>
    public int UnchangedCount => GetSnapshot().UnchangedCount;

    /// <summary>Computed unified LCS diff lines.</summary>
    public IReadOnlyList<ArcDiffLine> UnifiedLines => GetSnapshot().Lines;

    internal string LanguageLabel => ArcSyntaxHighlighter.GetLanguageDisplayName(Language);

    internal string HeaderTitleText
        => string.Equals(OriginalTitle, ModifiedTitle, StringComparison.Ordinal)
            ? OriginalTitle
            : $"{OriginalTitle} -> {ModifiedTitle}";

    internal string AddedBadgeText
        => string.Create(CultureInfo.InvariantCulture, $"+{AddedCount}");

    internal string RemovedBadgeText
        => string.Create(CultureInfo.InvariantCulture, $"-{RemovedCount}");

    internal string UnchangedSummaryText
        => string.Create(CultureInfo.InvariantCulture, $"{UnchangedCount} unchanged");

    internal IReadOnlyList<RenderedInlineRow> RenderedInlineLines
    {
        get
        {
            var lines = GetSnapshot().Lines;
            var lang = Language;
            var inv = CultureInfo.InvariantCulture;
            var rows = new RenderedInlineRow[lines.Count];
            for (var i = 0; i < lines.Count; i++)
            {
                var entry = lines[i];
                var rowKey = string.Create(inv, $"u{i}");
                rows[i] = new RenderedInlineRow(
                    rowKey,
                    entry.OriginalLineNumber.HasValue ? entry.OriginalLineNumber.Value.ToString(inv) : string.Empty,
                    entry.ModifiedLineNumber.HasValue ? entry.ModifiedLineNumber.Value.ToString(inv) : string.Empty,
                    entry.Kind switch
                    {
                        ArcDiffLineKind.Added => "+",
                        ArcDiffLineKind.Removed => "-",
                        _ => " "
                    },
                    entry.Kind,
                    TokenizeDiffLine(rowKey, entry.Text, lang));
            }
            return rows;
        }
    }

    internal IReadOnlyList<RenderedSplitRow> RenderedSideBySideRows
    {
        get
        {
            var lines = GetSnapshot().Lines;
            var lang = Language;
            var inv = CultureInfo.InvariantCulture;
            var rows = new List<RenderedSplitRow>(lines.Count);
            var i = 0;

            while (i < lines.Count)
            {
                if (lines[i].Kind == ArcDiffLineKind.Unchanged)
                {
                    var line = lines[i];
                    var rowKey = string.Create(inv, $"s{rows.Count}");
                    var leftNum = line.OriginalLineNumber.HasValue ? line.OriginalLineNumber.Value.ToString(inv) : string.Empty;
                    var rightNum = line.ModifiedLineNumber.HasValue ? line.ModifiedLineNumber.Value.ToString(inv) : string.Empty;
                    rows.Add(new RenderedSplitRow(
                        rowKey,
                        leftNum,
                        " ",
                        ArcDiffLineKind.Unchanged,
                        TokenizeDiffLine($"{rowKey}_l", line.Text, lang),
                        rightNum,
                        " ",
                        ArcDiffLineKind.Unchanged,
                        TokenizeDiffLine($"{rowKey}_r", line.Text, lang)));
                    i++;
                    continue;
                }

                // Pair contiguous Removed & Added hunk lines side-by-side
                var removed = new List<ArcDiffLine>(4);
                var added = new List<ArcDiffLine>(4);
                while (i < lines.Count && lines[i].Kind != ArcDiffLineKind.Unchanged)
                {
                    if (lines[i].Kind == ArcDiffLineKind.Removed) removed.Add(lines[i]);
                    else if (lines[i].Kind == ArcDiffLineKind.Added) added.Add(lines[i]);
                    i++;
                }

                var pairCount = Math.Max(removed.Count, added.Count);
                for (var p = 0; p < pairCount; p++)
                {
                    var rowKey = string.Create(inv, $"s{rows.Count}");
                    var hasLeft = p < removed.Count;
                    var hasRight = p < added.Count;
                    var left = hasLeft ? removed[p] : null;
                    var right = hasRight ? added[p] : null;

                    rows.Add(new RenderedSplitRow(
                        rowKey,
                        left?.OriginalLineNumber is int ln ? ln.ToString(inv) : string.Empty,
                        hasLeft ? "-" : " ",
                        hasLeft ? ArcDiffLineKind.Removed : ArcDiffLineKind.Empty,
                        hasLeft ? TokenizeDiffLine($"{rowKey}_l", left!.Text, lang) : Array.Empty<DiffSyntaxSpan>(),
                        right?.ModifiedLineNumber is int rn ? rn.ToString(inv) : string.Empty,
                        hasRight ? "+" : " ",
                        hasRight ? ArcDiffLineKind.Added : ArcDiffLineKind.Empty,
                        hasRight ? TokenizeDiffLine($"{rowKey}_r", right!.Text, lang) : Array.Empty<DiffSyntaxSpan>()));
                }
            }

            return rows;
        }
    }

    /// <summary>Toggles between side-by-side split view and unified inline diff mode.</summary>
    public void ToggleInlineMode() => InlineMode = !InlineMode;

    /// <summary>Computes an optimal LCS line diff between <paramref name="original"/> and <paramref name="modified"/>.</summary>
    public static IReadOnlyList<ArcDiffLine> ComputeLineDiff(string? original, string? modified)
    {
        var origLines = SplitLines(original);
        var modLines = SplitLines(modified);
        var n = origLines.Length;
        var m = modLines.Length;

        if (n == 0 && m == 0)
        {
            return Array.Empty<ArcDiffLine>();
        }

        // Trim common prefix and suffix to keep DP matrix minimal
        var prefix = 0;
        while (prefix < n && prefix < m && string.Equals(origLines[prefix], modLines[prefix], StringComparison.Ordinal))
        {
            prefix++;
        }

        var suffix = 0;
        while (suffix < n - prefix
            && suffix < m - prefix
            && string.Equals(origLines[n - 1 - suffix], modLines[m - 1 - suffix], StringComparison.Ordinal))
        {
            suffix++;
        }

        var result = new List<ArcDiffLine>(n + m);

        for (var i = 0; i < prefix; i++)
        {
            result.Add(new ArcDiffLine(i + 1, i + 1, ArcDiffLineKind.Unchanged, origLines[i]));
        }

        var midOrigLen = n - prefix - suffix;
        var midModLen = m - prefix - suffix;

        if (midOrigLen == 0)
        {
            for (var j = 0; j < midModLen; j++)
            {
                result.Add(new ArcDiffLine(null, prefix + j + 1, ArcDiffLineKind.Added, modLines[prefix + j]));
            }
        }
        else if (midModLen == 0)
        {
            for (var i = 0; i < midOrigLen; i++)
            {
                result.Add(new ArcDiffLine(prefix + i + 1, null, ArcDiffLineKind.Removed, origLines[prefix + i]));
            }
        }
        else if ((long)(midOrigLen + 1) * (midModLen + 1) <= 2_000_000L)
        {
            var stride = midModLen + 1;
            var dp = new int[(midOrigLen + 1) * stride];

            for (var i = midOrigLen - 1; i >= 0; i--)
            {
                var origText = origLines[prefix + i];
                var rowOffset = i * stride;
                var nextRowOffset = (i + 1) * stride;
                for (var j = midModLen - 1; j >= 0; j--)
                {
                    if (string.Equals(origText, modLines[prefix + j], StringComparison.Ordinal))
                    {
                        dp[rowOffset + j] = dp[nextRowOffset + j + 1] + 1;
                    }
                    else
                    {
                        var down = dp[nextRowOffset + j];
                        var right = dp[rowOffset + j + 1];
                        dp[rowOffset + j] = down >= right ? down : right;
                    }
                }
            }

            var a = 0;
            var b = 0;
            while (a < midOrigLen && b < midModLen)
            {
                if (string.Equals(origLines[prefix + a], modLines[prefix + b], StringComparison.Ordinal))
                {
                    result.Add(new ArcDiffLine(prefix + a + 1, prefix + b + 1, ArcDiffLineKind.Unchanged, origLines[prefix + a]));
                    a++;
                    b++;
                }
                else if (dp[(a + 1) * stride + b] >= dp[a * stride + b + 1])
                {
                    result.Add(new ArcDiffLine(prefix + a + 1, null, ArcDiffLineKind.Removed, origLines[prefix + a]));
                    a++;
                }
                else
                {
                    result.Add(new ArcDiffLine(null, prefix + b + 1, ArcDiffLineKind.Added, modLines[prefix + b]));
                    b++;
                }
            }

            while (a < midOrigLen)
            {
                result.Add(new ArcDiffLine(prefix + a + 1, null, ArcDiffLineKind.Removed, origLines[prefix + a]));
                a++;
            }

            while (b < midModLen)
            {
                result.Add(new ArcDiffLine(null, prefix + b + 1, ArcDiffLineKind.Added, modLines[prefix + b]));
                b++;
            }
        }
        else
        {
            for (var i = 0; i < midOrigLen; i++)
            {
                result.Add(new ArcDiffLine(prefix + i + 1, null, ArcDiffLineKind.Removed, origLines[prefix + i]));
            }
            for (var j = 0; j < midModLen; j++)
            {
                result.Add(new ArcDiffLine(null, prefix + j + 1, ArcDiffLineKind.Added, modLines[prefix + j]));
            }
        }

        for (var s = 0; s < suffix; s++)
        {
            var oi = n - suffix + s;
            var mi = m - suffix + s;
            result.Add(new ArcDiffLine(oi + 1, mi + 1, ArcDiffLineKind.Unchanged, origLines[oi]));
        }

        return result;
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = OriginalCode;
            _ = ModifiedCode;
            _ = InlineMode;
            SyncSemantics(arena, rootNode);
        }, scheduler));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var global = ResolveArcToken(in theme, config, out var patchHash);
        var token = ArcCodeEditorToken.FromGlobal(in global);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        var inv = CultureInfo.InvariantCulture;
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: $"Diff Editor: {HeaderTitleText}",
            value: string.Create(inv, $"+{AddedCount} -{RemovedCount} ({UnchangedCount} unchanged)"));
    }

    private ComputedDiffSnapshot GetSnapshot()
    {
        var orig = OriginalCode ?? string.Empty;
        var mod = ModifiedCode ?? string.Empty;
        if (_cachedDiff is { } cached
            && string.Equals(cached.Original, orig, StringComparison.Ordinal)
            && string.Equals(cached.Modified, mod, StringComparison.Ordinal))
        {
            return cached;
        }

        var lines = ComputeLineDiff(orig, mod);
        var added = 0;
        var removed = 0;
        var unchanged = 0;
        for (var i = 0; i < lines.Count; i++)
        {
            switch (lines[i].Kind)
            {
                case ArcDiffLineKind.Added: added++; break;
                case ArcDiffLineKind.Removed: removed++; break;
                case ArcDiffLineKind.Unchanged: unchanged++; break;
            }
        }

        _cachedDiff = new ComputedDiffSnapshot(orig, mod, lines, added, removed, unchanged);
        return _cachedDiff;
    }

    private static string[] SplitLines(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return Array.Empty<string>();
        }
        var normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        return normalized.Split('\n');
    }

    private static DiffSyntaxSpan[] TokenizeDiffLine(string keyPrefix, string text, ArcSyntaxLanguage language)
    {
        var tokens = ArcSyntaxHighlighter.TokenizeLine(text, language);
        if (tokens.Count == 0)
        {
            return Array.Empty<DiffSyntaxSpan>();
        }

        var inv = CultureInfo.InvariantCulture;
        var spans = new DiffSyntaxSpan[tokens.Count];
        for (var i = 0; i < tokens.Count; i++)
        {
            var tok = tokens[i];
            spans[i] = new DiffSyntaxSpan(
                string.Create(inv, $"{keyPrefix}_{i}_{tok.Start}"),
                tok.Kind,
                tok.Text);
        }
        return spans;
    }
}
