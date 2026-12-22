using System.Runtime.CompilerServices;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Hosting;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Mobile;

/// <summary>
/// Supported built-in locales for Ant Design Mobile v5 components.
/// </summary>
public enum AdmLocale : byte
{
    /// <summary>Simplified Chinese (<c>zh-CN</c>).</summary>
    ZhCN = 0,

    /// <summary>English (United States, <c>en-US</c>).</summary>
    EnUS = 1
}

/// <summary>
/// Immutable localized copy bundle consumed by Ant Design Mobile v5 components
/// (Dialog, ActionSheet, Picker, Calendar, PullToRefresh, InfiniteScroll, ErrorBlock, SearchBar, Ellipsis, Empty).
/// </summary>
public sealed record AdmLocaleStrings(
    string Confirm,
    string Cancel,
    string Back,
    string Close,
    string Loading,
    string NoMore,
    string PullToRefresh,
    string ReleaseToRefresh,
    string Refreshing,
    string RefreshComplete,
    string EmptyDescription,
    string SearchPlaceholder,
    string Expand,
    string Collapse,
    string Today,
    string SelectPrompt,
    string ErrorDefaultTitle,
    string ErrorDefaultDescription,
    string ErrorDisconnectedTitle,
    string ErrorDisconnectedDescription,
    string ErrorEmptyTitle,
    string ErrorEmptyDescription,
    string ErrorBusyTitle,
    string ErrorBusyDescription,
    IReadOnlyList<string> WeekdayShortNames)
{
    /// <summary>Simplified Chinese (<c>zh-CN</c>) mobile copy.</summary>
    public static AdmLocaleStrings ZhCN { get; } = new(
        Confirm: "确定",
        Cancel: "取消",
        Back: "返回",
        Close: "关闭",
        Loading: "加载中...",
        NoMore: "没有更多了",
        PullToRefresh: "下拉刷新",
        ReleaseToRefresh: "释放立即刷新",
        Refreshing: "加载中...",
        RefreshComplete: "刷新成功",
        EmptyDescription: "暂无数据",
        SearchPlaceholder: "请输入内容",
        Expand: "展开",
        Collapse: "收起",
        Today: "今天",
        SelectPrompt: "请选择",
        ErrorDefaultTitle: "页面遇到一些小问题",
        ErrorDefaultDescription: "待会来试试",
        ErrorDisconnectedTitle: "网络有点忙",
        ErrorDisconnectedDescription: "动动手指帮忙修复",
        ErrorEmptyTitle: "没有找到你需要的东西",
        ErrorEmptyDescription: "找找其他的吧",
        ErrorBusyTitle: "前方拥堵",
        ErrorBusyDescription: "刷新试试",
        WeekdayShortNames: ["日", "一", "二", "三", "四", "五", "六"]);

    /// <summary>English (<c>en-US</c>) mobile copy.</summary>
    public static AdmLocaleStrings EnUS { get; } = new(
        Confirm: "Confirm",
        Cancel: "Cancel",
        Back: "Back",
        Close: "Close",
        Loading: "Loading...",
        NoMore: "No more",
        PullToRefresh: "Pull down to refresh",
        ReleaseToRefresh: "Release to refresh",
        Refreshing: "Loading...",
        RefreshComplete: "Refresh successful",
        EmptyDescription: "No data",
        SearchPlaceholder: "Search",
        Expand: "Expand",
        Collapse: "Collapse",
        Today: "Today",
        SelectPrompt: "Please select",
        ErrorDefaultTitle: "Oops, something went wrong",
        ErrorDefaultDescription: "Please wait a minute and try again",
        ErrorDisconnectedTitle: "Network is busy",
        ErrorDisconnectedDescription: "Try to refresh the page",
        ErrorEmptyTitle: "Hmm, couldn't find that...",
        ErrorEmptyDescription: "Want to try a new search?",
        ErrorBusyTitle: "Oops, not working!",
        ErrorBusyDescription: "Try to refresh the page",
        WeekdayShortNames: ["Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat"]);

    /// <summary>Returns the canonical <see cref="AdmLocaleStrings"/> for <paramref name="locale"/>.</summary>
    public static AdmLocaleStrings For(AdmLocale locale) => locale switch
    {
        AdmLocale.EnUS => EnUS,
        _ => ZhCN
    };
}

/// <summary>
/// Mobile configuration context providing reactive theming, locale copy, device safe-area insets,
/// stylesheet caching, and optional <see cref="PortalOverlayManager"/> integration across a component subtree.
/// Supports deterministic nested scopes via <see cref="EnterScope"/> and <see cref="AdmConfigProvider"/>.
/// </summary>
public sealed class AdmConfigContext
{
    [ThreadStatic]
    private static Stack<AdmConfigContext>? s_ambientStack;

    private static readonly ConditionalWeakTable<NodeArena, AdmConfigContext> s_arenaContexts = new();
    private static readonly ConditionalWeakTable<NodeArena, Dictionary<NodeId, AdmConfigContext>> s_providerNodes = new();

    /// <summary>Process-wide fallback context (light theme, <see cref="AdmLocale.ZhCN"/>, zero safe-area insets).</summary>
    public static AdmConfigContext Default { get; } = new();

    private static readonly AdmConfigContext s_defaultEnUS = new(locale: AdmLocale.EnUS);

    private readonly Signal<ResolvedTheme> _theme;
    private readonly Signal<AdmThemeTokenPatch> _tokenPatch;
    private readonly Signal<AdmLocale> _locale;
    private readonly Signal<float> _safeAreaTop;
    private readonly Signal<float> _safeAreaBottom;
    private readonly Signal<float> _safeAreaLeft;
    private readonly Signal<float> _safeAreaRight;
    private readonly Signal<float> _keyboardHeight;
    private readonly Signal<PortalOverlayManager?> _portalManager;

    /// <summary>Creates a new <see cref="AdmConfigContext"/> with optional parent inheritance and overrides.</summary>
    public AdmConfigContext(
        ResolvedTheme? theme = null,
        AdmThemeTokenPatch tokenPatch = default,
        AdmLocale locale = AdmLocale.ZhCN,
        float safeAreaTop = 0f,
        float safeAreaBottom = 0f,
        float safeAreaLeft = 0f,
        float safeAreaRight = 0f,
        PortalOverlayManager? portalManager = null,
        StyleSheetCache? styleCache = null,
        AdmConfigContext? parent = null,
        float keyboardHeight = 0f)
    {
        Parent = parent;
        StyleCache = styleCache ?? parent?.StyleCache ?? new StyleSheetCache();
        _theme = new Signal<ResolvedTheme>(theme ?? parent?.Theme ?? AdmThemeRegistry.ResolveLightTheme());
        _tokenPatch = new Signal<AdmThemeTokenPatch>(tokenPatch.HasAnyOverride ? tokenPatch : (parent?.TokenPatch ?? default));
        _locale = new Signal<AdmLocale>(locale);
        _safeAreaTop = new Signal<float>(SanitizeInset(safeAreaTop));
        _safeAreaBottom = new Signal<float>(SanitizeInset(safeAreaBottom));
        _safeAreaLeft = new Signal<float>(SanitizeInset(safeAreaLeft));
        _safeAreaRight = new Signal<float>(SanitizeInset(safeAreaRight));
        _keyboardHeight = new Signal<float>(SanitizeInset(keyboardHeight));
        _portalManager = new Signal<PortalOverlayManager?>(portalManager ?? parent?.PortalManager);
    }

    /// <summary>Optional enclosing parent context when nested inside another <see cref="AdmConfigProvider"/>.</summary>
    public AdmConfigContext? Parent { get; }

    /// <summary>Shared stylesheet cache used to avoid redundant CSS-in-C# compilation across components.</summary>
    public StyleSheetCache StyleCache { get; }

    /// <summary>Reactive resolved theme signal.</summary>
    public Signal<ResolvedTheme> ThemeSignal => _theme;

    /// <summary>Reactive mobile token patch signal.</summary>
    public Signal<AdmThemeTokenPatch> TokenPatchSignal => _tokenPatch;

    /// <summary>Reactive locale signal.</summary>
    public Signal<AdmLocale> LocaleSignal => _locale;

    /// <summary>Reactive top safe-area inset signal in logical pixels.</summary>
    public Signal<float> SafeAreaTopSignal => _safeAreaTop;

    /// <summary>Reactive bottom safe-area inset signal in logical pixels.</summary>
    public Signal<float> SafeAreaBottomSignal => _safeAreaBottom;

    /// <summary>Reactive left safe-area inset signal in logical pixels.</summary>
    public Signal<float> SafeAreaLeftSignal => _safeAreaLeft;

    /// <summary>Reactive right safe-area inset signal in logical pixels.</summary>
    public Signal<float> SafeAreaRightSignal => _safeAreaRight;

    /// <summary>Reactive virtual soft keyboard height signal in logical pixels (0 when hidden).</summary>
    public Signal<float> KeyboardHeightSignal => _keyboardHeight;

    /// <summary>Reactive <see cref="PortalOverlayManager"/> signal for overlays mounted in this scope.</summary>
    public Signal<PortalOverlayManager?> PortalManagerSignal => _portalManager;

    private static T ReadSignalSafe<T>(Signal<T> signal)
        => ReferenceEquals(signal.Scheduler, ReactiveScheduler.Current) ? signal.Value : signal.Peek();

    /// <summary>Current resolved theme.</summary>
    public ResolvedTheme Theme
    {
        get => ReadSignalSafe(_theme);
        set => _theme.Value = value;
    }

    /// <summary>Current mobile token override patch.</summary>
    public AdmThemeTokenPatch TokenPatch
    {
        get => ReadSignalSafe(_tokenPatch);
        set => _tokenPatch.Value = value;
    }

    /// <summary>Derived <see cref="AdmThemeToken"/> combining <see cref="Theme"/> and <see cref="TokenPatch"/>.</summary>
    public AdmThemeToken ResolvedToken
    {
        get
        {
            var alias = ReadSignalSafe(_theme).Alias;
            var patch = ReadSignalSafe(_tokenPatch);
            return AdmThemeToken.FromAlias(in alias, in patch);
        }
    }

    /// <summary>Active mobile locale.</summary>
    public AdmLocale Locale
    {
        get => ReadSignalSafe(_locale);
        set => _locale.Value = value;
    }

    /// <summary>Localized copy bundle for <see cref="Locale"/>.</summary>
    public AdmLocaleStrings Strings => AdmLocaleStrings.For(ReadSignalSafe(_locale));

    /// <summary>Top safe-area inset in logical pixels (e.g., iOS Dynamic Island / status bar).</summary>
    public float SafeAreaTop
    {
        get => ReadSignalSafe(_safeAreaTop);
        set => _safeAreaTop.Value = SanitizeInset(value);
    }

    /// <summary>Bottom safe-area inset in logical pixels (e.g., iOS home indicator).</summary>
    public float SafeAreaBottom
    {
        get => ReadSignalSafe(_safeAreaBottom);
        set => _safeAreaBottom.Value = SanitizeInset(value);
    }

    /// <summary>Left safe-area inset in logical pixels (landscape notch).</summary>
    public float SafeAreaLeft
    {
        get => ReadSignalSafe(_safeAreaLeft);
        set => _safeAreaLeft.Value = SanitizeInset(value);
    }

    /// <summary>Right safe-area inset in logical pixels (landscape notch).</summary>
    public float SafeAreaRight
    {
        get => ReadSignalSafe(_safeAreaRight);
        set => _safeAreaRight.Value = SanitizeInset(value);
    }

    /// <summary>Visible virtual soft keyboard height in logical pixels (0 when hidden).</summary>
    public float KeyboardHeight
    {
        get => ReadSignalSafe(_keyboardHeight);
        set => _keyboardHeight.Value = SanitizeInset(value);
    }

    /// <summary>Reactive flag indicating whether a virtual soft keyboard is currently visible.</summary>
    public bool IsKeyboardVisible => ReadSignalSafe(_keyboardHeight) > 0.5f;

    /// <summary>Optional <see cref="PortalOverlayManager"/> hosting popups, modals, action sheets, and toasts.</summary>
    public PortalOverlayManager? PortalManager
    {
        get => ReadSignalSafe(_portalManager);
        set => _portalManager.Value = value;
    }

    /// <summary>Active ambient <see cref="AdmConfigContext"/> on the current UI thread, or <see langword="null"/> outside a provider scope.</summary>
    public static AdmConfigContext? CurrentAmbient
        => s_ambientStack is { Count: > 0 } stack ? stack.Peek() : null;

    /// <summary>Maps a BCP-47 <paramref name="culture"/> tag to the closest built-in <see cref="AdmLocale"/> preset.</summary>
    public static AdmLocale ResolveFromCulture(string? culture)
    {
        if (string.IsNullOrWhiteSpace(culture))
        {
            return AdmLocale.EnUS;
        }

        var span = culture.AsSpan().Trim();
        var sep = span.IndexOfAny('-', '_');
        var primary = sep >= 0 ? span[..sep] : span;
        return primary.Equals("zh", StringComparison.OrdinalIgnoreCase) ? AdmLocale.ZhCN : AdmLocale.EnUS;
    }

    /// <summary>Returns the active <see cref="AdmLocale"/> for <paramref name="arena"/> and optional <paramref name="node"/>, falling back to ambient <see cref="IWowLocalizer"/> or <see cref="AdmLocale.ZhCN"/>.</summary>
    public static AdmLocale GetLocale(NodeArena? arena, NodeId node = default)
    {
        if (s_ambientStack is { Count: > 0 } stack)
        {
            return stack.Peek().LocaleSignal.Peek();
        }

        if (arena is not null)
        {
            if (!node.IsNone && arena.IsAlive(node) && s_providerNodes.TryGetValue(arena, out var map) && map.Count > 0)
            {
                var cur = node;
                while (!cur.IsNone && arena.IsAlive(cur))
                {
                    if (map.TryGetValue(cur, out var ancestorCtx))
                    {
                        return ancestorCtx.LocaleSignal.Peek();
                    }
                    cur = arena.GetTopology(cur).Parent;
                }
            }

            if (s_arenaContexts.TryGetValue(arena, out var arenaConfig))
            {
                return arenaConfig.LocaleSignal.Peek();
            }

            var localizer = node.IsNone ? LocalizationAmbient.TryGet(arena) : LocalizationAmbient.TryGetForNode(arena, node);
            if (localizer is not null)
            {
                return ResolveFromCulture(localizer.Culture);
            }
        }

        return AdmLocale.ZhCN;
    }

    /// <summary>Resolves the active context from explicit override, ambient mount stack, nearest ancestor <see cref="AdmConfigProvider"/> node, arena binding, ambient <see cref="IWowLocalizer"/>, or <see cref="Default"/>.</summary>
    public static AdmConfigContext Resolve(AdmConfigContext? explicitConfig = null, NodeArena? arena = null, NodeId node = default)
    {
        if (explicitConfig is not null)
        {
            return explicitConfig;
        }

        if (s_ambientStack is { Count: > 0 } stack)
        {
            return stack.Peek();
        }

        if (arena is not null)
        {
            if (!node.IsNone && arena.IsAlive(node) && s_providerNodes.TryGetValue(arena, out var map) && map.Count > 0)
            {
                var cur = node;
                while (!cur.IsNone && arena.IsAlive(cur))
                {
                    if (map.TryGetValue(cur, out var ancestorCtx))
                    {
                        return ancestorCtx;
                    }
                    cur = arena.GetTopology(cur).Parent;
                }
            }

            if (s_arenaContexts.TryGetValue(arena, out var arenaConfig))
            {
                return arenaConfig;
            }

            var localizer = node.IsNone ? LocalizationAmbient.TryGet(arena) : LocalizationAmbient.TryGetForNode(arena, node);
            if (localizer is not null)
            {
                return ResolveFromCulture(localizer.Culture) == AdmLocale.EnUS ? s_defaultEnUS : Default;
            }
        }

        return Default;
    }

    /// <summary>Registers an <see cref="AdmConfigProvider"/> root node for subtree-scoped ancestor resolution.</summary>
    internal static void RegisterProviderNode(NodeArena arena, NodeId providerRoot, AdmConfigContext context)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(context);
        var map = s_providerNodes.GetOrCreateValue(arena);
        map[providerRoot] = context;
    }

    /// <summary>Unregisters an <see cref="AdmConfigProvider"/> root node on unmount.</summary>
    internal static void UnregisterProviderNode(NodeArena arena, NodeId providerRoot)
    {
        if (s_providerNodes.TryGetValue(arena, out var map))
        {
            map.Remove(providerRoot);
        }
    }

    /// <summary>Associates a default <see cref="AdmConfigContext"/> with <paramref name="arena"/>.</summary>
    public static void SetForArena(NodeArena arena, AdmConfigContext context)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(context);
        s_arenaContexts.AddOrUpdate(arena, context);
    }

    /// <summary>Pushes this context onto the thread-local ambient mount scope stack until disposed.</summary>
    public ScopeGuard EnterScope()
    {
        s_ambientStack ??= new Stack<AdmConfigContext>(4);
        s_ambientStack.Push(this);
        return new ScopeGuard(this);
    }

    /// <summary>Updates <see cref="Theme"/> from a <see cref="ThemeConfig"/> and optional mobile token patch.</summary>
    public ResolvedTheme UpdateTheme(ThemeConfig config, AdmThemeTokenPatch tokenPatch = default)
    {
        ArgumentNullException.ThrowIfNull(config);
        var resolved = ThemeEngine.Resolve(config, Parent?.Theme);
        _theme.Value = resolved;
        _tokenPatch.Value = tokenPatch;
        return resolved;
    }

    private static float SanitizeInset(float px) => float.IsFinite(px) && px > 0f ? px : 0f;

    /// <summary>Zero-allocation scope guard restoring the previous ambient <see cref="AdmConfigContext"/> on disposal.</summary>
    public struct ScopeGuard : IDisposable
    {
        private AdmConfigContext? _pushed;

        internal ScopeGuard(AdmConfigContext pushed)
        {
            _pushed = pushed;
        }

        /// <inheritdoc />
        public void Dispose()
        {
            var pushed = _pushed;
            if (pushed is null)
            {
                return;
            }

            _pushed = null;
            if (s_ambientStack is { Count: > 0 } stack && ReferenceEquals(stack.Peek(), pushed))
            {
                stack.Pop();
            }
        }
    }
}
