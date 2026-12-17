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

    /// <summary>Optional multi-line watermark text array (overrides single <see cref="Content"/> when non-empty).</summary>
    public string[]? Lines
    {
        get => _multiLines.Value;
        set => _multiLines.Value = value;
    }

    private ColorRgba ResolvedFontColor => FontColor ?? CurrentTheme.Alias.ColorText.WithAlpha(0.15f);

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
        BindConfigThemeIfPresent(ctx.Arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config)
    {
        var alias = theme.Alias;
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in alias, cache, 0u);
    }
}
