using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Single activity milestone rendered inside <see cref="ArcTimeline"/>.</summary>
public sealed record ArcTimelineItem(
    string Key,
    string Title,
    string? Description = null,
    string? Timestamp = null,
    ArcStatus Status = ArcStatus.Default,
    ArcIconName Icon = ArcIconName.None);

/// <summary>
/// Vertical activity timeline (<c>ArcTimeline.wowui</c> + <c>ArcTimeline.wowui.cs</c>)
/// displaying status-tinted milestone nodes, connectors, timestamps, compact spacing, and reversible ordering.
/// </summary>
public partial class ArcTimeline
{
    internal readonly record struct TimelineRow(ArcTimelineItem Item, bool IsLast);

    private readonly ArcScopedState<IReadOnlyList<ArcTimelineItem>> _items = new(Array.Empty<ArcTimelineItem>());

    /// <summary>Chronological timeline entries.</summary>
    public IReadOnlyList<ArcTimelineItem> Items
    {
        get => _items.Value;
        set => _items.Value = value ?? Array.Empty<ArcTimelineItem>();
    }

    internal IReadOnlyList<TimelineRow> OrderedItems
    {
        get
        {
            var src = _items.Value;
            if (src.Count == 0) return Array.Empty<TimelineRow>();

            var res = new TimelineRow[src.Count];
            if (Reverse)
            {
                for (var i = 0; i < src.Count; i++)
                {
                    res[i] = new TimelineRow(src[src.Count - 1 - i], i == src.Count - 1);
                }
            }
            else
            {
                for (var i = 0; i < src.Count; i++)
                {
                    res[i] = new TimelineRow(src[i], i == src.Count - 1);
                }
            }
            return res;
        }
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _items.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = _items.Value;
            _ = Reverse;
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
        var token = ResolveArcToken(in theme, config, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        var count = _items.Peek().Count;
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.List,
            name: "Timeline",
            value: string.Create(CultureInfo.InvariantCulture, $"{count} events"));
    }
}
