using WowUI.Controls;
using WowUI.Core;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Ant Design v5 Dropdown.Button split button (<c>AntDropdownButton.wowui</c> + <c>AntDropdownButton.wowui.cs</c>).</summary>
public partial class AntDropdownButton
{
    private AntDropdown? _dropdownRef;

    /// <summary>Menu items displayed when clicking the dropdown arrow button.</summary>
    public IReadOnlyList<AntMenuItem> MenuItems { get; set; } = Array.Empty<AntMenuItem>();

    /// <summary>Optional external <see cref="PortalOverlayManager"/> forwarded to the inner <see cref="AntDropdown"/>.</summary>
    public PortalOverlayManager? OverlayManager { get; set; }

    /// <summary>Inner dropdown component reference.</summary>
    public AntDropdown? DropdownRef => _dropdownRef;

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables) => AttachArena(ctx.Arena);

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        if (_dropdownRef is not null)
        {
            _dropdownRef.MenuItems = MenuItems;
            _dropdownRef.OverlayManager = OverlayManager;
        }
        BindConfigThemeIfPresent(ctx.Arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config)
    {
        var token = DropdownToken.FromAlias(theme.Alias);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, 0u);
    }
}
