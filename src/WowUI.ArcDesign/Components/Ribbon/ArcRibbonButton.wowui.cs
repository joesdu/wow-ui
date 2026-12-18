using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Office Ribbon command button (<c>ArcRibbonButton.wowui</c> + <c>ArcRibbonButton.wowui.cs</c>)
/// supporting <see cref="ArcRibbonButtonSize.Large"/> (vertical stacked icon+label) and
/// <see cref="ArcRibbonButtonSize.Small"/> (horizontal icon+label), toggle active state, disabled state,
/// and optional dropdown chevron indicator.
/// </summary>
public partial class ArcRibbonButton
{
    /// <summary>Effective disabled state combining <see cref="Disabled"/> and ambient theme context.</summary>
    public bool EffectiveDisabled => Disabled || AmbientDisabled;

    private float IconSizePx => Size == ArcRibbonButtonSize.Large ? 20f : 14f;

    /// <summary>Programmatically invokes this button's command when enabled.</summary>
    public void Trigger()
    {
        if (EffectiveDisabled) return;
        OnClick?.Invoke();
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;
        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Label;
            _ = Active;
            _ = Disabled;
            _ = Dropdown;
            SyncSemantics(arena, rootNode);
        }, scheduler));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var token = ArcRibbonToken.FromTheme(in theme, config, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        var disabled = EffectiveDisabled;
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Button,
            name: string.IsNullOrEmpty(Label) ? "Ribbon button" : Label,
            value: Dropdown ? "dropdown" : null,
            isEnabled: !disabled,
            isFocusable: !disabled,
            isChecked: Active);
    }

    private void HandleClick() => Trigger();

    private void HandleKeyDown(RoutedEvent evt)
    {
        if (EffectiveDisabled) return;
        var key = (VirtualKey)evt.KeyCode;
        if (key == VirtualKey.Enter || key == VirtualKey.Space)
        {
            Trigger();
            evt.PreventDefault();
            evt.StopPropagation();
        }
    }
}
