using WowUI.AntDesign;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Style;

namespace WowUI.AntDesign.Web3;

/// <summary>
/// Ant Design Web3 zero-boilerplate connector composing <see cref="Web3ConnectButton"/> and
/// <see cref="Web3ConnectModal"/> wired directly to the enclosing <see cref="Web3ConfigProvider"/> / <see cref="IWeb3Adapter"/>
/// for turnkey connect, disconnect, and chain-switching workflows.
/// </summary>
public sealed class Web3Connector : Web3DeclarativeComponentBase
{
    private static readonly ComponentStyleKey ConnectorStyleKey = ComponentStyleKey.Register("Web3Connector");
    private static readonly ushort ClsRoot = CssAtomRegistry.Intern("ant-web3-connector");

    private readonly Web3State<bool> _isModalOpen;
    private readonly Web3State<Web3ConnectModalMode> _modalMode;
    private readonly Web3State<bool> _showBalance;
    private readonly Web3State<bool> _showChainSelector;
    private readonly Web3State<bool> _quickConnect;

    private Web3Context? _fallbackContext;
    private Web3ConnectButton? _connectButton;
    private Web3ConnectModal? _connectModal;

    /// <summary>Creates a new <see cref="Web3Connector"/> instance.</summary>
    public Web3Connector()
    {
        _isModalOpen = CreateState(false);
        _modalMode = CreateState(Web3ConnectModalMode.Normal);
        _showBalance = CreateState(true);
        _showChainSelector = CreateState(true);
        _quickConnect = CreateState(false);
    }

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ConnectorStyleKey;

    /// <summary>Optional <see cref="IWeb3Adapter"/> used when mounted outside a <see cref="Web3ConfigProvider"/>.</summary>
    public IWeb3Adapter? Adapter { get; set; }

    /// <summary>Optional wallet list override forwarded to <see cref="Web3ConnectModal"/>.</summary>
    public IReadOnlyList<Web3WalletMetadata>? WalletList { get; set; }

    /// <summary>Optional wallet group ordering forwarded to <see cref="Web3ConnectModal"/>.</summary>
    public IReadOnlyList<string>? GroupOrder { get; set; }

    /// <summary>Optional chain list override forwarded to <see cref="Web3ConnectButton"/>.</summary>
    public IReadOnlyList<Web3Chain>? AvailableChains { get; set; }

    /// <summary>Layout mode forwarded to the composed <see cref="Web3ConnectModal"/>.</summary>
    public Web3ConnectModalMode ModalMode
    {
        get => _modalMode.Value;
        set => _modalMode.Value = value;
    }

    /// <summary>Whether the composed <see cref="Web3ConnectButton"/> displays the connected account's balance.</summary>
    public bool ShowBalance
    {
        get => _showBalance.Value;
        set => _showBalance.Value = value;
    }

    /// <summary>Whether the composed <see cref="Web3ConnectButton"/> displays the chain switcher pill.</summary>
    public bool ShowChainSelector
    {
        get => _showChainSelector.Value;
        set => _showChainSelector.Value = value;
    }

    /// <summary>When <see langword="true"/>, clicking the button connects immediately with the first available wallet without opening the modal.</summary>
    public bool QuickConnect
    {
        get => _quickConnect.Value;
        set => _quickConnect.Value = value;
    }

    /// <summary>True while the composed <see cref="Web3ConnectModal"/> is open.</summary>
    public bool IsModalOpen => _isModalOpen.Value;

    /// <summary>Composed <see cref="Web3ConnectButton"/> child component.</summary>
    public Web3ConnectButton? ConnectButton => _connectButton;

    /// <summary>Composed <see cref="Web3ConnectModal"/> child component.</summary>
    public Web3ConnectModal? ConnectModal => _connectModal;

    /// <summary>Resolved active <see cref="Web3Context"/> (enclosing <see cref="Web3ConfigProvider"/> context or local fallback).</summary>
    public Web3Context ActiveContext => ResolveOrCreateContext();

    /// <summary>Callback raised after a wallet successfully connects.</summary>
    public Action<Web3Account>? OnConnected { get; set; }

    /// <summary>Callback raised after the active wallet disconnects.</summary>
    public Action? OnDisconnected { get; set; }

    /// <summary>Callback raised after the active blockchain network switches.</summary>
    public Action<Web3Chain>? OnChainSwitched { get; set; }

    /// <summary>Callback raised when a wallet connection or chain-switch error occurs.</summary>
    public Action<string>? OnError { get; set; }

    /// <summary>Opens the composed <see cref="Web3ConnectModal"/>.</summary>
    public void OpenModal()
    {
        _isModalOpen.Value = true;
        if (_connectModal is not null)
        {
            _connectModal.Open = true;
        }
    }

    /// <summary>Closes the composed <see cref="Web3ConnectModal"/>.</summary>
    public void CloseModal()
    {
        _isModalOpen.Value = false;
        if (_connectModal is not null)
        {
            _connectModal.Open = false;
        }
    }

    /// <summary>Connects to <paramref name="wallet"/> through <see cref="ActiveContext"/> and updates modal/error state.</summary>
    public async Task<Web3Account?> ConnectWithWalletAsync(Web3WalletMetadata wallet, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(wallet);
        var context = ResolveOrCreateContext();
        var account = await context.ConnectAsync(wallet, cancellationToken);
        if (account is not null)
        {
            CloseModal();
            OnConnected?.Invoke(account);
            return account;
        }

        var err = context.LastError.Peek() ?? "Wallet connection failed.";
        _connectModal?.SetError(err);
        OnError?.Invoke(err);
        return null;
    }

    /// <summary>Disconnects the active wallet through <see cref="ActiveContext"/>.</summary>
    public async Task DisconnectAsync(CancellationToken cancellationToken = default)
    {
        var context = ResolveOrCreateContext();
        await context.DisconnectAsync(cancellationToken);
        OnDisconnected?.Invoke();
    }

    /// <summary>Switches the active blockchain network to <paramref name="chainId"/> through <see cref="ActiveContext"/>.</summary>
    public async Task<Web3Chain> SwitchChainAsync(long chainId, CancellationToken cancellationToken = default)
    {
        var context = ResolveOrCreateContext();
        var nextChain = await context.SwitchChainAsync(chainId, cancellationToken);
        var err = context.LastError.Peek();
        if (!string.IsNullOrEmpty(err))
        {
            OnError?.Invoke(err);
        }
        else
        {
            OnChainSwitched?.Invoke(nextChain);
        }
        return nextChain;
    }

    /// <inheritdoc />
    protected override UiNode RenderWeb3()
    {
        return Ui.Div("ant-web3-connector", b =>
        {
            b.Add(CreateArenaProbe());
            b.Add(Ui.Component(() => new Web3ConnectButton
            {
                ExplicitContext = ExplicitWeb3Context,
                AvailableChains = AvailableChains,
                OnConnectClick = HandleButtonConnectClick,
                OnDisconnectClick = () => RunAsync(DisconnectAsync),
                OnSwitchChain = chain => RunAsync(ct => SwitchChainAsync(chain.Id, ct))
            })
            .Bind(btn =>
            {
                btn.ShowBalance = _showBalance.Value;
                btn.ShowChainSelector = _showChainSelector.Value;
                btn.QuickConnect = _quickConnect.Value;
            })
            .Ref(btn => _connectButton = btn));

            b.Add(Ui.Component(() => new Web3ConnectModal
            {
                ExplicitWeb3Context = ExplicitWeb3Context,
                Adapter = Adapter,
                WalletList = WalletList,
                GroupOrder = GroupOrder,
                OnConnectWalletAsync = async wallet => _ = await ConnectWithWalletAsync(wallet),
                OnClose = () => _isModalOpen.Value = false
            })
            .Bind(modal =>
            {
                modal.Open = _isModalOpen.Value;
                modal.Mode = _modalMode.Value;
            })
            .Ref(modal => _connectModal = modal));
        });
    }

    /// <inheritdoc />
    protected override void OnWeb3Mounted(NodeArena arena)
    {
        var resolved = ResolveWeb3Context();
        if (resolved is null && Adapter is not null)
        {
            resolved = ResolveOrCreateContext();
            if (_connectButton is not null)
            {
                _connectButton.ExplicitContext = resolved;
            }
            if (_connectModal is not null)
            {
                _connectModal.ExplicitWeb3Context = resolved;
            }
        }
    }

    /// <inheritdoc />
    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        var ctx = ResolveWeb3Context() ?? _fallbackContext;
        var locale = ctx?.Locale ?? ResolveLocale();
        var account = ctx?.Account.Value;
        var chain = ctx?.Chain.Value;
        var isConnecting = ctx?.Connecting.Value == true;
        var modalOpen = _isModalOpen.Value;

        string summary;
        if (isConnecting)
        {
            summary = chain is not null ? $"{locale.Connecting} ({chain.Name})" : locale.Connecting;
        }
        else if (account is { Status: Web3AccountStatus.Connected })
        {
            var acctText = !string.IsNullOrWhiteSpace(account.Name)
                ? account.Name
                : Web3Formatting.FormatAddress(account.Address);
            summary = chain is not null ? $"{acctText} ({chain.Name})" : acctText;
        }
        else
        {
            summary = chain is not null ? $"Disconnected ({chain.Name})" : "Disconnected";
        }

        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: locale.ConnectWallet,
            value: summary,
            helpText: modalOpen ? locale.SelectWallet : chain?.Name);
    }

    /// <inheritdoc />
    protected override void OnCascadeChildThemes(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config)
    {
        ApplyChildTheme(_connectButton, arena, in theme, cache, config);
        ApplyChildTheme(_connectModal, arena, in theme, cache, config);
    }

    /// <inheritdoc />
    protected override void BuildWeb3Styles(StyleSheetBuilder css, in Web3ThemeToken token)
    {
        css.Rule(ClsRoot)
            .FlexColumn()
            .Gap(12f);
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        _connectButton = null;
        _connectModal = null;
        base.OnUnmounting();
    }

    private Web3Context ResolveOrCreateContext()
    {
        var ambient = ResolveWeb3Context();
        if (ambient is not null)
        {
            return ambient;
        }

        _fallbackContext ??= new Web3Context(
            adapter: Adapter,
            chains: AvailableChains,
            wallets: WalletList);
        if (Adapter is not null && _fallbackContext.Adapter is null)
        {
            _fallbackContext.Adapter = Adapter;
        }
        return _fallbackContext;
    }

    private void HandleButtonConnectClick()
    {
        if (_quickConnect.Peek())
        {
            var wallets = WalletList is { Count: > 0 } explicitWallets
                ? explicitWallets
                : ResolveOrCreateContext().AvailableWallets;
            if (wallets.Count > 0)
            {
                var first = wallets[0];
                RunAsync(ct => ConnectWithWalletAsync(first, ct));
                return;
            }
        }
        OpenModal();
    }
}
