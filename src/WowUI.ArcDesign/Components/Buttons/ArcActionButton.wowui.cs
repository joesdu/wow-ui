using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Compact icon-first action button (<c>ArcActionButton.wowui</c> + <c>ArcActionButton.wowui.cs</c>)
/// with optional label, tooltip metadata, active pressed styling, variants, and keyboard activation.
/// </summary>
public partial class ArcActionButton
{
    /// <summary>True when either <see cref="Disabled"/> or the ambient <see cref="ArcThemeProvider"/> is disabled.</summary>
    public bool EffectiveDisabled => Disabled || AmbientDisabled;

    private float ResolvedIconSize => Size switch
    {
        ArcControlSize.Small => 14f,
        ArcControlSize.Large => 20f,
        _ => 16f
    };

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
            if (!arena.IsAlive(rootNode)) return;
            var name = !string.IsNullOrEmpty(Label) ? Label : Tooltip;
            ApplyRootSemantics(
                arena,
                rootNode,
                role: SemanticsRole.Button,
                name: name,
                helpText: Tooltip,
                isEnabled: !EffectiveDisabled,
                isFocusable: !EffectiveDisabled,
                isChecked: Active ? true : null);
        }, scheduler));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var patch = config?.GlobalTokenOverride ?? default;
        var token = ArcButtonToken.FromAlias(theme.Alias, in patch);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patch.GetHash());
    }

    private void HandleClick()
    {
        if (EffectiveDisabled) return;
        OnClick?.Invoke();
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        if (EffectiveDisabled) return;
        var key = (VirtualKey)evt.KeyCode;
        if (key is VirtualKey.Enter or VirtualKey.Space)
        {
            evt.PreventDefault();
            OnClick?.Invoke();
        }
    }
}
