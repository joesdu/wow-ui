using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Stateful two-state swap button (<c>ArcActionSwap.wowui</c> + <c>ArcActionSwap.wowui.cs</c>)
/// alternating between <see cref="PrimaryIcon"/>/<see cref="PrimaryLabel"/> and
/// <see cref="AlternateIcon"/>/<see cref="AlternateLabel"/> (e.g. Play/Pause, Copy/Check, Favorite/Unfavorite).
/// </summary>
public partial class ArcActionSwap
{
    /// <summary>True when either <see cref="Disabled"/> or the ambient <see cref="ArcThemeProvider"/> is disabled.</summary>
    public bool EffectiveDisabled => Disabled || AmbientDisabled;

    /// <summary>Currently displayed icon for the active swap state.</summary>
    public ArcIconName ActiveIcon => Swapped ? AlternateIcon : PrimaryIcon;

    /// <summary>Currently displayed label for the active swap state.</summary>
    public string ActiveLabel => Swapped
        ? (string.IsNullOrEmpty(AlternateLabel) ? PrimaryLabel : AlternateLabel)
        : PrimaryLabel;

    private float ResolvedIconSize => Size switch
    {
        ArcControlSize.Small => 14f,
        ArcControlSize.Large => 18f,
        _ => 16f
    };

    /// <summary>Toggles <see cref="Swapped"/> when enabled and raises <see cref="OnToggle"/>.</summary>
    public bool Toggle()
    {
        if (EffectiveDisabled) return false;
        var next = !Swapped;
        Swapped = next;
        OnToggle?.Invoke(next);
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
            ApplyRootSemantics(
                arena,
                rootNode,
                role: SemanticsRole.Button,
                name: string.IsNullOrEmpty(ActiveLabel) ? "Action Swap" : ActiveLabel,
                isEnabled: !EffectiveDisabled,
                isFocusable: !EffectiveDisabled,
                isChecked: Swapped);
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

    private void HandleClick() => _ = Toggle();

    private void HandleKeyDown(RoutedEvent evt)
    {
        if (EffectiveDisabled) return;
        var key = (VirtualKey)evt.KeyCode;
        if (key is VirtualKey.Enter or VirtualKey.Space)
        {
            evt.PreventDefault();
            _ = Toggle();
        }
    }
}
