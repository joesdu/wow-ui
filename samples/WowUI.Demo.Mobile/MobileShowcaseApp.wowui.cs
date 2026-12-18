using WowUI.AntDesign.Mobile;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.Demo.Mobile;

/// <summary>
/// Native mobile showcase application authored purely with <c>WowUI.AntDesign.Mobile</c> components
/// (<see cref="AdmNavBar"/>, <see cref="AdmNoticeBar"/>, <see cref="AdmCard"/>, <see cref="AdmButton"/>,
/// <see cref="AdmTag"/>, <see cref="AdmBadge"/>, <see cref="AdmList"/>, <see cref="AdmSwitch"/>,
/// and <see cref="AdmTabBar"/>) with zero dependency on desktop <c>WowUI.AntDesign</c>.
/// </summary>
public partial class MobileShowcaseApp
{
    private readonly AdmTabBarItem[] _tabItems =
    [
        new("home", "Home", AdmIconName.AppOutline),
        new("components", "Components", AdmIconName.UnorderedListOutline, badge: "69"),
        new("profile", "Profile", AdmIconName.UserOutline, badgeDot: true)
    ];

    /// <summary>Reactive counter incremented when the primary mobile CTA button is tapped.</summary>
    public Signal<int> ClickCount { get; } = new(0);

    /// <summary>Reactive theme status line updated by <see cref="MobileShowcaseHost"/>.</summary>
    public Signal<string> LiveThemeText { get; } = new("Theme: AntD Mobile Light");

    /// <summary>Reactive platform/backend/safe-area telemetry line updated each rendered frame.</summary>
    public Signal<string> TelemetryLine { get; } = new("Mobile Ready");

    /// <summary>Reactive indicator tracking whether Ant Design Mobile Dark theme is currently active.</summary>
    public Signal<bool> IsDarkTheme { get; } = new(false);

    /// <summary>Reactive active tab key bound to the bottom <see cref="AdmTabBar"/>.</summary>
    public Signal<string> ActiveTab { get; } = new("home");

    /// <summary>Bottom navigation tab definitions rendered by <see cref="AdmTabBar"/>.</summary>
    public IReadOnlyList<AdmTabBarItem> TabItems => _tabItems;

    /// <summary>Callback invoked when the user requests a Light/Dark theme switch.</summary>
    public Action? OnToggleTheme { get; set; }

    /// <summary>Increments <see cref="ClickCount"/> by one.</summary>
    public void HandleIncrement()
    {
        ClickCount.Value++;
    }

    /// <summary>Forwards a theme switch request to <see cref="OnToggleTheme"/>.</summary>
    public void HandleToggleTheme()
    {
        OnToggleTheme?.Invoke();
    }

    /// <summary>
    /// Applies <paramref name="theme"/> to this showcase root stylesheet and propagates the mobile
    /// <see cref="AdmThemeToken"/> theme across all mounted <c>WowUI.AntDesign.Mobile</c> child components.
    /// </summary>
    public void ApplyTheme(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);

        var alias = theme.Alias;
        var token = AdmThemeToken.FromAlias(in alias);
        ApplyTheme(arena, in theme, in token, cache, 0u);
        AdmThemeRegistry.ApplyThemeTree(this, arena, in theme, cache);
    }

    private string ActiveTabLabel() => ActiveTab.Value switch
    {
        "components" => "69 Mobile Controls",
        "profile" => "AOT + Impeller",
        _ => "AntD Mobile v5"
    };

    private void HandleDarkSwitchChange(bool next)
    {
        if (next != IsDarkTheme.Value)
        {
            OnToggleTheme?.Invoke();
        }
    }

    private void HandleTabChange(string key)
    {
        ActiveTab.Value = key;
    }

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        try
        {
            base.Dispose(disposing);
        }
        finally
        {
            if (disposing)
            {
                for (var i = 0; i < _tabItems.Length; i++)
                {
                    _tabItems[i].Dispose();
                }
            }
        }
    }
}
