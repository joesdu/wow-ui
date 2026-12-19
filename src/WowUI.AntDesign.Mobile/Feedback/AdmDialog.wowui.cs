using WowUI.Core;
using WowUI.Style;

namespace WowUI.AntDesign.Mobile;

/// <summary>Action button descriptor used by <see cref="AdmDialog"/> and <see cref="AdmModal"/>.</summary>
public sealed record AdmDialogAction(
    string Key,
    string Text,
    bool Danger = false,
    bool Bold = false,
    bool Disabled = false,
    bool Primary = false,
    Action? OnClick = null);

/// <summary>
/// Ant Design Mobile v5 Dialog centered alert/confirm popup (C+D <c>@component</c>) with localized
/// Confirm/Cancel defaults and custom action row support.
/// </summary>
public partial class AdmDialog
{
    private static readonly AdmDialogAction[] EmptyActions = [];

    /// <inheritdoc />
    public override ComponentStyleKey EffectiveStyleKey => StyleKey;

    private bool HasCustomActions() => Actions is { Count: > 0 };

    private IReadOnlyList<AdmDialogAction> GetCustomActions() => Actions ?? EmptyActions;

    private bool ShowCancelButton() => !string.IsNullOrEmpty(CancelText) || OnCancel is not null;

    private string ResolveConfirmText() => !string.IsNullOrEmpty(ConfirmText) ? ConfirmText! : ResolvedConfig.Strings.Confirm;

    private string ResolveCancelText() => !string.IsNullOrEmpty(CancelText) ? CancelText! : ResolvedConfig.Strings.Cancel;

    /// <summary>Confirms the dialog, invoking <see cref="OnConfirm"/> and closing when <see cref="CloseOnAction"/> is true.</summary>
    public void Confirm()
    {
        OnConfirm?.Invoke();
        if (CloseOnAction)
        {
            Close();
        }
    }

    /// <summary>Cancels the dialog, invoking <see cref="OnCancel"/> and closing.</summary>
    public void Cancel()
    {
        OnCancel?.Invoke();
        Close();
    }

    /// <summary>Invokes a custom dialog action button.</summary>
    public void InvokeCustomAction(AdmDialogAction action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (action.Disabled) return;

        var list = GetCustomActions();
        var index = -1;
        for (var i = 0; i < list.Count; i++)
        {
            if (string.Equals(list[i].Key, action.Key, StringComparison.Ordinal))
            {
                index = i;
                break;
            }
        }

        action.OnClick?.Invoke();
        OnAction?.Invoke(action, index);
        if (CloseOnAction)
        {
            Close();
        }
    }

    /// <summary>Closes the dialog and raises <see cref="OnClose"/>.</summary>
    public void Close()
    {
        if (!Visible) return;
        Visible = false;
        OnClose?.Invoke();
    }

    private void HandleMaskClick()
    {
        if (CloseOnMaskClick)
        {
            Close();
        }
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
            defaultRole: SemanticsRole.Dialog,
            defaultNameGetter: () => Title ?? Content ?? "Dialog",
            helpTextGetter: () => Title is not null ? Content : null,
            hiddenGetter: () => !Visible);
    }
}
