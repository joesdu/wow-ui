using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Table-of-contents outline with live reading progress bar (<c>ArcTocProgress.wowui</c> + <c>ArcTocProgress.wowui.cs</c>),
/// supporting multi-level heading indentation, active section highlight rail, live progress readout, and keyboard navigation.
/// </summary>
public partial class ArcTocProgress
{
    internal readonly record struct TocHeadingView(int Index, int ClampedLevel, bool Active, ArcTocItem Item);

    private NodeId _barFillNode = NodeId.None;

    /// <summary>Sanitized reading progress ratio clamped to <c>[0, 1]</c>.</summary>
    public double ClampedProgress => ArcSpecialVectorHelper.Clamp01(ReadProgress);

    /// <summary>Formatted percentage label for <see cref="ReadProgress"/>.</summary>
    public string PercentLabel => ArcSpecialVectorHelper.FormatPercent(ClampedProgress);

    internal TocHeadingView[] HeadingViews
    {
        get
        {
            var src = Headings;
            if (src is null || src.Count == 0) return Array.Empty<TocHeadingView>();
            var active = ActiveId;
            var arr = new TocHeadingView[src.Count];
            for (var i = 0; i < src.Count; i++)
            {
                var h = src[i];
                arr[i] = new TocHeadingView(
                    i,
                    Math.Clamp(h.Level, 1, 4),
                    string.Equals(h.Id, active, StringComparison.Ordinal),
                    h);
            }
            return arr;
        }
    }

    /// <summary>Selects the enabled heading matching <paramref name="id"/> and invokes <see cref="OnSelect"/>.</summary>
    public bool SelectHeading(string id)
    {
        var list = Headings;
        if (list is null || string.IsNullOrEmpty(id)) return false;

        for (var i = 0; i < list.Count; i++)
        {
            if (string.Equals(list[i].Id, id, StringComparison.Ordinal))
            {
                if (list[i].Disabled) return false;
                ActiveId = id;
                OnSelect?.Invoke(id);
                return true;
            }
        }
        return false;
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
            _ = ReadProgress;
            _ = Headings;
            _ = ActiveId;
            SyncProgressBar(arena);
            SyncSemantics(arena, rootNode);
        }, scheduler));

        disposables.Add(new ActionDisposable(() => _barFillNode = NodeId.None));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var token = ArcSpecialToken.FromTheme(in theme, config, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
        SyncProgressBar(arena);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.List,
            name: "Table of Contents",
            value: PercentLabel,
            isEnabled: true);
    }

    private void SyncProgressBar(NodeArena arena)
    {
        if (_barFillNode.IsNone || !arena.IsAlive(_barFillNode)) return;
        var pct = (float)(ClampedProgress * 100.0);
        LayoutStyleTable.Edit(arena, _barFillNode).Width = LayoutLength.Percent(pct);
        arena.MarkDirty(_barFillNode, DirtyFlags.Layout | DirtyFlags.Paint);
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        var list = Headings;
        if (list is null || list.Count == 0) return;

        var key = (VirtualKey)evt.KeyCode;
        var cur = -1;
        for (var i = 0; i < list.Count; i++)
        {
            if (string.Equals(list[i].Id, ActiveId, StringComparison.Ordinal))
            {
                cur = i;
                break;
            }
        }

        if (key == VirtualKey.Home)
        {
            for (var i = 0; i < list.Count; i++)
            {
                if (!list[i].Disabled)
                {
                    _ = SelectHeading(list[i].Id);
                    evt.PreventDefault();
                    return;
                }
            }
            return;
        }
        if (key == VirtualKey.End)
        {
            for (var i = list.Count - 1; i >= 0; i--)
            {
                if (!list[i].Disabled)
                {
                    _ = SelectHeading(list[i].Id);
                    evt.PreventDefault();
                    return;
                }
            }
            return;
        }

        var step = key switch
        {
            VirtualKey.Down => 1,
            VirtualKey.Up => -1,
            _ => 0
        };
        if (step == 0) return;

        var start = cur < 0 ? (step > 0 ? 0 : list.Count - 1) : (cur + step + list.Count) % list.Count;
        for (var attempt = 0; attempt < list.Count; attempt++)
        {
            var idx = (start + attempt * step + list.Count * 2) % list.Count;
            if (!list[idx].Disabled)
            {
                _ = SelectHeading(list[idx].Id);
                evt.PreventDefault();
                return;
            }
        }
    }
}
