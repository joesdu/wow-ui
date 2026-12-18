using WowUI.Controls;
using WowUI.Core;
using WowUI.Style;

namespace WowUI.AntDesign.Charts;

/// <summary>
/// C+D <c>.wowui</c> chart card wrapper component (<c>ChartFrame.wowui</c>) demonstrating
/// seamless <c>.wowui</c> ↔ pure C# <see cref="ChartCanvasBase"/> interop with scoped
/// <see cref="ChartThemeToken"/> styling and header/extra slot projection.
/// </summary>
public partial class ChartContainer
{
    /// <summary>
    /// Applies <paramref name="theme"/> by deriving <see cref="ChartThemeToken"/> from
    /// <see cref="ResolvedTheme.Alias"/> and registering the scoped stylesheet in <paramref name="cache"/>.
    /// </summary>
    public void ApplyTheme(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, in ChartThemeTokenPatch patch = default)
    {
        var token = ChartThemeToken.FromAlias(theme.Alias, in patch);
        ApplyTheme(arena, in theme, in token, cache, patch.GetHash());
    }

    /// <summary>
    /// Creates a declarative <see cref="UiNode"/> wrapping a pure C# <see cref="ChartCanvasBase"/>
    /// inside a C+D <see cref="ChartContainer"/> card.
    /// </summary>
    public static UiComponentNode<ChartContainer> Wrap(
        ChartCanvasBase chart,
        string? title = null,
        string? subtitle = null,
        bool bordered = true)
    {
        ArgumentNullException.ThrowIfNull(chart);
        return Ui.Component(() => new ChartContainer
            {
                Title = title ?? chart.Title ?? string.Empty,
                Subtitle = subtitle ?? string.Empty,
                Bordered = bordered
            })
            .Children(Ui.Component(chart));
    }
}
