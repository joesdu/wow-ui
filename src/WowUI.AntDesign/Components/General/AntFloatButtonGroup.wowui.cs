using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Trigger interaction for <see cref="AntFloatButtonGroup"/>.</summary>
public enum AntFloatButtonGroupTrigger : byte
{
    None = 0,
    Click = 1,
    Hover = 2
}

/// <summary>Expansion direction of <see cref="AntFloatButtonGroup"/> items relative to the trigger button.</summary>
public enum AntFloatButtonPlacement : byte
{
    Top = 0,
    Bottom = 1,
    Left = 2,
    Right = 3
}

/// <summary>
/// Ant Design v5 FloatButton.Group (<c>AntFloatButtonGroup.wowui</c> + <c>AntFloatButtonGroup.wowui.cs</c>)
/// supporting static stacked groups as well as Click/Hover collapsible menu groups in 4 directions.
/// </summary>
public partial class AntFloatButtonGroup
{
    private readonly ScopedState<bool> _uncontrolledOpen = new(false);

    /// <summary>Effective open state (respects controlled <see cref="Open"/> when supplied).</summary>
    public bool IsGroupOpen => Open ?? _uncontrolledOpen.Value;

    private string PlacementName => Placement switch
    {
        AntFloatButtonPlacement.Bottom => "bottom",
        AntFloatButtonPlacement.Left => "left",
        AntFloatButtonPlacement.Right => "right",
        _ => "top"
    };

    /// <summary>Programmatically sets or toggles the menu open state.</summary>
    public void SetOpen(bool open)
    {
        if (!Open.HasValue)
        {
            _uncontrolledOpen.Value = open;
        }
        OnOpenChange?.Invoke(open);
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _uncontrolledOpen.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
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

    private void HandleTriggerClick()
    {
        if (Trigger == AntFloatButtonGroupTrigger.Click)
        {
            SetOpen(!IsGroupOpen);
        }
    }

    private void HandlePointerEnter()
    {
        if (Trigger == AntFloatButtonGroupTrigger.Hover)
        {
            SetOpen(true);
        }
    }

    private void HandlePointerLeave()
    {
        if (Trigger == AntFloatButtonGroupTrigger.Hover)
        {
            SetOpen(false);
        }
    }
}
