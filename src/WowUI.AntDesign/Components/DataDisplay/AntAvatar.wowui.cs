using WowUI.Core;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Size preset for <see cref="AntAvatar"/>.</summary>
public enum AntAvatarSize : byte
{
    Default = 0,
    Small = 1,
    Large = 2
}

/// <summary>Shape preset for <see cref="AntAvatar"/>.</summary>
public enum AntAvatarShape : byte
{
    Circle = 0,
    Square = 1
}

/// <summary>Ant Design v5 Avatar (<c>AntAvatar.wowui</c> + <c>AntAvatar.wowui.cs</c>).</summary>
public partial class AntAvatar
{
    private NodeId _avatarNode = NodeId.None;

    /// <summary>Computed avatar diameter/side length in logical pixels.</summary>
    public float EffectiveSizePx => CustomSize ?? Size switch
    {
        AntAvatarSize.Small => 24f,
        AntAvatarSize.Large => 40f,
        _ => 32f
    };

    private float EffectiveFontSize => MathF.Max(10f, EffectiveSizePx * 0.44f);

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables) => AttachArena(ctx.Arena);
    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        if (!_avatarNode.IsNone && arena.IsAlive(_avatarNode))
        {
            var decl = new StyleDeclaration { Width = EffectiveSizePx, Height = EffectiveSizePx };
            if (BackgroundColor.HasValue) decl.Background = BackgroundColor.Value;
            if (Color.HasValue) decl.Color = Color.Value;
            StyleResolver.SetInlineStyle(arena, _avatarNode, decl);
        }
        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config)
    {
        var token = AvatarToken.FromAlias(theme.Alias);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, 0u);
    }

    private void HandleClick() => OnClick?.Invoke();
}
