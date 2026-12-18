using WowUI.Core;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>
/// Ant Design v5 Watermark (<c>AntWatermark.wowui</c> + <c>AntWatermark.wowui.cs</c>)
/// rendering tiled, rotated, single- or multi-line translucent text overlays above slot content.
/// </summary>
public partial class AntWatermark
{
    internal readonly record struct WatermarkLine(int Index, string Text);

    private readonly ScopedState<string[]?> _multiLines = new(null);
    private NodeId _overlayNode = NodeId.None;

    /// <summary>Optional multi-line watermark text array (overrides single <see cref="Content"/> when non-empty).</summary>
    public string[]? Lines
    {
        get => _multiLines.Value;
        set => _multiLines.Value = value;
    }

    private IReadOnlyList<int> RowIndices
    {
        get
        {
            var n = Math.Clamp(Rows, 1, 16);
            var arr = new int[n];
            for (var i = 0; i < n; i++) arr[i] = i;
            return arr;
        }
    }

    private IReadOnlyList<int> ColIndices
    {
        get
        {
            var n = Math.Clamp(Columns, 1, 16);
            var arr = new int[n];
            for (var i = 0; i < n; i++) arr[i] = i;
            return arr;
        }
    }

    internal IReadOnlyList<WatermarkLine> ContentLines
    {
        get
        {
            var multi = _multiLines.Value;
            if (multi is { Length: > 0 })
            {
                var res = new WatermarkLine[multi.Length];
                for (var i = 0; i < multi.Length; i++) res[i] = new WatermarkLine(i, multi[i]);
                return res;
            }
            return [new WatermarkLine(0, Content)];
        }
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _multiLines.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        if (!_overlayNode.IsNone && arena.IsAlive(_overlayNode))
        {
            arena.SetBoundaries(_overlayNode, arena.GetBoundaries(_overlayNode) | NodeBoundaryFlags.IgnoreHitTest);
            // Decorative repeated watermark labels must be pruned from screen readers while keeping slot content accessible.
            SemanticsTree.SetSemantics(arena, _overlayNode, isHidden: true);
        }

        var scheduler = WowUI.Reactive.ReactiveScheduler.Current;
        disposables.Add(new WowUI.Reactive.ReactiveEffect(() =>
        {
            var custom = FontColor;
            if (_overlayNode.IsNone || !arena.IsAlive(_overlayNode)) return;
            ApplyExplicitFontColor(arena, _overlayNode, custom);
        }, scheduler));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    private static void ApplyExplicitFontColor(NodeArena arena, NodeId node, ColorRgba? customColor)
    {
        if (arena.GetTag(node) == ElementTag.Text)
        {
            var existing = StyleResolver.GetInlineStyle(arena, node);
            if (customColor.HasValue || (existing is not null && existing.Color.HasValue))
            {
                var next = new StyleDeclaration
                {
                    FontSize = existing?.FontSize ?? Optional<float>.None,
                    Color = customColor.HasValue ? customColor.Value : Optional<ColorRgba>.None
                };
                StyleResolver.SetInlineStyle(arena, node, next);
            }
        }
        var child = arena.GetTopology(node).FirstChild;
        while (!child.IsNone)
        {
            ApplyExplicitFontColor(arena, child, customColor);
            child = arena.GetTopology(child).NextSibling;
        }
    }

    protected override void RegisterOwnStyleSheet(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config)
    {
        var alias = theme.Alias;
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in alias, cache, 0u);
    }
}
