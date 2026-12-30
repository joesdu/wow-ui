using WowUI.Controls;
using WowUI.Core;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Ant Design v5 Dropdown.Button split button (<c>AntDropdownButton.wowui</c> + <c>AntDropdownButton.wowui.cs</c>).</summary>
public partial class AntDropdownButton
{
    /// <summary>Menu items displayed when clicking the dropdown arrow button.</summary>
    public IReadOnlyList<AntMenuItem> MenuItems
    {
        get;
        set
        {
            field = value ?? [];
            if (DropdownRef is not null) DropdownRef.MenuItems = field;
        }
    } = [];

    /// <summary>Optional external <see cref="PortalOverlayManager"/> forwarded to the inner <see cref="AntDropdown"/>.</summary>
    public PortalOverlayManager? OverlayManager
    {
        get;
        set
        {
            field = value;
            if (DropdownRef is not null) DropdownRef.OverlayManager = value;
        }
    }

    /// <summary>Optional viewport rectangle forwarded to the inner <see cref="AntDropdown"/>.</summary>
    public LayoutRect ViewportRect
    {
        get;
        set
        {
            field = value;
            if (DropdownRef is not null) DropdownRef.ViewportRect = value;
        }
    }

    /// <summary>Inner dropdown component reference.</summary>
    public AntDropdown? DropdownRef { get; private set; }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables) => AttachArena(ctx.Arena);

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        if (DropdownRef is not null)
        {
            DropdownRef.MenuItems = MenuItems;
            if (OverlayManager is not null)
            {
                DropdownRef.OverlayManager = OverlayManager;
            }
            DropdownRef.ViewportRect = ViewportRect;
        }
        BindConfigThemeIfPresent(ctx.Arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config)
    {
        var token = DropdownToken.FromAlias(theme.Alias);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, 0u);
    }
}
