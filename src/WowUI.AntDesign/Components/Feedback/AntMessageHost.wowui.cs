using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Semantic severity category for <see cref="AntMessageHost"/> toasts.</summary>
public enum AntMessageType : byte
{
    /// <summary>Informational toast.</summary>
    Info = 0,
    /// <summary>Success toast.</summary>
    Success = 1,
    /// <summary>Warning toast.</summary>
    Warning = 2,
    /// <summary>Error toast.</summary>
    Error = 3,
    /// <summary>Ongoing loading toast.</summary>
    Loading = 4
}

/// <summary>
/// Handle returned when opening a toast in <see cref="AntMessageHost"/> allowing manual early dismissal.
/// </summary>
public sealed class AntMessageHandle : IDisposable
{
    private readonly AntMessageHost _host;

    internal AntMessageHandle(AntMessageHost host, long id)
    {
        _host = host;
        Id = id;
    }

    /// <summary>Unique monotonically increasing toast identifier.</summary>
    public long Id { get; }

    /// <summary>True while this toast remains active in its host queue.</summary>
    public bool IsOpen => _host.Contains(Id);

    /// <summary>Manually dismisses this toast immediately.</summary>
    public void Close() => _host.Close(Id);

    /// <inheritdoc />
    public void Dispose() => Close();
}

/// <summary>
/// Ant Design v5 CSS-in-C# style generator for <see cref="AntMessageHost"/>.
/// </summary>
public static class MessageStyles
{
    /// <summary>Registered component style scope key for <see cref="AntMessageHost"/>.</summary>
    public static readonly ComponentStyleKey StyleKey = ComponentStyleKey.Register("AntMessage");

    public static readonly ushort ClassContainer = CssAtomRegistry.Intern("ant-message");
    public static readonly ushort ClassNotice = CssAtomRegistry.Intern("ant-message-notice");
    public static readonly ushort ClassNoticeContent = CssAtomRegistry.Intern("ant-message-notice-content");
    public static readonly ushort ClassIcon = CssAtomRegistry.Intern("ant-message-icon");
    public static readonly ushort ClassIconInfo = CssAtomRegistry.Intern("ant-message-info");
    public static readonly ushort ClassIconSuccess = CssAtomRegistry.Intern("ant-message-success");
    public static readonly ushort ClassIconWarning = CssAtomRegistry.Intern("ant-message-warning");
    public static readonly ushort ClassIconError = CssAtomRegistry.Intern("ant-message-error");
    public static readonly ushort ClassIconLoading = CssAtomRegistry.Intern("ant-message-loading");
    public static readonly ushort ClassText = CssAtomRegistry.Intern("ant-message-text");

    /// <summary>Generates a scoped Ant Design v5 stylesheet for <see cref="AntMessageHost"/>.</summary>
    public static ResolvedStyleSheet Generate(in MessageToken token)
    {
        var t = token;
        var css = new StyleSheetBuilder(StyleKey.ScopeId);

        css.Rule(ClassContainer)
            .FlexColumn()
            .AlignCenter()
            .Gap(t.Alias.MarginXS)
            .Padding(t.TopOffset, 0f);

        css.Rule(ClassNotice)
            .FlexRow()
            .JustifyCenter()
            .AlignCenter();

        css.Rule(ClassNoticeContent)
            .FlexRow()
            .AlignCenter()
            .Gap(t.Alias.MarginXS)
            .Background(t.ContentBg)
            .Color(t.Alias.ColorText)
            .Padding(t.ContentPaddingVertical, t.ContentPaddingHorizontal)
            .BorderRadius(t.BorderRadiusLG)
            .BoxShadow(t.ContentShadow)
            .FontSize(t.Alias.FontSize)
            .LineHeight(t.Alias.LineHeight);

        css.Rule(ClassIcon)
            .FontSize(t.Alias.FontSizeLG)
            .FontWeight(t.Alias.FontWeightStrong);

        css.Rule(ClassIcon, ClassIconInfo).Color(t.Alias.ColorInfo);
        css.Rule(ClassIcon, ClassIconSuccess).Color(t.Alias.ColorSuccess);
        css.Rule(ClassIcon, ClassIconWarning).Color(t.Alias.ColorWarning);
        css.Rule(ClassIcon, ClassIconError).Color(t.Alias.ColorError);
        css.Rule(ClassIcon, ClassIconLoading).Color(t.Alias.ColorPrimary);

        css.Rule(ClassText)
            .Color(t.Alias.ColorText)
            .FontSize(t.Alias.FontSize);

        return css.Build();
    }
}

/// <summary>
/// Ant Design v5 top-center toast queue host supporting <see cref="AntMessageType"/> variants,
/// configurable <see cref="MaxCount"/>, controllable <see cref="TimeProvider"/> auto-dismiss duration,
/// and manual <see cref="AntMessageHandle"/> closure.
/// </summary>
public sealed partial class AntMessageHost : IAntdThemedComponent
{
    private sealed class MessageEntry
    {
        public required long Id { get; init; }
        public required AntMessageType Type { get; init; }
        public required string Content { get; init; }
        public required long CreatedTimestamp { get; init; }
        public required TimeSpan Duration { get; init; }
        public Action? OnClose { get; init; }
        public ITimer? Timer { get; set; }
        public NodeId NoticeNode { get; set; } = NodeId.None;
    }

    private readonly List<MessageEntry> _entries = [with(4)];
    private long _nextId = 1;
    private float _topOffset = 8f;
    private int _zIndexPopup = 1060;
    private float _stackWidth = 420f;
    private NodeArena? _mountedArena;
    private ReactiveScheduler? _mountedScheduler;
    private ReactiveEffect? _ambientThemeEffect;
    private NodeId _stackNode = NodeId.None;

    /// <summary>Most recently applied scoped stylesheet.</summary>
    public ResolvedStyleSheet? ActiveStyleSheet { get; private set; }

    /// <summary>Optional <see cref="PortalOverlayManager"/> hosting the top-center toast overlay.</summary>
    public PortalOverlayManager? OverlayManager { get; set; }

    /// <summary>Controllable clock used for deterministic auto-dismiss scheduling (defaults to <see cref="TimeProvider.System"/>).</summary>
    public TimeProvider TimeProvider { get; set; } = TimeProvider.System;

    /// <summary>Maximum number of concurrent messages (oldest evicted when exceeded; <c>0</c> = unlimited).</summary>
    public int MaxCount
    {
        get;
        set => field = Math.Max(0, value);
    }

    /// <summary>Default auto-dismiss duration (Ant Design v5 default is 3 seconds; <see cref="TimeSpan.Zero"/> disables auto-dismiss).</summary>
    public TimeSpan DefaultDuration { get; set; } = TimeSpan.FromSeconds(3);

    /// <summary>Viewport width in logical pixels used to horizontally center the top-center toast stack (0 = auto-detected from live root bounds).</summary>
    public float ViewportWidth
    {
        get;
        set
        {
            field = float.IsFinite(value) && value > 0f ? value : 0f;
            RepositionOverlay();
        }
    }

    private float EffectiveViewportWidth
        => ViewportWidth > 0f
            ? ViewportWidth
            : AntComponentBase.ResolveArenaViewportRect(_mountedArena, RootNode, default, 960f, 540f).Width;

    private PortalOverlayManager? EffectiveOverlayManager
        => OverlayManager ?? (_mountedArena is not null ? PortalOverlayManager.TryGetForArena(_mountedArena) : null);

    /// <summary>Active portal overlay entry when one or more toasts are visible, or <see langword="null"/>.</summary>
    public OverlayEntry? ActiveOverlay { get; private set; }

    /// <summary>Number of currently active messages in the queue.</summary>
    public int ActiveCount => _entries.Count;

    /// <summary>Returns <see langword="true"/> if message <paramref name="id"/> is currently open.</summary>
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

    /// <summary>Returns the mounted notice <see cref="NodeId"/> for <paramref name="id"/>, or <see cref="NodeId.None"/>.</summary>
    public NodeId GetNoticeNode(long id)
    {
        for (var i = 0; i < _entries.Count; i++)
        {
            if (_entries[i].Id == id)
            {
                return _entries[i].NoticeNode;
            }
        }
        return NodeId.None;
    }

    /// <summary>Opens a toast message and returns a handle for manual dismissal.</summary>
    public AntMessageHandle Open(
        AntMessageType type,
        string content,
        TimeSpan? duration = null,
        Action? onClose = null)
    {
        ArgumentNullException.ThrowIfNull(content);

        var id = _nextId++;
        var effectiveDuration = duration ?? DefaultDuration;
        if (effectiveDuration < TimeSpan.Zero)
        {
            effectiveDuration = TimeSpan.Zero;
        }

        if (MaxCount > 0)
        {
            while (_entries.Count >= MaxCount)
            {
                CloseAtIndex(0);
            }
        }

        var entry = new MessageEntry
        {
            Id = id,
            Type = type,
            Content = content,
            CreatedTimestamp = TimeProvider.GetTimestamp(),
            Duration = effectiveDuration,
            OnClose = onClose
        };

        _entries.Add(entry);
        EnsureContainerMounted();
        MountNoticeNode(entry);

        if (effectiveDuration > TimeSpan.Zero)
        {
            var scheduler = _mountedScheduler ?? ReactiveScheduler.Current;
            entry.Timer = TimeProvider.CreateTimer(
                static state =>
                {
                    var (host, targetId, targetScheduler) = ((AntMessageHost, long, ReactiveScheduler))state!;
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
                effectiveDuration,
                Timeout.InfiniteTimeSpan);
        }

        return new AntMessageHandle(this, id);
    }

    /// <summary>Opens an <see cref="AntMessageType.Info"/> toast.</summary>
    public AntMessageHandle Info(string content, TimeSpan? duration = null, Action? onClose = null)
        => Open(AntMessageType.Info, content, duration, onClose);

    /// <summary>Opens an <see cref="AntMessageType.Success"/> toast.</summary>
    public AntMessageHandle Success(string content, TimeSpan? duration = null, Action? onClose = null)
        => Open(AntMessageType.Success, content, duration, onClose);

    /// <summary>Opens an <see cref="AntMessageType.Warning"/> toast.</summary>
    public AntMessageHandle Warning(string content, TimeSpan? duration = null, Action? onClose = null)
        => Open(AntMessageType.Warning, content, duration, onClose);

    /// <summary>Opens an <see cref="AntMessageType.Error"/> toast.</summary>
    public AntMessageHandle Error(string content, TimeSpan? duration = null, Action? onClose = null)
        => Open(AntMessageType.Error, content, duration, onClose);

    /// <summary>Opens an <see cref="AntMessageType.Loading"/> toast.</summary>
    public AntMessageHandle Loading(string content, TimeSpan? duration = null, Action? onClose = null)
        => Open(AntMessageType.Loading, content, duration, onClose);

    /// <summary>Closes a specific toast by <paramref name="id"/>.</summary>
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

    /// <summary>
    /// Evaluates elapsed durations against <see cref="TimeProvider"/> and dismisses any expired toasts.
    /// Useful when driving a timestamp-only controllable <see cref="TimeProvider"/>.
    /// </summary>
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

    /// <summary>Dismisses all active toasts and releases their timers and portal nodes.</summary>
    public void Clear()
    {
        while (_entries.Count > 0)
        {
            CloseAtIndex(_entries.Count - 1);
        }
        CloseOverlayIfEmpty();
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

    /// <summary>Resolves and applies the <see cref="MessageToken"/> stylesheet to this host and active toasts.</summary>
    public void ApplyTheme(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        in MessageTokenPatch patch)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);

        var token = MessageToken.FromAlias(theme.Alias, in patch);
        _topOffset = token.TopOffset;
        _zIndexPopup = patch.ZIndexPopup.HasValue
            ? token.ZIndexPopup
            : Math.Max(token.ZIndexPopup, theme.Alias.ZIndexPopupBase + 60);

        var handle = cache.GetOrCreate(in theme, StyleKey, in token, patch.GetHash(), MessageStyles.Generate);
        if (cache.TryGetSheet(handle, out var sheet) && sheet is not null)
        {
            ActiveStyleSheet = sheet;
            StyleResolver.RegisterScopedStyleSheet(arena, sheet);
            if (!RootNode.IsNone && arena.IsAlive(RootNode))
            {
                StyleResolver.ResolveTree(arena, RootNode);
            }
            if (ActiveOverlay is { IsOpen: true } portal && arena.IsAlive(portal.ContentNode))
            {
                StyleResolver.ResolveTree(arena, portal.ContentNode);
            }
        }

        RepositionOverlay();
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
                    ApplyTheme(arena, cfg);
                }
                else
                {
                    if (!ReferenceEquals(themeScheduler, targetScheduler) && ActiveStyleSheet is null)
                    {
                        ApplyTheme(arena, cfg);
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

    private void EnsureContainerMounted()
    {
        var manager = EffectiveOverlayManager;
        var arena = _mountedArena ?? manager?.Arena;
        if (arena is null)
        {
            return;
        }

        if (manager is not null)
        {
            if (ActiveOverlay is { IsOpen: true } && arena.IsAlive(_stackNode))
            {
                return;
            }

            var left = MathF.Max(0f, (EffectiveViewportWidth - _stackWidth) * 0.5f);
            ActiveOverlay = manager.Open(
                new OverlayOptions
                {
                    Kind = OverlayKind.Toast,
                    DebugName = "AntMessagePortal",
                    ShowBackdrop = false,
                    DismissOnClickOutside = false,
                    DismissOnEscape = false,
                    BlockUnderlyingPointerEvents = false,
                    RestoreFocusOnClose = false,
                    ExplicitZIndex = _zIndexPopup,
                    InitialRect = new LayoutRect(left, _topOffset, _stackWidth, 0f)
                },
                (ref ComponentMountContext pctx, NodeId portalRoot, NodeId insertBefore, ref DisposableBag _) =>
                {
                    var stack = pctx.CreateElement(ElementTag.Div, "AntMessageStack");
                    StyleResolver.SetNodeScope(arena, stack, StyleKey.ScopeId);
                    arena.ToggleClass(stack, MessageStyles.ClassContainer, true);
                    pctx.AttachChild(portalRoot, stack, insertBefore);
                    _stackNode = stack;
                    SemanticsTree.SetSemantics(arena, stack, role: SemanticsRole.Group, name: "Messages");
                });

            if (arena.IsAlive(ActiveOverlay.ContentNode))
            {
                StyleResolver.ResolveTree(arena, ActiveOverlay.ContentNode);
            }
        }
        else if (!RootNode.IsNone && arena.IsAlive(RootNode))
        {
            if (_stackNode.IsNone || !arena.IsAlive(_stackNode))
            {
                var stack = arena.CreateNode(ElementTag.Div, "AntMessageStack");
                StyleResolver.SetNodeScope(arena, stack, StyleKey.ScopeId);
                arena.ToggleClass(stack, MessageStyles.ClassContainer, true);
                arena.AppendChild(RootNode, stack);
                _stackNode = stack;
            }
        }
    }

    private void MountNoticeNode(MessageEntry entry)
    {
        var arena = _mountedArena ?? EffectiveOverlayManager?.Arena;
        if (arena is null || _stackNode.IsNone || !arena.IsAlive(_stackNode))
        {
            return;
        }

        var scopeId = StyleKey.ScopeId;
        var notice = arena.CreateNode(ElementTag.Div, $"AntMessageNotice:{entry.Id}");
        StyleResolver.SetNodeScope(arena, notice, scopeId);
        arena.ToggleClass(notice, MessageStyles.ClassNotice, true);
        arena.AppendChild(_stackNode, notice);

        var pill = arena.CreateNode(ElementTag.Div, $"AntMessageContent:{entry.Id}");
        StyleResolver.SetNodeScope(arena, pill, scopeId);
        arena.ToggleClass(pill, MessageStyles.ClassNoticeContent, true);
        arena.AppendChild(notice, pill);

        var icon = arena.CreateNode(ElementTag.Text, $"AntMessageIcon:{entry.Id}");
        StyleResolver.SetNodeScope(arena, icon, scopeId);
        arena.ToggleClass(icon, MessageStyles.ClassIcon, true);
        arena.ToggleClass(icon, GetIconClass(entry.Type), true);
        arena.SetText(icon, GetIconGlyph(entry.Type));
        arena.AppendChild(pill, icon);

        var text = arena.CreateNode(ElementTag.Text, $"AntMessageText:{entry.Id}");
        StyleResolver.SetNodeScope(arena, text, scopeId);
        arena.ToggleClass(text, MessageStyles.ClassText, true);
        arena.SetText(text, entry.Content);
        arena.AppendChild(pill, text);

        entry.NoticeNode = notice;

        StyleResolver.ResolveTree(arena, notice);
    }

    private void CloseAtIndex(int index)
    {
        var entry = _entries[index];
        _entries.RemoveAt(index);

        try
        {
            entry.Timer?.Dispose();
            entry.Timer = null;

            var arena = _mountedArena ?? EffectiveOverlayManager?.Arena;
            if (arena is not null && !entry.NoticeNode.IsNone && arena.IsAlive(entry.NoticeNode))
            {
                arena.DestroySubtree(entry.NoticeNode);
            }
            entry.NoticeNode = NodeId.None;
            CloseOverlayIfEmpty();
        }
        finally
        {
            entry.OnClose?.Invoke();
        }
    }

    private void CloseOverlayIfEmpty()
    {
        if (_entries.Count > 0)
        {
            return;
        }

        if (ActiveOverlay is { IsOpen: true } portal)
        {
            ActiveOverlay = null;
            _stackNode = NodeId.None;
            portal.Close(OverlayDismissReason.Programmatic);
        }
        else if (_mountedArena is { } arena && !_stackNode.IsNone && arena.IsAlive(_stackNode))
        {
            arena.DestroySubtree(_stackNode);
            _stackNode = NodeId.None;
        }
    }

    private void RepositionOverlay()
    {
        if (EffectiveOverlayManager is { } manager && ActiveOverlay is { IsOpen: true } portal)
        {
            var left = MathF.Max(0f, (EffectiveViewportWidth - _stackWidth) * 0.5f);
            manager.SetOverlayRect(portal, new LayoutRect(left, _topOffset, _stackWidth, 0f));
        }
    }

    private static ushort GetIconClass(AntMessageType type) => type switch
    {
        AntMessageType.Success => MessageStyles.ClassIconSuccess,
        AntMessageType.Warning => MessageStyles.ClassIconWarning,
        AntMessageType.Error => MessageStyles.ClassIconError,
        AntMessageType.Loading => MessageStyles.ClassIconLoading,
        _ => MessageStyles.ClassIconInfo
    };

    private static string GetIconGlyph(AntMessageType type) => type switch
    {
        AntMessageType.Success => "✓",
        AntMessageType.Warning => "!",
        AntMessageType.Error => "×",
        AntMessageType.Loading => "◌",
        _ => "i"
    };
}

/// <summary>
/// Ergonomic Ant Design v5 message API facade bound to an <see cref="AntMessageHost"/>.
/// </summary>
public sealed class AntMessage(AntMessageHost host)
{
    private readonly AntMessageHost _host = host ?? throw new ArgumentNullException(nameof(host));

    /// <summary>Opens a toast of arbitrary <see cref="AntMessageType"/>.</summary>
    public AntMessageHandle Open(AntMessageType type, string content, TimeSpan? duration = null, Action? onClose = null)
        => _host.Open(type, content, duration, onClose);

    /// <summary>Opens an informational toast.</summary>
    public AntMessageHandle Info(string content, TimeSpan? duration = null, Action? onClose = null)
        => _host.Info(content, duration, onClose);

    /// <summary>Opens a success toast.</summary>
    public AntMessageHandle Success(string content, TimeSpan? duration = null, Action? onClose = null)
        => _host.Success(content, duration, onClose);

    /// <summary>Opens a warning toast.</summary>
    public AntMessageHandle Warning(string content, TimeSpan? duration = null, Action? onClose = null)
        => _host.Warning(content, duration, onClose);

    /// <summary>Opens an error toast.</summary>
    public AntMessageHandle Error(string content, TimeSpan? duration = null, Action? onClose = null)
        => _host.Error(content, duration, onClose);

    /// <summary>Opens a loading toast.</summary>
    public AntMessageHandle Loading(string content, TimeSpan? duration = null, Action? onClose = null)
        => _host.Loading(content, duration, onClose);

    /// <summary>Dismisses all active toasts on the bound host.</summary>
    public void Destroy() => _host.Clear();
}
