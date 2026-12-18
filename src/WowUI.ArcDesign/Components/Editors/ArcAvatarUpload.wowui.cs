using WowUI.Core;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Circular or rounded avatar upload control (<c>ArcAvatarUpload.wowui</c> + <c>ArcAvatarUpload.wowui.cs</c>)
/// displaying an image preview, uppercase initials, or user icon with pick/change, uploading spinner, and remove actions.
/// </summary>
public partial class ArcAvatarUpload
{
    private NodeId _imageNode = NodeId.None;

    /// <summary>Underlying <see cref="ElementTag.Image"/> node when <see cref="ImageUrl"/> is set.</summary>
    public NodeId ImageNode => _imageNode;

    /// <summary>True when <see cref="ImageUrl"/> is non-empty.</summary>
    public bool HasImage => !string.IsNullOrWhiteSpace(ImageUrl);

    internal float EffectiveSizePx => float.IsFinite(SizePx) && SizePx >= 24f ? SizePx : 72f;

    internal float InitialsFontSize => MathF.Max(12f, MathF.Round(EffectiveSizePx * 0.34f));

    internal string FormattedInitials
    {
        get
        {
            var raw = Initials?.Trim();
            if (string.IsNullOrEmpty(raw)) return string.Empty;
            var upper = raw.ToUpperInvariant();
            return upper.Length > 2 ? upper[..2] : upper;
        }
    }

    internal string PrimaryActionLabel => Uploading
        ? "Uploading..."
        : (HasImage ? "Change" : "Upload");

    /// <summary>Triggers the file picker callback if interactive.</summary>
    public void PickFile()
    {
        if (Disabled || Uploading) return;
        OnPickFile?.Invoke();
    }

    /// <summary>Triggers the avatar removal callback if interactive and an image is present.</summary>
    public void Remove()
    {
        if (Disabled || Uploading || !HasImage) return;
        OnRemove?.Invoke();
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        ApplyRootSemantics(ctx.Arena, rootNode, role: SemanticsRole.Group, name: "Avatar Upload", isEnabled: !Disabled);
        BindConfigThemeIfPresent(ctx.Arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var global = ResolveArcToken(in theme, config, out var patchHash);
        var token = ArcEditorToken.FromGlobal(in global);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }
}
