using WowUI.Core;
using WowUI.Style;

namespace WowUI.AntDesign.Mobile;

/// <summary>Action descriptor displayed inside <see cref="AdmActionSheet"/>.</summary>
public sealed record AdmActionSheetAction(
    string Key,
    string Text,
    string? Description = null,
    bool Danger = false,
    bool Bold = false,
    bool Disabled = false,
    Action? OnClick = null);

/// <summary>
/// Ant Design Mobile v5 ActionSheet bottom modal menu (C+D <c>@component</c>) with extra header text,
/// danger/bold/disabled actions, cancel footer, and bottom safe-area spacing.
/// </summary>
public partial class AdmActionSheet
{
    private static readonly AdmActionSheetAction[] EmptyActions = [];

    /// <inheritdoc />
    public override ComponentStyleKey EffectiveStyleKey => StyleKey;

    private IReadOnlyList<AdmActionSheetAction> GetActions() => Actions ?? EmptyActions;

    /// <summary>Invokes an action item (guarding disabled actions) and optionally closes the sheet.</summary>
    public void SelectAction(AdmActionSheetAction action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (action.Disabled)
        {
            return;
        }

        var list = GetActions();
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

    /// <summary>Closes the action sheet and raises <see cref="OnClose"/>.</summary>
    public void Close()
    {
        if (!Visible)
        {
            return;
        }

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
            defaultNameGetter: () => Extra ?? "ActionSheet",
            hiddenGetter: () => !Visible);
    }
}
