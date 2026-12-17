using System.Runtime.CompilerServices;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>
/// Ambient Ant Design configuration context attached to a <see cref="NodeArena"/> by <see cref="AntConfigProvider"/>,
/// giving descendant components zero-reflection access to active <see cref="ConfigProvider"/>, <see cref="Locale"/>,
/// <see cref="ComponentSize"/>, <see cref="ComponentDisabled"/>, and <see cref="Direction"/>.
/// </summary>
public sealed class AntConfigContext
{
    private static readonly ConditionalWeakTable<NodeArena, Stack<AntConfigContext>> ArenaStacks = new();

    public ConfigProvider Provider { get; }
    public AntControlSize ComponentSize { get; internal set; }
    public bool ComponentDisabled { get; internal set; }
    public AntDirection Direction { get; internal set; }
    public AntLocale Locale { get; internal set; }

    public AntConfigContext(
        ConfigProvider provider,
        AntControlSize componentSize,
        bool componentDisabled,
        AntDirection direction,
        AntLocale locale)
    {
        Provider = provider;
        ComponentSize = componentSize;
        ComponentDisabled = componentDisabled;
        Direction = direction;
        Locale = locale;
    }

    /// <summary>Returns the innermost active <see cref="AntConfigContext"/> mounted in <paramref name="arena"/>, if any.</summary>
    public static AntConfigContext? TryGetCurrent(NodeArena arena)
    {
        ArgumentNullException.ThrowIfNull(arena);
        return ArenaStacks.TryGetValue(arena, out var stack) && stack.Count > 0 ? stack.Peek() : null;
    }

    /// <summary>Returns the active <see cref="AntLocale"/> for <paramref name="arena"/> (defaults to <see cref="AntLocale.EnUS"/>).</summary>
    public static AntLocale GetLocale(NodeArena? arena)
        => arena is not null ? (TryGetCurrent(arena)?.Locale ?? AntLocale.EnUS) : AntLocale.EnUS;

    internal static IDisposable Push(NodeArena arena, AntConfigContext context)
    {
        var stack = ArenaStacks.GetValue(arena, static _ => new Stack<AntConfigContext>());
        stack.Push(context);
        return new ActionDisposable(() =>
        {
            if (stack.Count > 0 && ReferenceEquals(stack.Peek(), context))
            {
                stack.Pop();
            }
            else if (stack.Count > 0)
            {
                // Safe out-of-order unmount removal
                var temp = new List<AntConfigContext>(stack.Count);
                while (stack.Count > 0)
                {
                    var item = stack.Pop();
                    if (!ReferenceEquals(item, context)) temp.Add(item);
                }
                for (var i = temp.Count - 1; i >= 0; i--) stack.Push(temp[i]);
            }
        });
    }
}

/// <summary>
/// Declarative Ant Design v5 <c>&lt;ConfigProvider&gt;</c> wrapper component (<c>AntConfigProvider.wowui</c> + <c>AntConfigProvider.wowui.cs</c>)
/// providing nested theme scoping, component token overrides, <see cref="AntLocale"/>, <see cref="ComponentSize"/>,
/// <see cref="ComponentDisabled"/>, and <see cref="Direction"/> propagation to descendant components.
/// </summary>
public partial class AntConfigProvider
{
    private ConfigProvider? _ownedProvider;
    private AntConfigContext? _context;

    /// <summary>Optional external <see cref="ConfigProvider"/> instance; when omitted, one is created automatically (inheriting any outer <see cref="AntConfigProvider"/>).</summary>
    public ConfigProvider? Provider { get; set; }

    /// <summary>Optional component-level token override patches applied to the managed <see cref="ConfigProvider"/>.</summary>
    public AntdComponentTokenPatches ComponentPatches { get; set; }

    /// <summary>The active <see cref="ConfigProvider"/> instance for this subtree after mounting.</summary>
    public ConfigProvider ActiveProvider => Provider ?? (_ownedProvider ??= new ConfigProvider(Theme));

    /// <summary>The active <see cref="AntConfigContext"/> published for descendants while mounted.</summary>
    public AntConfigContext? ActiveContext => _context;

    private string SizeName => ComponentSize switch
    {
        AntControlSize.Small => "small",
        AntControlSize.Large => "large",
        _ => "middle"
    };

    /// <summary>Updates the theme configuration dynamically and cascades it to all mounted AntD descendants.</summary>
    public void UpdateTheme(ThemeConfig nextTheme, in AntdComponentTokenPatches patches = default)
    {
        Theme = nextTheme;
        ComponentPatches = patches;
        ActiveProvider.UpdateTheme(nextTheme, in patches);
        if (IsMountedAlive && MountedArena is { } arena)
        {
            ApplyTheme(arena, ActiveProvider);
        }
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        AttachArena(arena);

        var parentCtx = AntConfigContext.TryGetCurrent(arena);
        var provider = Provider;
        if (provider is null)
        {
            provider = new ConfigProvider(Theme, parentCtx?.Provider, parentCtx?.Provider.StyleCache);
            if (ComponentPatches.HasAnyOverride)
            {
                provider.UpdateComponentOverrides(ComponentPatches);
            }
            _ownedProvider = provider;
        }
        Config = provider;

        var effectiveLocale = Locale ?? parentCtx?.Locale ?? AntLocale.EnUS;
        _context = new AntConfigContext(provider, ComponentSize, ComponentDisabled, Direction, effectiveLocale);
        disposables.Add(AntConfigContext.Push(arena, _context));
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;
        disposables.Add(new ReactiveEffect(() =>
        {
            if (_context is null) return;
            _context.ComponentSize = ComponentSize;
            _context.ComponentDisabled = ComponentDisabled;
            _context.Direction = Direction;
            if (Locale is not null)
            {
                _context.Locale = Locale;
            }
        }, scheduler));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ConfigProvider? config)
    {
        var alias = theme.Alias;
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in alias, cache, 0u);
    }
}
