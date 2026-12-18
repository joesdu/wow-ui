using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Team directory management block (<c>ArcTeamMembersBlock.wowui</c> + <c>ArcTeamMembersBlock.wowui.cs</c>)
/// combining an email invite bar with validation, live presence avatars, role badges, and remove actions.
/// </summary>
public partial class ArcTeamMembersBlock
{
    private readonly ArcScopedState<string?> _inviteFeedback = new(null);
    private readonly ArcScopedState<bool> _inviteError = new(false);

    private IReadOnlyList<ArcTeamMember> SafeMembers => Members ?? Array.Empty<ArcTeamMember>();
    private string? InviteFeedback => _inviteFeedback.Value;
    private bool HasInviteError => _inviteError.Value;

    /// <summary>Validates <see cref="InviteEmail"/>, clears the input, and invokes <see cref="OnInvite"/>.</summary>
    public bool Invite()
    {
        var email = (InviteEmail ?? string.Empty).Trim();
        if (!ArcBlockHelpers.IsValidEmail(email))
        {
            _inviteError.Value = true;
            _inviteFeedback.Value = "Enter a valid email address (for example, teammate@company.com).";
            return false;
        }

        _inviteError.Value = false;
        _inviteFeedback.Value = $"Invitation dispatched to {email}.";
        InviteEmail = string.Empty;
        OnInvite?.Invoke(email);
        return true;
    }

    /// <summary>Invokes <see cref="OnRemoveMember"/> when <paramref name="member"/> permits removal.</summary>
    public void RemoveMember(ArcTeamMember member)
    {
        ArgumentNullException.ThrowIfNull(member);
        if (!member.CanRemove) return;
        OnRemoveMember?.Invoke(member);
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _inviteFeedback.Attach(ref disposables);
        _inviteError.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = SafeMembers.Count;
            SyncSemantics(arena, rootNode);
        }, scheduler));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        var countText = string.Create(CultureInfo.InvariantCulture, $"{SafeMembers.Count} members");
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.List,
            name: "Team Members",
            value: countText);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var token = ArcBlockToken.FromTheme(in theme, config, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    private void HandleInviteEmailChange(string next)
    {
        InviteEmail = next;
        if (_inviteError.Peek())
        {
            _inviteError.Value = false;
            _inviteFeedback.Value = null;
        }
    }

    private void HandleInviteClick()
    {
        _ = Invite();
    }

    private void HandleInviteSubmit(string value)
    {
        _ = value;
        _ = Invite();
    }
}
