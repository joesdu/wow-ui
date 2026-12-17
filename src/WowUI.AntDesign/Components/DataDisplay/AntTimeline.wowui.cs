using WowUI.Core;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Alignment mode of <see cref="AntTimeline"/>.</summary>
public enum AntTimelineMode : byte
{
    Left = 0,
    Alternate = 1,
    Right = 2
}

/// <summary>Single milestone entry inside <see cref="AntTimeline"/>.</summary>
public sealed record AntTimelineItem(
    string Key,
    string Content,
    string? Label = null,
    string? Color = null,
    AntIconName Icon = AntIconName.None);

/// <summary>Ant Design v5 Timeline (<c>AntTimeline.wowui</c> + <c>AntTimeline.wowui.cs</c>).</summary>
public partial class AntTimeline
{
    internal sealed record TimelineRow(string Key, AntTimelineItem Item, bool IsLast, bool AlignRight, bool IsPending);

    private readonly ScopedState<IReadOnlyList<AntTimelineItem>> _items = new(Array.Empty<AntTimelineItem>());

    /// <summary>Timeline entries.</summary>
    public IReadOnlyList<AntTimelineItem> Items
    {
        get => _items.Value;
        set => _items.Value = value ?? Array.Empty<AntTimelineItem>();
    }

    internal IReadOnlyList<TimelineRow> OrderedItems
    {
        get
        {
            var src = _items.Value;
            var list = new List<AntTimelineItem>(src.Count + 1);
            if (Reverse)
            {
                if (!string.IsNullOrEmpty(Pending))
                {
                    list.Add(new AntTimelineItem("__pending__", Pending!, Icon: AntIconName.Loading));
                }
                for (var i = src.Count - 1; i >= 0; i--) list.Add(src[i]);
            }
            else
            {
                for (var i = 0; i < src.Count; i++) list.Add(src[i]);
                if (!string.IsNullOrEmpty(Pending))
                {
                    list.Add(new AntTimelineItem("__pending__", Pending!, Icon: AntIconName.Loading));
                }
            }

            var res = new TimelineRow[list.Count];
            for (var i = 0; i < list.Count; i++)
            {
                var alignRight = Mode == AntTimelineMode.Right || (Mode == AntTimelineMode.Alternate && (i % 2) == 1);
                var isPending = string.Equals(list[i].Key, "__pending__", StringComparison.Ordinal);
                res[i] = new TimelineRow(list[i].Key, list[i], i == list.Count - 1, alignRight, isPending);
            }
            return res;
        }
    }

    /// <summary>Total displayed entries including optional <see cref="Pending"/> row.</summary>
    public int DisplayItemCount => OrderedItems.Count;

    private ColorRgba ResolveDotColor(string? color)
    {
        var alias = CurrentTheme.Alias;
        if (string.IsNullOrWhiteSpace(color)) return alias.ColorPrimary;
        return color.Trim().ToLowerInvariant() switch
        {
            "green" => alias.ColorSuccess,
            "red" => alias.ColorError,
            "gray" or "grey" => alias.ColorTextDisabled,
            "blue" => alias.ColorPrimary,
            "orange" or "yellow" => alias.ColorWarning,
            _ => ColorRgba.TryParse(color, out var parsed) ? parsed : alias.ColorPrimary
        };
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _items.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables) => BindConfigThemeIfPresent(ctx.Arena, rootNode, ref disposables);

    protected override void RegisterOwnStyleSheet(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config)
    {
        var token = TimelineToken.FromAlias(theme.Alias);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, 0u);
    }
}
