using WowUI.Core;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Descriptor for an avatar inside <see cref="AntAvatarGroup"/>.</summary>
public sealed record AntAvatarItem(
    string Key,
    string? Text = null,
    AntIconName Icon = AntIconName.None,
    ColorRgba? BackgroundColor = null);

/// <summary>Ant Design v5 Avatar.Group (<c>AntAvatarGroup.wowui</c> + <c>AntAvatarGroup.wowui.cs</c>).</summary>
public partial class AntAvatarGroup
{
    private readonly ScopedState<IReadOnlyList<AntAvatarItem>> _items = new(Array.Empty<AntAvatarItem>());

    /// <summary>Avatars displayed in this group.</summary>
    public IReadOnlyList<AntAvatarItem> Items
    {
        get => _items.Value;
        set => _items.Value = value ?? Array.Empty<AntAvatarItem>();
    }

    /// <summary>Number of hidden avatars beyond <see cref="MaxCount"/>.</summary>
    public int OverflowCount
    {
        get
        {
            var src = _items.Value;
            return MaxCount.HasValue && MaxCount.Value >= 0 && src.Count > MaxCount.Value
                ? src.Count - MaxCount.Value
                : 0;
        }
    }

    private string OverflowLabel => $"+{OverflowCount}";

    internal IReadOnlyList<AntAvatarItem> VisibleItems
    {
        get
        {
            var src = _items.Value;
            if (!MaxCount.HasValue || MaxCount.Value < 0 || src.Count <= MaxCount.Value) return src;
            var res = new AntAvatarItem[MaxCount.Value];
            for (var i = 0; i < MaxCount.Value; i++) res[i] = src[i];
            return res;
        }
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _items.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables) => BindConfigThemeIfPresent(ctx.Arena, rootNode, ref disposables);

    protected override void RegisterOwnStyleSheet(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config)
    {
        var token = AvatarToken.FromAlias(theme.Alias);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, 0u);
    }
}
