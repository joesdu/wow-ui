using WowUI.Core;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Visual type of <see cref="AntFloatButton"/> aligned with Ant Design v5.</summary>
public enum AntFloatButtonType : byte
{
    Default = 0,
    Primary = 1
}

/// <summary>Corner geometry of <see cref="AntFloatButton"/> aligned with Ant Design v5.</summary>
public enum AntFloatButtonShape : byte
{
    Circle = 0,
    Square = 1
}

/// <summary>
/// Ant Design v5 FloatButton (<c>AntFloatButton.wowui</c> + <c>AntFloatButton.wowui.cs</c>)
/// supporting Default/Primary styles, Circle/Square shapes, native vector icon, description, badge, and keyboard activation.
/// </summary>
public partial class AntFloatButton
{
    private AntIcon? _iconRef;

    /// <summary>Mounted icon child component, if rendered.</summary>
    public AntIcon? IconRef => _iconRef;

    /// <summary>Optional hyperlink target metadata.</summary>
    public string? Href { get; set; }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var label = !string.IsNullOrEmpty(Description)
            ? Description
            : (!string.IsNullOrEmpty(Tooltip) ? Tooltip : (Icon != AntIconName.None ? Icon.ToString() : "Float Button"));
        ApplyRootSemantics(ctx.Arena, rootNode, role: SemanticsRole.Button, name: label, isFocusable: true);
        BindConfigThemeIfPresent(ctx.Arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ConfigProvider? config)
    {
        var token = FloatButtonToken.FromAlias(theme.Alias);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, 0u);
    }

    private void HandleClick(RoutedEvent evt)
    {
        if (Disabled)
        {
            evt.StopImmediatePropagation();
            return;
        }
        OnClick?.Invoke();
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        if (Disabled) return;
        var key = (VirtualKey)evt.KeyCode;
        if (key is VirtualKey.Enter or VirtualKey.Space)
        {
            evt.PreventDefault();
            OnClick?.Invoke();
        }
    }
}
