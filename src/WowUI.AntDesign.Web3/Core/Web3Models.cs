using System.Numerics;

namespace WowUI.AntDesign.Web3;

/// <summary>Blockchain protocol family supported by Ant Design Web3 adapters and components.</summary>
public enum Web3ChainFamily : byte
{
    /// <summary>Ethereum Virtual Machine compatible chains (Ethereum, Polygon, Arbitrum, Optimism, Base, BNB Smart Chain).</summary>
    Evm = 0,

    /// <summary>Solana Sealevel runtime chains.</summary>
    Solana = 1,

    /// <summary>Bitcoin UTXO networks.</summary>
    Bitcoin = 2,

    /// <summary>The Open Network (TON).</summary>
    Ton = 3,

    /// <summary>Sui Move object-centric network.</summary>
    Sui = 4,

    /// <summary>TRON TVM network.</summary>
    Tron = 5
}

/// <summary>Connection lifecycle status of a <see cref="Web3Account"/>.</summary>
public enum Web3AccountStatus : byte
{
    /// <summary>No wallet account is connected.</summary>
    Disconnected = 0,

    /// <summary>A wallet connection handshake is currently in progress.</summary>
    Connecting = 1,

    /// <summary>Wallet account is connected and ready.</summary>
    Connected = 2,

    /// <summary>Last wallet connection attempt failed.</summary>
    Error = 3
}

/// <summary>Block explorer resource category used by <see cref="Web3BrowserLink"/> and <see cref="Web3Formatting.BuildExplorerUrl"/>.</summary>
public enum Web3BrowserLinkType : byte
{
    /// <summary>Wallet account or smart contract address page.</summary>
    Address = 0,

    /// <summary>Transaction hash or signature detail page.</summary>
    Transaction = 1,

    /// <summary>Fungible or non-fungible token contract/mint page.</summary>
    Token = 2
}

/// <summary>Layout presentation mode for <see cref="Web3ConnectModal"/>.</summary>
public enum Web3ConnectModalMode : byte
{
    /// <summary>Two-column split-pane layout with wallet groups on the left and QR code / guide on the right.</summary>
    Normal = 0,

    /// <summary>Compact single-column wallet selector.</summary>
    Simple = 1
}

/// <summary>Execution status of a multi-chain checkout in <see cref="Web3PayPanel"/>.</summary>
public enum Web3PaymentStatus : byte
{
    /// <summary>Payment details are ready for confirmation.</summary>
    Ready = 0,

    /// <summary>Payment transaction has been submitted and is awaiting confirmation.</summary>
    Pending = 1,

    /// <summary>Payment transaction has been confirmed.</summary>
    Confirmed = 2,

    /// <summary>Payment validation or execution failed.</summary>
    Failed = 3
}

/// <summary>Immutable blockchain network descriptor.</summary>
/// <param name="Id">Chain identifier (EIP-155 chain ID for EVM, SLIP-44 or canonical ID for non-EVM chains).</param>
/// <param name="Name">Human-readable chain name.</param>
/// <param name="NativeSymbol">Native gas currency ticker (e.g. ETH, SOL, BTC).</param>
/// <param name="NativeDecimals">Decimal places of the native base unit (e.g. 18 for Wei, 9 for Lamport, 8 for Satoshi).</param>
/// <param name="Family">Blockchain protocol family.</param>
/// <param name="ExplorerBaseUrl">Base HTTPS URL of the chain's primary block explorer.</param>
/// <param name="IconColorHex">Optional brand accent hex color for chain badges.</param>
/// <param name="IsTestnet">Whether this chain is a test network.</param>
public sealed record Web3Chain(
    long Id,
    string Name,
    string NativeSymbol,
    int NativeDecimals,
    Web3ChainFamily Family,
    string ExplorerBaseUrl,
    string? IconColorHex = null,
    bool IsTestnet = false);

/// <summary>Connected wallet account metadata.</summary>
/// <param name="Address">Canonical on-chain account address.</param>
/// <param name="Name">Optional human-readable domain name (e.g. ENS, SNS, TON DNS).</param>
/// <param name="AvatarText">Optional short monogram or avatar label.</param>
/// <param name="Status">Connection status of this account.</param>
public sealed record Web3Account(
    string Address,
    string? Name = null,
    string? AvatarText = null,
    Web3AccountStatus Status = Web3AccountStatus.Connected);

/// <summary>
/// Exact arbitrary-precision token balance stored in base integer units (Wei, Lamports, Satoshis, etc.)
/// to avoid floating-point rounding drift.
/// </summary>
/// <param name="RawValue">Raw base-unit integer value.</param>
/// <param name="Decimals">Number of fractional decimal places for this asset.</param>
/// <param name="Symbol">Asset ticker symbol.</param>
/// <param name="FiatUnitPriceUsd">Optional USD unit price for fiat conversion.</param>
public sealed record Web3Balance(
    BigInteger RawValue,
    int Decimals,
    string Symbol,
    decimal? FiatUnitPriceUsd = null)
{
    /// <summary>Formats the base-unit balance into a human-readable decimal string using exact integer division.</summary>
    public string FormatAmount(int fixedDecimals = 4, bool trimTrailingZeros = true)
        => Web3Formatting.FormatTokenAmount(RawValue, Decimals, fixedDecimals, trimTrailingZeros);

    /// <summary>Formats the balance with its ticker symbol (e.g. <c>"2.5 ETH"</c>).</summary>
    public string FormatWithSymbol(int fixedDecimals = 4, bool trimTrailingZeros = true)
    {
        var amount = FormatAmount(fixedDecimals, trimTrailingZeros);
        return string.IsNullOrEmpty(Symbol) ? amount : $"{amount} {Symbol}";
    }

    /// <summary>Formats the estimated fiat value when <see cref="FiatUnitPriceUsd"/> is available, or <see langword="null"/>.</summary>
    public string? FormatFiat(string currencySymbol = "$")
        => FiatUnitPriceUsd.HasValue
            ? Web3Formatting.FormatFiatValue(RawValue, Decimals, FiatUnitPriceUsd.Value, currencySymbol)
            : null;

    /// <summary>Converts this base-unit balance into a <see cref="decimal"/> token amount.</summary>
    public decimal ToDecimalAmount() => Web3Formatting.ToDecimalAmount(RawValue, Decimals);

    /// <summary>Creates a <see cref="Web3Balance"/> from a decimal token amount by scaling by <c>10^decimals</c>.</summary>
    public static Web3Balance FromDecimal(decimal amount, int decimals, string symbol, decimal? fiatUnitPriceUsd = null)
    {
        var raw = Web3Formatting.FromDecimalAmount(amount, decimals);
        return new Web3Balance(raw, decimals, symbol, fiatUnitPriceUsd);
    }
}

/// <summary>Fungible crypto token metadata used in token selectors, swap cards, and payment panels.</summary>
/// <param name="Symbol">Token ticker symbol (e.g. ETH, USDC, SOL).</param>
/// <param name="Name">Human-readable token name.</param>
/// <param name="Decimals">Token decimal precision.</param>
/// <param name="ChainId">Chain identifier where this token resides.</param>
/// <param name="ContractAddress">Optional on-chain token contract / mint address (<see langword="null"/> for native assets).</param>
/// <param name="PriceUsd">Indicative USD price per whole token.</param>
/// <param name="IconColorHex">Optional brand color hex for token badges.</param>
public sealed record Web3Token(
    string Symbol,
    string Name,
    int Decimals,
    long ChainId,
    string? ContractAddress = null,
    decimal PriceUsd = 0m,
    string? IconColorHex = null);

/// <summary>Wallet provider metadata presented inside <see cref="Web3ConnectModal"/>.</summary>
/// <param name="Id">Stable unique wallet identifier.</param>
/// <param name="Name">Display name of the wallet.</param>
/// <param name="Description">Short wallet description shown in the connection modal.</param>
/// <param name="Group">Logical group heading (e.g. <c>"Popular"</c>, <c>"More"</c>, <c>"Bitcoin"</c>).</param>
/// <param name="SupportedFamilies">Chain protocol families supported by this wallet.</param>
/// <param name="HasExtension">Whether a browser or desktop extension is available/installed.</param>
/// <param name="SupportsQrCode">Whether this wallet supports WalletConnect / mobile QR pairing.</param>
/// <param name="DownloadUrl">Optional installation page URL.</param>
/// <param name="UniversalLink">Optional mobile deep-link prefix.</param>
public sealed record Web3WalletMetadata(
    string Id,
    string Name,
    string Description,
    string Group,
    Web3ChainFamily[] SupportedFamilies,
    bool HasExtension = false,
    bool SupportsQrCode = true,
    string? DownloadUrl = null,
    string? UniversalLink = null)
{
    /// <summary>Returns <see langword="true"/> when this wallet supports <paramref name="family"/>.</summary>
    public bool SupportsFamily(Web3ChainFamily family)
    {
        if (SupportedFamilies is null)
        {
            return false;
        }
        for (var i = 0; i < SupportedFamilies.Length; i++)
        {
            if (SupportedFamilies[i] == family)
            {
                return true;
            }
        }
        return false;
    }
}

/// <summary>Non-fungible token metadata rendered by <see cref="Web3NftCard"/> and <see cref="Web3NftImage"/>.</summary>
/// <param name="Name">NFT display title.</param>
/// <param name="CollectionName">Parent collection name.</param>
/// <param name="TokenId">On-chain token identifier.</param>
/// <param name="Description">Optional artwork description.</param>
/// <param name="ImageUrl">Optional artwork URI.</param>
/// <param name="Price">Optional listing or floor price.</param>
/// <param name="OwnerAddress">Optional current owner address.</param>
/// <param name="Attributes">Optional trait key-value dictionary.</param>
public sealed record Web3NftMetadata(
    string Name,
    string CollectionName,
    string TokenId,
    string? Description = null,
    string? ImageUrl = null,
    Web3Balance? Price = null,
    string? OwnerAddress = null,
    IReadOnlyDictionary<string, string>? Attributes = null);

/// <summary>Computed DEX token swap quote rendered by <see cref="Web3Swap"/>.</summary>
/// <param name="FromToken">Input token being sold.</param>
/// <param name="ToToken">Output token being bought.</param>
/// <param name="FromAmount">Input token quantity.</param>
/// <param name="ToAmount">Estimated output token quantity after price impact.</param>
/// <param name="ExchangeRate">Spot exchange rate (<c>ToToken</c> per 1 <c>FromToken</c>).</param>
/// <param name="PriceImpactPercent">Estimated price impact percentage (0..100).</param>
/// <param name="EstimatedGasUsd">Estimated network fee in USD.</param>
public sealed record Web3SwapQuote(
    Web3Token FromToken,
    Web3Token ToToken,
    decimal FromAmount,
    decimal ToAmount,
    decimal ExchangeRate,
    decimal PriceImpactPercent,
    decimal EstimatedGasUsd);

/// <summary>Multi-chain crypto checkout payment request for <see cref="Web3PayPanel"/>.</summary>
/// <param name="RecipientAddress">Destination wallet address.</param>
/// <param name="Token">Payment asset.</param>
/// <param name="Amount">Payment token amount.</param>
/// <param name="Chain">Target blockchain network.</param>
/// <param name="EstimatedGasNative">Estimated network fee denominated in <see cref="Web3Chain.NativeSymbol"/>.</param>
/// <param name="Memo">Optional payment reference or memo.</param>
public sealed record Web3PaymentRequest(
    string RecipientAddress,
    Web3Token Token,
    decimal Amount,
    Web3Chain Chain,
    decimal EstimatedGasNative,
    string? Memo = null);
