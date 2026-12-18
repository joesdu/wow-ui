using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Privacy redaction preview (<c>ArcPiiRedaction.wowui</c> + <c>ArcPiiRedaction.wowui.cs</c>)
/// toggling between masked entity tags (e.g. <c>[EMAIL]</c>, <c>[PHONE]</c>) and revealed values globally or per span.
/// </summary>
public partial class ArcPiiRedaction
{
    internal readonly record struct ResolvedPiiSegment(
        string RowKey,
        ArcPiiSegment Segment,
        bool IsRevealed,
        string DisplayText);

    private readonly ArcScopedState<int> _overrideVersion = new(0);
    private readonly Dictionary<string, bool> _segmentOverrides = new(StringComparer.Ordinal);

    /// <summary>Total number of redacted entity spans in <see cref="Segments"/>.</summary>
    public int RedactedCount
    {
        get
        {
            var src = Segments;
            if (src is null || src.Count == 0) return 0;
            var count = 0;
            for (var i = 0; i < src.Count; i++)
            {
                if (src[i].IsRedacted) count++;
            }
            return count;
        }
    }

    private string RedactedSummary =>
        string.Create(CultureInfo.InvariantCulture, $"{RedactedCount} redacted");

    internal ResolvedPiiSegment[] ResolvedSegments
    {
        get
        {
            _ = _overrideVersion.Value;
            var src = Segments;
            if (src is null || src.Count == 0) return Array.Empty<ResolvedPiiSegment>();

            var revealAll = RevealAll;
            var rows = new ResolvedPiiSegment[src.Count];
            for (var i = 0; i < src.Count; i++)
            {
                var seg = src[i];
                var revealed = seg.IsRedacted
                    ? (_segmentOverrides.TryGetValue(seg.Id, out var ov) ? ov : revealAll)
                    : true;
                var display = seg.IsRedacted && !revealed
                    ? FormatMaskTag(seg.EntityType)
                    : seg.Text;
                rows[i] = new ResolvedPiiSegment($"{i}:{seg.Id}", seg, revealed, display);
            }
            return rows;
        }
    }

    /// <summary>Toggles global <see cref="RevealAll"/> state, clears per-span overrides, and invokes <see cref="OnRevealAllChange"/>.</summary>
    public void ToggleRevealAll()
    {
        var next = !RevealAll;
        _segmentOverrides.Clear();
        RevealAll = next;
        _overrideVersion.Value = _overrideVersion.Peek() + 1;
        OnRevealAllChange?.Invoke(next);
    }

    /// <summary>Toggles reveal state for a single redacted segment by <paramref name="segmentId"/>.</summary>
    public bool ToggleSegment(string segmentId)
    {
        var src = Segments;
        if (src is null || string.IsNullOrEmpty(segmentId)) return false;

        for (var i = 0; i < src.Count; i++)
        {
            var seg = src[i];
            if (seg.IsRedacted && string.Equals(seg.Id, segmentId, StringComparison.Ordinal))
            {
                var cur = _segmentOverrides.TryGetValue(seg.Id, out var ov) ? ov : RevealAll;
                var next = !cur;
                _segmentOverrides[seg.Id] = next;
                _overrideVersion.Value = _overrideVersion.Peek() + 1;
                OnToggleSegment?.Invoke(seg, next);
                return true;
            }
        }
        return false;
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _overrideVersion.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Segments;
            _ = RevealAll;
            _ = _overrideVersion.Value;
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
        var token = ArcAiToken.FromTheme(in theme, config, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: !string.IsNullOrEmpty(Title) ? Title : "Privacy redaction",
            value: $"{RedactedSummary}, {(RevealAll ? "Revealed" : "Masked")}");
    }

    private void HandleRevealAllKeyDown(RoutedEvent evt)
    {
        var vk = (VirtualKey)evt.KeyCode;
        if (vk is VirtualKey.Enter or VirtualKey.Space)
        {
            evt.PreventDefault();
            ToggleRevealAll();
        }
    }

    private void HandleSegmentKeyDown(RoutedEvent evt, string segmentId)
    {
        var vk = (VirtualKey)evt.KeyCode;
        if (vk is VirtualKey.Enter or VirtualKey.Space)
        {
            evt.PreventDefault();
            _ = ToggleSegment(segmentId);
        }
    }

    private static string FormatMaskTag(string? entityType)
    {
        if (string.IsNullOrWhiteSpace(entityType)) return "[REDACTED]";
        var trimmed = entityType.Trim();
        return trimmed.StartsWith('[') && trimmed.EndsWith(']')
            ? trimmed
            : $"[{trimmed.ToUpperInvariant()}]";
    }
}
