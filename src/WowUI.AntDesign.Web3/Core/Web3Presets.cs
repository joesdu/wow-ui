namespace WowUI.AntDesign.Web3;

/// <summary>Built-in multi-chain network presets aligned with Ant Design Web3.</summary>
public static class Web3Chains
{
    /// <summary>Ethereum Mainnet (Chain ID 1).</summary>
    public static Web3Chain Ethereum { get; } = new(
        Id: 1,
        Name: "Ethereum",
        NativeSymbol: "ETH",
        NativeDecimals: 18,
        Family: Web3ChainFamily.Evm,
        ExplorerBaseUrl: "https://etherscan.io",
        IconColorHex: "#627EEA",
        IsTestnet: false);

    /// <summary>Ethereum Sepolia Testnet (Chain ID 11155111).</summary>
    public static Web3Chain Sepolia { get; } = new(
        Id: 11155111,
        Name: "Sepolia",
        NativeSymbol: "ETH",
        NativeDecimals: 18,
        Family: Web3ChainFamily.Evm,
        ExplorerBaseUrl: "https://sepolia.etherscan.io",
        IconColorHex: "#627EEA",
        IsTestnet: true);

    /// <summary>Polygon PoS Mainnet (Chain ID 137).</summary>
    public static Web3Chain Polygon { get; } = new(
        Id: 137,
        Name: "Polygon",
        NativeSymbol: "MATIC",
        NativeDecimals: 18,
        Family: Web3ChainFamily.Evm,
        ExplorerBaseUrl: "https://polygonscan.com",
        IconColorHex: "#8247E5",
        IsTestnet: false);

    /// <summary>Arbitrum One Mainnet (Chain ID 42161).</summary>
    public static Web3Chain Arbitrum { get; } = new(
        Id: 42161,
        Name: "Arbitrum One",
        NativeSymbol: "ETH",
        NativeDecimals: 18,
        Family: Web3ChainFamily.Evm,
        ExplorerBaseUrl: "https://arbiscan.io",
        IconColorHex: "#28A0F0",
        IsTestnet: false);

    /// <summary>Optimism Mainnet (Chain ID 10).</summary>
    public static Web3Chain Optimism { get; } = new(
        Id: 10,
        Name: "Optimism",
        NativeSymbol: "ETH",
        NativeDecimals: 18,
        Family: Web3ChainFamily.Evm,
        ExplorerBaseUrl: "https://optimistic.etherscan.io",
        IconColorHex: "#FF0420",
        IsTestnet: false);

    /// <summary>Base Mainnet (Chain ID 8453).</summary>
    public static Web3Chain Base { get; } = new(
        Id: 8453,
        Name: "Base",
        NativeSymbol: "ETH",
        NativeDecimals: 18,
        Family: Web3ChainFamily.Evm,
        ExplorerBaseUrl: "https://basescan.org",
        IconColorHex: "#0052FF",
        IsTestnet: false);

    /// <summary>BNB Smart Chain Mainnet (Chain ID 56).</summary>
    public static Web3Chain BnbSmartChain { get; } = new(
        Id: 56,
        Name: "BNB Smart Chain",
        NativeSymbol: "BNB",
        NativeDecimals: 18,
        Family: Web3ChainFamily.Evm,
        ExplorerBaseUrl: "https://bscscan.com",
        IconColorHex: "#F0B90B",
        IsTestnet: false);

    /// <summary>Solana Mainnet Beta (SLIP-44 ID 501).</summary>
    public static Web3Chain Solana { get; } = new(
        Id: 501,
        Name: "Solana",
        NativeSymbol: "SOL",
        NativeDecimals: 9,
        Family: Web3ChainFamily.Solana,
        ExplorerBaseUrl: "https://solscan.io",
        IconColorHex: "#9945FF",
        IsTestnet: false);

    /// <summary>Bitcoin Mainnet (SLIP-44 ID 0).</summary>
    public static Web3Chain Bitcoin { get; } = new(
        Id: 0,
        Name: "Bitcoin",
        NativeSymbol: "BTC",
        NativeDecimals: 8,
        Family: Web3ChainFamily.Bitcoin,
        ExplorerBaseUrl: "https://mempool.space",
        IconColorHex: "#F7931A",
        IsTestnet: false);

    /// <summary>The Open Network Mainnet (SLIP-44 ID 607).</summary>
    public static Web3Chain Ton { get; } = new(
        Id: 607,
        Name: "TON",
        NativeSymbol: "TON",
        NativeDecimals: 9,
        Family: Web3ChainFamily.Ton,
        ExplorerBaseUrl: "https://tonviewer.com",
        IconColorHex: "#0098EA",
        IsTestnet: false);

    /// <summary>Sui Mainnet (SLIP-44 ID 784).</summary>
    public static Web3Chain Sui { get; } = new(
        Id: 784,
        Name: "Sui",
        NativeSymbol: "SUI",
        NativeDecimals: 9,
        Family: Web3ChainFamily.Sui,
        ExplorerBaseUrl: "https://suiscan.xyz/mainnet",
        IconColorHex: "#4DA2FF",
        IsTestnet: false);

    /// <summary>TRON Mainnet (SLIP-44 ID 195).</summary>
    public static Web3Chain Tron { get; } = new(
        Id: 195,
        Name: "TRON",
        NativeSymbol: "TRX",
        NativeDecimals: 6,
        Family: Web3ChainFamily.Tron,
        ExplorerBaseUrl: "https://tronscan.org/#",
        IconColorHex: "#FF0013",
        IsTestnet: false);

    /// <summary>All 12 built-in multi-chain network presets.</summary>
    public static IReadOnlyList<Web3Chain> All { get; } =
    [
        Ethereum,
        Sepolia,
        Polygon,
        Arbitrum,
        Optimism,
        Base,
        BnbSmartChain,
        Solana,
        Bitcoin,
        Ton,
        Sui,
        Tron
    ];

    /// <summary>Finds a built-in chain preset by its <see cref="Web3Chain.Id"/>, or returns <see langword="null"/>.</summary>
    public static Web3Chain? FindById(long chainId)
    {
        for (var i = 0; i < All.Count; i++)
        {
            if (All[i].Id == chainId)
            {
                return All[i];
            }
        }
        return null;
    }

    /// <summary>Returns all built-in chain presets matching <paramref name="family"/>.</summary>
    public static IReadOnlyList<Web3Chain> GetByFamily(Web3ChainFamily family)
    {
        var result = new List<Web3Chain>(4);
        for (var i = 0; i < All.Count; i++)
        {
            if (All[i].Family == family)
            {
                result.Add(All[i]);
            }
        }
        return result;
    }
}

/// <summary>Built-in wallet provider metadata presets aligned with Ant Design Web3.</summary>
public static class Web3Wallets
{
    /// <summary>MetaMask EVM wallet.</summary>
    public static Web3WalletMetadata MetaMask { get; } = new(
        Id: "metamask",
        Name: "MetaMask",
        Description: "Connect with the MetaMask browser extension or mobile app.",
        Group: "Popular",
        SupportedFamilies: [Web3ChainFamily.Evm],
        HasExtension: true,
        SupportsQrCode: true,
        DownloadUrl: "https://metamask.io/download/",
        UniversalLink: "https://metamask.app.link");

    /// <summary>WalletConnect universal multi-chain QR protocol.</summary>
    public static Web3WalletMetadata WalletConnect { get; } = new(
        Id: "walletconnect",
        Name: "WalletConnect",
        Description: "Scan a QR code with any WalletConnect v2 compatible mobile wallet.",
        Group: "Popular",
        SupportedFamilies: [Web3ChainFamily.Evm, Web3ChainFamily.Solana, Web3ChainFamily.Ton, Web3ChainFamily.Sui, Web3ChainFamily.Tron],
        HasExtension: false,
        SupportsQrCode: true,
        DownloadUrl: "https://walletconnect.com",
        UniversalLink: "wc:");

    /// <summary>Coinbase Wallet extension and mobile app.</summary>
    public static Web3WalletMetadata CoinbaseWallet { get; } = new(
        Id: "coinbase-wallet",
        Name: "Coinbase Wallet",
        Description: "Self-custody wallet from Coinbase supporting EVM and Solana.",
        Group: "Popular",
        SupportedFamilies: [Web3ChainFamily.Evm, Web3ChainFamily.Solana],
        HasExtension: true,
        SupportsQrCode: true,
        DownloadUrl: "https://www.coinbase.com/wallet",
        UniversalLink: "https://go.cb-w.com");

    /// <summary>Phantom multi-chain wallet.</summary>
    public static Web3WalletMetadata Phantom { get; } = new(
        Id: "phantom",
        Name: "Phantom",
        Description: "Friendly multi-chain wallet built for Solana, Ethereum, Bitcoin, and Sui.",
        Group: "Popular",
        SupportedFamilies: [Web3ChainFamily.Solana, Web3ChainFamily.Evm, Web3ChainFamily.Bitcoin, Web3ChainFamily.Sui],
        HasExtension: true,
        SupportsQrCode: true,
        DownloadUrl: "https://phantom.app/download",
        UniversalLink: "https://phantom.app/ul");

    /// <summary>OKX Web3 Wallet supporting all six chain families.</summary>
    public static Web3WalletMetadata OkxWallet { get; } = new(
        Id: "okx-wallet",
        Name: "OKX Wallet",
        Description: "Multi-chain Web3 portal spanning EVM, Solana, Bitcoin, TON, Sui, and TRON.",
        Group: "More",
        SupportedFamilies: [Web3ChainFamily.Evm, Web3ChainFamily.Solana, Web3ChainFamily.Bitcoin, Web3ChainFamily.Ton, Web3ChainFamily.Sui, Web3ChainFamily.Tron],
        HasExtension: true,
        SupportsQrCode: true,
        DownloadUrl: "https://www.okx.com/web3",
        UniversalLink: "https://www.okx.com/download");

    /// <summary>UniSat Bitcoin and Ordinals wallet.</summary>
    public static Web3WalletMetadata Unisat { get; } = new(
        Id: "unisat",
        Name: "UniSat Wallet",
        Description: "Open-source Bitcoin wallet for native BTC, Ordinals, and Runes.",
        Group: "Bitcoin",
        SupportedFamilies: [Web3ChainFamily.Bitcoin],
        HasExtension: true,
        SupportsQrCode: false,
        DownloadUrl: "https://unisat.io/download",
        UniversalLink: null);

    /// <summary>Tonkeeper TON Connect wallet.</summary>
    public static Web3WalletMetadata Tonkeeper { get; } = new(
        Id: "tonkeeper",
        Name: "Tonkeeper",
        Description: "Non-custodial wallet for The Open Network (TON).",
        Group: "Multi-Chain",
        SupportedFamilies: [Web3ChainFamily.Ton],
        HasExtension: true,
        SupportsQrCode: true,
        DownloadUrl: "https://tonkeeper.com",
        UniversalLink: "https://app.tonkeeper.com");

    /// <summary>Sui Wallet for Sui Move applications.</summary>
    public static Web3WalletMetadata SuiWallet { get; } = new(
        Id: "sui-wallet",
        Name: "Sui Wallet",
        Description: "Official browser extension wallet for the Sui network.",
        Group: "Multi-Chain",
        SupportedFamilies: [Web3ChainFamily.Sui],
        HasExtension: true,
        SupportsQrCode: false,
        DownloadUrl: "https://suiwallet.com",
        UniversalLink: null);

    /// <summary>TronLink wallet for the TRON ecosystem.</summary>
    public static Web3WalletMetadata TronLink { get; } = new(
        Id: "tronlink",
        Name: "TronLink",
        Description: "Official TRON ecosystem wallet supporting TRX and TRC-20 tokens.",
        Group: "Multi-Chain",
        SupportedFamilies: [Web3ChainFamily.Tron],
        HasExtension: true,
        SupportsQrCode: true,
        DownloadUrl: "https://www.tronlink.org",
        UniversalLink: "tronlinkoutside://");

    /// <summary>All 9 built-in wallet presets.</summary>
    public static IReadOnlyList<Web3WalletMetadata> All { get; } =
    [
        MetaMask,
        WalletConnect,
        CoinbaseWallet,
        Phantom,
        OkxWallet,
        Unisat,
        Tonkeeper,
        SuiWallet,
        TronLink
    ];

    /// <summary>Finds a built-in wallet preset by its <see cref="Web3WalletMetadata.Id"/>, or returns <see langword="null"/>.</summary>
    public static Web3WalletMetadata? FindById(string walletId)
    {
        if (string.IsNullOrWhiteSpace(walletId))
        {
            return null;
        }
        for (var i = 0; i < All.Count; i++)
        {
            if (string.Equals(All[i].Id, walletId, StringComparison.OrdinalIgnoreCase))
            {
                return All[i];
            }
        }
        return null;
    }

    /// <summary>Returns all built-in wallets supporting <paramref name="family"/>.</summary>
    public static IReadOnlyList<Web3WalletMetadata> GetByFamily(Web3ChainFamily family)
    {
        var result = new List<Web3WalletMetadata>(4);
        for (var i = 0; i < All.Count; i++)
        {
            if (All[i].SupportsFamily(family))
            {
                result.Add(All[i]);
            }
        }
        return result;
    }
}

/// <summary>Built-in fungible crypto token presets aligned with Ant Design Web3.</summary>
public static class Web3Tokens
{
    /// <summary>Native Ether (ETH) on Ethereum Mainnet.</summary>
    public static Web3Token ETH { get; } = new(
        Symbol: "ETH",
        Name: "Ethereum",
        Decimals: 18,
        ChainId: 1,
        ContractAddress: null,
        PriceUsd: 3200m,
        IconColorHex: "#627EEA");

    /// <summary>USD Coin (USDC) ERC-20 on Ethereum Mainnet.</summary>
    public static Web3Token USDC { get; } = new(
        Symbol: "USDC",
        Name: "USD Coin",
        Decimals: 6,
        ChainId: 1,
        ContractAddress: "0xA0b86991c6218b36c1d19D4a2e9Eb0cE3606eB48",
        PriceUsd: 1.00m,
        IconColorHex: "#2775CA");

    /// <summary>Tether USD (USDT) ERC-20 on Ethereum Mainnet.</summary>
    public static Web3Token USDT { get; } = new(
        Symbol: "USDT",
        Name: "Tether USD",
        Decimals: 6,
        ChainId: 1,
        ContractAddress: "0xdAC17F958D2ee523a2206206994597C13D831ec7",
        PriceUsd: 1.00m,
        IconColorHex: "#26A17B");

    /// <summary>Wrapped Bitcoin (WBTC) ERC-20 on Ethereum Mainnet.</summary>
    public static Web3Token WBTC { get; } = new(
        Symbol: "WBTC",
        Name: "Wrapped Bitcoin",
        Decimals: 8,
        ChainId: 1,
        ContractAddress: "0x2260FAC5E5542a773Aa44fBCfeDf7C193bc2C599",
        PriceUsd: 90000m,
        IconColorHex: "#F09242");

    /// <summary>Native Solana (SOL).</summary>
    public static Web3Token SOL { get; } = new(
        Symbol: "SOL",
        Name: "Solana",
        Decimals: 9,
        ChainId: 501,
        ContractAddress: null,
        PriceUsd: 180m,
        IconColorHex: "#9945FF");

    /// <summary>Native Bitcoin (BTC).</summary>
    public static Web3Token BTC { get; } = new(
        Symbol: "BTC",
        Name: "Bitcoin",
        Decimals: 8,
        ChainId: 0,
        ContractAddress: null,
        PriceUsd: 90000m,
        IconColorHex: "#F7931A");

    /// <summary>Native Toncoin (TON).</summary>
    public static Web3Token TON { get; } = new(
        Symbol: "TON",
        Name: "Toncoin",
        Decimals: 9,
        ChainId: 607,
        ContractAddress: null,
        PriceUsd: 5.50m,
        IconColorHex: "#0098EA");

    /// <summary>Native Sui (SUI).</summary>
    public static Web3Token SUI { get; } = new(
        Symbol: "SUI",
        Name: "Sui",
        Decimals: 9,
        ChainId: 784,
        ContractAddress: null,
        PriceUsd: 3.20m,
        IconColorHex: "#4DA2FF");

    /// <summary>Native TRON (TRX).</summary>
    public static Web3Token TRX { get; } = new(
        Symbol: "TRX",
        Name: "TRON",
        Decimals: 6,
        ChainId: 195,
        ContractAddress: null,
        PriceUsd: 0.25m,
        IconColorHex: "#FF0013");

    /// <summary>Native Polygon (MATIC).</summary>
    public static Web3Token MATIC { get; } = new(
        Symbol: "MATIC",
        Name: "Polygon",
        Decimals: 18,
        ChainId: 137,
        ContractAddress: null,
        PriceUsd: 0.65m,
        IconColorHex: "#8247E5");

    /// <summary>All 10 built-in fungible token presets.</summary>
    public static IReadOnlyList<Web3Token> All { get; } =
    [
        ETH,
        USDC,
        USDT,
        WBTC,
        SOL,
        BTC,
        TON,
        SUI,
        TRX,
        MATIC
    ];

    /// <summary>Finds a built-in token preset by ticker symbol, or returns <see langword="null"/>.</summary>
    public static Web3Token? FindBySymbol(string symbol)
    {
        if (string.IsNullOrWhiteSpace(symbol))
        {
            return null;
        }
        for (var i = 0; i < All.Count; i++)
        {
            if (string.Equals(All[i].Symbol, symbol, StringComparison.OrdinalIgnoreCase))
            {
                return All[i];
            }
        }
        return null;
    }
}
