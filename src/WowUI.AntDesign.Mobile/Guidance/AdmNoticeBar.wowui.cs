using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Mobile;

/// <summary>Semantic banner color preset for <see cref="AdmNoticeBar"/>.</summary>
public enum AdmNoticeBarColor : byte
{
    /// <summary>Neutral gray notice bar.</summary>
    Default = 0,

    /// <summary>Amber alert banner.</summary>
    Alert = 1,

    /// <summary>Danger/error banner.</summary>
    Error = 2,

    /// <summary>Primary blue informational banner.</summary>
    Info = 3
}

/// <summary>
/// Ant Design Mobile v5 NoticeBar announcement banner (C+D <c>@component</c>) with semantic color presets,
/// extra slot, and close button dismissal.
/// </summary>
public partial class AdmNoticeBar
{
    /// <summary>Reactive dismissal flag set to true once <see cref="Close"/> is invoked.</summary>
    public Signal<bool> Dismissed { get; } = new(false);

    /// <inheritdoc />
    public override ComponentStyleKey EffectiveStyleKey => StyleKey;

    private AdmIconName ResolveIconName() => Color switch
    {
        AdmNoticeBarColor.Error => AdmIconName.CloseCircleFill,
        AdmNoticeBarColor.Alert => AdmIconName.ExclamationCircleFill,
        _ => AdmIconName.InformationCircleFill
    };

    /// <summary>Dismisses the notice bar and raises <see cref="OnClose"/>.</summary>
    public void Close()
    {
        if (Dismissed.Value)
        {
            return;
        }

        Dismissed.Value = true;
        OnClose?.Invoke();
    }

    /// <summary>Re-shows a previously dismissed notice bar.</summary>
    public void Reset() => Dismissed.Value = false;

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
            defaultRole: SemanticsRole.Group,
            defaultNameGetter: () => Content,
            helpTextGetter: () => !string.IsNullOrEmpty(Extra)
                ? Extra
                : (Color != AdmNoticeBarColor.Default ? Color.ToString() : null),
            hiddenGetter: () => Dismissed.Value);
    }
}
