using System.Globalization;
using System.Runtime.CompilerServices;
using WowUI.AntDesign;
using WowUI.Core;
using WowUI.Hosting;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Web3;

/// <summary>
/// Reactive, subtree-isolated Web3 wallet and network state context published by <see cref="Web3ConfigProvider"/>
/// and resolved via <see cref="ConditionalWeakTable{TKey, TValue}"/> without runtime reflection.
/// </summary>
public sealed class Web3Context
{
    private static readonly ConditionalWeakTable<NodeArena, Stack<Web3Context>> ArenaStacks = new();
    private static readonly ConditionalWeakTable<NodeArena, Dictionary<NodeId, Web3Context>> SubtreeScopes = new();

    private IReadOnlyList<Web3Chain>? _explicitChains;
    private IReadOnlyList<Web3WalletMetadata>? _explicitWallets;

    /// <summary>Creates a new reactive <see cref="Web3Context"/> attached to <paramref name="scheduler"/> (or <see cref="ReactiveScheduler.Current"/>).</summary>
    public Web3Context(
        IWeb3Adapter? adapter = null,
        Web3Chain? initialChain = null,
        Web3Locale? locale = null,
        IReadOnlyList<Web3Chain>? chains = null,
        IReadOnlyList<Web3WalletMetadata>? wallets = null,
        ReactiveScheduler? scheduler = null)
    {
        var sched = scheduler ?? ReactiveScheduler.Current;
        Adapter = adapter;
        Locale = locale ?? Web3Locale.EnUS;
        _explicitChains = chains;
        _explicitWallets = wallets;

        var defaultChain = initialChain
            ?? (chains is { Count: > 0 } ? chains[0] : null)
            ?? (adapter?.SupportedChains is { Count: > 0 } ? adapter.SupportedChains[0] : null)
            ?? Web3Chains.Ethereum;

        Account = new Signal<Web3Account?>(null, sched);
        Balance = new Signal<Web3Balance?>(null, sched);
        Chain = new Signal<Web3Chain>(defaultChain, sched);
        Connecting = new Signal<bool>(false, sched);
        LastError = new Signal<string?>(null, sched);
        ConnectedWallet = new Signal<Web3WalletMetadata?>(null, sched);
    }

    /// <summary>Reactive signal holding the currently connected <see cref="Web3Account"/>, or <see langword="null"/> when disconnected.</summary>
    public Signal<Web3Account?> Account { get; }

    /// <summary>Reactive signal holding the native balance of <see cref="Account"/> on <see cref="Chain"/>.</summary>
    public Signal<Web3Balance?> Balance { get; }

    /// <summary>Reactive signal holding the active <see cref="Web3Chain"/>.</summary>
    public Signal<Web3Chain> Chain { get; }

    /// <summary>Reactive signal indicating whether a wallet connection handshake is currently in progress.</summary>
    public Signal<bool> Connecting { get; }

    /// <summary>Reactive signal holding the most recent adapter error message, or <see langword="null"/>.</summary>
    public Signal<string?> LastError { get; }

    /// <summary>Reactive signal holding the metadata of the currently connected wallet.</summary>
    public Signal<Web3WalletMetadata?> ConnectedWallet { get; }

    /// <summary>Active chain-agnostic <see cref="IWeb3Adapter"/> powering wallet and RPC actions.</summary>
    public IWeb3Adapter? Adapter { get; set; }

    /// <summary>Active localization dictionary for Web3 UI components in this subtree.</summary>
    public Web3Locale Locale { get; set; }

    /// <summary>Optional callback invoked whenever <see cref="Account"/> connects or disconnects.</summary>
    public Action<Web3Account?>? OnAccountChange { get; set; }

    /// <summary>Optional callback invoked whenever <see cref="Chain"/> switches.</summary>
    public Action<Web3Chain>? OnChainChange { get; set; }

    /// <summary>Chains available for switching in this context.</summary>
    public IReadOnlyList<Web3Chain> AvailableChains
        => _explicitChains is { Count: > 0 }
            ? _explicitChains
            : (Adapter?.SupportedChains is { Count: > 0 } ? Adapter.SupportedChains : Web3Chains.All);

    /// <summary>Wallets available for selection in this context.</summary>
    public IReadOnlyList<Web3WalletMetadata> AvailableWallets
        => _explicitWallets is { Count: > 0 }
            ? _explicitWallets
            : (Adapter?.AvailableWallets is { Count: > 0 } ? Adapter.AvailableWallets : Web3Wallets.All);

    /// <summary>Updates the explicit chain/wallet overrides configured on this context.</summary>
    internal void UpdateOverrides(IReadOnlyList<Web3Chain>? chains, IReadOnlyList<Web3WalletMetadata>? wallets)
    {
        _explicitChains = chains;
        _explicitWallets = wallets;
    }

    /// <summary>
    /// Connects to <paramref name="wallet"/> through <see cref="Adapter"/>, refreshes the account's balance,
    /// and updates reactive signals. Records adapter failures into <see cref="LastError"/>.
    /// </summary>
    public async Task<Web3Account?> ConnectAsync(Web3WalletMetadata wallet, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(wallet);

        if (Adapter is null)
        {
            LastError.Value = "No Web3 adapter is configured.";
            return null;
        }

        Connecting.Value = true;
        LastError.Value = null;
        try
        {
            var account = await Adapter.ConnectAsync(wallet, cancellationToken);
            Account.Value = account;
            ConnectedWallet.Value = wallet;

            var activeChain = Chain.Peek();
            try
            {
                Balance.Value = await Adapter.GetBalanceAsync(account.Address, activeChain.Id, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                LastError.Value = ex.Message;
            }

            OnAccountChange?.Invoke(account);
            return account;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            LastError.Value = ex.Message;
            return null;
        }
        finally
        {
            Connecting.Value = false;
        }
    }

    /// <summary>Disconnects the active wallet session and clears account, balance, and error signals.</summary>
    public async Task DisconnectAsync(CancellationToken cancellationToken = default)
    {
        if (Adapter is not null)
        {
            await Adapter.DisconnectAsync(cancellationToken);
        }

        Account.Value = null;
        Balance.Value = null;
        ConnectedWallet.Value = null;
        LastError.Value = null;
        OnAccountChange?.Invoke(null);
    }

    /// <summary>
    /// Switches the active blockchain network to <paramref name="chainId"/> and refreshes the connected
    /// account balance on the newly selected chain.
    /// </summary>
    public async Task<Web3Chain> SwitchChainAsync(long chainId, CancellationToken cancellationToken = default)
    {
        LastError.Value = null;
        try
        {
            Web3Chain nextChain;
            if (Adapter is not null)
            {
                nextChain = await Adapter.SwitchChainAsync(chainId, cancellationToken);
            }
            else
            {
                nextChain = FindChain(chainId)
                    ?? throw new InvalidOperationException($"Unsupported chain ID {chainId}.");
            }

            Chain.Value = nextChain;

            var account = Account.Peek();
            if (account is not null && Adapter is not null)
            {
                Balance.Value = await Adapter.GetBalanceAsync(account.Address, nextChain.Id, cancellationToken);
            }

            OnChainChange?.Invoke(nextChain);
            return nextChain;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            LastError.Value = ex.Message;
            return Chain.Peek();
        }
    }

    /// <summary>Refreshes <see cref="Balance"/> for the currently connected account and active chain.</summary>
    public async Task<Web3Balance?> RefreshBalanceAsync(CancellationToken cancellationToken = default)
    {
        var account = Account.Peek();
        if (account is null || Adapter is null)
        {
            return null;
        }

        var balance = await Adapter.GetBalanceAsync(account.Address, Chain.Peek().Id, cancellationToken);
        Balance.Value = balance;
        return balance;
    }

    /// <summary>Returns the innermost <see cref="Web3Context"/> currently active on the mount stack of <paramref name="arena"/>.</summary>
    public static Web3Context? TryGetCurrent(NodeArena arena)
    {
        ArgumentNullException.ThrowIfNull(arena);
        return ArenaStacks.TryGetValue(arena, out var stack) && stack.Count > 0 ? stack.Peek() : null;
    }

    /// <summary>
    /// Resolves the nearest enclosing <see cref="Web3Context"/> for <paramref name="node"/> by walking its
    /// ancestor chain in <paramref name="arena"/>, isolating sibling <see cref="Web3ConfigProvider"/> subtrees.
    /// Falls back to the active synchronous mount stack when <paramref name="node"/> is detached during build.
    /// </summary>
    public static Web3Context? TryGetForNode(NodeArena arena, NodeId node)
    {
        ArgumentNullException.ThrowIfNull(arena);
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
        return TryGetCurrent(arena);
    }

    /// <summary>Resolves the active <see cref="Web3Locale"/> for <paramref name="arena"/> and optional <paramref name="node"/> (falls back to ambient <see cref="IWowLocalizer"/> or <see cref="Web3Locale.EnUS"/>).</summary>
    public static Web3Locale GetLocale(NodeArena? arena, NodeId node = default)
    {
        if (arena is null)
        {
            return Web3Locale.EnUS;
        }

        var ctx = node.IsNone ? TryGetCurrent(arena) : TryGetForNode(arena, node);
        if (ctx is not null)
        {
            return ctx.Locale;
        }

        var localizer = node.IsNone ? LocalizationAmbient.TryGet(arena) : LocalizationAmbient.TryGetForNode(arena, node);
        return localizer is not null ? Web3Locale.FromCulture(localizer.Culture) : Web3Locale.EnUS;
    }

    internal static IDisposable RegisterSubtreeScope(NodeArena arena, NodeId rootNode, Web3Context context)
    {
        var map = SubtreeScopes.GetValue(arena, static _ => new Dictionary<NodeId, Web3Context>());
        map[rootNode] = context;
        return new ActionDisposable(() =>
        {
            if (map.TryGetValue(rootNode, out var cur) && ReferenceEquals(cur, context))
            {
                map.Remove(rootNode);
            }
        });
    }

    internal static IDisposable Push(NodeArena arena, Web3Context context)
    {
        var stack = ArenaStacks.GetValue(arena, static _ => new Stack<Web3Context>());
        stack.Push(context);
        return new ActionDisposable(() =>
        {
            if (stack.Count > 0 && ReferenceEquals(stack.Peek(), context))
            {
                stack.Pop();
            }
            else if (stack.Count > 0)
            {
                var temp = new List<Web3Context>(stack.Count);
                while (stack.Count > 0)
                {
                    var item = stack.Pop();
                    if (!ReferenceEquals(item, context))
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

    private Web3Chain? FindChain(long chainId)
    {
        var list = AvailableChains;
        for (var i = 0; i < list.Count; i++)
        {
            if (list[i].Id == chainId)
            {
                return list[i];
            }
        }
        return Web3Chains.FindById(chainId);
    }
}

/// <summary>
/// Declarative Ant Design Web3 <c>&lt;Web3ConfigProvider&gt;</c> component (<c>Web3ConfigProvider.wowui</c> +
/// <c>Web3ConfigProvider.wowui.cs</c>) scoping a reactive <see cref="Web3Context"/>, <see cref="IWeb3Adapter"/>,
/// and <see cref="Web3Locale"/> to its descendant subtree without clobbering sibling providers.
/// </summary>
public partial class Web3ConfigProvider
{
    private Web3Context? _ownedContext;
    private Web3Context? _activeContext;
    private IDisposable? _mountPushScope;

    /// <summary>Active <see cref="Web3Context"/> published to descendants while mounted.</summary>
    public Web3Context ActiveContext => _activeContext
        ?? Context
        ?? (_ownedContext ??= new Web3Context(Adapter, InitialChain, Locale, Chains, Wallets));

    private string ResolvedLocaleCode => (Locale ?? _activeContext?.Locale ?? Web3Locale.EnUS).Code;

    private string ActiveChainIdText
        => (_activeContext?.Chain.Value ?? InitialChain ?? Web3Chains.Ethereum).Id.ToString(CultureInfo.InvariantCulture);

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        AttachArena(arena);

        var parentCtx = Web3Context.TryGetCurrent(arena);
        var effectiveLocale = Locale
            ?? parentCtx?.Locale
            ?? (LocalizationAmbient.TryGet(arena) is { } loc ? Web3Locale.FromCulture(loc.Culture) : Web3Locale.EnUS);
        var context = Context;
        if (context is null)
        {
            context = new Web3Context(
                adapter: Adapter ?? parentCtx?.Adapter,
                initialChain: InitialChain ?? parentCtx?.Chain.Peek(),
                locale: effectiveLocale,
                chains: Chains,
                wallets: Wallets,
                scheduler: ReactiveScheduler.Current);
            _ownedContext = context;
        }
        else
        {
            if (Adapter is not null)
            {
                context.Adapter = Adapter;
            }
            if (Locale is not null)
            {
                context.Locale = Locale;
            }
            if (Chains is not null || Wallets is not null)
            {
                context.UpdateOverrides(Chains, Wallets);
            }
        }

        context.OnAccountChange = OnAccountChange;
        context.OnChainChange = OnChainChange;
        _activeContext = context;

        // Push during synchronous slot construction so child components read this provider during OnBuilding,
        // then pop in OnBuilt once SubtreeScopes[rootNode] is registered so sibling providers stay 100% isolated.
        _mountPushScope = Web3Context.Push(arena, context);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        if (_activeContext is not null)
        {
            disposables.Add(Web3Context.RegisterSubtreeScope(arena, rootNode, _activeContext));
        }

        _mountPushScope?.Dispose();
        _mountPushScope = null;

        var scheduler = ReactiveScheduler.Current;
        disposables.Add(new ReactiveEffect(() =>
        {
            if (_activeContext is null)
            {
                return;
            }
            if (Adapter is not null)
            {
                _activeContext.Adapter = Adapter;
            }
            if (Locale is not null)
            {
                _activeContext.Locale = Locale;
            }
            _activeContext.UpdateOverrides(Chains, Wallets);
            _activeContext.OnAccountChange = OnAccountChange;
            _activeContext.OnChainChange = OnChainChange;
        }, scheduler));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    /// <inheritdoc />
    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ConfigProvider? config)
    {
        var token = Web3ThemeToken.FromAlias(theme.Alias);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, 0u);
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        _mountPushScope?.Dispose();
        _mountPushScope = null;
        base.OnUnmounting();
    }
}
