using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Semantic icon/severity category for <see cref="AntNotificationHost"/> cards.</summary>
public enum AntNotificationType : byte
{
    /// <summary>Neutral notification without semantic icon tint.</summary>
    Open = 0,
    /// <summary>Informational notification.</summary>
    Info = 1,
    /// <summary>Success notification.</summary>
    Success = 2,
    /// <summary>Warning notification.</summary>
    Warning = 3,
    /// <summary>Error notification.</summary>
    Error = 4
}

/// <summary>Viewport corner anchor for <see cref="AntNotificationHost"/> stacks.</summary>
public enum AntNotificationPlacement : byte
{
    /// <summary>Top-right corner of the viewport (Ant Design default).</summary>
    TopRight = 0,
    /// <summary>Top-left corner of the viewport.</summary>
    TopLeft = 1,
    /// <summary>Bottom-right corner of the viewport.</summary>
    BottomRight = 2,
    /// <summary>Bottom-left corner of the viewport.</summary>
    BottomLeft = 3
}

/// <summary>Configuration options for opening a card in <see cref="AntNotificationHost"/>.</summary>
public sealed class AntNotificationOptions
{
    /// <summary>Notification heading text.</summary>
    public required string Title { get; init; }

    /// <summary>Detailed notification body description.</summary>
    public string? Description { get; init; }

    /// <summary>Semantic type/icon style (default <see cref="AntNotificationType.Info"/>).</summary>
    public AntNotificationType Type { get; init; } = AntNotificationType.Info;

    /// <summary>Viewport corner placement (default <see cref="AntNotificationPlacement.TopRight"/>).</summary>
    public AntNotificationPlacement Placement { get; init; } = AntNotificationPlacement.TopRight;

    /// <summary>Auto-dismiss duration (null uses host default 4.5 s; <see cref="TimeSpan.Zero"/> stays open until manually closed).</summary>
    public TimeSpan? Duration { get; init; }

    /// <summary>Whether to render the close (<c>×</c>) button (default <see langword="true"/>).</summary>
    public bool Closable { get; init; } = true;

    /// <summary>Callback invoked when this notification closes.</summary>
    public Action? OnClose { get; init; }
}

/// <summary>
/// Handle returned when opening a notification card allowing manual early dismissal.
/// </summary>
public sealed class AntNotificationHandle : IDisposable
{
    private readonly AntNotificationHost _host;

    internal AntNotificationHandle(AntNotificationHost host, long id)
    {
        _host = host;
        Id = id;
    }

    /// <summary>Unique monotonically increasing notification identifier.</summary>
    public long Id { get; }

    /// <summary>True while this notification remains open.</summary>
    public bool IsOpen => _host.Contains(Id);

    /// <summary>Manually dismisses this notification immediately.</summary>
    public void Close() => _host.Close(Id);

    /// <inheritdoc />
    public void Dispose() => Close();
}

/// <summary>
/// Ant Design v5 CSS-in-C# style generator for <see cref="AntNotificationHost"/>.
/// </summary>
public static class NotificationStyles
{
    /// <summary>Registered component style scope key for <see cref="AntNotificationHost"/>.</summary>
    public static readonly ComponentStyleKey StyleKey = ComponentStyleKey.Register("AntNotification");

    public static readonly ushort ClassStack = CssAtomRegistry.Intern("ant-notification");
    public static readonly ushort ClassNotice = CssAtomRegistry.Intern("ant-notification-notice");
    public static readonly ushort ClassHeader = CssAtomRegistry.Intern("ant-notification-notice-header");
    public static readonly ushort ClassIcon = CssAtomRegistry.Intern("ant-notification-notice-icon");
    public static readonly ushort ClassIconInfo = CssAtomRegistry.Intern("ant-notification-notice-icon-info");
    public static readonly ushort ClassIconSuccess = CssAtomRegistry.Intern("ant-notification-notice-icon-success");
    public static readonly ushort ClassIconWarning = CssAtomRegistry.Intern("ant-notification-notice-icon-warning");
    public static readonly ushort ClassIconError = CssAtomRegistry.Intern("ant-notification-notice-icon-error");
    public static readonly ushort ClassTitle = CssAtomRegistry.Intern("ant-notification-notice-message");
    public static readonly ushort ClassClose = CssAtomRegistry.Intern("ant-notification-notice-close");
    public static readonly ushort ClassDescription = CssAtomRegistry.Intern("ant-notification-notice-description");

    /// <summary>Generates a scoped Ant Design v5 stylesheet for <see cref="AntNotificationHost"/>.</summary>
    public static ResolvedStyleSheet Generate(in NotificationToken token)
    {
        var t = token;
        var css = new StyleSheetBuilder(StyleKey.ScopeId);

        css.Rule(ClassStack)
            .FlexColumn()
            .Gap(t.MarginBottom)
            .Width(t.Width);

        css.Rule(ClassNotice)
            .FlexColumn()
            .Gap(t.Alias.MarginXS)
            .Width(t.Width)
            .Background(t.Bg)
            .Color(t.Alias.ColorText)
            .Padding(t.PaddingVertical, t.PaddingHorizontal)
            .BorderRadius(t.BorderRadiusLG)
            .BoxShadow(t.CardShadow)
            .FontSize(t.Alias.FontSize)
            .LineHeight(t.Alias.LineHeight);

        css.Rule(ClassHeader)
            .FlexRow()
            .AlignCenter()
            .Gap(t.Alias.MarginXS);

        css.Rule(ClassIcon)
            .FontSize(t.Alias.FontSizeXL)
            .FontWeight(t.Alias.FontWeightStrong);

        css.Rule(ClassIcon, ClassIconInfo).Color(t.Alias.ColorInfo);
        css.Rule(ClassIcon, ClassIconSuccess).Color(t.Alias.ColorSuccess);
        css.Rule(ClassIcon, ClassIconWarning).Color(t.Alias.ColorWarning);
        css.Rule(ClassIcon, ClassIconError).Color(t.Alias.ColorError);

        css.Rule(ClassTitle)
            .FlexGrow(1f)
            .Color(t.Alias.ColorTextHeading)
            .FontSize(t.Alias.FontSizeLG)
            .LineHeight(t.Alias.LineHeightLG)
            .FontWeight(t.Alias.FontWeightStrong);

        css.Rule(ClassClose)
            .FlexRow()
            .JustifyCenter()
            .AlignCenter()
            .Width(22f)
            .Height(22f)
            .BorderRadius(t.Alias.BorderRadiusSM)
            .Background(ColorRgba.FromPacked(0))
            .Color(t.Alias.ColorIcon)
            .FontSize(t.Alias.FontSize)
            .When(ElementStateFlags.Hover, r => r
                .Background(t.Alias.ColorBgTextHover)
                .Color(t.Alias.ColorIconHover));

        css.Rule(ClassDescription)
            .Color(t.Alias.ColorText)
            .FontSize(t.Alias.FontSize)
            .LineHeight(t.Alias.LineHeight);

        return css.Build();
    }
}

/// <summary>
/// Ant Design v5 4-corner notification host managing <see cref="AntNotificationPlacement.TopRight"/>,
/// <see cref="AntNotificationPlacement.TopLeft"/>, <see cref="AntNotificationPlacement.BottomRight"/>, and
/// <see cref="AntNotificationPlacement.BottomLeft"/> notification cards with semantic icons, close buttons,
/// and controllable <see cref="TimeProvider"/> auto-dismissal.
/// </summary>
public sealed partial class AntNotificationHost : IAntdThemedComponent
{
    private sealed class NotificationEntry
    {
        public required long Id { get; init; }
        public required AntNotificationOptions Options { get; init; }
        public required long CreatedTimestamp { get; init; }
        public required TimeSpan Duration { get; init; }
        public ITimer? Timer { get; set; }
        public NodeId CardNode { get; set; } = NodeId.None;
        public NodeId CloseButtonNode { get; set; } = NodeId.None;
    }

    private sealed class CornerState
    {
        public OverlayEntry? Portal;
        public NodeId StackNode = NodeId.None;
        public int Count;
    }

    private readonly List<NotificationEntry> _entries = [with(4)];
    private readonly CornerState[] _corners =
    [
        new CornerState(),
        new CornerState(),
        new CornerState(),
        new CornerState()
    ];

    private long _nextId = 1;
    private float _cardWidth = 384f;
    private float _edgeMargin = 24f;
    private int _zIndexPopup = 1050;
    private NodeArena? _mountedArena;
    private ReactiveScheduler? _mountedScheduler;
    private ReactiveEffect? _ambientThemeEffect;

    /// <summary>Most recently applied scoped stylesheet.</summary>
    public ResolvedStyleSheet? ActiveStyleSheet { get; private set; }

    /// <summary>Optional <see cref="PortalOverlayManager"/> hosting the 4 corner overlays.</summary>
    public PortalOverlayManager? OverlayManager { get; set; }

    /// <summary>Controllable clock used for deterministic auto-dismiss scheduling (defaults to <see cref="TimeProvider.System"/>).</summary>
    public TimeProvider TimeProvider { get; set; } = TimeProvider.System;

    /// <summary>Default auto-dismiss duration (Ant Design v5 default is 4.5 seconds).</summary>
    public TimeSpan DefaultDuration { get; set; } = TimeSpan.FromMilliseconds(4500);

    /// <summary>Viewport rectangle in logical pixels used to anchor the 4 corner notification stacks (auto-detected from live root bounds when unset).</summary>
    public LayoutRect ViewportRect
    {
        get;
        set
        {
            field = value;
            RepositionAllCorners();
        }
    }

    private PortalOverlayManager? EffectiveOverlayManager
        => OverlayManager ?? (_mountedArena is not null ? PortalOverlayManager.TryGetForArena(_mountedArena) : null);

    /// <summary>Total number of currently open notifications across all 4 corners.</summary>
    public int ActiveCount => _entries.Count;

    /// <summary>Returns the number of open notifications anchored in <paramref name="placement"/>.</summary>
    public int GetCornerCount(AntNotificationPlacement placement) => _corners[(int)placement].Count;

    /// <summary>Returns the active <see cref="OverlayEntry"/> for <paramref name="placement"/>, or <see langword="null"/> if empty.</summary>
    public OverlayEntry? GetCornerOverlay(AntNotificationPlacement placement) => _corners[(int)placement].Portal;

    /// <summary>Returns <see langword="true"/> when notification <paramref name="id"/> is currently open.</summary>
    public bool Contains(long id)
    {
        for (var i = 0; i < _entries.Count; i++)
        {
            if (_entries[i].Id == id)
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>Returns the mounted card <see cref="NodeId"/> for <paramref name="id"/>, or <see cref="NodeId.None"/>.</summary>
    public NodeId GetCardNode(long id)
    {
        for (var i = 0; i < _entries.Count; i++)
        {
            if (_entries[i].Id == id)
            {
                return _entries[i].CardNode;
            }
        }
        return NodeId.None;
    }

    /// <summary>Returns the close button <see cref="NodeId"/> for <paramref name="id"/>, or <see cref="NodeId.None"/>.</summary>
    public NodeId GetCloseButtonNode(long id)
    {
        for (var i = 0; i < _entries.Count; i++)
        {
            if (_entries[i].Id == id)
            {
                return _entries[i].CloseButtonNode;
            }
        }
        return NodeId.None;
    }

    /// <summary>Opens a notification card according to <paramref name="options"/>.</summary>
    public AntNotificationHandle Open(AntNotificationOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var id = _nextId++;
        var duration = options.Duration ?? DefaultDuration;
        if (duration < TimeSpan.Zero)
        {
            duration = TimeSpan.Zero;
        }

        var entry = new NotificationEntry
        {
            Id = id,
            Options = options,
            CreatedTimestamp = TimeProvider.GetTimestamp(),
            Duration = duration
        };

        _entries.Add(entry);
        var corner = _corners[(int)options.Placement];
        corner.Count++;

        EnsureCornerMounted(options.Placement, corner);
        MountCardNode(entry, corner);

        if (duration > TimeSpan.Zero)
        {
            var scheduler = _mountedScheduler ?? ReactiveScheduler.Current;
            entry.Timer = TimeProvider.CreateTimer(
                static state =>
                {
                    var (host, targetId, targetScheduler) = ((AntNotificationHost, long, ReactiveScheduler))state!;
                    if (targetScheduler.CheckAccess())
                    {
                        host.Close(targetId);
                    }
                    else
                    {
                        targetScheduler.PostToFrame(() => host.Close(targetId));
                    }
                },
                (this, id, scheduler),
                duration,
                Timeout.InfiniteTimeSpan);
        }

        return new AntNotificationHandle(this, id);
    }

    /// <summary>Opens an informational notification.</summary>
    public AntNotificationHandle Info(string title, string? description = null, AntNotificationPlacement placement = AntNotificationPlacement.TopRight, TimeSpan? duration = null)
        => Open(new AntNotificationOptions { Title = title, Description = description, Type = AntNotificationType.Info, Placement = placement, Duration = duration });

    /// <summary>Opens a success notification.</summary>
    public AntNotificationHandle Success(string title, string? description = null, AntNotificationPlacement placement = AntNotificationPlacement.TopRight, TimeSpan? duration = null)
        => Open(new AntNotificationOptions { Title = title, Description = description, Type = AntNotificationType.Success, Placement = placement, Duration = duration });

    /// <summary>Opens a warning notification.</summary>
    public AntNotificationHandle Warning(string title, string? description = null, AntNotificationPlacement placement = AntNotificationPlacement.TopRight, TimeSpan? duration = null)
        => Open(new AntNotificationOptions { Title = title, Description = description, Type = AntNotificationType.Warning, Placement = placement, Duration = duration });

    /// <summary>Opens an error notification.</summary>
    public AntNotificationHandle Error(string title, string? description = null, AntNotificationPlacement placement = AntNotificationPlacement.TopRight, TimeSpan? duration = null)
        => Open(new AntNotificationOptions { Title = title, Description = description, Type = AntNotificationType.Error, Placement = placement, Duration = duration });

    /// <summary>Closes notification <paramref name="id"/> immediately.</summary>
    public bool Close(long id)
    {
        for (var i = 0; i < _entries.Count; i++)
        {
            if (_entries[i].Id == id)
            {
                CloseAtIndex(i);
                return true;
            }
        }
        return false;
    }

    /// <summary>Evaluates elapsed durations against <see cref="TimeProvider"/> and dismisses any expired notifications.</summary>
    public int ProcessExpired()
    {
        var dismissed = 0;
        var now = TimeProvider.GetTimestamp();
        for (var i = _entries.Count - 1; i >= 0; i--)
        {
            var e = _entries[i];
            if (e.Duration > TimeSpan.Zero && TimeProvider.GetElapsedTime(e.CreatedTimestamp, now) >= e.Duration)
            {
                CloseAtIndex(i);
                dismissed++;
            }
        }
        return dismissed;
    }

    /// <summary>Dismisses all active notifications across all 4 corners.</summary>
    public void Clear()
    {
        while (_entries.Count > 0)
        {
            CloseAtIndex(_entries.Count - 1);
        }
        for (var c = 0; c < _corners.Length; c++)
        {
            CloseCornerIfEmpty(_corners[c]);
        }
    }

    /// <inheritdoc />
    public void ApplyTheme(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache)
        => ApplyTheme(arena, in theme, cache, default);

    /// <inheritdoc />
    public void ApplyTheme(NodeArena arena, ConfigProvider config)
    {
        ArgumentNullException.ThrowIfNull(config);
        var theme = AntComponentBase.PeekConfigTheme(config);
        ApplyTheme(arena, in theme, config.StyleCache, default);
    }

    /// <summary>Resolves and applies the <see cref="NotificationToken"/> stylesheet to this host and all active corner overlays.</summary>
    public void ApplyTheme(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        in NotificationTokenPatch patch)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);

        var token = NotificationToken.FromAlias(theme.Alias, in patch);
        _cardWidth = token.Width;
        _edgeMargin = token.EdgeMargin;
        _zIndexPopup = token.ZIndexPopup;

        var handle = cache.GetOrCreate(in theme, StyleKey, in token, patch.GetHash(), NotificationStyles.Generate);
        if (cache.TryGetSheet(handle, out var sheet) && sheet is not null)
        {
            ActiveStyleSheet = sheet;
            StyleResolver.RegisterScopedStyleSheet(arena, sheet);
            if (!RootNode.IsNone && arena.IsAlive(RootNode))
            {
                StyleResolver.ResolveTree(arena, RootNode);
            }
            for (var c = 0; c < _corners.Length; c++)
            {
                var portal = _corners[c].Portal;
                if (portal is { IsOpen: true } && arena.IsAlive(portal.ContentNode))
                {
                    StyleResolver.ResolveTree(arena, portal.ContentNode);
                }
            }
        }

        RepositionAllCorners();
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var anchor = rootNode;
        var arena = ctx.Arena;
        _mountedArena = arena;
        _mountedScheduler = ReactiveScheduler.Current;

        disposables.Add(new ActionDisposable(Clear));
    }

    /// <inheritdoc />
    protected override void OnMounted()
    {
        base.OnMounted();
        if (_mountedArena is { } arena && !RootNode.IsNone && arena.IsAlive(RootNode))
        {
            _ambientThemeEffect?.Dispose();
            if (AntConfigContext.TryGetForNode(arena, RootNode)?.Provider is { } cfg)
            {
                var targetScheduler = _mountedScheduler ?? ReactiveScheduler.Current;
                var themeScheduler = (cfg.Theme as Signal<ResolvedTheme>)?.Scheduler ?? targetScheduler;
                if (!themeScheduler.CheckAccess())
                {
                    var snapshot = AntComponentBase.PeekConfigTheme(cfg);
                    ApplyTheme(arena, in snapshot, cfg.StyleCache, default);
                }
                else
                {
                    if (!ReferenceEquals(themeScheduler, targetScheduler) && ActiveStyleSheet is null)
                    {
                        var snapshot = AntComponentBase.PeekConfigTheme(cfg);
                        ApplyTheme(arena, in snapshot, cfg.StyleCache, default);
                    }
                    _ambientThemeEffect = new ReactiveEffect(() =>
                    {
                        var nextTheme = cfg.Theme.Value;
                        if (ReferenceEquals(themeScheduler, targetScheduler))
                        {
                            if (arena.IsAlive(RootNode))
                            {
                                _ = ReactiveScheduler.RunUntracked(() => { ApplyTheme(arena, in nextTheme, cfg.StyleCache, default); return 0; });
                            }
                        }
                        else
                        {
                            targetScheduler.PostToFrame(() =>
                            {
                                using var scope = targetScheduler.EnterScope();
                                if (arena.IsAlive(RootNode))
                                {
                                    _ = ReactiveScheduler.RunUntracked(() => { ApplyTheme(arena, in nextTheme, cfg.StyleCache, default); return 0; });
                                }
                            });
                        }
                    }, themeScheduler);
                }
            }
            else if (ActiveStyleSheet is null)
            {
                if (ThemeAmbient.TryGet(arena, out var ambTheme, out var ambCache) && ambCache is not null)
                {
                    ApplyTheme(arena, in ambTheme, ambCache, default);
                }
                else
                {
                    var fallbackTheme = ThemeEngine.Resolve();
                    ApplyTheme(arena, in fallbackTheme, new StyleSheetCache(), default);
                }
            }
        }
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        _ambientThemeEffect?.Dispose();
        _ambientThemeEffect = null;
        Clear();
        _mountedArena = null;
        _mountedScheduler = null;
        base.OnUnmounting();
    }

    private void EnsureCornerMounted(AntNotificationPlacement placement, CornerState corner)
    {
        var manager = EffectiveOverlayManager;
        var arena = _mountedArena ?? manager?.Arena;
        if (arena is null)
        {
            return;
        }

        if (manager is not null)
        {
            if (corner.Portal is { IsOpen: true } && arena.IsAlive(corner.StackNode))
            {
                return;
            }

            var portal = manager.Open(
                new OverlayOptions
                {
                    Kind = OverlayKind.Toast,
                    DebugName = $"AntNotificationPortal:{placement}",
                    ShowBackdrop = false,
                    DismissOnClickOutside = false,
                    DismissOnEscape = false,
                    BlockUnderlyingPointerEvents = false,
                    RestoreFocusOnClose = false,
                    ExplicitZIndex = _zIndexPopup + (int)placement
                },
                (ref ComponentMountContext pctx, NodeId portalRoot, NodeId insertBefore, ref DisposableBag _) =>
                {
                    var stack = pctx.CreateElement(ElementTag.Div, $"AntNotificationStack:{placement}");
                    StyleResolver.SetNodeScope(arena, stack, StyleKey.ScopeId);
                    arena.ToggleClass(stack, NotificationStyles.ClassStack, true);
                    pctx.AttachChild(portalRoot, stack, insertBefore);
                    corner.StackNode = stack;
                    SemanticsTree.SetSemantics(arena, stack, role: SemanticsRole.Group, name: "Notifications");
                });

            corner.Portal = portal;
            ApplyCornerPosition(arena, placement, portal);

            if (arena.IsAlive(portal.ContentNode))
            {
                StyleResolver.ResolveTree(arena, portal.ContentNode);
            }
        }
        else if (!RootNode.IsNone && arena.IsAlive(RootNode))
        {
            if (corner.StackNode.IsNone || !arena.IsAlive(corner.StackNode))
            {
                var stack = arena.CreateNode(ElementTag.Div, $"AntNotificationStack:{placement}");
                StyleResolver.SetNodeScope(arena, stack, StyleKey.ScopeId);
                arena.ToggleClass(stack, NotificationStyles.ClassStack, true);
                arena.AppendChild(RootNode, stack);
                corner.StackNode = stack;
            }
        }
    }

    private void ApplyCornerPosition(NodeArena arena, AntNotificationPlacement placement, OverlayEntry portal)
    {
        if (!arena.IsAlive(portal.ContentNode))
        {
            return;
        }

        ref var ext = ref LayoutStyleTable.Edit(arena, portal.ContentNode);
        ext.Position = PositionType.Fixed;
        ext.Width = LayoutLength.Px(_cardWidth);
        ext.Height = LayoutLength.Auto;

        var isTop = placement is AntNotificationPlacement.TopLeft or AntNotificationPlacement.TopRight;
        var isLeft = placement is AntNotificationPlacement.TopLeft or AntNotificationPlacement.BottomLeft;

        ext.InsetTop = isTop ? LayoutLength.Px(_edgeMargin) : LayoutLength.Auto;
        ext.InsetBottom = !isTop ? LayoutLength.Px(_edgeMargin) : LayoutLength.Auto;
        ext.InsetLeft = isLeft ? LayoutLength.Px(_edgeMargin) : LayoutLength.Auto;
        ext.InsetRight = !isLeft ? LayoutLength.Px(_edgeMargin) : LayoutLength.Auto;
    }

    private void RepositionAllCorners()
    {
        var arena = _mountedArena ?? EffectiveOverlayManager?.Arena;
        if (arena is null)
        {
            return;
        }

        for (var i = 0; i < _corners.Length; i++)
        {
            if (_corners[i].Portal is { IsOpen: true } portal)
            {
                ApplyCornerPosition(arena, (AntNotificationPlacement)i, portal);
            }
        }
    }

    private void MountCardNode(NotificationEntry entry, CornerState corner)
    {
        var arena = _mountedArena ?? EffectiveOverlayManager?.Arena;
        if (arena is null || corner.StackNode.IsNone || !arena.IsAlive(corner.StackNode))
        {
            return;
        }

        var scopeId = StyleKey.ScopeId;
        var opts = entry.Options;

        var card = arena.CreateNode(ElementTag.Div, $"AntNotificationCard:{entry.Id}");
        StyleResolver.SetNodeScope(arena, card, scopeId);
        arena.ToggleClass(card, NotificationStyles.ClassNotice, true);
        arena.AppendChild(corner.StackNode, card);

        var header = arena.CreateNode(ElementTag.Div, $"AntNotificationHeader:{entry.Id}");
        StyleResolver.SetNodeScope(arena, header, scopeId);
        arena.ToggleClass(header, NotificationStyles.ClassHeader, true);
        arena.AppendChild(card, header);

        if (opts.Type != AntNotificationType.Open)
        {
            var icon = arena.CreateNode(ElementTag.Text, $"AntNotificationIcon:{entry.Id}");
            StyleResolver.SetNodeScope(arena, icon, scopeId);
            arena.ToggleClass(icon, NotificationStyles.ClassIcon, true);
            arena.ToggleClass(icon, GetIconClass(opts.Type), true);
            arena.SetText(icon, GetIconGlyph(opts.Type));
            arena.AppendChild(header, icon);
        }

        var title = arena.CreateNode(ElementTag.Text, $"AntNotificationTitle:{entry.Id}");
        StyleResolver.SetNodeScope(arena, title, scopeId);
        arena.ToggleClass(title, NotificationStyles.ClassTitle, true);
        arena.SetText(title, opts.Title);
        arena.AppendChild(header, title);

        if (opts.Closable)
        {
            var closeBtn = arena.CreateNode(ElementTag.Button, $"AntNotificationClose:{entry.Id}");
            StyleResolver.SetNodeScope(arena, closeBtn, scopeId);
            arena.ToggleClass(closeBtn, NotificationStyles.ClassClose, true);
            arena.SetText(closeBtn, "×");
            arena.SetTabIndex(closeBtn, 0);
            arena.AppendChild(header, closeBtn);
            entry.CloseButtonNode = closeBtn;

            var targetId = entry.Id;
            arena.AddEventListener(closeBtn, EventKind.Click, _ => Close(targetId));
        }

        if (!string.IsNullOrEmpty(opts.Description))
        {
            var desc = arena.CreateNode(ElementTag.Text, $"AntNotificationDesc:{entry.Id}");
            StyleResolver.SetNodeScope(arena, desc, scopeId);
            arena.ToggleClass(desc, NotificationStyles.ClassDescription, true);
            arena.SetText(desc, opts.Description);
            arena.AppendChild(card, desc);
        }

        entry.CardNode = card;

        StyleResolver.ResolveTree(arena, card);
    }

    private void CloseAtIndex(int index)
    {
        var entry = _entries[index];
        _entries.RemoveAt(index);

        var corner = _corners[(int)entry.Options.Placement];
        if (corner.Count > 0)
        {
            corner.Count--;
        }

        try
        {
            entry.Timer?.Dispose();
            entry.Timer = null;

            var arena = _mountedArena ?? EffectiveOverlayManager?.Arena;
            if (arena is not null && !entry.CardNode.IsNone && arena.IsAlive(entry.CardNode))
            {
                arena.DestroySubtree(entry.CardNode);
            }
            entry.CardNode = NodeId.None;
            entry.CloseButtonNode = NodeId.None;

            CloseCornerIfEmpty(corner);
        }
        finally
        {
            entry.Options.OnClose?.Invoke();
        }
    }

    private void CloseCornerIfEmpty(CornerState corner)
    {
        if (corner.Count > 0)
        {
            return;
        }

        if (corner.Portal is { IsOpen: true } portal)
        {
            corner.Portal = null;
            corner.StackNode = NodeId.None;
            portal.Close(OverlayDismissReason.Programmatic);
        }
        else if (_mountedArena is { } arena && !corner.StackNode.IsNone && arena.IsAlive(corner.StackNode))
        {
            arena.DestroySubtree(corner.StackNode);
            corner.StackNode = NodeId.None;
        }
    }

    private static ushort GetIconClass(AntNotificationType type) => type switch
    {
        AntNotificationType.Success => NotificationStyles.ClassIconSuccess,
        AntNotificationType.Warning => NotificationStyles.ClassIconWarning,
        AntNotificationType.Error => NotificationStyles.ClassIconError,
        _ => NotificationStyles.ClassIconInfo
    };

    private static string GetIconGlyph(AntNotificationType type) => type switch
    {
        AntNotificationType.Success => "✓",
        AntNotificationType.Warning => "!",
        AntNotificationType.Error => "×",
        _ => "i"
    };
}

/// <summary>
/// Ergonomic Ant Design v5 notification API facade bound to an <see cref="AntNotificationHost"/>.
/// </summary>
public sealed class AntNotification(AntNotificationHost host)
{
    private readonly AntNotificationHost _host = host ?? throw new ArgumentNullException(nameof(host));

    /// <summary>Opens a notification card with full options.</summary>
    public AntNotificationHandle Open(AntNotificationOptions options) => _host.Open(options);

    /// <summary>Opens an informational notification.</summary>
    public AntNotificationHandle Info(string title, string? description = null, AntNotificationPlacement placement = AntNotificationPlacement.TopRight, TimeSpan? duration = null)
        => _host.Info(title, description, placement, duration);

    /// <summary>Opens a success notification.</summary>
    public AntNotificationHandle Success(string title, string? description = null, AntNotificationPlacement placement = AntNotificationPlacement.TopRight, TimeSpan? duration = null)
        => _host.Success(title, description, placement, duration);

    /// <summary>Opens a warning notification.</summary>
    public AntNotificationHandle Warning(string title, string? description = null, AntNotificationPlacement placement = AntNotificationPlacement.TopRight, TimeSpan? duration = null)
        => _host.Warning(title, description, placement, duration);

    /// <summary>Opens an error notification.</summary>
    public AntNotificationHandle Error(string title, string? description = null, AntNotificationPlacement placement = AntNotificationPlacement.TopRight, TimeSpan? duration = null)
        => _host.Error(title, description, placement, duration);

    /// <summary>Dismisses all active notifications on the bound host.</summary>
    public void Destroy() => _host.Clear();
}
