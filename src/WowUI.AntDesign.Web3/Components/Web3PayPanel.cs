using System.Globalization;
using WowUI.AntDesign;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Style;

namespace WowUI.AntDesign.Web3;

/// <summary>
/// Ant Design Web3 multi-chain cryptocurrency checkout panel supporting chain/token switching,
/// recipient and gas summary, live ISO/IEC 18004 payment URI QR code via <see cref="AntQRCode"/>,
/// and deterministic <see cref="Web3PaymentStatus"/> lifecycle transitions.
/// </summary>
public sealed class Web3PayPanel : Web3DeclarativeComponentBase
{
    private static readonly ComponentStyleKey PayPanelStyleKey = ComponentStyleKey.Register("Web3PayPanel");

    private static readonly IReadOnlyList<Web3Chain> DefaultPaymentChains =
    [
        Web3Chains.Ethereum,
        Web3Chains.Polygon,
        Web3Chains.Arbitrum,
        Web3Chains.Base,
        Web3Chains.Solana,
        Web3Chains.Bitcoin,
        Web3Chains.Ton,
        Web3Chains.Sui,
        Web3Chains.Tron
    ];

    private static readonly ushort ClsRoot = CssAtomRegistry.Intern("ant-web3-pay-panel");
    private static readonly ushort ClsHeader = CssAtomRegistry.Intern("ant-web3-pay-header");
    private static readonly ushort ClsTitle = CssAtomRegistry.Intern("ant-web3-pay-title");
    private static readonly ushort ClsStatus = CssAtomRegistry.Intern("ant-web3-pay-status");
    private static readonly ushort ClsStatusConfirmed = CssAtomRegistry.Intern("ant-web3-pay-status-confirmed");
    private static readonly ushort ClsStatusFailed = CssAtomRegistry.Intern("ant-web3-pay-status-failed");
    private static readonly ushort ClsSectionLabel = CssAtomRegistry.Intern("ant-web3-pay-section-label");
    private static readonly ushort ClsChipRow = CssAtomRegistry.Intern("ant-web3-pay-chip-row");
    private static readonly ushort ClsChip = CssAtomRegistry.Intern("ant-web3-pay-chip");
    private static readonly ushort ClsChipActive = CssAtomRegistry.Intern("ant-web3-pay-chip-active");
    private static readonly ushort ClsSummary = CssAtomRegistry.Intern("ant-web3-pay-summary");
    private static readonly ushort ClsSummaryRow = CssAtomRegistry.Intern("ant-web3-pay-summary-row");
    private static readonly ushort ClsSummaryKey = CssAtomRegistry.Intern("ant-web3-pay-summary-key");
    private static readonly ushort ClsSummaryVal = CssAtomRegistry.Intern("ant-web3-pay-summary-val");
    private static readonly ushort ClsQrWrap = CssAtomRegistry.Intern("ant-web3-pay-qr-wrap");
    private static readonly ushort ClsActions = CssAtomRegistry.Intern("ant-web3-pay-actions");
    private static readonly ushort ClsPayBtn = CssAtomRegistry.Intern("ant-web3-pay-btn");
    private static readonly ushort ClsCancelBtn = CssAtomRegistry.Intern("ant-web3-pay-cancel-btn");

    private readonly Web3State<decimal> _amount;
    private readonly Web3State<Web3Chain> _selectedChain;
    private readonly Web3State<Web3Token> _selectedToken;
    private readonly Web3State<string> _recipientAddress;
    private readonly Web3State<IReadOnlyList<Web3Chain>> _supportedChains;
    private readonly Web3State<IReadOnlyList<Web3Token>> _supportedTokens;
    private readonly Web3State<decimal> _estimatedGas;
    private readonly Web3State<string?> _memo;
    private readonly Web3State<Web3PaymentStatus> _status;
    private readonly Web3State<string?> _statusMessage;

    private readonly NodeRef _payButtonRef = new();
    private readonly NodeRef _cancelButtonRef = new();
    private AntQRCode? _activeQrCode;

    /// <summary>Creates a new <see cref="Web3PayPanel"/> instance.</summary>
    public Web3PayPanel()
    {
        _amount = CreateState(0m);
        _selectedChain = CreateState(Web3Chains.Ethereum);
        _selectedToken = CreateState(Web3Tokens.USDC);
        _recipientAddress = CreateState(string.Empty);
        _supportedChains = CreateState(DefaultPaymentChains);
        _supportedTokens = CreateState(Web3Tokens.All);
        _estimatedGas = CreateState(0.0012m);
        _memo = CreateState<string?>(null);
        _status = CreateState(Web3PaymentStatus.Ready);
        _statusMessage = CreateState<string?>(null);
    }

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => PayPanelStyleKey;

    /// <summary>
    /// Gets or sets the complete <see cref="Web3PaymentRequest"/>. Assigning this property updates
    /// <see cref="RecipientAddress"/>, <see cref="SelectedToken"/>, <see cref="Amount"/>,
    /// <see cref="SelectedChain"/>, <see cref="EstimatedGas"/>, and <see cref="Memo"/> together.
    /// </summary>
    public Web3PaymentRequest? Request
    {
        get => CurrentRequest;
        set
        {
            if (value is null)
            {
                return;
            }
            _recipientAddress.Value = value.RecipientAddress;
            _selectedToken.Value = value.Token;
            _amount.Value = value.Amount;
            _selectedChain.Value = value.Chain;
            _estimatedGas.Value = value.EstimatedGasNative;
            _memo.Value = value.Memo;
            _status.Value = Web3PaymentStatus.Ready;
            _statusMessage.Value = null;
        }
    }

    /// <summary>Payment amount denominated in <see cref="SelectedToken"/>.</summary>
    public decimal Amount
    {
        get => _amount.Value;
        set => _amount.Value = value;
    }

    /// <summary>Selected settlement blockchain network.</summary>
    public Web3Chain SelectedChain
    {
        get => _selectedChain.Value;
        set => _selectedChain.Value = value ?? Web3Chains.Ethereum;
    }

    /// <summary>Selected payment cryptocurrency token.</summary>
    public Web3Token SelectedToken
    {
        get => _selectedToken.Value;
        set => _selectedToken.Value = value ?? Web3Tokens.USDC;
    }

    /// <summary>Merchant / recipient blockchain address.</summary>
    public string RecipientAddress
    {
        get => _recipientAddress.Value;
        set => _recipientAddress.Value = value ?? string.Empty;
    }

    /// <summary>Supported settlement networks displayed as selectable chips.</summary>
    public IReadOnlyList<Web3Chain> SupportedChains
    {
        get => _supportedChains.Value;
        set => _supportedChains.Value = value ?? DefaultPaymentChains;
    }

    /// <summary>Supported payment tokens displayed as selectable chips.</summary>
    public IReadOnlyList<Web3Token> SupportedTokens
    {
        get => _supportedTokens.Value;
        set => _supportedTokens.Value = value ?? Web3Tokens.All;
    }

    /// <summary>Estimated network gas fee in <see cref="SelectedChain"/>'s native currency.</summary>
    public decimal EstimatedGas
    {
        get => _estimatedGas.Value;
        set => _estimatedGas.Value = value;
    }

    /// <summary>Optional order reference or payment memo included in <see cref="PaymentUri"/>.</summary>
    public string? Memo
    {
        get => _memo.Value;
        set => _memo.Value = value;
    }

    /// <summary>Current payment workflow status (<see cref="Web3PaymentStatus"/>).</summary>
    public Web3PaymentStatus Status
    {
        get => _status.Value;
        set => _status.Value = value;
    }

    /// <summary>Optional detail message describing the active status or failure reason.</summary>
    public string? StatusMessage
    {
        get => _statusMessage.Value;
        set => _statusMessage.Value = value;
    }

    /// <summary>Async payment submission handler returning <see langword="true"/> when payment confirms.</summary>
    public Func<Web3PaymentRequest, CancellationToken, Task<bool>>? OnPayAsync { get; set; }

    /// <summary>Callback invoked when the user cancels checkout.</summary>
    public Action? OnCancel { get; set; }

    /// <summary>Snapshot of the active <see cref="Web3PaymentRequest"/> built from current panel state.</summary>
    public Web3PaymentRequest CurrentRequest => new(
        RecipientAddress: _recipientAddress.Value,
        Token: _selectedToken.Value,
        Amount: _amount.Value,
        Chain: _selectedChain.Value,
        EstimatedGasNative: _estimatedGas.Value,
        Memo: _memo.Value);

    /// <summary>Multi-chain payment URI dynamically encoded by <see cref="ActiveQrCode"/>.</summary>
    public string PaymentUri => Web3Formatting.BuildPaymentUri(CurrentRequest);

    /// <summary>Embedded <see cref="AntQRCode"/> rendering <see cref="PaymentUri"/>.</summary>
    public AntQRCode? ActiveQrCode => _activeQrCode;

    /// <summary>Primary Pay CTA button node.</summary>
    public NodeId PayButtonNode => _payButtonRef.Current;

    /// <summary>Cancel action button node.</summary>
    public NodeId CancelButtonNode => _cancelButtonRef.Current;

    /// <summary>Selects a settlement chain and updates the embedded payment URI QR code.</summary>
    public void SelectChain(Web3Chain chain)
    {
        ArgumentNullException.ThrowIfNull(chain);
        _selectedChain.Value = chain;
        if (_status.Peek() == Web3PaymentStatus.Failed)
        {
            _status.Value = Web3PaymentStatus.Ready;
            _statusMessage.Value = null;
        }
    }

    /// <summary>Selects a payment token and updates the embedded payment URI QR code.</summary>
    public void SelectToken(Web3Token token)
    {
        ArgumentNullException.ThrowIfNull(token);
        _selectedToken.Value = token;
        if (_status.Peek() == Web3PaymentStatus.Failed)
        {
            _status.Value = Web3PaymentStatus.Ready;
            _statusMessage.Value = null;
        }
    }

    /// <summary>Executes the active payment request, transitioning <see cref="Status"/> through Pending -> Confirmed/Failed.</summary>
    public async Task<bool> ExecutePaymentAsync(CancellationToken cancellationToken = default)
    {
        if (_status.Peek() == Web3PaymentStatus.Pending)
        {
            return false;
        }

        var request = CurrentRequest;
        if (request.Amount <= 0m || string.IsNullOrWhiteSpace(request.RecipientAddress))
        {
            _status.Value = Web3PaymentStatus.Failed;
            _statusMessage.Value = "Valid recipient address and positive payment amount are required.";
            return false;
        }

        _status.Value = Web3PaymentStatus.Pending;
        _statusMessage.Value = null;
        try
        {
            var succeeded = OnPayAsync is not null
                ? await OnPayAsync(request, cancellationToken)
                : true;
            _status.Value = succeeded ? Web3PaymentStatus.Confirmed : Web3PaymentStatus.Failed;
            if (!succeeded && string.IsNullOrEmpty(_statusMessage.Peek()))
            {
                _statusMessage.Value = ResolveLocale().PaymentFailed;
            }
            return succeeded;
        }
        catch (OperationCanceledException)
        {
            _status.Value = Web3PaymentStatus.Ready;
            throw;
        }
        catch (Exception ex)
        {
            _status.Value = Web3PaymentStatus.Failed;
            _statusMessage.Value = ex.Message;
            return false;
        }
    }

    /// <summary>Resets payment state back to <see cref="Web3PaymentStatus.Ready"/> and invokes <see cref="OnCancel"/>.</summary>
    public void Cancel()
    {
        _status.Value = Web3PaymentStatus.Ready;
        _statusMessage.Value = null;
        OnCancel?.Invoke();
    }

    /// <inheritdoc />
    protected override UiNode RenderWeb3()
    {
        return Ui.Div("ant-web3-pay-panel", b =>
        {
            b.Add(CreateArenaProbe());

            b.Div("ant-web3-pay-header", header =>
            {
                header.Text(() => $"{ResolveLocale().PayNow} ({_selectedToken.Value.Symbol})").Class("ant-web3-pay-title");
                header.Add(Ui.Switch(() => _status.Value, status =>
                {
                    var locale = ResolveLocale();
                    return status switch
                    {
                        Web3PaymentStatus.Pending => Ui.Text(locale.PaymentPending).Class("ant-web3-pay-status"),
                        Web3PaymentStatus.Confirmed => Ui.Text(locale.PaymentConfirmed).Class("ant-web3-pay-status ant-web3-pay-status-confirmed"),
                        Web3PaymentStatus.Failed => Ui.Text(_statusMessage.Value ?? locale.PaymentFailed).Class("ant-web3-pay-status ant-web3-pay-status-failed"),
                        _ => Ui.Text("Ready").Class("ant-web3-pay-status")
                    };
                }));
            }).Ref(ApplyNoShrink);

            b.Text(() => ResolveLocale().Network).Class("ant-web3-pay-section-label").Ref(ApplyNoShrink);
            b.Div("ant-web3-pay-chip-row", row =>
            {
                row.Add(Ui.ForReactive(
                    itemsGetter: () => _supportedChains.Value,
                    keySelector: c => c.Id,
                    renderItem: chainSig => Ui.Button(() => chainSig.Value.Name)
                        .Class("ant-web3-pay-chip")
                        .ClassWhen("ant-web3-pay-chip-active", () => _selectedChain.Value.Id == chainSig.Value.Id)
                        .Data("chain-id", () => chainSig.Value.Id.ToString(CultureInfo.InvariantCulture))
                        .Ref(ApplyNoShrink)
                        .OnClick(() => SelectChain(chainSig.Value))));
            }).Ref(ApplyWrapNoShrink);

            b.Text(() => ResolveLocale().SelectToken).Class("ant-web3-pay-section-label").Ref(ApplyNoShrink);
            b.Div("ant-web3-pay-chip-row", row =>
            {
                row.Add(Ui.ForReactive(
                    itemsGetter: () => _supportedTokens.Value,
                    keySelector: t => $"{t.ChainId}:{t.Symbol}",
                    renderItem: tokSig => Ui.Button(() => tokSig.Value.Symbol)
                        .Class("ant-web3-pay-chip")
                        .ClassWhen("ant-web3-pay-chip-active", () =>
                            string.Equals(_selectedToken.Value.Symbol, tokSig.Value.Symbol, StringComparison.OrdinalIgnoreCase) &&
                            _selectedToken.Value.ChainId == tokSig.Value.ChainId)
                        .Ref(ApplyNoShrink)
                        .OnClick(() => SelectToken(tokSig.Value))));
            }).Ref(ApplyWrapNoShrink);

            b.Div("ant-web3-pay-summary", summary =>
            {
                summary.Div("ant-web3-pay-summary-row", r =>
                {
                    r.Text(() => ResolveLocale().Recipient).Class("ant-web3-pay-summary-key");
                    r.Text(() => Web3Formatting.FormatAddress(_recipientAddress.Value)).Class("ant-web3-pay-summary-val");
                }).Ref(ApplyNoShrink);
                summary.Div("ant-web3-pay-summary-row", r =>
                {
                    r.Text(() => ResolveLocale().Network).Class("ant-web3-pay-summary-key");
                    r.Text(() => _selectedChain.Value.Name).Class("ant-web3-pay-summary-val");
                }).Ref(ApplyNoShrink);
                summary.Div("ant-web3-pay-summary-row", r =>
                {
                    r.Text("Total").Class("ant-web3-pay-summary-key");
                    r.Text(() => string.Create(
                        CultureInfo.InvariantCulture,
                        $"{_amount.Value:0.######} {_selectedToken.Value.Symbol}"))
                        .Class("ant-web3-pay-summary-val");
                }).Ref(ApplyNoShrink);
                summary.Div("ant-web3-pay-summary-row", r =>
                {
                    r.Text(() => ResolveLocale().EstimatedGas).Class("ant-web3-pay-summary-key");
                    r.Text(() => string.Create(
                        CultureInfo.InvariantCulture,
                        $"{_estimatedGas.Value:0.######} {_selectedChain.Value.NativeSymbol}"))
                        .Class("ant-web3-pay-summary-val");
                }).Ref(ApplyNoShrink);
            }).Ref(ApplyNoShrink);

            b.Div("ant-web3-pay-qr-wrap", qrWrap =>
            {
                qrWrap.Text(() => ResolveLocale().ScanQrCode).Class("ant-web3-pay-section-label").Ref(ApplyNoShrink);
                qrWrap.Add(Ui.Component(() => new AntQRCode
                {
                    Size = 128f,
                    Bordered = true
                })
                .Bind(qr =>
                {
                    qr.Value = PaymentUri;
                })
                .Ref(qr =>
                {
                    _activeQrCode = qr;
                    ApplyLatestThemeToChild(qr);
                }));
            }).Ref(ApplyNoShrink);

            b.Div("ant-web3-pay-actions", actions =>
            {
                actions.Button(() => _status.Value == Web3PaymentStatus.Pending
                    ? ResolveLocale().PaymentPending
                    : ResolveLocale().PayNow)
                    .Class("ant-web3-pay-btn")
                    .StateWhen(ElementStateFlags.Disabled, () => _status.Value == Web3PaymentStatus.Pending || _status.Value == Web3PaymentStatus.Confirmed)
                    .Ref(_payButtonRef)
                    .OnClick(() => RunAsync(ExecutePaymentAsync));

                actions.Button(() => ResolveLocale().Cancel)
                    .Class("ant-web3-pay-cancel-btn")
                    .Ref(_cancelButtonRef)
                    .OnClick(Cancel);
            }).Ref(ApplyNoShrink);
        }).Data("payment-status", () => _status.Value.ToString().ToLowerInvariant()).Ref(ApplyNoShrink);
    }

    /// <inheritdoc />
    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        var locale = ResolveLocale();
        var amount = _amount.Value;
        var token = _selectedToken.Value;
        var chain = _selectedChain.Value;
        var status = _status.Value;
        var statusMsg = _statusMessage.Value;

        var statusText = status switch
        {
            Web3PaymentStatus.Pending => locale.PaymentPending,
            Web3PaymentStatus.Confirmed => locale.PaymentConfirmed,
            Web3PaymentStatus.Failed => !string.IsNullOrWhiteSpace(statusMsg) ? statusMsg! : locale.PaymentFailed,
            _ => "Ready"
        };

        var summaryName = $"{locale.PayNow} ({token.Symbol})";
        var summaryValue = string.Create(
            CultureInfo.InvariantCulture,
            $"{amount:0.######} {token.Symbol} on {chain.Name} - {statusText}");

        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: summaryName,
            value: summaryValue,
            helpText: statusMsg ?? statusText,
            isEnabled: status != Web3PaymentStatus.Pending);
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

        css.Rule(ClsRoot)
            .FlexColumn()
            .Width(440f)
            .Gap(8f)
            .Padding(14f)
            .BorderRadius(a.BorderRadiusLG)
            .Border(a.LineWidth, t.PayPanelBorderColor)
            .Background(a.ColorBgContainer)
            .BoxShadow(a.BoxShadow);

        css.Rule(ClsHeader)
            .FlexRow()
            .AlignCenter()
            .Gap(8f);

        css.Rule(ClsTitle)
            .FlexGrow(1f)
            .FontSize(a.FontSizeLG)
            .FontWeight(a.FontWeightStrong)
            .Color(a.ColorTextHeading);

        css.Rule(ClsStatus)
            .Padding(2f, 8f)
            .BorderRadius(a.BorderRadiusSM)
            .Background(t.BadgeChainBg)
            .FontSize(a.FontSizeSM)
            .Color(a.ColorTextSecondary);

        css.Rule(ClsStatus, ClsStatusConfirmed)
            .Background(a.ColorSuccessBg)
            .Color(t.PricePositiveColor);

        css.Rule(ClsStatus, ClsStatusFailed)
            .Background(a.ColorErrorBg)
            .Color(t.PriceNegativeColor);

        css.Rule(ClsSectionLabel)
            .Height(18f)
            .FontSize(a.FontSizeSM)
            .FontWeight(500)
            .Color(a.ColorTextSecondary);

        css.Rule(ClsChipRow)
            .FlexRow()
            .Gap(6f);

        css.Rule(ClsChip)
            .FlexRow()
            .AlignCenter()
            .JustifyCenter()
            .Padding(4f, 10f)
            .BorderRadius(a.BorderRadiusSM)
            .Border(a.LineWidth, a.ColorBorderSecondary)
            .Background(t.WalletCardBg)
            .Color(a.ColorText)
            .FontSize(a.FontSizeSM);

        css.Rule(ClsChip, ClsChipActive)
            .Background(t.WalletCardHoverBg)
            .BorderColor(a.ColorPrimary)
            .Color(a.ColorPrimaryText);

        css.Rule(ClsSummary)
            .FlexColumn()
            .Gap(6f)
            .Padding(10f, 12f)
            .BorderRadius(a.BorderRadius)
            .Background(t.AddressBg);

        css.Rule(ClsSummaryRow)
            .FlexRow()
            .AlignCenter()
            .Height(20f);

        css.Rule(ClsSummaryKey)
            .FlexGrow(1f)
            .FontSize(a.FontSizeSM)
            .Color(a.ColorTextSecondary);

        css.Rule(ClsSummaryVal)
            .FontSize(a.FontSizeSM)
            .FontWeight(600)
            .Color(a.ColorText);

        css.Rule(ClsQrWrap)
            .FlexColumn()
            .AlignCenter()
            .Gap(8f)
            .Padding(8f);

        css.Rule(ClsActions)
            .FlexRow()
            .Gap(10f);

        css.Rule(ClsPayBtn)
            .FlexRow()
            .FlexGrow(1f)
            .JustifyCenter()
            .AlignCenter()
            .Height(a.ControlHeightLG)
            .BorderRadius(a.BorderRadius)
            .Background(a.ColorPrimary)
            .Color(a.ColorTextLightSolid)
            .FontWeight(600)
            .When(ElementStateFlags.Hover, r => r.Background(a.ColorPrimaryHover))
            .When(ElementStateFlags.Disabled, r => r.Opacity(a.OpacityLoading));

        css.Rule(ClsCancelBtn)
            .FlexRow()
            .JustifyCenter()
            .AlignCenter()
            .Height(a.ControlHeightLG)
            .Padding(0f, 16f)
            .BorderRadius(a.BorderRadius)
            .Border(a.LineWidth, a.ColorBorder)
            .Background(t.ConnectButtonBg)
            .Color(a.ColorText);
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

    private void ApplyWrapNoShrink(NodeId node)
    {
        if (MountedArena is { } arena && !node.IsNone && arena.IsAlive(node))
        {
            ref var ext = ref LayoutStyleTable.Edit(arena, node);
            ext.FlexWrap = FlexWrap.Wrap;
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
}
