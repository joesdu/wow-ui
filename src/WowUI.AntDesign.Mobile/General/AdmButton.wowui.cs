using WowUI.Core;
using WowUI.Style;

namespace WowUI.AntDesign.Mobile;

/// <summary>Fill style variant for <see cref="AdmButton"/>.</summary>
public enum AdmButtonFill : byte
{
    /// <summary>Filled background button.</summary>
    Solid = 0,

    /// <summary>Outlined button with hairline border and transparent/surface background.</summary>
    Outline = 1,

    /// <summary>Borderless text-only button.</summary>
    None = 2
}

/// <summary>Semantic color variant for <see cref="AdmButton"/>.</summary>
public enum AdmButtonColor : byte
{
    /// <summary>Neutral default surface color.</summary>
    Default = 0,

    /// <summary>Brand primary accent color.</summary>
    Primary = 1,

    /// <summary>Positive/success semantic color.</summary>
    Success = 2,

    /// <summary>Caution/warning semantic color.</summary>
    Warning = 3,

    /// <summary>Destructive/danger semantic color.</summary>
    Danger = 4
}

/// <summary>Touch-first size presets for <see cref="AdmButton"/> (<c>Middle = 44dp</c>, <c>Large = 52dp</c>).</summary>
public enum AdmButtonSize : byte
{
    /// <summary>28dp compact action pill.</summary>
    Mini = 0,

    /// <summary>32dp small button.</summary>
    Small = 1,

    /// <summary>44dp default mobile touch target button.</summary>
    Middle = 2,

    /// <summary>52dp prominent full-width action button.</summary>
    Large = 3
}

/// <summary>Corner geometry preset for <see cref="AdmButton"/>.</summary>
public enum AdmButtonShape : byte
{
    /// <summary>Standard rounded corners (<c>RadiusS</c>).</summary>
    Default = 0,

    /// <summary>Full capsule pill corners.</summary>
    Rounded = 1,

    /// <summary>Sharp rectangular corners (<c>0px</c>).</summary>
    Rectangular = 2
}

/// <summary>
/// Ant Design Mobile v5 Button component (C+D <c>@component</c> with code-behind).
/// Enforces 44dp default touch target height, guards clicks while disabled/loading, and publishes
/// <see cref="SemanticsRole.Button"/> accessibility metadata.
/// </summary>
public partial class AdmButton
{
    /// <inheritdoc />
    public override ComponentStyleKey EffectiveStyleKey => StyleKey;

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
            defaultRole: SemanticsRole.Button,
            defaultNameGetter: () => Text,
            enabledGetter: () => !Disabled && !Loading);
    }

    private void HandleClick()
    {
        if (Disabled || Loading)
        {
            return;
        }

        OnClick?.Invoke();
    }
}
