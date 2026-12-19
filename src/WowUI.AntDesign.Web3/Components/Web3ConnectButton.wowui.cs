using WowUI.AntDesign;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Web3;

/// <summary>
/// Ant Design Web3 wallet connection trigger and account bar (<c>Web3ConnectButton.wowui</c> +
/// <c>Web3ConnectButton.wowui.cs</c>) displaying Disconnected, Connecting, and Connected states
/// with optional chain selector pill, exact balance display, ENS/truncated address, and disconnect action.
/// </summary>
public partial class Web3ConnectButton
{
    private readonly ScopedState<Web3Context?> _explicitContext = new();
    private readonly ScopedState<Web3Context?> _ambientContext = new();
    private NodeId _actionButtonNode = NodeId.None;
    private NodeId _chainPillNode = NodeId.None;
    private NodeId _balanceNode = NodeId.None;
    private NodeId _profileButtonNode = NodeId.None;
    private NodeId _disconnectButtonNode = NodeId.None;
    private NodeId _labelNode = NodeId.None;

    /// <summary>Optional explicit <see cref="Web3Context"/> overriding enclosing <see cref="Web3ConfigProvider"/>.</summary>
    public Web3Context? ExplicitContext
    {
        get => _explicitContext.Value;
        set => _explicitContext.Value = value;
    }

    /// <summary>Optional callback invoked when clicking the connected profile badge.</summary>
    public Action<Web3Account>? OnProfileClick { get; set; }

    /// <summary>Active action button node when disconnected or connecting.</summary>
    public NodeId ActionButtonNode => _actionButtonNode;

    /// <summary>Chain selector pill node when connected and <see cref="ShowChainSelector"/> is enabled.</summary>
    public NodeId ChainPillNode => _chainPillNode;

    /// <summary>Balance label node when connected and <see cref="ShowBalance"/> is enabled.</summary>
    public NodeId BalanceNode => _balanceNode;

    /// <summary>Connected account/ENS pill button node.</summary>
    public NodeId ProfileButtonNode => _profileButtonNode;

    /// <summary>Connected disconnect button node.</summary>
    public NodeId DisconnectButtonNode => _disconnectButtonNode;

    /// <summary>Primary text label node inside the active button.</summary>
    public NodeId LabelNode => _labelNode;

    /// <summary>Effective connected account (explicit <see cref="Account"/> prop or ambient <see cref="Web3Context.Account"/>).</summary>
    public Web3Account? EffectiveAccount => Account ?? ActiveContext?.Account.Value;

    /// <summary>Effective account balance (explicit <see cref="Balance"/> prop or ambient <see cref="Web3Context.Balance"/>).</summary>
    public Web3Balance? EffectiveBalance => Balance ?? ActiveContext?.Balance.Value;

    /// <summary>Effective blockchain network (explicit <see cref="Chain"/> prop or ambient <see cref="Web3Context.Chain"/>).</summary>
    public Web3Chain? EffectiveChain => Chain ?? ActiveContext?.Chain.Value;

    /// <summary>True while either <see cref="Connecting"/> or the ambient <see cref="Web3Context.Connecting"/> signal is active.</summary>
    public bool IsConnecting => Connecting || (ActiveContext?.Connecting.Value == true);

    /// <summary>True when not connecting and an account is connected.</summary>
    public bool IsConnected => !IsConnecting && EffectiveAccount is { Status: Web3AccountStatus.Connected };

    /// <summary>Formatted balance string (e.g. <c>"2.5 ETH"</c>), or empty when no balance is available.</summary>
    public string FormattedBalance => EffectiveBalance?.FormatWithSymbol() ?? string.Empty;

    /// <summary>Account display text showing ENS/domain name when present, or middle-truncated address.</summary>
    public string AccountLabel
    {
        get
        {
            var account = EffectiveAccount;
            if (account is null)
            {
                return string.Empty;
            }
            return !string.IsNullOrWhiteSpace(account.Name)
                ? account.Name
                : Web3Formatting.FormatAddress(account.Address);
        }
    }

    private Web3Context? ActiveContext => ExplicitContext ?? _ambientContext.Value;

    private Web3Locale ActiveLocale => ActiveContext?.Locale ?? Web3Locale.EnUS;

    private string ResolvedConnectLabel => !string.IsNullOrEmpty(ConnectText)
        ? ConnectText
        : ActiveLocale.ConnectWallet;

    private string ConnectingLabel => ActiveLocale.Connecting;

    private string DisconnectLabel => ActiveLocale.Disconnect;

    private string ChainLabel => EffectiveChain?.Name ?? string.Empty;

    private string ConnectionStatusAttr => IsConnecting
        ? "connecting"
        : (IsConnected ? "connected" : "disconnected");

    /// <summary>Programmatically triggers the connect click action unless disabled or already connecting.</summary>
    public void TriggerConnect()
    {
        if (Disabled || IsConnecting)
        {
            return;
        }
        OnConnectClick?.Invoke();
    }

    /// <summary>Programmatically triggers the disconnect action unless disabled.</summary>
    public void TriggerDisconnect()
    {
        if (Disabled)
        {
            return;
        }
        OnDisconnectClick?.Invoke();
    }

    /// <summary>Programmatically selects <paramref name="chain"/> and notifies <see cref="OnSwitchChain"/>.</summary>
    public void SelectChain(Web3Chain chain)
    {
        ArgumentNullException.ThrowIfNull(chain);
        if (Disabled)
        {
            return;
        }
        OnSwitchChain?.Invoke(chain);
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _explicitContext.Attach(ref disposables);
        _ambientContext.Attach(ref disposables);
        _ambientContext.Value = _explicitContext.Peek() ?? Web3Context.TryGetCurrent(ctx.Arena);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        disposables.Add(new ReactiveEffect(() =>
        {
            if (!arena.IsAlive(rootNode)) return;
            SyncSemantics(arena, rootNode);
        }, ReactiveScheduler.Current));
        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    /// <inheritdoc />
    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        if (rootNode.IsNone || !arena.IsAlive(rootNode)) return;

        var isConnecting = IsConnecting;
        var isConnected = IsConnected;
        var disabled = Disabled;
        var connectLabel = ResolvedConnectLabel;
        var connectingLabel = ConnectingLabel;
        var accountLabel = AccountLabel;
        var balanceText = FormattedBalance;
        var chainLabel = ChainLabel;

        if (isConnecting)
        {
            ApplyRootSemantics(
                arena,
                rootNode,
                role: SemanticsRole.Button,
                name: connectingLabel,
                value: "connecting",
                isEnabled: false,
                isFocusable: false);
        }
        else if (isConnected)
        {
            ApplyRootSemantics(
                arena,
                rootNode,
                role: SemanticsRole.Group,
                name: !string.IsNullOrEmpty(accountLabel) ? accountLabel : connectLabel,
                value: !string.IsNullOrEmpty(balanceText) ? balanceText : (string.IsNullOrEmpty(chainLabel) ? "connected" : chainLabel),
                helpText: !string.IsNullOrEmpty(chainLabel) ? chainLabel : null,
                isEnabled: !disabled);
        }
        else
        {
            ApplyRootSemantics(
                arena,
                rootNode,
                role: SemanticsRole.Button,
                name: connectLabel,
                value: "disconnected",
                isEnabled: !disabled,
                isFocusable: !disabled);
        }
    }

    /// <inheritdoc />
    protected override void OnMounted()
    {
        base.OnMounted();
        if (MountedArena is { } arena && !RootNode.IsNone && arena.IsAlive(RootNode))
        {
            var scoped = _explicitContext.Peek() ?? Web3Context.TryGetForNode(arena, RootNode);
            if (scoped is not null && !ReferenceEquals(_ambientContext.Peek(), scoped))
            {
                _ambientContext.Value = scoped;
            }
            SyncSemantics(arena, RootNode);
        }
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

    private void HandleConnectClick(RoutedEvent evt)
    {
        if (Disabled || IsConnecting)
        {
            evt.StopImmediatePropagation();
            return;
        }
        OnConnectClick?.Invoke();
    }

    private void HandleDisconnectClick(RoutedEvent evt)
    {
        if (Disabled)
        {
            evt.StopImmediatePropagation();
            return;
        }
        OnDisconnectClick?.Invoke();
    }

    private void HandleProfileClick(RoutedEvent evt)
    {
        if (Disabled)
        {
            evt.StopImmediatePropagation();
            return;
        }
        if (EffectiveAccount is { } account)
        {
            OnProfileClick?.Invoke(account);
        }
    }

    private void HandleChainPillClick(RoutedEvent evt)
    {
        if (Disabled)
        {
            evt.StopImmediatePropagation();
            return;
        }

        var chains = AvailableChains is { Count: > 0 }
            ? AvailableChains
            : (ActiveContext?.AvailableChains ?? Web3Chains.All);
        if (chains.Count == 0)
        {
            return;
        }

        var current = EffectiveChain;
        var nextIndex = 0;
        if (current is not null)
        {
            for (var i = 0; i < chains.Count; i++)
            {
                if (chains[i].Id == current.Id)
                {
                    nextIndex = (i + 1) % chains.Count;
                    break;
                }
            }
        }

        OnSwitchChain?.Invoke(chains[nextIndex]);
    }
}
