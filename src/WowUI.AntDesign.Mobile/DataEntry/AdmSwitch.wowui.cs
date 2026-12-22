using WowUI.Core;
using WowUI.Platform.Abstractions;
using WowUI.Style;

namespace WowUI.AntDesign.Mobile;

/// <summary>
/// Ant Design Mobile v5 Switch toggle component (C+D <c>@component</c>) with iOS-inspired 51x31dp capsule geometry,
/// checked/unchecked labels, loading state, and <see cref="SemanticsRole.CheckBox"/> accessibility.
/// </summary>
public partial class AdmSwitch
{
    /// <inheritdoc />
    public override ComponentStyleKey EffectiveStyleKey => StyleKey;

    /// <summary>Toggles <see cref="Checked"/> when neither disabled nor loading and raises <see cref="OnChange"/>.</summary>
    public void Toggle()
    {
        if (Disabled || Loading)
        {
            return;
        }

        var next = !Checked;
        Checked = next;
        _ = MobileHapticsAmbient.Trigger(MountedArena, MobileHapticFeedbackKind.Selection);
        OnChange?.Invoke(next);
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
            defaultRole: SemanticsRole.CheckBox,
            defaultNameGetter: () => Checked ? (CheckedText ?? "On") : (UncheckedText ?? "Off"),
            checkedGetter: () => Checked,
            enabledGetter: () => !Disabled && !Loading);
    }
}
