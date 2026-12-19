using System.Runtime.CompilerServices;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.Hosting;

/// <summary>
/// Unified reactive zero-reflection localization service contract exposed to WowUI hosts, components, and UI libraries.
/// Reading <see cref="Culture"/>, <see cref="Direction"/>, <see cref="GetString"/>, <see cref="Format(string, string, string)"/>,
/// or <see cref="Plural"/> inside a reactive scope automatically tracks culture/direction changes.
/// </summary>
public interface IWowLocalizer
{
    /// <summary>Reactive signal holding the active normalized BCP-47 culture tag.</summary>
    IReadOnlySignal<string> CurrentCulture { get; }

    /// <summary>Reactive signal holding the active <see cref="LayoutDirection"/> (auto-detected or explicitly overridden).</summary>
    IReadOnlySignal<LayoutDirection> CurrentDirection { get; }

    /// <summary>Current normalized BCP-47 culture tag.</summary>
    string Culture { get; }

    /// <summary>Current resolved layout direction.</summary>
    LayoutDirection Direction { get; }

    /// <summary>Fallback BCP-47 culture tag used when a key is absent from the active culture chain.</summary>
    string FallbackCulture { get; }

    /// <summary>Switches the active BCP-47 <paramref name="culture"/> and optionally overrides <see cref="Direction"/>.</summary>
    void SetCulture(string culture, LayoutDirection? directionOverride = null);

    /// <summary>Overrides <see cref="Direction"/> independently of <see cref="Culture"/>, or passes <see langword="null"/> to restore automatic BCP-47 detection.</summary>
    void SetDirectionOverride(LayoutDirection? directionOverride);

    /// <summary>Looks up the localized string for <paramref name="key"/> using BCP-47 fallback traversal; returns <paramref name="key"/> when not found.</summary>
    string GetString(string key);

    /// <summary>Shorthand indexer forwarding to <see cref="GetString"/>.</summary>
    string this[string key] { get; }

    /// <summary>Looks up <paramref name="key"/> and formats named/positional placeholders without reflection.</summary>
    string Format(string key, params ReadOnlySpan<(string Name, string Value)> args);

    /// <summary>Looks up <paramref name="key"/> and replaces a single named string placeholder.</summary>
    string Format(string key, string argName, string argValue);

    /// <summary>Looks up a pipe-delimited cardinal plural template for <paramref name="key"/> and formats it for <paramref name="count"/>.</summary>
    string Plural(string key, long count, params ReadOnlySpan<(string Name, string Value)> args);
}

/// <summary>
/// Application-wide localization configuration passed to <see cref="WowLocalizationHostingExtensions.UseLocalization{TBuilder}"/>.
/// </summary>
public sealed class WowLocalizationOptions
{
    private readonly List<ILocalizationCatalog> _catalogs = [];
    private DictionaryLocalizationCatalog? _tailInlineCatalog;

    /// <summary>Initial active BCP-47 culture tag (defaults to <c>"en-US"</c>).</summary>
    public string DefaultCulture { get; set; } = "en-US";

    /// <summary>Fallback BCP-47 culture tag consulted when a key is absent from the active culture chain (defaults to <c>"en-US"</c>).</summary>
    public string FallbackCulture { get; set; } = "en-US";

    /// <summary>Optional explicit layout direction overriding automatic BCP-47 RTL detection.</summary>
    public LayoutDirection? DirectionOverride { get; set; }

    /// <summary>When <see langword="true"/> (default), <see cref="LocalizationDesignSystem"/> mirrors <see cref="IWowLocalizer.Direction"/> onto <see cref="WowUIContext.Direction"/> and the root inline style.</summary>
    public bool SyncRootDirection { get; set; } = true;

    /// <summary>Registered localization catalogs in insertion order (later catalogs take precedence over earlier ones for identical culture and key).</summary>
    public IReadOnlyList<ILocalizationCatalog> Catalogs => _catalogs;

    /// <summary>Registers a single localized string entry fluently.</summary>
    public WowLocalizationOptions AddString(string culture, string key, string value)
    {
        _tailInlineCatalog ??= AppendInlineCatalog();
        _tailInlineCatalog.Add(culture, key, value);
        return this;
    }

    /// <summary>Registers an <see cref="ILocalizationCatalog"/> fluently.</summary>
    public WowLocalizationOptions AddCatalog(ILocalizationCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        _tailInlineCatalog = null;
        _catalogs.Add(catalog);
        return this;
    }

    /// <summary>Parses a multi-culture JSON catalog using source-generated <see cref="LocalizationJsonContext"/> and registers it fluently.</summary>
    public WowLocalizationOptions AddJsonCatalog(string json)
    {
        var catalog = new DictionaryLocalizationCatalog().AddFromJson(json);
        return AddCatalog(catalog);
    }

    private DictionaryLocalizationCatalog AppendInlineCatalog()
    {
        var catalog = new DictionaryLocalizationCatalog();
        _catalogs.Add(catalog);
        return catalog;
    }
}

/// <summary>
/// Default reactive zero-reflection implementation of <see cref="IWowLocalizer"/> backed by <see cref="Signal{T}"/>
/// bound to the UI <see cref="ReactiveScheduler"/> and an ordered list of <see cref="ILocalizationCatalog"/> sources.
/// </summary>
public sealed class WowLocalizationService : IWowLocalizer
{
    private readonly ReactiveScheduler _scheduler;
    private readonly Signal<string> _culture;
    private readonly Signal<LayoutDirection> _direction;
    private readonly Signal<int> _catalogVersion;
    private readonly Lock _catalogLock = new();
    private readonly List<ILocalizationCatalog> _catalogs = [];
    private LayoutDirection? _directionOverride;

    /// <summary>Creates a new <see cref="WowLocalizationService"/> configured from <paramref name="options"/> and bound to <paramref name="scheduler"/> (or <see cref="ReactiveScheduler.Current"/>).</summary>
    public WowLocalizationService(WowLocalizationOptions? options = null, ReactiveScheduler? scheduler = null)
    {
        var opts = options ?? new WowLocalizationOptions();
        _scheduler = scheduler ?? ReactiveScheduler.Current;

        var initialCulture = CultureDirectionHelper.NormalizeCultureTag(opts.DefaultCulture);
        if (initialCulture.Length == 0)
        {
            initialCulture = "en-US";
        }

        var fallback = CultureDirectionHelper.NormalizeCultureTag(opts.FallbackCulture);
        FallbackCulture = fallback.Length > 0 ? fallback : "en-US";

        _directionOverride = opts.DirectionOverride;
        var initialDirection = _directionOverride ?? CultureDirectionHelper.GetDirection(initialCulture);

        _culture = new Signal<string>(initialCulture, _scheduler);
        _direction = new Signal<LayoutDirection>(initialDirection, _scheduler);
        _catalogVersion = new Signal<int>(0, _scheduler);

        for (var i = 0; i < opts.Catalogs.Count; i++)
        {
            _catalogs.Add(opts.Catalogs[i]);
        }
    }

    /// <inheritdoc />
    public IReadOnlySignal<string> CurrentCulture => _culture;

    /// <inheritdoc />
    public IReadOnlySignal<LayoutDirection> CurrentDirection => _direction;

    /// <inheritdoc />
    public string Culture => _culture.Value;

    /// <inheritdoc />
    public LayoutDirection Direction => _direction.Value;

    /// <inheritdoc />
    public string FallbackCulture { get; }

    /// <summary>Explicit layout direction override currently active, or <see langword="null"/> when following BCP-47 auto-detection.</summary>
    public LayoutDirection? DirectionOverride => _directionOverride;

    /// <summary>Owning <see cref="ReactiveScheduler"/> for this service's reactive signals.</summary>
    public ReactiveScheduler Scheduler => _scheduler;

    /// <summary>Appends <paramref name="catalog"/> at runtime with highest lookup priority and notifies reactive observers.</summary>
    public void AddCatalog(ILocalizationCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        lock (_catalogLock)
        {
            _catalogs.Add(catalog);
        }

        if (_scheduler.CheckAccess())
        {
            _catalogVersion.Value = _catalogVersion.Peek() + 1;
        }
        else
        {
            _scheduler.PostToFrame(() => _catalogVersion.Value = _catalogVersion.Peek() + 1);
        }
    }

    /// <inheritdoc />
    public void SetCulture(string culture, LayoutDirection? directionOverride = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(culture);
        var normalized = CultureDirectionHelper.NormalizeCultureTag(culture);
        _directionOverride = directionOverride;
        var nextDirection = directionOverride ?? CultureDirectionHelper.GetDirection(normalized);

        _scheduler.Batch(() =>
        {
            _culture.Value = normalized;
            _direction.Value = nextDirection;
        });
    }

    /// <inheritdoc />
    public void SetDirectionOverride(LayoutDirection? directionOverride)
    {
        _directionOverride = directionOverride;
        _direction.Value = directionOverride ?? CultureDirectionHelper.GetDirection(_culture.Peek());
    }

    /// <summary>Attempts to resolve <paramref name="key"/> from registered catalogs along the BCP-47 fallback chain.</summary>
    public bool TryGetString(string key, out string value)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (key.Length == 0)
        {
            value = string.Empty;
            return false;
        }

        var activeCulture = _culture.Value;
        _ = _catalogVersion.Value;

        ILocalizationCatalog[] snapshot;
        lock (_catalogLock)
        {
            if (_catalogs.Count == 0)
            {
                value = string.Empty;
                return false;
            }
            snapshot = _catalogs.ToArray();
        }

        foreach (var candidateCulture in CultureDirectionHelper.EnumerateFallbackCultures(activeCulture, FallbackCulture))
        {
            for (var i = snapshot.Length - 1; i >= 0; i--)
            {
                if (snapshot[i].TryGetString(candidateCulture, key, out var found))
                {
                    value = found;
                    return true;
                }
            }
        }

        value = string.Empty;
        return false;
    }

    /// <inheritdoc />
    public string GetString(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return key.Length == 0 ? string.Empty : (TryGetString(key, out var found) ? found : key);
    }

    /// <inheritdoc />
    public string this[string key] => GetString(key);

    /// <inheritdoc />
    public string Format(string key, params ReadOnlySpan<(string Name, string Value)> args)
        => LocalizationFormatter.Format(GetString(key), args);

    /// <inheritdoc />
    public string Format(string key, string argName, string argValue)
        => LocalizationFormatter.Format(GetString(key), argName, argValue);

    /// <inheritdoc />
    public string Plural(string key, long count, params ReadOnlySpan<(string Name, string Value)> args)
        => LocalizationFormatter.FormatPlural(GetString(key), count, args);
}

/// <summary>
/// Arena- and subtree-scoped ambient <see cref="IWowLocalizer"/> registry using <see cref="ConditionalWeakTable{TKey, TValue}"/>,
/// allowing UI libraries and components to discover the active window or subtree localizer without coupling to platform hosts.
/// </summary>
public static class LocalizationAmbient
{
    private static readonly ConditionalWeakTable<NodeArena, IWowLocalizer> ArenaLocalizers = new();
    private static readonly ConditionalWeakTable<NodeArena, Stack<IWowLocalizer>> SubtreeStacks = new();
    private static readonly ConditionalWeakTable<NodeArena, Dictionary<NodeId, IWowLocalizer>> SubtreeScopes = new();

    /// <summary>Registers <paramref name="localizer"/> as the arena-wide ambient localizer until the returned handle is disposed.</summary>
    public static IDisposable Register(NodeArena arena, IWowLocalizer localizer)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(localizer);

        ArenaLocalizers.AddOrUpdate(arena, localizer);
        return new ActionDisposable(() =>
        {
            if (ArenaLocalizers.TryGetValue(arena, out var current) && ReferenceEquals(current, localizer))
            {
                ArenaLocalizers.Remove(arena);
            }
        });
    }

    /// <summary>Returns the innermost pushed subtree localizer or the arena-wide <see cref="IWowLocalizer"/> for <paramref name="arena"/>, or <see langword="null"/>.</summary>
    public static IWowLocalizer? TryGet(NodeArena? arena)
    {
        if (arena is null)
        {
            return null;
        }

        if (SubtreeStacks.TryGetValue(arena, out var stack) && stack.Count > 0)
        {
            return stack.Peek();
        }

        return ArenaLocalizers.TryGetValue(arena, out var localizer) ? localizer : null;
    }

    /// <summary>Pushes a transient subtree <see cref="IWowLocalizer"/> onto <paramref name="arena"/>'s mount stack until disposed.</summary>
    public static IDisposable PushSubtree(NodeArena arena, IWowLocalizer localizer)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(localizer);

        var stack = SubtreeStacks.GetValue(arena, static _ => new Stack<IWowLocalizer>());
        stack.Push(localizer);
        return new ActionDisposable(() =>
        {
            if (stack.Count > 0 && ReferenceEquals(stack.Peek(), localizer))
            {
                stack.Pop();
            }
            else if (stack.Count > 0)
            {
                var temp = new List<IWowLocalizer>(stack.Count);
                while (stack.Count > 0)
                {
                    var item = stack.Pop();
                    if (!ReferenceEquals(item, localizer))
                    {
                        temp.Add(item);
                    }
                }
                for (var i = temp.Count - 1; i >= 0; i--)
                {
                    stack.Push(temp[i]);
                }
            }
        });
    }

    /// <summary>Anchors a subtree-isolated <see cref="IWowLocalizer"/> at <paramref name="rootNode"/> in <paramref name="arena"/> until disposed.</summary>
    public static IDisposable RegisterSubtreeScope(NodeArena arena, NodeId rootNode, IWowLocalizer localizer)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(localizer);

        var map = SubtreeScopes.GetValue(arena, static _ => new Dictionary<NodeId, IWowLocalizer>());
        map[rootNode] = localizer;
        return new ActionDisposable(() =>
        {
            if (map.TryGetValue(rootNode, out var current) && ReferenceEquals(current, localizer))
            {
                map.Remove(rootNode);
            }
        });
    }

    /// <summary>
    /// Resolves the nearest enclosing <see cref="IWowLocalizer"/> for <paramref name="node"/> by walking its ancestor
    /// chain in <paramref name="arena"/>, falling back to <see cref="TryGet(NodeArena?)"/>.
    /// </summary>
    public static IWowLocalizer? TryGetForNode(NodeArena? arena, NodeId node)
    {
        if (arena is null)
        {
            return null;
        }

        if (!node.IsNone && arena.IsAlive(node) && SubtreeScopes.TryGetValue(arena, out var map) && map.Count > 0)
        {
            var cur = node;
            while (!cur.IsNone && arena.IsAlive(cur))
            {
                if (map.TryGetValue(cur, out var scoped))
                {
                    return scoped;
                }
                cur = arena.GetTopology(cur).Parent;
            }
        }

        return TryGet(arena);
    }
}

/// <summary>Registers unified zero-reflection localization services on any <see cref="IWowUIBuilder"/> host.</summary>
public static class WowLocalizationHostingExtensions
{
    /// <summary>
    /// Registers singleton <see cref="WowLocalizationService"/>, <see cref="IWowLocalizer"/>, and <see cref="LocalizationDesignSystem"/>
    /// so every hosted window receives ambient localization and automatic root <see cref="LayoutDirection"/> synchronization.
    /// </summary>
    public static TBuilder UseLocalization<TBuilder>(this TBuilder builder, Action<WowLocalizationOptions>? configure = null)
        where TBuilder : IWowUIBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        var options = new WowLocalizationOptions();
        configure?.Invoke(options);

        builder.Services.TryAddSingleton(options);
        // Created lazily on the UI thread (when the window resolves its design systems) so its reactive signals bind to the UI scheduler.
        builder.Services.TryAddSingleton(static sp => new WowLocalizationService(sp.GetRequiredService<WowLocalizationOptions>()));
        builder.Services.TryAddSingleton<IWowLocalizer>(static sp => sp.GetRequiredService<WowLocalizationService>());
        return builder.UseDesignSystem<TBuilder, LocalizationDesignSystem>();
    }
}

/// <summary>
/// <see cref="IWowUIDesignSystem"/> integration wiring <see cref="IWowLocalizer"/> into <see cref="WowUIContext"/>,
/// <see cref="LocalizationAmbient"/>, and root inline <see cref="LayoutDirection"/> synchronization.
/// </summary>
public sealed class LocalizationDesignSystem : IWowUIDesignSystem
{
    private readonly IWowLocalizer _localizer;
    private readonly WowLocalizationOptions _options;

    /// <summary>Creates a new <see cref="LocalizationDesignSystem"/> driven by <paramref name="localizer"/> and <paramref name="options"/>.</summary>
    public LocalizationDesignSystem(IWowLocalizer localizer, WowLocalizationOptions options)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        ArgumentNullException.ThrowIfNull(options);
        _localizer = localizer;
        _options = options;
    }

    /// <inheritdoc />
    public string Name => "WowUI Localization";

    /// <summary>Application-wide localizer attached to hosted windows.</summary>
    public IWowLocalizer Localizer => _localizer;

    /// <inheritdoc />
    public IDisposable? Attach(WowUIContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var localizer = (context.Services.GetService(typeof(IWowLocalizer)) as IWowLocalizer) ?? _localizer;
        var ambientHandle = LocalizationAmbient.Register(context.Arena, localizer);
        context.Localizer = localizer;

        var effectScheduler = (localizer.CurrentCulture as Signal<string>)?.Scheduler ?? context.Scheduler;
        var initialized = false;
        var effect = new ReactiveEffect(() =>
        {
            _ = localizer.CurrentCulture.Value;
            var direction = localizer.CurrentDirection.Value;

            if (_options.SyncRootDirection)
            {
                context.Direction = direction;
                ApplyRootDirectionInlineStyle(context, direction);
            }

            if (initialized)
            {
                context.InvalidateTheme();
            }

            initialized = true;
        }, effectScheduler);

        return new ActionDisposable(() =>
        {
            effect.Dispose();
            ambientHandle.Dispose();
            if (ReferenceEquals(context.Localizer, localizer))
            {
                context.Localizer = null;
            }
        });
    }

    /// <inheritdoc />
    public void ApplyTheme(WowUIContext context, WowComponent? rootComponent)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (_options.SyncRootDirection)
        {
            context.Direction = ReactiveScheduler.RunUntracked(() => _localizer.Direction);
        }
    }

    private static void ApplyRootDirectionInlineStyle(WowUIContext context, LayoutDirection direction)
    {
        if (!context.Arena.IsAlive(context.Root))
        {
            return;
        }

        var inline = StyleResolver.GetInlineStyle(context.Arena, context.Root) ?? new StyleDeclaration();
        // Preserve any host-applied safe-area padding on the root node when committing inline style updates.
        if (!inline.Padding.HasValue)
        {
            var existingPadding = context.Arena.GetLayoutSpec(context.Root).Padding;
            if (existingPadding != EdgeInsets.Zero)
            {
                inline.Padding = existingPadding;
            }
        }

        inline.Direction = direction;
        StyleResolver.SetInlineStyle(context.Arena, context.Root, inline);
        context.Arena.MarkDirty(context.Root, DirtyFlags.Style | DirtyFlags.Layout | DirtyFlags.Paint);
    }
}
