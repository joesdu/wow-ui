using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Mobile;

/// <summary>
/// Descriptor item for <see cref="AdmTabBar"/> supporting key, label, vector icon, badge text/dot, and active state.
/// </summary>
public sealed class AdmTabBarItem : AdmComponentBase
{
    /// <summary>Scoped style key for <see cref="AdmTabBarItem"/>.</summary>
    public static readonly ComponentStyleKey ComponentKey = ComponentStyleKey.Register("WowUI.AntDesign.Mobile.AdmTabBarItem");

    private string _key = string.Empty;
    private string? _title;
    private AdmIconName? _icon;
    private string? _badge;
    private bool _badgeDot;
    private bool _active;

    /// <summary>Creates an empty <see cref="AdmTabBarItem"/>.</summary>
    public AdmTabBarItem()
    {
    }

    /// <summary>Creates a configured <see cref="AdmTabBarItem"/> descriptor.</summary>
    public AdmTabBarItem(string key, string? title = null, AdmIconName? icon = null, string? badge = null, bool badgeDot = false)
    {
        _key = key ?? string.Empty;
        _title = title;
        _icon = icon;
        _badge = badge;
        _badgeDot = badgeDot;
    }

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ComponentKey;

    /// <summary>Unique identifier for this tab bar item.</summary>
    public string Key { get => _key; set => _key = value ?? string.Empty; }

    /// <summary>Label text rendered beneath the tab icon.</summary>
    public string? Title { get => _title; set => _title = value; }

    /// <summary>Optional built-in mobile vector icon.</summary>
    public AdmIconName? Icon { get => _icon; set => _icon = value; }

    /// <summary>Optional text badge (e.g. unread count).</summary>
    public string? Badge { get => _badge; set => _badge = value; }

    /// <summary>When true, displays a compact red notification dot.</summary>
    public bool BadgeDot { get => _badgeDot; set => _badgeDot = value; }

    /// <summary>Whether this standalone tab item is currently active.</summary>
    public bool Active { get => _active; set => _active = value; }

    /// <summary>Optional click callback invoked when tapped in standalone slot mode.</summary>
    public Action<string>? OnSelect { get; set; }

    /// <inheritdoc />
    protected override void BuildAdmStyles(StyleSheetBuilder css, in AdmThemeToken token)
    {
        css.Rule(".adm-tab-bar-standalone-item")
           .FlexColumn()
           .JustifyCenter()
           .AlignCenter()
           .FlexGrow(1f)
           .Gap(2f)
           .Color(token.ColorWeak);
        css.Rule(".adm-tab-bar-standalone-item-active")
           .Color(token.ColorPrimary);
    }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var root = Ui.Button()
            .Class("adm-tab-bar-standalone-item")
            .ClassWhen("adm-tab-bar-standalone-item-active", () => Active)
            .OnClick(() => OnSelect?.Invoke(Key))
            .Children(b =>
            {
                if (Icon.HasValue)
                {
                    b.Component(() => new AdmIcon { Name = Icon.Value, Size = 22f });
                }
                if (!string.IsNullOrEmpty(Title))
                {
                    b.Text(Title);
                }
                b.Slot();
            });

        return ConfigureRoot(root, defaultRole: SemanticsRole.TabItem, defaultNameGetter: () => Title ?? Key);
    }
}

/// <summary>
/// Ant Design Mobile v5 TabBar bottom navigation bar (50dp height, safe-area support, badges, and reactive selection).
/// </summary>
public partial class AdmTabBar
{
    private static readonly AdmTabBarItem[] EmptyItems = [];

    /// <inheritdoc />
    public override ComponentStyleKey EffectiveStyleKey => StyleKey;

    private IReadOnlyList<AdmTabBarItem> GetItems() => Items ?? EmptyItems;

    /// <summary>Selects the tab identified by <paramref name="key"/> and invokes <see cref="OnChange"/>.</summary>
    public void SelectItem(string key)
    {
        if (string.Equals(ActiveKey, key, StringComparison.Ordinal))
        {
            return;
        }

        ActiveKey = key;
        OnChange?.Invoke(key);
    }

    /// <inheritdoc />
    public override void ApplyTheme(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);

        var token = ResolveThemeToken(in theme, out var patchHash);
        var sheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
        if (sheet is not null)
        {
            ActiveStyleSheet = sheet;
            var root = ActiveRootNode;
            if (!root.IsNone && arena.IsAlive(root))
            {
                StyleResolver.ResolveTree(arena, root);
            }
        }
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        InitializeAdmRoot(
            ctx.Arena,
            rootNode,
            ref disposables,
            defaultRole: SemanticsRole.Tab,
            defaultNameGetter: () => "TabBar");
    }
}
