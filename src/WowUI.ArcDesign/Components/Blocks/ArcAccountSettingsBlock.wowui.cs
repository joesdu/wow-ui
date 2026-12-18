using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Categorized account settings page block (<c>ArcAccountSettingsBlock.wowui</c> + <c>ArcAccountSettingsBlock.wowui.cs</c>)
/// organizing Profile, Preferences (Compact UI / Dark Mode), and Notifications sections with dirty tracking
/// and a Save / Reset action bar.
/// </summary>
public partial class ArcAccountSettingsBlock
{
    private readonly ArcScopedState<bool> _justSaved = new(false);

    private string _baselineDisplayName = string.Empty;
    private string _baselineEmail = string.Empty;
    private string _baselineRole = string.Empty;
    private bool _baselineEmailNotifications;
    private bool _baselineCompactUi;
    private bool _baselineDarkMode;

    private string ResolvedDisplayName => string.IsNullOrWhiteSpace(DisplayName) ? "Unnamed User" : DisplayName;

    private bool HasJustSaved => _justSaved.Value;

    private string StatusSummary => Dirty
        ? "You have unsaved changes."
        : (_justSaved.Value ? "All account preferences saved." : "All settings are up to date.");

    /// <summary>Commits the current settings as the clean baseline, clears <see cref="Dirty"/>, and invokes <see cref="OnSave"/>.</summary>
    public void Save()
    {
        CaptureBaseline();
        Dirty = false;
        _justSaved.Value = true;
        OnSave?.Invoke();
    }

    /// <summary>Restores settings to the last saved baseline, clears <see cref="Dirty"/>, and invokes <see cref="OnReset"/>.</summary>
    public void Reset()
    {
        DisplayName = _baselineDisplayName;
        Email = _baselineEmail;
        Role = _baselineRole;
        EmailNotifications = _baselineEmailNotifications;
        CompactUi = _baselineCompactUi;
        DarkMode = _baselineDarkMode;
        Dirty = false;
        _justSaved.Value = false;
        OnReset?.Invoke();
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _justSaved.Attach(ref disposables);
        CaptureBaseline();
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = DisplayName;
            _ = Dirty;
            SyncSemantics(arena, rootNode);
        }, scheduler));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: "Account Settings",
            value: ResolvedDisplayName,
            helpText: StatusSummary);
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

    private void CaptureBaseline()
    {
        _baselineDisplayName = DisplayName ?? string.Empty;
        _baselineEmail = Email ?? string.Empty;
        _baselineRole = Role ?? string.Empty;
        _baselineEmailNotifications = EmailNotifications;
        _baselineCompactUi = CompactUi;
        _baselineDarkMode = DarkMode;
    }

    private void MarkEdited()
    {
        _justSaved.Value = false;
        Dirty = true;
    }

    private void HandleDisplayNameChange(string next)
    {
        DisplayName = next;
        MarkEdited();
    }

    private void HandleEmailChange(string next)
    {
        Email = next;
        MarkEdited();
    }

    private void HandleRoleChange(string next)
    {
        Role = next;
        MarkEdited();
    }

    private void HandleCompactChange(bool next)
    {
        CompactUi = next;
        MarkEdited();
    }

    private void HandleDarkModeChange(bool next)
    {
        DarkMode = next;
        MarkEdited();
    }

    private void HandleNotificationsChange(bool next)
    {
        EmailNotifications = next;
        MarkEdited();
    }
}
