using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Avatar item descriptor rendered inside <see cref="ArcAvatarGroup"/>.</summary>
public sealed record ArcAvatarItem(
    string Key,
    string? Name = null,
    string? Initials = null,
    string? ImageUrl = null,
    ArcIconName Icon = ArcIconName.None,
    ArcPresenceStatus StatusDot = ArcPresenceStatus.None,
    ColorRgba? BackgroundColor = null);

/// <summary>
/// Overlapping avatar stack (<c>ArcAvatarGroup.wowui</c> + <c>ArcAvatarGroup.wowui.cs</c>)
/// with crisp surface separation rings and an interactive <c>+N</c> overflow counter pill.
/// </summary>
public partial class ArcAvatarGroup
{
    internal readonly record struct AvatarGroupEntry(ArcAvatarItem Item, EdgeInsets Margin);

    private readonly ArcScopedState<IReadOnlyList<ArcAvatarItem>> _items = new(Array.Empty<ArcAvatarItem>());

    /// <summary>Full ordered list of avatars in this group.</summary>
    public IReadOnlyList<ArcAvatarItem> Items
    {
        get => _items.Value;
        set => _items.Value = value ?? Array.Empty<ArcAvatarItem>();
    }

    /// <summary>Number of hidden avatars exceeding <see cref="MaxVisible"/>.</summary>
    public int OverflowCount
    {
        get
        {
            var src = _items.Value;
            var limit = Math.Max(0, MaxVisible);
            return src.Count > limit ? src.Count - limit : 0;
        }
    }

    private string OverflowLabel => string.Create(CultureInfo.InvariantCulture, $"+{OverflowCount}");

    private float OverflowSizePx
    {
        get
        {
            var compact = CurrentTheme.Alias.Map.IsCompact;
            return Size switch
            {
                ArcAvatarSize.SM => compact ? 22f : 26f,
                ArcAvatarSize.LG => compact ? 34f : 40f,
                ArcAvatarSize.XL => compact ? 44f : 52f,
                _ => compact ? 28f : 32f
            };
        }
    }

    private float OverlapPx => MathF.Round(OverflowSizePx * 0.25f);
    private float OverflowFontSizePx => MathF.Max(10f, MathF.Round(OverflowSizePx * 0.34f));

    private EdgeInsets OverflowMargin =>
        VisibleEntries.Count > 0 ? new EdgeInsets(0f, 0f, 0f, -OverlapPx) : EdgeInsets.Zero;

    internal IReadOnlyList<AvatarGroupEntry> VisibleEntries
    {
        get
        {
            var src = _items.Value;
            var count = Math.Min(src.Count, Math.Max(0, MaxVisible));
            if (count == 0) return Array.Empty<AvatarGroupEntry>();

            var overlap = OverlapPx;
            var res = new AvatarGroupEntry[count];
            for (var i = 0; i < count; i++)
            {
                var margin = i == 0 ? EdgeInsets.Zero : new EdgeInsets(0f, 0f, 0f, -overlap);
                res[i] = new AvatarGroupEntry(src[i], margin);
            }
            return res;
        }
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _items.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = _items.Value;
            _ = MaxVisible;
            SyncSemantics(arena, rootNode);
        }, scheduler));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var token = ResolveArcToken(in theme, config, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        var total = _items.Peek().Count;
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: string.Create(CultureInfo.InvariantCulture, $"Avatar group ({total})"));
    }

    private void HandleOverflowClick()
    {
        var overflow = OverflowCount;
        if (overflow > 0)
        {
            OnOverflowClick?.Invoke(overflow);
        }
    }

    private void HandleOverflowKeyDown(RoutedEvent evt)
    {
        var key = (VirtualKey)evt.KeyCode;
        if (key == VirtualKey.Enter || key == VirtualKey.Space)
        {
            evt.PreventDefault();
            HandleOverflowClick();
        }
    }
}
