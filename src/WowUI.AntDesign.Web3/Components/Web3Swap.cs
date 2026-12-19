using System.Globalization;
using WowUI.AntDesign;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Style;

namespace WowUI.AntDesign.Web3;

/// <summary>
/// Ant Design Web3 decentralized exchange (DEX) swap card composing paired <see cref="Web3CryptoInput"/> controls,
/// token pair flip action, live quote breakdown (exchange rate, price impact, estimated gas), slippage indicator,
/// and async swap execution.
/// </summary>
public sealed class Web3Swap : Web3DeclarativeComponentBase
{
    private static readonly ComponentStyleKey SwapStyleKey = ComponentStyleKey.Register("Web3Swap");

    private static readonly ushort ClsRoot = CssAtomRegistry.Intern("ant-web3-swap");
    private static readonly ushort ClsHeader = CssAtomRegistry.Intern("ant-web3-swap-header");
    private static readonly ushort ClsTitle = CssAtomRegistry.Intern("ant-web3-swap-title");
    private static readonly ushort ClsSlippage = CssAtomRegistry.Intern("ant-web3-swap-slippage");
    private static readonly ushort ClsFlipWrap = CssAtomRegistry.Intern("ant-web3-swap-flip-wrap");
    private static readonly ushort ClsFlipBtn = CssAtomRegistry.Intern("ant-web3-swap-flip-btn");
    private static readonly ushort ClsQuoteBox = CssAtomRegistry.Intern("ant-web3-swap-quote");
    private static readonly ushort ClsQuoteRow = CssAtomRegistry.Intern("ant-web3-swap-quote-row");
    private static readonly ushort ClsQuoteLabel = CssAtomRegistry.Intern("ant-web3-swap-quote-label");
    private static readonly ushort ClsQuoteValue = CssAtomRegistry.Intern("ant-web3-swap-quote-value");
    private static readonly ushort ClsQuoteImpactHigh = CssAtomRegistry.Intern("ant-web3-swap-impact-high");
    private static readonly ushort ClsError = CssAtomRegistry.Intern("ant-web3-swap-error");
    private static readonly ushort ClsSwapBtn = CssAtomRegistry.Intern("ant-web3-swap-btn");

    private readonly Web3State<IReadOnlyList<Web3Token>> _tokens;
    private readonly Web3State<Web3Token?> _fromToken;
    private readonly Web3State<Web3Token?> _toToken;
    private readonly Web3State<string> _fromAmount;
    private readonly Web3State<decimal> _slippagePercent;
    private readonly Web3State<Web3Balance?> _fromBalance;
    private readonly Web3State<Web3Balance?> _toBalance;
    private readonly Web3State<bool> _swapping;
    private readonly Web3State<string?> _lastError;

    private readonly NodeRef _flipButtonRef = new();
    private readonly NodeRef _swapButtonRef = new();
    private Web3CryptoInput? _fromInput;
    private Web3CryptoInput? _toInput;

    /// <summary>Creates a new <see cref="Web3Swap"/> card pre-configured with ETH -> USDC.</summary>
    public Web3Swap()
    {
        _tokens = CreateState<IReadOnlyList<Web3Token>>(Web3Tokens.All);
        _fromToken = CreateState<Web3Token?>(Web3Tokens.ETH);
        _toToken = CreateState<Web3Token?>(Web3Tokens.USDC);
        _fromAmount = CreateState(string.Empty);
        _slippagePercent = CreateState(0.5m);
        _fromBalance = CreateState<Web3Balance?>(null);
        _toBalance = CreateState<Web3Balance?>(null);
        _swapping = CreateState(false);
        _lastError = CreateState<string?>(null);
    }

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => SwapStyleKey;

    /// <summary>Token universe offered in both input and output selectors.</summary>
    public IReadOnlyList<Web3Token> Tokens
    {
        get => _tokens.Value;
        set => _tokens.Value = value ?? Web3Tokens.All;
    }

    /// <summary>Input token being sold.</summary>
    public Web3Token? FromToken
    {
        get => _fromToken.Value;
        set => _fromToken.Value = value;
    }

    /// <summary>Output token being bought.</summary>
    public Web3Token? ToToken
    {
        get => _toToken.Value;
        set => _toToken.Value = value;
    }

    /// <summary>Input amount string entered by the user.</summary>
    public string FromAmount
    {
        get => _fromAmount.Value;
        set => _fromAmount.Value = value ?? string.Empty;
    }

    /// <summary>Maximum allowed slippage tolerance percentage (default <c>0.5%</c>).</summary>
    public decimal SlippagePercent
    {
        get => _slippagePercent.Value;
        set => _slippagePercent.Value = Math.Clamp(value, 0.01m, 50m);
    }

    /// <summary>Optional wallet balance for <see cref="FromToken"/> (enables <c>MAX</c> fill).</summary>
    public Web3Balance? FromBalance
    {
        get => _fromBalance.Value;
        set => _fromBalance.Value = value;
    }

    /// <summary>Optional wallet balance for <see cref="ToToken"/>.</summary>
    public Web3Balance? ToBalance
    {
        get => _toBalance.Value;
        set => _toBalance.Value = value;
    }

    /// <summary>Optional custom DEX quote provider delegate; defaults to indicative USD-price ratio calculation.</summary>
    public Func<Web3Token, Web3Token, decimal, Web3SwapQuote>? RateProvider { get; set; }

    /// <summary>Optional async swap execution callback.</summary>
    public Func<Web3SwapQuote, CancellationToken, Task>? OnSwapAsync { get; set; }

    /// <summary>Optional synchronous callback invoked with the executed <see cref="Web3SwapQuote"/>.</summary>
    public Action<Web3SwapQuote>? OnSwap { get; set; }

    /// <summary>True while <see cref="ExecuteSwapAsync"/> is in flight.</summary>
    public bool Swapping => _swapping.Value;

    /// <summary>Most recent swap error message, or <see langword="null"/>.</summary>
    public string? LastError => _lastError.Value;

    /// <summary>Computed quote for the current <see cref="FromToken"/>, <see cref="ToToken"/>, and <see cref="FromAmount"/>.</summary>
    public Web3SwapQuote? CurrentQuote => ComputeQuote();

    /// <summary>Estimated output token quantity from <see cref="CurrentQuote"/>.</summary>
    public decimal ToAmount => CurrentQuote?.ToAmount ?? 0m;

    /// <summary>Formatted output amount string displayed in <see cref="ToInput"/>.</summary>
    public string FormattedToAmount
    {
        get
        {
            var quote = CurrentQuote;
            return quote is { ToAmount: > 0m }
                ? quote.ToAmount.ToString("0.######", CultureInfo.InvariantCulture)
                : string.Empty;
        }
    }

    /// <summary>Embedded input <see cref="Web3CryptoInput"/> child.</summary>
    public Web3CryptoInput? FromInput => _fromInput;

    /// <summary>Embedded output <see cref="Web3CryptoInput"/> child.</summary>
    public Web3CryptoInput? ToInput => _toInput;

    /// <summary>Token pair flip button node.</summary>
    public NodeId FlipButtonNode => _flipButtonRef.Current;

    /// <summary>Primary swap submission button node.</summary>
    public NodeId SwapButtonNode => _swapButtonRef.Current;

    /// <summary>Swaps <see cref="FromToken"/> with <see cref="ToToken"/> (and their associated balances).</summary>
    public void FlipTokens()
    {
        var prevFrom = _fromToken.Peek();
        var prevTo = _toToken.Peek();
        var prevFromBal = _fromBalance.Peek();
        var prevToBal = _toBalance.Peek();

        _fromToken.Value = prevTo;
        _toToken.Value = prevFrom;
        _fromBalance.Value = prevToBal;
        _toBalance.Value = prevFromBal;
        _lastError.Value = null;
    }

    /// <summary>Executes the active swap quote via <see cref="OnSwapAsync"/> and <see cref="OnSwap"/>.</summary>
    public async Task<Web3SwapQuote?> ExecuteSwapAsync(CancellationToken cancellationToken = default)
    {
        if (_swapping.Peek())
        {
            return null;
        }

        var quote = ComputeQuote();
        if (quote is null || quote.FromAmount <= 0m)
        {
            _lastError.Value = "Enter a valid positive swap amount.";
            return null;
        }

        _swapping.Value = true;
        _lastError.Value = null;
        try
        {
            if (OnSwapAsync is not null)
            {
                await OnSwapAsync(quote, cancellationToken);
            }
            OnSwap?.Invoke(quote);
            return quote;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _lastError.Value = ex.Message;
            return null;
        }
        finally
        {
            _swapping.Value = false;
        }
    }

    /// <inheritdoc />
    protected override UiNode RenderWeb3()
    {
        return Ui.Div("ant-web3-swap", b =>
        {
            b.Add(CreateArenaProbe());

            b.Div("ant-web3-swap-header", header =>
            {
                header.Text(() => ResolveLocale().Swap).Class("ant-web3-swap-title");
                header.Text(() => string.Create(
                    CultureInfo.InvariantCulture,
                    $"{ResolveLocale().Slippage}: {_slippagePercent.Value:0.##}%"))
                    .Class("ant-web3-swap-slippage");
            }).Ref(ApplyNoShrink);

            b.Add(Ui.Component(() => new Web3CryptoInput
            {
                OnAmountChange = v => { _fromAmount.Value = v; _lastError.Value = null; },
                OnTokenChange = tok => { _fromToken.Value = tok; _lastError.Value = null; }
            })
            .Bind(input =>
            {
                input.Label = ResolveLocale().From;
                input.Tokens = _tokens.Value;
                input.SelectedToken = _fromToken.Value;
                input.Value = _fromAmount.Value;
                input.AvailableBalance = _fromBalance.Value;
                input.Disabled = _swapping.Value;
            })
            .Ref(input => _fromInput = input));

            b.Div("ant-web3-swap-flip-wrap", wrap =>
            {
                wrap.Button("⇅")
                    .Class("ant-web3-swap-flip-btn")
                    .Ref(_flipButtonRef)
                    .OnClick(FlipTokens);
            }).Ref(ApplyNoShrink);

            b.Add(Ui.Component(() => new Web3CryptoInput
            {
                ReadOnly = true,
                OnTokenChange = tok => { _toToken.Value = tok; _lastError.Value = null; }
            })
            .Bind(input =>
            {
                input.Label = ResolveLocale().To;
                input.Tokens = _tokens.Value;
                input.SelectedToken = _toToken.Value;
                input.Value = FormattedToAmount;
                input.AvailableBalance = _toBalance.Value;
                input.Disabled = _swapping.Value;
            })
            .Ref(input => _toInput = input));

            b.Add(Ui.Dynamic(() =>
            {
                var quote = ComputeQuote();
                if (quote is null)
                {
                    return Ui.Empty;
                }

                var locale = ResolveLocale();
                var inv = CultureInfo.InvariantCulture;
                var rateText = string.Create(inv, $"1 {quote.FromToken.Symbol} = {quote.ExchangeRate:0.######} {quote.ToToken.Symbol}");
                var impactText = string.Create(inv, $"{quote.PriceImpactPercent:0.##}%");
                var gasText = string.Create(inv, $"${quote.EstimatedGasUsd:N2}");

                return Ui.Div("ant-web3-swap-quote", q =>
                {
                    q.Div("ant-web3-swap-quote-row", r =>
                    {
                        r.Text(locale.ExchangeRate).Class("ant-web3-swap-quote-label");
                        r.Text(rateText).Class("ant-web3-swap-quote-value");
                    }).Ref(ApplyNoShrink);
                    q.Div("ant-web3-swap-quote-row", r =>
                    {
                        r.Text(locale.PriceImpact).Class("ant-web3-swap-quote-label");
                        r.Text(impactText).Class(quote.PriceImpactPercent >= 2m
                            ? "ant-web3-swap-quote-value ant-web3-swap-impact-high"
                            : "ant-web3-swap-quote-value");
                    }).Ref(ApplyNoShrink);
                    q.Div("ant-web3-swap-quote-row", r =>
                    {
                        r.Text(locale.EstimatedGas).Class("ant-web3-swap-quote-label");
                        r.Text(gasText).Class("ant-web3-swap-quote-value");
                    }).Ref(ApplyNoShrink);
                }).Ref(ApplyNoShrink);
            }));

            b.Add(Ui.Dynamic(() =>
            {
                var err = _lastError.Value;
                return string.IsNullOrEmpty(err)
                    ? Ui.Empty
                    : Ui.Div("ant-web3-swap-error", e => e.Text(err));
            }));

            b.Button(() => _swapping.Value ? ResolveLocale().Swapping : ResolveLocale().Swap)
                .Class("ant-web3-swap-btn")
                .StateWhen(ElementStateFlags.Disabled, () => _swapping.Value || CurrentQuote is null)
                .Ref(_swapButtonRef)
                .Ref(ApplyNoShrink)
                .OnClick(() => RunAsync(ExecuteSwapAsync));
        }).Ref(ApplyNoShrink);
    }

    /// <inheritdoc />
    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        var locale = ResolveLocale();
        var from = _fromToken.Value;
        var to = _toToken.Value;
        var fromAmt = _fromAmount.Value;
        var swapping = _swapping.Value;
        var error = _lastError.Value;
        var quote = CurrentQuote;

        var pairName = from is not null && to is not null
            ? $"{locale.Swap} {from.Symbol} -> {to.Symbol}"
            : locale.Swap;

        string? valueText;
        if (quote is not null)
        {
            valueText = string.Create(
                CultureInfo.InvariantCulture,
                $"{quote.FromAmount:0.######} {quote.FromToken.Symbol} -> {quote.ToAmount:0.######} {quote.ToToken.Symbol}");
        }
        else if (!string.IsNullOrWhiteSpace(fromAmt) && from is not null)
        {
            valueText = $"{fromAmt} {from.Symbol}";
        }
        else
        {
            valueText = null;
        }

        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: pairName,
            value: valueText,
            helpText: error,
            isEnabled: !swapping);
    }

    /// <inheritdoc />
    protected override void OnCascadeChildThemes(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config)
    {
        ApplyChildTheme(_fromInput, arena, in theme, cache, config);
        ApplyChildTheme(_toInput, arena, in theme, cache, config);
    }

    /// <inheritdoc />
    protected override void BuildWeb3Styles(StyleSheetBuilder css, in Web3ThemeToken token)
    {
        var t = token;
        var a = t.Alias;

        css.Rule(ClsRoot)
            .FlexColumn()
            .Width(420f)
            .Gap(10f)
            .Padding(16f)
            .BorderRadius(a.BorderRadiusLG)
            .Border(a.LineWidth, a.ColorBorderSecondary)
            .Background(a.ColorBgContainer)
            .BoxShadow(a.BoxShadow);

        css.Rule(ClsHeader)
            .FlexRow()
            .AlignCenter();

        css.Rule(ClsTitle)
            .FlexGrow(1f)
            .FontSize(a.FontSizeLG)
            .FontWeight(a.FontWeightStrong)
            .Color(a.ColorTextHeading);

        css.Rule(ClsSlippage)
            .Padding(2f, 8f)
            .BorderRadius(a.BorderRadiusSM)
            .Background(t.BadgeChainBg)
            .FontSize(a.FontSizeSM)
            .Color(a.ColorTextSecondary);

        css.Rule(ClsFlipWrap)
            .FlexRow()
            .JustifyCenter()
            .AlignCenter();

        css.Rule(ClsFlipBtn)
            .FlexRow()
            .JustifyCenter()
            .AlignCenter()
            .Width(32f)
            .Height(32f)
            .BorderRadius(16f)
            .Border(a.LineWidth, a.ColorBorder)
            .Background(t.ConnectButtonBg)
            .Color(a.ColorText)
            .When(ElementStateFlags.Hover, r => r
                .BorderColor(a.ColorPrimary)
                .Color(a.ColorPrimary));

        css.Rule(ClsQuoteBox)
            .FlexColumn()
            .Gap(6f)
            .Padding(10f, 12f)
            .BorderRadius(a.BorderRadius)
            .Background(t.AddressBg);

        css.Rule(ClsQuoteRow)
            .FlexRow()
            .AlignCenter()
            .Height(18f);

        css.Rule(ClsQuoteLabel)
            .FlexGrow(1f)
            .FontSize(a.FontSizeSM)
            .Color(a.ColorTextSecondary);

        css.Rule(ClsQuoteValue)
            .FontSize(a.FontSizeSM)
            .FontWeight(500)
            .Color(a.ColorText);

        css.Rule(ClsQuoteValue, ClsQuoteImpactHigh)
            .Color(t.PriceNegativeColor);

        css.Rule(ClsError)
            .Padding(8f, 12f)
            .BorderRadius(a.BorderRadius)
            .Background(a.ColorErrorBg)
            .Color(a.ColorErrorText)
            .FontSize(a.FontSizeSM);

        css.Rule(ClsSwapBtn)
            .FlexRow()
            .JustifyCenter()
            .AlignCenter()
            .Height(a.ControlHeightLG)
            .BorderRadius(a.BorderRadius)
            .Background(a.ColorPrimary)
            .Color(a.ColorTextLightSolid)
            .FontSize(a.FontSizeLG)
            .FontWeight(600)
            .When(ElementStateFlags.Hover, r => r.Background(a.ColorPrimaryHover))
            .When(ElementStateFlags.Disabled, r => r.Opacity(a.OpacityLoading));
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        _fromInput = null;
        _toInput = null;
        base.OnUnmounting();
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

    private Web3SwapQuote? ComputeQuote()
    {
        var from = _fromToken.Value;
        var to = _toToken.Value;
        var amountText = _fromAmount.Value;
        if (from is null || to is null || string.IsNullOrWhiteSpace(amountText))
        {
            return null;
        }
        if (!decimal.TryParse(amountText.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var fromAmount) || fromAmount <= 0m)
        {
            return null;
        }

        if (RateProvider is not null)
        {
            return RateProvider(from, to, fromAmount);
        }

        if (string.Equals(from.Symbol, to.Symbol, StringComparison.OrdinalIgnoreCase) && from.ChainId == to.ChainId)
        {
            return new Web3SwapQuote(from, to, fromAmount, fromAmount, 1m, 0m, from.ChainId == 1 ? 3.25m : 0.08m);
        }

        if (from.PriceUsd <= 0m || to.PriceUsd <= 0m)
        {
            return null;
        }

        var rate = Math.Round(from.PriceUsd / to.PriceUsd, 8, MidpointRounding.AwayFromZero);
        var notionalUsd = fromAmount * from.PriceUsd;
        var impact = Math.Min(5.0m, Math.Round(notionalUsd / 1_000_000m * 0.15m, 4, MidpointRounding.AwayFromZero));
        var precision = Math.Min(6, Math.Max(0, to.Decimals));
        var toAmount = Math.Round(fromAmount * rate * (1m - impact / 100m), precision, MidpointRounding.AwayFromZero);
        var gasUsd = from.ChainId == 1 ? 3.25m : 0.08m;

        return new Web3SwapQuote(from, to, fromAmount, toAmount, rate, impact, gasUsd);
    }
}
