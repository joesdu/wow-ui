using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using WowUI.Core;
using WowUI.Hosting;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Web3;

/// <summary>
/// Application-wide Ant Design Web3 defaults applied by <see cref="AntDesignWeb3HostingExtensions.UseAntDesignWeb3"/>.
/// </summary>
public sealed class AntDesignWeb3Options
{
    /// <summary>Optional initial Ant Design theme applied when <c>UseAntDesign()</c> has not already configured one.</summary>
    public ThemeConfig? Theme { get; set; }

    /// <summary>Optional explicit <see cref="IWeb3Adapter"/>; falls back to any <see cref="IWeb3Adapter"/> registered in DI.</summary>
    public IWeb3Adapter? Adapter { get; set; }

    /// <summary>Optional initial blockchain network (defaults to adapter's first supported chain or Ethereum).</summary>
    public Web3Chain? InitialChain { get; set; }

    /// <summary>Localization strings for Web3 components (defaults to <see cref="Web3Locale.EnUS"/>).</summary>
    public Web3Locale Locale { get; set; } = Web3Locale.EnUS;

    /// <summary>Optional explicit list of selectable chains overriding adapter defaults.</summary>
    public IReadOnlyList<Web3Chain>? Chains { get; set; }

    /// <summary>Optional explicit list of selectable wallets overriding adapter defaults.</summary>
    public IReadOnlyList<Web3WalletMetadata>? Wallets { get; set; }

    /// <summary>Optional callback invoked whenever the connected <see cref="Web3Account"/> changes.</summary>
    public Action<Web3Account?>? OnAccountChange { get; set; }

    /// <summary>Optional callback invoked whenever the active <see cref="Web3Chain"/> changes.</summary>
    public Action<Web3Chain>? OnChainChange { get; set; }
}

/// <summary>Registers Ant Design Web3 with a WowUI application builder.</summary>
public static class AntDesignWeb3HostingExtensions
{
    /// <summary>
    /// Adds Ant Design Web3: idempotently ensures Ant Design base theming (<see cref="ConfigProvider"/> and
    /// <see cref="AntQRCode"/> support), registers a singleton <see cref="Web3Context"/> (resolving any DI-registered
    /// <see cref="IWeb3Adapter"/> when <see cref="AntDesignWeb3Options.Adapter"/> is unset), installs ambient
    /// <see cref="Web3Context"/> scoping and all 12 Web3 component stylesheets, and automatically re-applies styles on
    /// theme changes.
    /// </summary>
    public static TBuilder UseAntDesignWeb3<TBuilder>(this TBuilder builder, Action<AntDesignWeb3Options>? configure = null)
        where TBuilder : IWowUIBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        var options = new AntDesignWeb3Options();
        configure?.Invoke(options);

        builder.UseAntDesign(ant =>
        {
            if (options.Theme is not null)
            {
                ant.Theme = options.Theme;
            }
        });

        builder.Services.TryAddSingleton(options);
        builder.Services.TryAddSingleton(static sp =>
        {
            var opts = sp.GetRequiredService<AntDesignWeb3Options>();
            var adapter = opts.Adapter ?? sp.GetService<IWeb3Adapter>();
            var ctx = new Web3Context(
                adapter,
                opts.InitialChain,
                opts.Locale,
                opts.Chains,
                opts.Wallets,
                ReactiveScheduler.Current)
            {
                OnAccountChange = opts.OnAccountChange,
                OnChainChange = opts.OnChainChange
            };
            return ctx;
        });
        return builder.UseDesignSystem<TBuilder, AntDesignWeb3DesignSystem>();
    }
}

/// <summary><see cref="IWowUIDesignSystem"/> integration for Ant Design Web3.</summary>
public sealed class AntDesignWeb3DesignSystem : IWowUIDesignSystem
{
    private readonly ConfigProvider _provider;
    private readonly Web3Context _web3Context;

    /// <summary>Creates a new <see cref="AntDesignWeb3DesignSystem"/> sharing <paramref name="provider"/> and <paramref name="web3Context"/>.</summary>
    public AntDesignWeb3DesignSystem(ConfigProvider provider, Web3Context web3Context)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(web3Context);
        _provider = provider;
        _web3Context = web3Context;
    }

    /// <inheritdoc />
    public string Name => "Ant Design Web3";

    /// <summary>Shared reactive <see cref="Web3Context"/> published for the hosted window.</summary>
    public Web3Context Context => _web3Context;

    /// <inheritdoc />
    public IDisposable? Attach(WowUIContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var mountScope = Web3Context.Push(context.Arena, _web3Context);
        var subtreeScope = Web3Context.RegisterSubtreeScope(context.Arena, context.Root, _web3Context);

        return new ActionDisposable(() =>
        {
            subtreeScope.Dispose();
            mountScope.Dispose();
        });
    }

    /// <inheritdoc />
    public void ApplyTheme(WowUIContext context, WowComponent? rootComponent)
    {
        ArgumentNullException.ThrowIfNull(context);
        var theme = ReactiveScheduler.RunUntracked(() => _provider.Theme.Value);
        _ = Web3ThemeRegistry.ApplyWeb3Theme(context.Arena, NodeId.None, in theme, _provider.StyleCache);
    }
}
