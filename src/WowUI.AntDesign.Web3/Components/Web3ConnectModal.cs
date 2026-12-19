using System.Globalization;
using WowUI.AntDesign;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Style;

namespace WowUI.AntDesign.Web3;

/// <summary>
/// Ant Design Web3 split-pane wallet selection modal supporting grouped wallets (<see cref="GroupOrder"/>),
/// <see cref="Web3ConnectModalMode.Normal"/> and <see cref="Web3ConnectModalMode.Simple"/> layouts,
/// live ISO/IEC 18004 WalletConnect QR code generation via <see cref="AntQRCode"/>, installation guides,
/// and connection error banners.
/// </summary>
public sealed class Web3ConnectModal : Web3DeclarativeComponentBase
{
    private static readonly ComponentStyleKey ModalStyleKey = ComponentStyleKey.Register("Web3ConnectModal");
    private static readonly string[] DefaultGroupOrder = ["Popular", "Bitcoin", "Multi-Chain", "More"];

    private static readonly ushort ClsOverlay = CssAtomRegistry.Intern("ant-web3-modal-host");
    private static readonly ushort ClsDialog = CssAtomRegistry.Intern("ant-web3-modal-dialog");
    private static readonly ushort ClsDialogSimple = CssAtomRegistry.Intern("ant-web3-modal-dialog-simple");
    private static readonly ushort ClsHeader = CssAtomRegistry.Intern("ant-web3-modal-header");
    private static readonly ushort ClsTitle = CssAtomRegistry.Intern("ant-web3-modal-title");
    private static readonly ushort ClsClose = CssAtomRegistry.Intern("ant-web3-modal-close");
    private static readonly ushort ClsError = CssAtomRegistry.Intern("ant-web3-modal-error");
    private static readonly ushort ClsBody = CssAtomRegistry.Intern("ant-web3-modal-body");
    private static readonly ushort ClsSidebar = CssAtomRegistry.Intern("ant-web3-modal-sidebar");
    private static readonly ushort ClsGroupTitle = CssAtomRegistry.Intern("ant-web3-modal-group-title");
    private static readonly ushort ClsWalletCard = CssAtomRegistry.Intern("ant-web3-modal-wallet-card");
    private static readonly ushort ClsWalletCardSelected = CssAtomRegistry.Intern("ant-web3-modal-wallet-card-selected");
    private static readonly ushort ClsWalletName = CssAtomRegistry.Intern("ant-web3-modal-wallet-name");
    private static readonly ushort ClsWalletDesc = CssAtomRegistry.Intern("ant-web3-modal-wallet-desc");
    private static readonly ushort ClsWalletTag = CssAtomRegistry.Intern("ant-web3-modal-wallet-tag");
    private static readonly ushort ClsDetail = CssAtomRegistry.Intern("ant-web3-modal-detail");
    private static readonly ushort ClsDetailTitle = CssAtomRegistry.Intern("ant-web3-modal-detail-title");
    private static readonly ushort ClsDetailHint = CssAtomRegistry.Intern("ant-web3-modal-detail-hint");
    private static readonly ushort ClsGuideBox = CssAtomRegistry.Intern("ant-web3-modal-guide");
    private static readonly ushort ClsConnectBtn = CssAtomRegistry.Intern("ant-web3-modal-connect-btn");

    private readonly Web3State<bool> _open;
    private readonly Web3State<Web3ConnectModalMode> _mode;
    private readonly Web3State<IReadOnlyList<Web3WalletMetadata>?> _walletList;
    private readonly Web3State<IReadOnlyList<string>?> _groupOrder;
    private readonly Web3State<Web3WalletMetadata?> _selectedWallet;
    private readonly Web3State<string?> _title;
    private readonly Web3State<string?> _qrCodeUri;
    private readonly Web3State<string?> _errorMessage;
    private readonly Web3State<bool> _connecting;

    private readonly NodeRef _closeButtonRef = new();
    private readonly NodeRef _connectButtonRef = new();
    private readonly NodeRef _errorBannerRef = new();
    private AntQRCode? _activeQrCode;

    /// <summary>Creates a new <see cref="Web3ConnectModal"/> instance.</summary>
    public Web3ConnectModal()
    {
        _open = CreateState(false);
        _mode = CreateState(Web3ConnectModalMode.Normal);
        _walletList = CreateState<IReadOnlyList<Web3WalletMetadata>?>(null);
        _groupOrder = CreateState<IReadOnlyList<string>?>(null);
        _selectedWallet = CreateState<Web3WalletMetadata?>(null);
        _title = CreateState<string?>(null);
        _qrCodeUri = CreateState<string?>(null);
        _errorMessage = CreateState<string?>(null);
        _connecting = CreateState(false);
    }

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ModalStyleKey;

    /// <summary>Controls whether the wallet selection modal is visible.</summary>
    public bool Open
    {
        get => _open.Value;
        set
        {
            _open.Value = value;
            if (value)
            {
                EnsureInitialWalletSelection();
            }
            else
            {
                _activeQrCode = null;
            }
        }
    }

    /// <summary>Layout presentation mode (<see cref="Web3ConnectModalMode.Normal"/> split-pane or <see cref="Web3ConnectModalMode.Simple"/>).</summary>
    public Web3ConnectModalMode Mode
    {
        get => _mode.Value;
        set => _mode.Value = value;
    }

    /// <summary>Optional wallet catalog override; falls back to ambient <see cref="Web3Context.AvailableWallets"/> or <see cref="Web3Wallets.All"/>.</summary>
    public IReadOnlyList<Web3WalletMetadata>? WalletList
    {
        get => _walletList.Value;
        set
        {
            _walletList.Value = value;
            if (value is { Count: > 0 } && _selectedWallet.Peek() is { } current)
            {
                var found = false;
                for (var i = 0; i < value.Count; i++)
                {
                    if (string.Equals(value[i].Id, current.Id, StringComparison.Ordinal))
                    {
                        found = true;
                        break;
                    }
                }
                if (!found)
                {
                    _selectedWallet.Value = null;
                    _qrCodeUri.Value = null;
                }
            }
        }
    }

    /// <summary>Preferred ordering of wallet group headings (e.g. <c>["Popular", "More"]</c>).</summary>
    public IReadOnlyList<string>? GroupOrder
    {
        get => _groupOrder.Value;
        set => _groupOrder.Value = value;
    }

    /// <summary>Currently highlighted wallet inside the modal.</summary>
    public Web3WalletMetadata? SelectedWallet
    {
        get => _selectedWallet.Value;
        set
        {
            _selectedWallet.Value = value;
            if (value is not null && value.SupportsQrCode)
            {
                PopulateQrUriSynchronously(value);
            }
        }
    }

    /// <summary>Optional modal title override (defaults to localized <see cref="Web3Locale.SelectWallet"/>).</summary>
    public string? Title
    {
        get => _title.Value;
        set => _title.Value = value;
    }

    /// <summary>Active WalletConnect / mobile pairing URI encoded by <see cref="ActiveQrCode"/>.</summary>
    public string? QrCodeUri
    {
        get => _qrCodeUri.Value;
        set => _qrCodeUri.Value = value;
    }

    /// <summary>Optional error message rendered inside the modal alert banner.</summary>
    public string? ErrorMessage
    {
        get => _errorMessage.Value;
        set => _errorMessage.Value = value;
    }

    /// <summary>True while a wallet connection attempt initiated from this modal is in progress.</summary>
    public bool Connecting
    {
        get => _connecting.Value;
        set => _connecting.Value = value;
    }

    /// <summary>Optional explicit <see cref="IWeb3Adapter"/> overriding ambient <see cref="Web3Context.Adapter"/>.</summary>
    public IWeb3Adapter? Adapter { get; set; }

    /// <summary>Callback invoked whenever a wallet card is selected.</summary>
    public Action<Web3WalletMetadata>? OnSelectWallet { get; set; }

    /// <summary>Optional async connection handler invoked when confirming wallet connection.</summary>
    public Func<Web3WalletMetadata, Task>? OnConnectWalletAsync { get; set; }

    /// <summary>Callback invoked when the modal is dismissed.</summary>
    public Action? OnClose { get; set; }

    /// <summary>Mounted <see cref="AntQRCode"/> child rendering the WalletConnect pairing matrix, when visible.</summary>
    public AntQRCode? ActiveQrCode => _activeQrCode;

    /// <summary>Close button node while the modal is open.</summary>
    public NodeId CloseButtonNode => _closeButtonRef.Current;

    /// <summary>Primary connect action button node while the modal is open.</summary>
    public NodeId ConnectButtonNode => _connectButtonRef.Current;

    /// <summary>Error banner container node while an error is displayed.</summary>
    public NodeId ErrorBannerNode => _errorBannerRef.Current;

    /// <summary>Effective wallet list resolved from <see cref="WalletList"/>, ambient <see cref="Web3Context"/>, or <see cref="Web3Wallets.All"/>.</summary>
    public IReadOnlyList<Web3WalletMetadata> EffectiveWallets
        => _walletList.Value is { Count: > 0 } explicitWallets
            ? explicitWallets
            : (ResolveWeb3Context()?.AvailableWallets is { Count: > 0 } ctxWallets
                ? ctxWallets
                : Web3Wallets.All);

    /// <summary>Effective WalletConnect pairing URI for the currently selected wallet.</summary>
    public string EffectiveQrCodeUri
    {
        get
        {
            var explicitUri = _qrCodeUri.Value;
            if (!string.IsNullOrWhiteSpace(explicitUri))
            {
                return explicitUri;
            }
            var wallet = _selectedWallet.Value;
            return wallet is { SupportsQrCode: true }
                ? BuildFallbackPairingUri(wallet)
                : string.Empty;
        }
    }

    /// <summary>Returns wallets grouped by <see cref="Web3WalletMetadata.Group"/> ordered according to <see cref="GroupOrder"/>.</summary>
    public IReadOnlyList<(string Group, IReadOnlyList<Web3WalletMetadata> Wallets)> GetGroupedWallets()
    {
        var wallets = EffectiveWallets;
        if (wallets.Count == 0)
        {
            return Array.Empty<(string, IReadOnlyList<Web3WalletMetadata>)>();
        }

        var buckets = new Dictionary<string, List<Web3WalletMetadata>>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < wallets.Count; i++)
        {
            var wallet = wallets[i];
            var groupName = string.IsNullOrWhiteSpace(wallet.Group) ? "More" : wallet.Group;
            if (!buckets.TryGetValue(groupName, out var list))
            {
                list = new List<Web3WalletMetadata>(4);
                buckets[groupName] = list;
            }
            list.Add(wallet);
        }

        var order = _groupOrder.Value is { Count: > 0 } customOrder ? customOrder : DefaultGroupOrder;
        var ordered = new List<(string Group, IReadOnlyList<Web3WalletMetadata> Wallets)>(buckets.Count);
        var added = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < order.Count; i++)
        {
            var name = order[i];
            if (buckets.TryGetValue(name, out var list) && added.Add(name))
            {
                ordered.Add((name, list));
            }
        }

        var remaining = new List<string>(buckets.Count);
        foreach (var kv in buckets)
        {
            if (added.Add(kv.Key))
            {
                remaining.Add(kv.Key);
            }
        }
        remaining.Sort(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < remaining.Count; i++)
        {
            var name = remaining[i];
            ordered.Add((name, buckets[name]));
        }

        return ordered;
    }

    /// <summary>Selects <paramref name="wallet"/>, refreshes its QR code URI if supported, and notifies <see cref="OnSelectWallet"/>.</summary>
    public void SelectWallet(Web3WalletMetadata wallet)
    {
        ArgumentNullException.ThrowIfNull(wallet);
        _errorMessage.Value = null;
        _selectedWallet.Value = wallet;
        if (wallet.SupportsQrCode)
        {
            PopulateQrUriSynchronously(wallet);
        }
        else
        {
            _qrCodeUri.Value = null;
        }
        OnSelectWallet?.Invoke(wallet);
    }

    /// <summary>Selects <paramref name="wallet"/> and asynchronously fetches its WalletConnect URI from the active adapter.</summary>
    public async Task<string?> SelectWalletAsync(Web3WalletMetadata wallet, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(wallet);
        _errorMessage.Value = null;
        _selectedWallet.Value = wallet;
        OnSelectWallet?.Invoke(wallet);

        if (!wallet.SupportsQrCode)
        {
            _qrCodeUri.Value = null;
            return null;
        }

        var adapter = ResolveAdapter();
        var uri = adapter is not null
            ? await adapter.GetWalletConnectUriAsync(wallet, cancellationToken)
            : BuildFallbackPairingUri(wallet);
        _qrCodeUri.Value = uri;
        return uri;
    }

    /// <summary>Initiates connection for <see cref="SelectedWallet"/>, surfacing any failure into <see cref="ErrorMessage"/>.</summary>
    public async Task<bool> ConnectSelectedWalletAsync(CancellationToken cancellationToken = default)
    {
        var wallet = _selectedWallet.Peek();
        if (wallet is null)
        {
            var wallets = EffectiveWallets;
            if (wallets.Count == 0)
            {
                _errorMessage.Value = "No wallet selected.";
                return false;
            }
            wallet = wallets[0];
            _selectedWallet.Value = wallet;
        }

        return await ConnectWalletAsync(wallet, cancellationToken);
    }

    /// <summary>Connects to <paramref name="wallet"/> via <see cref="OnConnectWalletAsync"/>, ambient <see cref="Web3Context"/>, or <see cref="Adapter"/>.</summary>
    public async Task<bool> ConnectWalletAsync(Web3WalletMetadata wallet, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(wallet);
        _connecting.Value = true;
        _errorMessage.Value = null;
        try
        {
            if (OnConnectWalletAsync is not null)
            {
                await OnConnectWalletAsync(wallet);
                if (!string.IsNullOrEmpty(_errorMessage.Peek()))
                {
                    return false;
                }
                Close();
                return true;
            }

            // Prefer explicit Adapter property on this modal before falling back to ambient Web3Context.
            if (Adapter is { } explicitAdapter)
            {
                _ = await explicitAdapter.ConnectAsync(wallet, cancellationToken);
                Close();
                return true;
            }

            var ctx = ResolveWeb3Context();
            if (ctx is not null)
            {
                var account = await ctx.ConnectAsync(wallet, cancellationToken);
                if (account is null)
                {
                    _errorMessage.Value = ctx.LastError.Peek() ?? "Wallet connection failed.";
                    return false;
                }
                Close();
                return true;
            }

            _errorMessage.Value = "No Web3 adapter is configured.";
            return false;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _errorMessage.Value = ex.Message;
            return false;
        }
        finally
        {
            _connecting.Value = false;
        }
    }

    /// <summary>Records an explicit error banner message inside the modal.</summary>
    public void SetError(string? message) => _errorMessage.Value = message;

    /// <summary>Closes the modal and invokes <see cref="OnClose"/>.</summary>
    public void Close()
    {
        if (!_open.Peek())
        {
            return;
        }
        _open.Value = false;
        _activeQrCode = null;
        OnClose?.Invoke();
    }

    /// <inheritdoc />
    protected override UiNode RenderWeb3()
    {
        return Ui.Div("ant-web3-modal-host", b =>
        {
            b.Add(CreateArenaProbe());
            b.Add(Ui.Dynamic(() =>
            {
                if (!_open.Value)
                {
                    _activeQrCode = null;
                    return Ui.Empty;
                }

                var isSimple = _mode.Value == Web3ConnectModalMode.Simple;
                var locale = ResolveLocale();
                var titleText = !string.IsNullOrWhiteSpace(_title.Value) ? _title.Value! : locale.SelectWallet;
                var grouped = GetGroupedWallets();
                var selected = _selectedWallet.Value;
                if (selected is null && grouped.Count > 0 && grouped[0].Wallets.Count > 0)
                {
                    selected = grouped[0].Wallets[0];
                }

                return Ui.Div(isSimple ? "ant-web3-modal-dialog ant-web3-modal-dialog-simple" : "ant-web3-modal-dialog", dialog =>
                {
                    dialog.Div("ant-web3-modal-header", header =>
                    {
                        header.Text(titleText).Class("ant-web3-modal-title");
                        header.Button("×")
                            .Class("ant-web3-modal-close")
                            .Ref(_closeButtonRef)
                            .OnClick(Close);
                    });

                    var err = _errorMessage.Value;
                    if (!string.IsNullOrEmpty(err))
                    {
                        dialog.Div("ant-web3-modal-error", errBox =>
                        {
                            errBox.Text(err);
                        }).Ref(_errorBannerRef);
                    }

                    dialog.Div(isSimple ? "ant-web3-modal-body ant-web3-modal-body-simple" : "ant-web3-modal-body", body =>
                    {
                        body.Div(isSimple ? "ant-web3-modal-sidebar ant-web3-modal-sidebar-simple" : "ant-web3-modal-sidebar", sidebar =>
                        {
                            for (var g = 0; g < grouped.Count; g++)
                            {
                                var (groupName, groupWallets) = grouped[g];
                                sidebar.Text(groupName).Class("ant-web3-modal-group-title").Ref(ApplyNoShrink);
                                for (var w = 0; w < groupWallets.Count; w++)
                                {
                                    var wallet = groupWallets[w];
                                    var isSelected = selected is not null && string.Equals(selected.Id, wallet.Id, StringComparison.Ordinal);
                                    sidebar.Button(card =>
                                    {
                                        card.Text(wallet.Name).Class("ant-web3-modal-wallet-name").Ref(ApplyNoShrink);
                                        if (!string.IsNullOrWhiteSpace(wallet.Description))
                                        {
                                            card.Text(wallet.Description).Class("ant-web3-modal-wallet-desc").Ref(ApplyNoShrink);
                                        }
                                        if (wallet.HasExtension)
                                        {
                                            card.Text(locale.ExtensionAvailable).Class("ant-web3-modal-wallet-tag").Ref(ApplyNoShrink);
                                        }
                                        else if (wallet.SupportsQrCode)
                                        {
                                            card.Text(locale.QrSupported).Class("ant-web3-modal-wallet-tag").Ref(ApplyNoShrink);
                                        }
                                    })
                                    .Class(isSelected ? "ant-web3-modal-wallet-card ant-web3-modal-wallet-card-selected" : "ant-web3-modal-wallet-card")
                                    .Data("wallet-id", wallet.Id)
                                    .Ref(ApplyNoShrink)
                                    .OnClick(() => SelectWallet(wallet));
                                }
                            }
                        });

                        if (!isSimple && selected is not null)
                        {
                            var activeWallet = selected;
                            body.Div("ant-web3-modal-detail", detail =>
                            {
                                detail.Text(activeWallet.Name).Class("ant-web3-modal-detail-title");
                                detail.Text(activeWallet.Description).Class("ant-web3-modal-detail-hint");

                                if (activeWallet.SupportsQrCode)
                                {
                                    var qrUri = !string.IsNullOrWhiteSpace(_qrCodeUri.Value)
                                        ? _qrCodeUri.Value!
                                        : BuildFallbackPairingUri(activeWallet);

                                    detail.Text(locale.ScanQrCode).Class("ant-web3-modal-detail-hint");
                                    detail.Add(Ui.Component(() => new AntQRCode
                                    {
                                        Value = qrUri,
                                        Size = 180f,
                                        Bordered = true
                                    })
                                    .Ref(qr =>
                                    {
                                        _activeQrCode = qr;
                                        ApplyLatestThemeToChild(qr);
                                    }));
                                }
                                else
                                {
                                    _activeQrCode = null;
                                }

                                detail.Div("ant-web3-modal-guide", guide =>
                                {
                                    var installText = activeWallet.HasExtension
                                        ? $"{activeWallet.Name}: {locale.ExtensionAvailable}"
                                        : $"{locale.GetWallet}: {activeWallet.DownloadUrl ?? activeWallet.Name}";
                                    guide.Text(installText).Class("ant-web3-modal-detail-hint");
                                });

                                var isBusy = _connecting.Value;
                                detail.Button(isBusy ? locale.Connecting : $"{locale.ConnectWallet} ({activeWallet.Name})")
                                    .Class("ant-web3-modal-connect-btn")
                                    .State(ElementStateFlags.Disabled, isBusy)
                                    .Ref(_connectButtonRef)
                                    .OnClick(() => RunAsync(ct => ConnectWalletAsync(activeWallet, ct)));
                            });
                        }
                        else
                        {
                            _activeQrCode = null;
                            if (selected is not null)
                            {
                                var activeWallet = selected;
                                var isBusy = _connecting.Value;
                                body.Button(isBusy ? locale.Connecting : $"{locale.ConnectWallet} ({activeWallet.Name})")
                                    .Class("ant-web3-modal-connect-btn")
                                    .State(ElementStateFlags.Disabled, isBusy)
                                    .Ref(_connectButtonRef)
                                    .OnClick(() => RunAsync(ct => ConnectWalletAsync(activeWallet, ct)));
                            }
                        }
                    });
                }).Data("mode", isSimple ? "simple" : "normal");
            }));
        }).Data("open", () => _open.Value ? "true" : "false");
    }

    /// <inheritdoc />
    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        var isOpen = _open.Value;
        var title = !string.IsNullOrWhiteSpace(_title.Value)
            ? _title.Value!
            : ResolveLocale().SelectWallet;
        var selectedName = _selectedWallet.Value?.Name;
        var error = _errorMessage.Value;
        var isConnecting = _connecting.Value;

        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Dialog,
            name: title,
            value: selectedName,
            helpText: error,
            isEnabled: !isConnecting,
            isHidden: !isOpen);
    }

    /// <inheritdoc />
    protected override void OnCascadeChildThemes(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config)
    {
        ApplyChildTheme(_activeQrCode, arena, in theme, cache, config);
    }

    /// <inheritdoc />
    protected override void BuildWeb3Styles(StyleSheetBuilder css, in Web3ThemeToken token)
    {
        var t = token;
        var a = t.Alias;

        css.Rule(ClsOverlay)
            .FlexColumn();

        css.Rule(ClsDialog)
            .FlexColumn()
            .Width(680f)
            .BorderRadius(a.BorderRadiusLG)
            .Border(a.LineWidth, a.ColorBorderSecondary)
            .Background(a.ColorBgElevated)
            .Color(a.ColorText)
            .BoxShadow(a.BoxShadowSecondary);

        css.Rule(ClsDialog, ClsDialogSimple)
            .Width(380f);

        css.Rule(ClsHeader)
            .FlexRow()
            .AlignCenter()
            .Padding(14f, 20f)
            .BorderColor(a.ColorBorderSecondary);

        css.Rule(ClsTitle)
            .FlexGrow(1f)
            .FontSize(a.FontSizeLG)
            .FontWeight(a.FontWeightStrong)
            .Color(a.ColorTextHeading);

        css.Rule(ClsClose)
            .FlexRow()
            .JustifyCenter()
            .AlignCenter()
            .Width(28f)
            .Height(28f)
            .BorderRadius(a.BorderRadiusSM)
            .Background(ColorRgba.FromPacked(0))
            .Color(a.ColorIcon)
            .When(ElementStateFlags.Hover, r => r
                .Background(a.ColorBgTextHover)
                .Color(a.ColorIconHover));

        css.Rule(ClsError)
            .FlexRow()
            .AlignCenter()
            .Padding(8f, 16f)
            .Margin(0f, 16f)
            .BorderRadius(a.BorderRadius)
            .Border(a.LineWidth, a.ColorErrorBorder)
            .Background(a.ColorErrorBg)
            .Color(a.ColorErrorText)
            .FontSize(a.FontSizeSM);

        css.Rule(ClsBody)
            .FlexRow()
            .Gap(16f)
            .Padding(16f);

        css.Rule(".ant-web3-modal-body-simple")
            .FlexColumn()
            .Gap(12f);

        css.Rule(ClsSidebar)
            .FlexColumn()
            .Width(260f)
            .Gap(8f)
            .Padding(12f)
            .BorderRadius(a.BorderRadius)
            .Background(t.ModalSidebarBg);

        css.Rule(".ant-web3-modal-sidebar-simple")
            .Width(CssLength.Percent(100f));

        css.Rule(ClsGroupTitle)
            .FontSize(a.FontSizeSM)
            .FontWeight(a.FontWeightStrong)
            .Color(a.ColorTextSecondary);

        css.Rule(ClsWalletCard)
            .FlexColumn()
            .Gap(6f)
            .Padding(10f, 12f)
            .BorderRadius(a.BorderRadius)
            .Border(a.LineWidth, a.ColorBorderSecondary)
            .Background(t.WalletCardBg)
            .Color(a.ColorText)
            .When(ElementStateFlags.Hover, r => r
                .Background(t.WalletCardHoverBg)
                .BorderColor(a.ColorPrimaryBorderHover));

        css.Rule(ClsWalletCard, ClsWalletCardSelected)
            .Background(t.WalletCardHoverBg)
            .BorderColor(a.ColorPrimary);

        css.Rule(ClsWalletName)
            .FontSize(a.FontSize)
            .FontWeight(600)
            .LineHeight(1.35f)
            .Color(a.ColorText);

        css.Rule(ClsWalletDesc)
            .FontSize(a.FontSizeSM)
            .LineHeight(1.4f)
            .Padding(new CssEdgeInsets(CssLength.Zero, CssLength.Zero, CssLength.Px(4f), CssLength.Zero))
            .Color(a.ColorTextDescription);

        css.Rule(ClsWalletTag)
            .FontSize(a.FontSizeSM)
            .LineHeight(1.3f)
            .Color(a.ColorPrimaryText);

        css.Rule(ClsDetail)
            .FlexColumn()
            .FlexGrow(1f)
            .AlignCenter()
            .Gap(12f)
            .Padding(12f);

        css.Rule(ClsDetailTitle)
            .FontSize(a.FontSizeXL)
            .FontWeight(a.FontWeightStrong)
            .Color(a.ColorTextHeading);

        css.Rule(ClsDetailHint)
            .FontSize(a.FontSizeSM)
            .Color(a.ColorTextSecondary);

        css.Rule(ClsGuideBox)
            .FlexRow()
            .AlignCenter()
            .Padding(8f, 12f)
            .BorderRadius(a.BorderRadius)
            .Background(t.AddressBg);

        css.Rule(ClsConnectBtn)
            .FlexRow()
            .JustifyCenter()
            .AlignCenter()
            .Height(a.ControlHeightLG)
            .Padding(0f, 20f)
            .BorderRadius(a.BorderRadius)
            .Background(a.ColorPrimary)
            .Color(a.ColorTextLightSolid)
            .FontWeight(500)
            .When(ElementStateFlags.Hover, r => r.Background(a.ColorPrimaryHover))
            .When(ElementStateFlags.Disabled, r => r.Opacity(a.OpacityLoading));
    }

    private void ApplyNoShrink(NodeId node)
    {
        if (MountedArena is { } arena && !node.IsNone && arena.IsAlive(node))
        {
            ref var ext = ref LayoutStyleTable.Edit(arena, node);
            ext.HasFlexShrink = true;
            ext.FlexShrink = 0f;
        }
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        _activeQrCode = null;
        base.OnUnmounting();
    }

    private IWeb3Adapter? ResolveAdapter() => Adapter ?? ResolveWeb3Context()?.Adapter;

    private void EnsureInitialWalletSelection()
    {
        if (_selectedWallet.Peek() is not null)
        {
            if (_selectedWallet.Peek() is { SupportsQrCode: true } existing && string.IsNullOrWhiteSpace(_qrCodeUri.Peek()))
            {
                PopulateQrUriSynchronously(existing);
            }
            return;
        }

        var grouped = GetGroupedWallets();
        if (grouped.Count > 0 && grouped[0].Wallets.Count > 0)
        {
            var first = grouped[0].Wallets[0];
            _selectedWallet.Value = first;
            if (first.SupportsQrCode)
            {
                PopulateQrUriSynchronously(first);
            }
        }
    }

    private void PopulateQrUriSynchronously(Web3WalletMetadata wallet)
    {
        var adapter = ResolveAdapter();
        if (adapter is not null)
        {
            var task = adapter.GetWalletConnectUriAsync(wallet);
            if (task.IsCompletedSuccessfully)
            {
                _qrCodeUri.Value = task.Result;
                return;
            }
        }
        _qrCodeUri.Value = BuildFallbackPairingUri(wallet);
    }

    private string BuildFallbackPairingUri(Web3WalletMetadata wallet)
    {
        var chainId = ResolveWeb3Context()?.Chain.Peek().Id ?? Web3Chains.Ethereum.Id;
        var prefix = !string.IsNullOrWhiteSpace(wallet.UniversalLink) &&
                     wallet.UniversalLink.StartsWith("wc:", StringComparison.OrdinalIgnoreCase)
            ? "wc:"
            : "wc:";
        return $"{prefix}{wallet.Id}-chain-{chainId.ToString(CultureInfo.InvariantCulture)}@2?relay-protocol=irn&symKey=0123456789abcdef0123456789abcdef";
    }
}
