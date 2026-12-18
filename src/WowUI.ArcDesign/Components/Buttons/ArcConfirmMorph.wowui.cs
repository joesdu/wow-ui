using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Two-step inline confirmation button (<c>ArcConfirmMorph.wowui</c> + <c>ArcConfirmMorph.wowui.cs</c>)
/// morphing from an initial prompt button (e.g. "Delete") into Confirm / Cancel inline controls,
/// with Escape cancellation and keyboard/pointer support.
/// </summary>
public partial class ArcConfirmMorph
{
    /// <summary>True when either <see cref="Disabled"/> or the ambient <see cref="ArcThemeProvider"/> is disabled.</summary>
    public bool EffectiveDisabled => Disabled || AmbientDisabled;

    private float ResolvedIconSize => Size switch
    {
        ArcControlSize.Small => 13f,
        ArcControlSize.Large => 18f,
        _ => 15f
    };

    /// <summary>Enters the confirmation state when enabled.</summary>
    public bool BeginConfirm()
    {
        if (EffectiveDisabled || Confirming) return false;
        Confirming = true;
        return true;
    }

    /// <summary>Commits the confirmation action, resets <see cref="Confirming"/>, and invokes <see cref="OnConfirm"/>.</summary>
    public bool Confirm()
    {
        if (EffectiveDisabled) return false;
        Confirming = false;
        OnConfirm?.Invoke();
        return true;
    }

    /// <summary>Cancels the pending confirmation, resets <see cref="Confirming"/>, and invokes <see cref="OnCancel"/>.</summary>
    public bool Cancel()
    {
        if (!Confirming) return false;
        Confirming = false;
        OnCancel?.Invoke();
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
                role: SemanticsRole.Group,
                name: Confirming ? ConfirmText : PromptText,
                isEnabled: !EffectiveDisabled);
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

    private void HandlePromptClick() => _ = BeginConfirm();
    private void HandleConfirmClick() => _ = Confirm();
    private void HandleCancelClick() => _ = Cancel();

    private void HandleKeyDown(RoutedEvent evt)
    {
        if (EffectiveDisabled) return;
        if ((VirtualKey)evt.KeyCode == VirtualKey.Escape && Confirming)
        {
            evt.PreventDefault();
            _ = Cancel();
        }
    }
}
