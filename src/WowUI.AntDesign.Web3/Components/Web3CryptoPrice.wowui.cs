using System.Numerics;
using WowUI.AntDesign;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Web3;

/// <summary>
/// Ant Design Web3 cryptocurrency price and balance component (<c>Web3CryptoPrice.wowui</c> +
/// <c>Web3CryptoPrice.wowui.cs</c>) formatting exact base-unit <see cref="BigInteger"/> balances
/// with optional USD/fiat conversion.
/// </summary>
public partial class Web3CryptoPrice
{
    private NodeId _amountNode = NodeId.None;
    private NodeId _symbolNode = NodeId.None;
    private NodeId _fiatNode = NodeId.None;

    /// <summary>Text node displaying <see cref="FormattedAmount"/>.</summary>
    public NodeId AmountNode => _amountNode;

    /// <summary>Text node displaying <see cref="EffectiveSymbol"/>.</summary>
    public NodeId SymbolNode => _symbolNode;

    /// <summary>Text node displaying the optional fiat conversion.</summary>
    public NodeId FiatNode => _fiatNode;

    /// <summary>Effective raw base-unit value (taken from <see cref="Balance"/> when provided, otherwise <see cref="Value"/>).</summary>
    public BigInteger EffectiveRawValue => Balance is not null ? Balance.RawValue : Value;

    /// <summary>Effective token decimal precision.</summary>
    public int EffectiveDecimals => Balance is not null ? Balance.Decimals : Decimals;

    /// <summary>Effective token ticker symbol.</summary>
    public string EffectiveSymbol => Balance is not null ? Balance.Symbol : (Symbol ?? string.Empty);

    /// <summary>Effective fiat unit price (explicit <see cref="FiatUnitPriceUsd"/> takes precedence over <see cref="Web3Balance.FiatUnitPriceUsd"/>).</summary>
    public decimal? EffectiveFiatUnitPriceUsd => FiatUnitPriceUsd ?? Balance?.FiatUnitPriceUsd;

    /// <summary>Exact decimal string formatted from <see cref="EffectiveRawValue"/> using <see cref="Web3Formatting.FormatTokenAmount"/>.</summary>
    public string FormattedAmount
        => Web3Formatting.FormatTokenAmount(EffectiveRawValue, EffectiveDecimals, Fixed, TrimTrailingZeros);

    /// <summary>Formatted fiat string (e.g. <c>"$3,200.00"</c>) when <see cref="ShowFiat"/> is enabled and a unit price is set, otherwise <see langword="null"/>.</summary>
    public string? FormattedFiat
    {
        get
        {
            if (!ShowFiat || !EffectiveFiatUnitPriceUsd.HasValue)
            {
                return null;
            }
            return Web3Formatting.FormatFiatValue(
                EffectiveRawValue,
                EffectiveDecimals,
                EffectiveFiatUnitPriceUsd.Value,
                CurrencySymbol);
        }
    }

    private bool HasFiatText => !string.IsNullOrEmpty(FormattedFiat);

    private string FormattedFiatParenthesized => FormattedFiat is { Length: > 0 } fiat ? $"({fiat})" : string.Empty;

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables) => AttachArena(ctx.Arena);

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

        var amount = FormattedAmount;
        var symbol = EffectiveSymbol;
        var fiat = FormattedFiat;
        var display = !string.IsNullOrEmpty(symbol) ? $"{amount} {symbol}" : amount;

        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: display,
            value: fiat,
            helpText: !string.IsNullOrEmpty(symbol) ? $"{symbol} Price" : null);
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
}
