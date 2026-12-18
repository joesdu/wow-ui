using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Arc Design checkbox (<c>ArcCheckbox.wowui</c> + <c>ArcCheckbox.wowui.cs</c>) with crisp AntD-aligned
/// <c>RadiusSM</c> (<c>4px</c>) box geometry, <see cref="Checked"/>, <see cref="Indeterminate"/>,
/// <see cref="Disabled"/>, <see cref="Label"/>, <see cref="Description"/>, <see cref="Size"/>,
/// Space/Click toggling, and <see cref="SemanticsRole.CheckBox"/> accessibility.
/// </summary>
public partial class ArcCheckbox
{
    /// <summary>True when either <see cref="Disabled"/> or the ambient <see cref="ArcThemeProvider"/> is disabled.</summary>
    public bool EffectiveDisabled => Disabled || AmbientDisabled;

    private float ResolvedGlyphSize => Size switch
    {
        ArcControlSize.Small => 10f,
        ArcControlSize.Large => 14f,
        _ => 12f
    };

    /// <summary>Toggles <see cref="Checked"/> (clearing <see cref="Indeterminate"/>) when enabled and raises <see cref="OnChange"/>.</summary>
    public bool Toggle()
    {
        if (EffectiveDisabled) return false;
        Indeterminate = false;
        var next = !Checked;
        Checked = next;
        OnChange?.Invoke(next);
        return true;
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
            if (!arena.IsAlive(rootNode)) return;
            var help = Indeterminate && !Checked
                ? "Indeterminate"
                : (string.IsNullOrEmpty(Description) ? null : Description);
            ApplyRootSemantics(
                arena,
                rootNode,
                role: SemanticsRole.CheckBox,
                name: string.IsNullOrEmpty(Label) ? "Checkbox" : Label,
                helpText: help,
                isEnabled: !EffectiveDisabled,
                isFocusable: !EffectiveDisabled,
                isChecked: Checked);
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
        var token = ArcToggleToken.FromAlias(theme.Alias, in patch);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patch.GetHash());
    }

    private void HandleClick(RoutedEvent evt)
    {
        if (EffectiveDisabled) return;
        evt.StopPropagation();
        _ = Toggle();
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        if (EffectiveDisabled) return;
        if ((VirtualKey)evt.KeyCode == VirtualKey.Space)
        {
            evt.PreventDefault();
            _ = Toggle();
        }
    }
}
