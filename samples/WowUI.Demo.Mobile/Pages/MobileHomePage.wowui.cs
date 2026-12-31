using WowUI.AntDesign.Mobile;
using WowUI.Core;
using WowUI.Style;

namespace WowUI.Demo.Mobile.Pages;

/// <summary>Home overview page: reactive signal counter, theme switch, and adaptive WindowInsets / SafeArea telemetry.</summary>
public partial class MobileHomePage : IThemeableComponent
{
    private MobileShowcaseApp Host => App ?? throw new InvalidOperationException("MobileHomePage requires App host.");

    /// <inheritdoc />
    public void ApplyTheme(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);

        var alias = theme.Alias;
        var token = AdmThemeToken.FromAlias(in alias);
        ApplyTheme(arena, in theme, in token, cache, 0u);
        var children = MountedChildren;
        for (var i = 0; i < children.Count; i++)
        {
            AdmThemeRegistry.ApplyThemeTree(children[i], arena, in theme, cache);
        }
    }

    private float ClickProgressPercent()
    {
        var count = Host.ClickCount.Value;
        return count <= 0 ? 0f : MathF.Min(100f, (((count - 1) % 10) + 1) * 10f);
    }

    private void HandleIncrement() => Host.HandleIncrement();
    private void HandleResetCounter() => Host.HandleResetCounter();
    private void HandleToggleTheme() => Host.HandleToggleTheme();
    private void HandleOpenDetail() => Host.OpenDetail("impeller");
    private void HandleOpenImmersive() => Host.OpenImmersiveDemo();
    private void HandleOpenHardwareLab() => Host.OpenHardwareLab("all");

    private void HandleDarkSwitchChange(bool next)
    {
        if (next != Host.IsDarkTheme.Value)
        {
            Host.HandleToggleTheme();
        }
    }
}
