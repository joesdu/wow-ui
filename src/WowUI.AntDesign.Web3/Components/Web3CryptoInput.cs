using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Style;

namespace WowUI.AntDesign.Web3;

/// <summary>
/// Ant Design Web3 precision cryptocurrency amount input composing a numeric input field,
/// embedded <see cref="Web3TokenSelect"/>, available balance display, <c>MAX</c> quick-fill trigger,
/// and live USD estimate.
/// </summary>
public sealed class Web3CryptoInput : Web3DeclarativeComponentBase
{
    private static readonly ComponentStyleKey InputStyleKey = ComponentStyleKey.Register("Web3CryptoInput");

    private static readonly ushort ClsRoot = CssAtomRegistry.Intern("ant-web3-crypto-input");
    private static readonly ushort ClsHeader = CssAtomRegistry.Intern("ant-web3-crypto-input-header");
    private static readonly ushort ClsLabel = CssAtomRegistry.Intern("ant-web3-crypto-input-label");
    private static readonly ushort ClsBalanceRow = CssAtomRegistry.Intern("ant-web3-crypto-input-balance-row");
    private static readonly ushort ClsBalanceText = CssAtomRegistry.Intern("ant-web3-crypto-input-balance");
    private static readonly ushort ClsMaxBtn = CssAtomRegistry.Intern("ant-web3-crypto-input-max-btn");
    private static readonly ushort ClsMainRow = CssAtomRegistry.Intern("ant-web3-crypto-input-main");
    private static readonly ushort ClsAmountField = CssAtomRegistry.Intern("ant-web3-crypto-input-field");
    private static readonly ushort ClsFooter = CssAtomRegistry.Intern("ant-web3-crypto-input-footer");
    private static readonly ushort ClsUsdText = CssAtomRegistry.Intern("ant-web3-crypto-input-usd");

    private readonly Web3State<string> _value;
    private readonly Web3State<Web3Token?> _selectedToken;
    private readonly Web3State<Web3Balance?> _availableBalance;
    private readonly Web3State<IReadOnlyList<Web3Token>> _tokens;
    private readonly Web3State<string?> _label;
    private readonly Web3State<bool> _readOnly;
    private readonly Web3State<bool> _disabled;

    private readonly NodeRef _amountInputRef = new();
    private readonly NodeRef _maxButtonRef = new();
    private readonly NodeRef _usdTextRef = new();

    /// <summary>Creates a new <see cref="Web3CryptoInput"/> instance.</summary>
    public Web3CryptoInput()
    {
        _value = CreateState(string.Empty);
        _selectedToken = CreateState<Web3Token?>(Web3Tokens.ETH);
        _availableBalance = CreateState<Web3Balance?>(null);
        _tokens = CreateState<IReadOnlyList<Web3Token>>(Web3Tokens.All);
        _label = CreateState<string?>(null);
        _readOnly = CreateState(false);
        _disabled = CreateState(false);
    }

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => InputStyleKey;

    /// <summary>Current decimal amount text (e.g. <c>"1.5"</c>).</summary>
    public string Value
    {
        get => _value.Value;
        set => _value.Value = value ?? string.Empty;
    }

    /// <summary>Currently selected <see cref="Web3Token"/>.</summary>
    public Web3Token? SelectedToken
    {
        get => _selectedToken.Value;
        set => _selectedToken.Value = value;
    }

    /// <summary>Optional available balance shown in the header and used by <see cref="FillMax"/>.</summary>
    public Web3Balance? AvailableBalance
    {
        get => _availableBalance.Value;
        set => _availableBalance.Value = value;
    }

    /// <summary>Token options forwarded to the embedded <see cref="Web3TokenSelect"/>.</summary>
    public IReadOnlyList<Web3Token> Tokens
    {
        get => _tokens.Value;
        set => _tokens.Value = value ?? Web3Tokens.All;
    }

    /// <summary>Optional header caption (e.g. <c>"From"</c> or <c>"To"</c>).</summary>
    public string? Label
    {
        get => _label.Value;
        set => _label.Value = value;
    }

    /// <summary>When <see langword="true"/>, suppresses manual amount edits and hides the <c>MAX</c> trigger.</summary>
    public bool ReadOnly
    {
        get => _readOnly.Value;
        set => _readOnly.Value = value;
    }

    /// <summary>Disables amount input, <c>MAX</c> button, and token selector.</summary>
    public bool Disabled
    {
        get => _disabled.Value;
        set => _disabled.Value = value;
    }

    /// <summary>Callback invoked whenever the amount text changes.</summary>
    public Action<string>? OnAmountChange { get; set; }

    /// <summary>Callback invoked whenever the selected token changes.</summary>
    public Action<Web3Token>? OnTokenChange { get; set; }

    /// <summary>Embedded <see cref="Web3TokenSelect"/> child component.</summary>
    public Web3TokenSelect? TokenSelect { get; private set; }

    /// <summary>Numeric <c>input</c> node.</summary>
    public NodeId AmountInputNode => _amountInputRef.Current;

    /// <summary><c>MAX</c> quick-fill button node when <see cref="AvailableBalance"/> is set.</summary>
    public NodeId MaxButtonNode => _maxButtonRef.Current;

    /// <summary>Live USD estimate text node.</summary>
    public NodeId UsdEstimateNode => _usdTextRef.Current;

    /// <summary>Parsed non-negative <see cref="decimal"/> amount from <see cref="Value"/>, or <c>0</c> when empty/invalid.</summary>
    public decimal ParsedAmount
    {
        get
        {
            var text = _value.Value;
            if (string.IsNullOrWhiteSpace(text))
            {
                return 0m;
            }
            return decimal.TryParse(text.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed) && parsed > 0m
                ? parsed
                : 0m;
        }
    }

    /// <summary>Live estimated USD value computed from <see cref="ParsedAmount"/> and token / balance unit price.</summary>
    public decimal EstimatedUsdValue
    {
        get
        {
            var amount = ParsedAmount;
            if (amount <= 0m)
            {
                return 0m;
            }
            var unitPrice = _selectedToken.Value is { PriceUsd: > 0m } token
                ? token.PriceUsd
                : (_availableBalance.Value?.FiatUnitPriceUsd ?? 0m);
            try
            {
                return Math.Round(amount * unitPrice, 2, MidpointRounding.AwayFromZero);
            }
            catch (OverflowException)
            {
                return decimal.MaxValue;
            }
        }
    }

    /// <summary>Formatted live USD estimate string (e.g. <c>"~$3,200.00"</c>).</summary>
    public string FormattedUsdEstimate
        => string.Create(CultureInfo.InvariantCulture, $"~${EstimatedUsdValue:N2}");

    /// <summary>Updates <see cref="Value"/> and invokes <see cref="OnAmountChange"/> unless read-only or disabled.</summary>
    public void SetAmount(string amountText)
    {
        if (_disabled.Peek() || _readOnly.Peek())
        {
            return;
        }
        var next = amountText ?? string.Empty;
        if (string.Equals(_value.Peek(), next, StringComparison.Ordinal))
        {
            return;
        }
        _value.Value = next;
        OnAmountChange?.Invoke(next);
    }

    /// <summary>Fills <see cref="Value"/> with the full formatted <see cref="AvailableBalance"/> and invokes <see cref="OnAmountChange"/>.</summary>
    public bool FillMax()
    {
        if (_disabled.Peek() || _readOnly.Peek())
        {
            return false;
        }
        var balance = _availableBalance.Peek();
        if (balance is null)
        {
            return false;
        }

        var maxText = Web3Formatting.FormatTokenAmount(
            balance.RawValue,
            balance.Decimals,
            Math.Min(balance.Decimals, 8),
            trimTrailingZeros: true);
        _value.Value = maxText;
        OnAmountChange?.Invoke(maxText);
        return true;
    }

    /// <summary>Selects <paramref name="token"/> and invokes <see cref="OnTokenChange"/>.</summary>
    public void SelectToken(Web3Token token)
    {
        ArgumentNullException.ThrowIfNull(token);
        if (_disabled.Peek())
        {
            return;
        }
        _selectedToken.Value = token;
        OnTokenChange?.Invoke(token);
    }

    /// <inheritdoc />
    protected override UiNode RenderWeb3()
    {
        return Ui.Div("ant-web3-crypto-input", b =>
        {
            b.Add(CreateArenaProbe());

            b.Div("ant-web3-crypto-input-header", header =>
            {
                header.Text(() => _label.Value ?? string.Empty).Class("ant-web3-crypto-input-label");
                header.Add(Ui.Dynamic(() =>
                {
                    var bal = _availableBalance.Value;
                    if (bal is null)
                    {
                        return Ui.Empty;
                    }

                    var locale = ResolveLocale();
                    return Ui.Div("ant-web3-crypto-input-balance-row", balRow =>
                    {
                        balRow.Text($"{locale.Balance}: {bal.FormatWithSymbol()}")
                            .Class("ant-web3-crypto-input-balance");

                        if (!_readOnly.Value)
                        {
                            balRow.Button(locale.Max)
                                .Class("ant-web3-crypto-input-max-btn")
                                .State(ElementStateFlags.Disabled, _disabled.Value)
                                .Ref(_maxButtonRef)
                                .OnClick(() => _ = FillMax());
                        }
                    });
                }));
            }).Ref(ApplyNoShrink);

            b.Div("ant-web3-crypto-input-main", main =>
            {
                main.Input(() => _value.Value, SetAmount)
                    .Class("ant-web3-crypto-input-field")
                    .StateWhen(ElementStateFlags.Disabled, () => _disabled.Value || _readOnly.Value)
                    .Data("placeholder", "0.0")
                    .Ref(_amountInputRef);

                main.Add(Ui.Component(() => new Web3TokenSelect
                {
                    OnChange = SelectToken
                })
                .Bind(select =>
                {
                    select.Tokens = _tokens.Value;
                    select.Value = _selectedToken.Value;
                    select.Disabled = _disabled.Value;
                })
                .Ref(select => TokenSelect = select));
            }).Ref(ApplyNoShrink);

            b.Div("ant-web3-crypto-input-footer", footer =>
            {
                footer.Text(() => FormattedUsdEstimate)
                    .Class("ant-web3-crypto-input-usd")
                    .Ref(_usdTextRef);
            }).Ref(ApplyNoShrink);
        }).Ref(ApplyNoShrink);
    }

    /// <inheritdoc />
    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        var amount = _value.Value;
        var token = _selectedToken.Value;
        var label = _label.Value;
        var disabled = _disabled.Value;
        var readOnly = _readOnly.Value;
        var usd = FormattedUsdEstimate;

        var symbol = token?.Symbol ?? string.Empty;
        var effectiveName = !string.IsNullOrWhiteSpace(label)
            ? label!
            : (symbol.Length > 0 ? $"{symbol} Amount" : "Crypto Amount");
        var combinedValue = symbol.Length > 0 && !string.IsNullOrWhiteSpace(amount)
            ? $"{amount} {symbol}"
            : amount;

        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: effectiveName,
            value: combinedValue,
            helpText: usd,
            isEnabled: !disabled);

        var inputNode = AmountInputNode;
        if (!inputNode.IsNone && arena.IsAlive(inputNode))
        {
            var canEdit = !disabled && !readOnly;
            SemanticsTree.SetSemantics(
                arena,
                inputNode,
                role: SemanticsRole.TextBox,
                name: AriaLabel ?? effectiveName,
                value: amount,
                helpText: AriaHelpText ?? usd,
                isEnabled: canEdit,
                isFocusable: canEdit);
        }
    }

    /// <inheritdoc />
    protected override void OnCascadeChildThemes(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config)
    {
        ApplyChildTheme(TokenSelect, arena, in theme, cache, config);
    }

    /// <inheritdoc />
    protected override void BuildWeb3Styles(StyleSheetBuilder css, in Web3ThemeToken token)
    {
        var t = token;
        var a = t.Alias;

        css.Rule(ClsRoot)
            .FlexColumn()
            .Gap(8f)
            .Padding(12f, 14f)
            .BorderRadius(a.BorderRadiusLG)
            .Border(a.LineWidth, a.ColorBorderSecondary)
            .Background(t.WalletCardBg);

        css.Rule(ClsHeader)
            .FlexRow()
            .AlignCenter()
            .Height(22f)
            .Gap(8f);

        css.Rule(ClsLabel)
            .FlexGrow(1f)
            .FontSize(a.FontSizeSM)
            .FontWeight(500)
            .Color(a.ColorTextSecondary);

        css.Rule(ClsBalanceRow)
            .FlexRow()
            .AlignCenter()
            .Gap(6f);

        css.Rule(ClsBalanceText)
            .FontSize(a.FontSizeSM)
            .Color(a.ColorTextDescription);

        css.Rule(ClsMaxBtn)
            .FlexRow()
            .JustifyCenter()
            .AlignCenter()
            .Padding(2f, 8f)
            .BorderRadius(a.BorderRadiusSM)
            .Background(t.BadgeChainBg)
            .Color(a.ColorPrimaryText)
            .FontSize(a.FontSizeSM)
            .FontWeight(600);

        css.Rule(ClsMainRow)
            .FlexRow()
            .AlignCenter()
            .Gap(10f);

        css.Rule(ClsAmountField)
            .FlexGrow(1f)
            .Height(a.ControlHeightLG)
            .Padding(4f, 10f)
            .BorderRadius(a.BorderRadius)
            .Border(a.LineWidth, a.ColorBorder)
            .Background(a.ColorBgContainer)
            .Color(a.ColorText)
            .FontSize(a.FontSizeXL)
            .FontWeight(600);

        css.Rule(ClsFooter)
            .FlexRow()
            .AlignCenter()
            .Height(20f);

        css.Rule(ClsUsdText)
            .FontSize(a.FontSizeSM)
            .Color(a.ColorTextDescription);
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
        TokenSelect = null;
        base.OnUnmounting();
    }
}
