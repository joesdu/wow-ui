using System.Globalization;
using System.Numerics;

namespace WowUI.AntDesign.Web3;

/// <summary>
/// Chain-agnostic Web3 adapter contract decoupling Ant Design Web3 UI components
/// from concrete wallet RPC / SDK implementations across EVM, Solana, Bitcoin, TON, Sui, and TRON.
/// </summary>
public interface IWeb3Adapter
{
    /// <summary>Primary blockchain protocol family served by this adapter.</summary>
    Web3ChainFamily Family { get; }

    /// <summary>Blockchain networks supported by this adapter.</summary>
    IReadOnlyList<Web3Chain> SupportedChains { get; }

    /// <summary>Wallets exposed by this adapter.</summary>
    IReadOnlyList<Web3WalletMetadata> AvailableWallets { get; }

    /// <summary>Initiates a connection to <paramref name="wallet"/> and returns the active <see cref="Web3Account"/>.</summary>
    Task<Web3Account> ConnectAsync(Web3WalletMetadata wallet, CancellationToken cancellationToken = default);

    /// <summary>Disconnects the active wallet session.</summary>
    Task DisconnectAsync(CancellationToken cancellationToken = default);

    /// <summary>Switches the active chain to <paramref name="chainId"/> and returns the resolved <see cref="Web3Chain"/>.</summary>
    Task<Web3Chain> SwitchChainAsync(long chainId, CancellationToken cancellationToken = default);

    /// <summary>Fetches the native balance of <paramref name="address"/> on <paramref name="chainId"/>.</summary>
    Task<Web3Balance> GetBalanceAsync(string address, long chainId, CancellationToken cancellationToken = default);

    /// <summary>Resolves NFT metadata for <paramref name="contractAddress"/> and <paramref name="tokenId"/>, or <see langword="null"/> if not found.</summary>
    Task<Web3NftMetadata?> GetNftMetadataAsync(string contractAddress, string tokenId, CancellationToken cancellationToken = default);

    /// <summary>Creates a pairing URI (e.g. WalletConnect v2 URI) for QR code display.</summary>
    Task<string> GetWalletConnectUriAsync(Web3WalletMetadata wallet, CancellationToken cancellationToken = default);
}

/// <summary>
/// Shared base class for protocol-specific Web3 adapters providing family address validation
/// and block explorer URL construction.
/// </summary>
public abstract class Web3AdapterBase : IWeb3Adapter
{
    /// <inheritdoc />
    public abstract Web3ChainFamily Family { get; }

    /// <inheritdoc />
    public abstract IReadOnlyList<Web3Chain> SupportedChains { get; }

    /// <inheritdoc />
    public abstract IReadOnlyList<Web3WalletMetadata> AvailableWallets { get; }

    /// <summary>Validates whether <paramref name="address"/> conforms to this chain family's address syntax.</summary>
    public abstract bool IsValidAddress(string? address);

    /// <summary>Builds a block explorer address URL for <paramref name="chain"/>.</summary>
    public virtual string BuildAddressExplorerUrl(Web3Chain chain, string address)
        => Web3Formatting.BuildExplorerUrl(chain, address, Web3BrowserLinkType.Address);

    /// <summary>Builds a block explorer transaction URL for <paramref name="chain"/>.</summary>
    public virtual string BuildTransactionExplorerUrl(Web3Chain chain, string transactionHash)
        => Web3Formatting.BuildExplorerUrl(chain, transactionHash, Web3BrowserLinkType.Transaction);

    /// <summary>Builds a block explorer token URL for <paramref name="chain"/>.</summary>
    public virtual string BuildTokenExplorerUrl(Web3Chain chain, string tokenAddress)
        => Web3Formatting.BuildExplorerUrl(chain, tokenAddress, Web3BrowserLinkType.Token);

    /// <inheritdoc />
    public abstract Task<Web3Account> ConnectAsync(Web3WalletMetadata wallet, CancellationToken cancellationToken = default);

    /// <inheritdoc />
    public abstract Task DisconnectAsync(CancellationToken cancellationToken = default);

    /// <inheritdoc />
    public abstract Task<Web3Chain> SwitchChainAsync(long chainId, CancellationToken cancellationToken = default);

    /// <inheritdoc />
    public abstract Task<Web3Balance> GetBalanceAsync(string address, long chainId, CancellationToken cancellationToken = default);

    /// <inheritdoc />
    public abstract Task<Web3NftMetadata?> GetNftMetadataAsync(string contractAddress, string tokenId, CancellationToken cancellationToken = default);

    /// <inheritdoc />
    public abstract Task<string> GetWalletConnectUriAsync(Web3WalletMetadata wallet, CancellationToken cancellationToken = default);

    /// <summary>Validates an EVM <c>0x</c> 40-hex-character address.</summary>
    public static bool ValidateEvmAddress(string? address)
    {
        if (string.IsNullOrEmpty(address) || address.Length != 42)
        {
            return false;
        }
        if (address[0] != '0' || (address[1] != 'x' && address[1] != 'X'))
        {
            return false;
        }
        return IsHexSpan(address.AsSpan(2));
    }

    /// <summary>Validates a Solana Base58 public key address (32..44 characters).</summary>
    public static bool ValidateSolanaAddress(string? address)
    {
        if (string.IsNullOrEmpty(address) || address.Length is < 32 or > 44)
        {
            return false;
        }
        return IsBase58Span(address.AsSpan());
    }

    /// <summary>Validates a Bitcoin Bech32 (<c>bc1</c>/<c>tb1</c>) or Base58Check (<c>1</c>/<c>3</c>/<c>m</c>/<c>n</c>/<c>2</c>) address.</summary>
    public static bool ValidateBitcoinAddress(string? address)
    {
        if (string.IsNullOrEmpty(address))
        {
            return false;
        }
        if (address.StartsWith("bc1", StringComparison.OrdinalIgnoreCase) ||
            address.StartsWith("tb1", StringComparison.OrdinalIgnoreCase))
        {
            if (address.Length is < 14 or > 90)
            {
                return false;
            }
            for (var i = 3; i < address.Length; i++)
            {
                var ch = char.ToLowerInvariant(address[i]);
                if (!IsBech32Char(ch))
                {
                    return false;
                }
            }
            return true;
        }

        if (address.Length is >= 26 and <= 35 &&
            (address[0] == '1' || address[0] == '3' || address[0] == 'm' || address[0] == 'n' || address[0] == '2'))
        {
            return IsBase58Span(address.AsSpan());
        }

        return false;
    }

    /// <summary>Validates a TON user-friendly 48-character Base64url address (<c>EQ</c>/<c>UQ</c>/<c>kQ</c>/<c>0Q</c>) or raw <c>workchain:hex64</c> address.</summary>
    public static bool ValidateTonAddress(string? address)
    {
        if (string.IsNullOrEmpty(address))
        {
            return false;
        }
        if (address.Length == 48 &&
            (address.StartsWith("EQ", StringComparison.Ordinal) ||
             address.StartsWith("UQ", StringComparison.Ordinal) ||
             address.StartsWith("kQ", StringComparison.Ordinal) ||
             address.StartsWith("0Q", StringComparison.Ordinal)))
        {
            return IsBase64UrlSpan(address.AsSpan());
        }

        var colon = address.IndexOf(':');
        if (colon > 0 && address.Length - colon - 1 == 64)
        {
            var workchain = address.AsSpan(0, colon);
            if ((workchain.SequenceEqual("0") || workchain.SequenceEqual("-1")) &&
                IsHexSpan(address.AsSpan(colon + 1)))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Validates a Sui <c>0x</c> hex object/account address (1..64 hex characters).</summary>
    public static bool ValidateSuiAddress(string? address)
    {
        if (string.IsNullOrEmpty(address) || address.Length < 3 || address.Length > 66)
        {
            return false;
        }
        if (address[0] != '0' || (address[1] != 'x' && address[1] != 'X'))
        {
            return false;
        }
        return IsHexSpan(address.AsSpan(2));
    }

    /// <summary>Validates a TRON 34-character Base58Check address starting with <c>'T'</c>.</summary>
    public static bool ValidateTronAddress(string? address)
    {
        if (string.IsNullOrEmpty(address) || address.Length != 34 || address[0] != 'T')
        {
            return false;
        }
        return IsBase58Span(address.AsSpan());
    }

    /// <summary>Validates <paramref name="address"/> for the given <paramref name="family"/>.</summary>
    public static bool ValidateAddressForFamily(Web3ChainFamily family, string? address) => family switch
    {
        Web3ChainFamily.Evm => ValidateEvmAddress(address),
        Web3ChainFamily.Solana => ValidateSolanaAddress(address),
        Web3ChainFamily.Bitcoin => ValidateBitcoinAddress(address),
        Web3ChainFamily.Ton => ValidateTonAddress(address),
        Web3ChainFamily.Sui => ValidateSuiAddress(address),
        Web3ChainFamily.Tron => ValidateTronAddress(address),
        _ => false
    };

    private static bool IsHexSpan(ReadOnlySpan<char> span)
    {
        for (var i = 0; i < span.Length; i++)
        {
            var c = span[i];
            var isHex = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
            if (!isHex)
            {
                return false;
            }
        }
        return span.Length > 0;
    }

    private static bool IsBase58Span(ReadOnlySpan<char> span)
    {
        for (var i = 0; i < span.Length; i++)
        {
            var c = span[i];
            if (c == '0' || c == 'O' || c == 'I' || c == 'l')
            {
                return false;
            }
            var valid = (c >= '1' && c <= '9') || (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z');
            if (!valid)
            {
                return false;
            }
        }
        return span.Length > 0;
    }

    private static bool IsBech32Char(char c)
        => (c >= '0' && c <= '9' && c != '1') ||
           (c >= 'a' && c <= 'z' && c != 'b' && c != 'i' && c != 'o');

    private static bool IsBase64UrlSpan(ReadOnlySpan<char> span)
    {
        for (var i = 0; i < span.Length; i++)
        {
            var c = span[i];
            var valid = (c >= '0' && c <= '9') ||
                        (c >= 'A' && c <= 'Z') ||
                        (c >= 'a' && c <= 'z') ||
                        c == '-' || c == '_' || c == '+' || c == '/';
            if (!valid)
            {
                return false;
            }
        }
        return span.Length > 0;
    }
}

/// <summary>Base class for Ethereum / EVM wallet adapters (Wagmi, Ethers, Nethereum, EIP-1193).</summary>
public abstract class EvmAdapterBase : Web3AdapterBase
{
    /// <inheritdoc />
    public sealed override Web3ChainFamily Family => Web3ChainFamily.Evm;

    /// <inheritdoc />
    public override bool IsValidAddress(string? address) => ValidateEvmAddress(address);
}

/// <summary>Base class for Solana wallet adapters (Phantom, Solflare, Wallet Standard).</summary>
public abstract class SolanaAdapterBase : Web3AdapterBase
{
    /// <inheritdoc />
    public sealed override Web3ChainFamily Family => Web3ChainFamily.Solana;

    /// <inheritdoc />
    public override bool IsValidAddress(string? address) => ValidateSolanaAddress(address);
}

/// <summary>Base class for Bitcoin wallet adapters (UniSat, Xverse, OKX BTC).</summary>
public abstract class BitcoinAdapterBase : Web3AdapterBase
{
    /// <inheritdoc />
    public sealed override Web3ChainFamily Family => Web3ChainFamily.Bitcoin;

    /// <inheritdoc />
    public override bool IsValidAddress(string? address) => ValidateBitcoinAddress(address);
}

/// <summary>Base class for TON Connect wallet adapters (Tonkeeper, MyTonWallet).</summary>
public abstract class TonAdapterBase : Web3AdapterBase
{
    /// <inheritdoc />
    public sealed override Web3ChainFamily Family => Web3ChainFamily.Ton;

    /// <inheritdoc />
    public override bool IsValidAddress(string? address) => ValidateTonAddress(address);
}

/// <summary>Base class for Sui Move wallet adapters (Sui Wallet, Ethos, OKX Sui).</summary>
public abstract class SuiAdapterBase : Web3AdapterBase
{
    /// <inheritdoc />
    public sealed override Web3ChainFamily Family => Web3ChainFamily.Sui;

    /// <inheritdoc />
    public override bool IsValidAddress(string? address) => ValidateSuiAddress(address);
}

/// <summary>Base class for TRON wallet adapters (TronLink, OKX TRON).</summary>
public abstract class TronAdapterBase : Web3AdapterBase
{
    /// <inheritdoc />
    public sealed override Web3ChainFamily Family => Web3ChainFamily.Tron;

    /// <inheritdoc />
    public override bool IsValidAddress(string? address) => ValidateTronAddress(address);
}

/// <summary>
/// Deterministic, offline, zero-sleep <see cref="IWeb3Adapter"/> supporting all six blockchain families
/// for demos, design previews, and reproducible headless unit tests.
/// </summary>
public sealed class Web3MockAdapter : Web3AdapterBase
{
    private readonly Web3ChainFamily _family;
    private readonly IReadOnlyList<Web3Chain> _supportedChains;
    private readonly IReadOnlyList<Web3WalletMetadata> _availableWallets;
    private readonly Dictionary<long, Web3Balance> _customBalances = new();
    private readonly Dictionary<string, Web3NftMetadata> _customNfts = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Creates a deterministic mock adapter scoped to <paramref name="family"/> (or custom chains/wallets).
    /// </summary>
    public Web3MockAdapter(
        Web3ChainFamily family = Web3ChainFamily.Evm,
        IReadOnlyList<Web3Chain>? supportedChains = null,
        IReadOnlyList<Web3WalletMetadata>? availableWallets = null)
    {
        _family = family;
        _supportedChains = supportedChains is { Count: > 0 }
            ? supportedChains
            : Web3Chains.GetByFamily(family);
        _availableWallets = availableWallets is { Count: > 0 }
            ? availableWallets
            : Web3Wallets.GetByFamily(family);
        CurrentChain = _supportedChains[0];
    }

    /// <inheritdoc />
    public override Web3ChainFamily Family => _family;

    /// <inheritdoc />
    public override IReadOnlyList<Web3Chain> SupportedChains => _supportedChains;

    /// <inheritdoc />
    public override IReadOnlyList<Web3WalletMetadata> AvailableWallets => _availableWallets;

    /// <summary>When <see langword="true"/>, <see cref="ConnectAsync"/> fails deterministically with <see cref="ConnectErrorMessage"/>.</summary>
    public bool ShouldFailConnect { get; set; }

    /// <summary>Error message thrown when <see cref="ShouldFailConnect"/> is <see langword="true"/>.</summary>
    public string ConnectErrorMessage { get; set; } = "User rejected wallet connection request.";

    /// <summary>When <see langword="true"/>, <see cref="SwitchChainAsync"/> fails deterministically.</summary>
    public bool ShouldFailSwitchChain { get; set; }

    /// <summary>Optional custom account returned by <see cref="ConnectAsync"/>.</summary>
    public Web3Account? CustomAccount { get; set; }

    /// <summary>Currently connected mock account, or <see langword="null"/> when disconnected.</summary>
    public Web3Account? CurrentAccount { get; private set; }

    /// <summary>Currently active mock chain.</summary>
    public Web3Chain CurrentChain { get; private set; }

    /// <summary>Last wallet connected through this mock adapter.</summary>
    public Web3WalletMetadata? ConnectedWallet { get; private set; }

    /// <summary>Total number of <see cref="ConnectAsync"/> invocations.</summary>
    public int ConnectCallCount { get; private set; }

    /// <summary>Total number of <see cref="DisconnectAsync"/> invocations.</summary>
    public int DisconnectCallCount { get; private set; }

    /// <summary>Total number of <see cref="SwitchChainAsync"/> invocations.</summary>
    public int SwitchChainCallCount { get; private set; }

    /// <summary>Registers a deterministic balance returned by <see cref="GetBalanceAsync"/> for <paramref name="chainId"/>.</summary>
    public Web3MockAdapter WithBalance(long chainId, Web3Balance balance)
    {
        ArgumentNullException.ThrowIfNull(balance);
        _customBalances[chainId] = balance;
        return this;
    }

    /// <summary>Registers deterministic NFT metadata returned by <see cref="GetNftMetadataAsync"/>.</summary>
    public Web3MockAdapter WithNft(string contractAddress, string tokenId, Web3NftMetadata metadata)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(contractAddress);
        ArgumentException.ThrowIfNullOrWhiteSpace(tokenId);
        ArgumentNullException.ThrowIfNull(metadata);
        _customNfts[$"{contractAddress}:{tokenId}"] = metadata;
        return this;
    }

    /// <inheritdoc />
    public override bool IsValidAddress(string? address) => ValidateAddressForFamily(_family, address);

    /// <inheritdoc />
    public override Task<Web3Account> ConnectAsync(Web3WalletMetadata wallet, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(wallet);
        cancellationToken.ThrowIfCancellationRequested();
        ConnectCallCount++;

        if (ShouldFailConnect)
        {
            return Task.FromException<Web3Account>(new InvalidOperationException(ConnectErrorMessage));
        }

        var account = CustomAccount ?? CreateDefaultAccount(_family);
        CurrentAccount = account;
        ConnectedWallet = wallet;
        return Task.FromResult(account);
    }

    /// <inheritdoc />
    public override Task DisconnectAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        DisconnectCallCount++;
        CurrentAccount = null;
        ConnectedWallet = null;
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public override Task<Web3Chain> SwitchChainAsync(long chainId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        SwitchChainCallCount++;

        if (ShouldFailSwitchChain)
        {
            return Task.FromException<Web3Chain>(new InvalidOperationException($"Failed to switch to chain {chainId}."));
        }

        Web3Chain? matched = null;
        for (var i = 0; i < _supportedChains.Count; i++)
        {
            if (_supportedChains[i].Id == chainId)
            {
                matched = _supportedChains[i];
                break;
            }
        }

        matched ??= Web3Chains.FindById(chainId);
        if (matched is null)
        {
            return Task.FromException<Web3Chain>(new InvalidOperationException($"Unsupported chain ID {chainId}."));
        }

        CurrentChain = matched;
        return Task.FromResult(matched);
    }

    /// <inheritdoc />
    public override Task<Web3Balance> GetBalanceAsync(string address, long chainId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(address);
        cancellationToken.ThrowIfCancellationRequested();

        if (_customBalances.TryGetValue(chainId, out var custom))
        {
            return Task.FromResult(custom);
        }

        var chain = Web3Chains.FindById(chainId) ?? CurrentChain;
        return Task.FromResult(CreateDefaultBalance(chain));
    }

    /// <inheritdoc />
    public override Task<Web3NftMetadata?> GetNftMetadataAsync(string contractAddress, string tokenId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(contractAddress);
        ArgumentException.ThrowIfNullOrWhiteSpace(tokenId);
        cancellationToken.ThrowIfCancellationRequested();

        if (_customNfts.TryGetValue($"{contractAddress}:{tokenId}", out var custom))
        {
            return Task.FromResult<Web3NftMetadata?>(custom);
        }

        var defaultMeta = new Web3NftMetadata(
            Name: $"Ant Web3 Collectible #{tokenId}",
            CollectionName: "Ant Design Web3 Genesis",
            TokenId: tokenId,
            Description: $"Mock NFT metadata for contract {Web3Formatting.FormatAddress(contractAddress)}.",
            ImageUrl: $"https://assets.wowui.dev/nft/{tokenId}.png",
            Price: new Web3Balance(BigInteger.Parse("1500000000000000000", CultureInfo.InvariantCulture), 18, "ETH", 3200m),
            OwnerAddress: CurrentAccount?.Address ?? CreateDefaultAccount(_family).Address,
            Attributes: new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["Chain"] = CurrentChain.Name,
                ["Edition"] = "Genesis"
            });
        return Task.FromResult<Web3NftMetadata?>(defaultMeta);
    }

    /// <inheritdoc />
    public override Task<string> GetWalletConnectUriAsync(Web3WalletMetadata wallet, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(wallet);
        cancellationToken.ThrowIfCancellationRequested();
        var topic = $"{wallet.Id}-{_family.ToString().ToLowerInvariant()}-{CurrentChain.Id.ToString(CultureInfo.InvariantCulture)}";
        return Task.FromResult($"wc:{topic}@2?relay-protocol=irn&symKey=0123456789abcdef0123456789abcdef");
    }

    private static Web3Account CreateDefaultAccount(Web3ChainFamily family) => family switch
    {
        Web3ChainFamily.Solana => new Web3Account("7xKXtg2CW87d97TXJSDpbD5jBkheTqA83TZRuJosgAsU", "wowui.sol", "SO"),
        Web3ChainFamily.Bitcoin => new Web3Account("bc1qxy2kgdygjrsqtzq2n0yrf2493p83kkfjhx0wlh", null, "BT"),
        Web3ChainFamily.Ton => new Web3Account("UQCD39VS5jcptHL8vMjEXrzGaRcCVYto7HUn4bpAOg8xqEBI", "wowui.ton", "TN"),
        Web3ChainFamily.Sui => new Web3Account("0x0000000000000000000000000000000000000000000000000000000000000002", "wowui.sui", "SU"),
        Web3ChainFamily.Tron => new Web3Account("TNPeeaaFB7K9cmo4uQpcU32zGK8G1NYqeL", null, "TR"),
        _ => new Web3Account("0x71C7656EC7ab88b098defB751B7401B5f6d8976F", "vitalik.eth", "VT")
    };

    private static Web3Balance CreateDefaultBalance(Web3Chain chain) => chain.Family switch
    {
        Web3ChainFamily.Solana => new Web3Balance(new BigInteger(42_125_000_000L), chain.NativeDecimals, chain.NativeSymbol, 180m),
        Web3ChainFamily.Bitcoin => new Web3Balance(new BigInteger(45_250_000L), chain.NativeDecimals, chain.NativeSymbol, 90000m),
        Web3ChainFamily.Ton => new Web3Balance(new BigInteger(125_500_000_000L), chain.NativeDecimals, chain.NativeSymbol, 5.50m),
        Web3ChainFamily.Sui => new Web3Balance(new BigInteger(850_000_000_000L), chain.NativeDecimals, chain.NativeSymbol, 3.20m),
        Web3ChainFamily.Tron => new Web3Balance(new BigInteger(1_200_000_000L), chain.NativeDecimals, chain.NativeSymbol, 0.25m),
        _ => chain.Id == 137
            ? new Web3Balance(BigInteger.Parse("1250000000000000000000", CultureInfo.InvariantCulture), 18, "MATIC", 0.65m)
            : new Web3Balance(BigInteger.Parse("2500000000000000000", CultureInfo.InvariantCulture), chain.NativeDecimals, chain.NativeSymbol, 3200m)
    };
}
