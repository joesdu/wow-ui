using System.Globalization;
using System.Numerics;
using WowUI.AntDesign;
using WowUI.AntDesign.Web3;
using WowUI.Core;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// Deterministic headless verification suite for <c>WowUI.AntDesign.Web3</c> covering
/// multi-chain formatting and adapters, <see cref="Web3ThemeToken"/> Light/Dark derivation,
/// <see cref="Web3ConfigProvider"/> subtree isolation, and all 12 official Ant Design Web3 components.
/// </summary>
public sealed class AntdWeb3Tests
{
    [Fact]
    public async Task Web3FormattingAndAdapters_FormatsBigIntegerBalancesTruncatesAddressesAndBuildsMultiChainExplorerUrls()
    {
        // Exact 18-decimal Wei BigInteger formatting with zero floating-point rounding drift
        var oneEthPlusOneWei = BigInteger.Parse("1000000000000000001", CultureInfo.InvariantCulture);
        Assert.Equal("1.000000000000000001", Web3Formatting.FormatTokenAmount(oneEthPlusOneWei, 18, fixedDecimals: 18));
        Assert.Equal("1", Web3Formatting.FormatTokenAmount(oneEthPlusOneWei, 18, fixedDecimals: 4, trimTrailingZeros: true));
        Assert.Equal("1.0000", Web3Formatting.FormatTokenAmount(oneEthPlusOneWei, 18, fixedDecimals: 4, trimTrailingZeros: false));

        var largeWei = BigInteger.Parse("123456789012345678901234", CultureInfo.InvariantCulture);
        Assert.Equal("123456.789012345678901234", Web3Formatting.FormatTokenAmount(largeWei, 18, fixedDecimals: 18));

        var twoPointFiveEth = BigInteger.Parse("2500000000000000000", CultureInfo.InvariantCulture);
        Assert.Equal("2.5", Web3Formatting.FormatTokenAmount(twoPointFiveEth, 18, fixedDecimals: 4));
        Assert.Equal("$8,000.00", Web3Formatting.FormatFiatValue(twoPointFiveEth, 18, 3200m));
        Assert.Equal("-0.5", Web3Formatting.FormatTokenAmount(BigInteger.Parse("-500000000000000000", CultureInfo.InvariantCulture), 18, fixedDecimals: 4));

        var roundTrip = Web3Balance.FromDecimal(42.125m, 9, "SOL", 180m);
        Assert.Equal(new BigInteger(42_125_000_000L), roundTrip.RawValue);
        Assert.Equal("42.125 SOL", roundTrip.FormatWithSymbol());
        Assert.Equal("$7,582.50", roundTrip.FormatFiat());

        // Address truncation across EVM, Solana Base58, Bitcoin Bech32, and short strings
        const string evmAddr = "0x71C7656EC7ab88b098defB751B7401B5f6d8976F";
        const string solAddr = "7xKXtg2CW87d97TXJSDpbD5jBkheTqA83TZRuJosgAsU";
        const string btcAddr = "bc1qxy2kgdygjrsqtzq2n0yrf2493p83kkfjhx0wlh";
        const string tonAddr = "UQCD39VS5jcptHL8vMjEXrzGaRcCVYto7HUn4bpAOg8xqEBI";
        const string suiAddr = "0x0000000000000000000000000000000000000000000000000000000000000002";
        const string tronAddr = "TNPeeaaFB7K9cmo4uQpcU32zGK8G1NYqeL";

        Assert.Equal("0x71C7...976F", Web3Formatting.FormatAddress(evmAddr));
        Assert.Equal("7xKXtg...gAsU", Web3Formatting.FormatAddress(solAddr));
        Assert.Equal("bc1qxy...0wlh", Web3Formatting.FormatAddress(btcAddr));
        Assert.Equal("0x1234", Web3Formatting.FormatAddress("0x1234"));

        // Built-in presets
        Assert.Equal(12, Web3Chains.All.Count);
        Assert.Equal(Web3Chains.Polygon, Web3Chains.FindById(137));
        Assert.Equal(Web3Chains.Solana, Web3Chains.FindById(501));
        Assert.Equal(9, Web3Wallets.All.Count);
        Assert.Equal(10, Web3Tokens.All.Count);

        // Multi-chain explorer URLs across all 6 families
        Assert.Equal($"https://etherscan.io/address/{evmAddr}", Web3Formatting.BuildExplorerUrl(Web3Chains.Ethereum, evmAddr, Web3BrowserLinkType.Address));
        Assert.Equal("https://polygonscan.com/tx/0xabc", Web3Formatting.BuildExplorerUrl(Web3Chains.Polygon, "0xabc", Web3BrowserLinkType.Transaction));
        Assert.Equal($"https://solscan.io/account/{solAddr}", Web3Formatting.BuildExplorerUrl(Web3Chains.Solana, solAddr, Web3BrowserLinkType.Address));
        Assert.Equal("https://solscan.io/tx/5sig", Web3Formatting.BuildExplorerUrl(Web3Chains.Solana, "5sig", Web3BrowserLinkType.Transaction));
        Assert.Equal($"https://mempool.space/address/{btcAddr}", Web3Formatting.BuildExplorerUrl(Web3Chains.Bitcoin, btcAddr, Web3BrowserLinkType.Address));
        Assert.Equal($"https://tonviewer.com/{tonAddr}", Web3Formatting.BuildExplorerUrl(Web3Chains.Ton, tonAddr, Web3BrowserLinkType.Address));
        Assert.Equal("https://tonviewer.com/transaction/txton", Web3Formatting.BuildExplorerUrl(Web3Chains.Ton, "txton", Web3BrowserLinkType.Transaction));
        Assert.Equal($"https://suiscan.xyz/mainnet/account/{suiAddr}", Web3Formatting.BuildExplorerUrl(Web3Chains.Sui, suiAddr, Web3BrowserLinkType.Address));
        Assert.Equal($"https://suiscan.xyz/mainnet/coin/{suiAddr}", Web3Formatting.BuildExplorerUrl(Web3Chains.Sui, suiAddr, Web3BrowserLinkType.Token));
        Assert.Equal($"https://tronscan.org/#/address/{tronAddr}", Web3Formatting.BuildExplorerUrl(Web3Chains.Tron, tronAddr, Web3BrowserLinkType.Address));
        Assert.Equal("https://tronscan.org/#/transaction/txtron", Web3Formatting.BuildExplorerUrl(Web3Chains.Tron, "txtron", Web3BrowserLinkType.Transaction));

        // Family-specific adapter address validation & deterministic mock adapters
        Assert.True(Web3AdapterBase.ValidateEvmAddress(evmAddr));
        Assert.False(Web3AdapterBase.ValidateEvmAddress(solAddr));
        Assert.True(Web3AdapterBase.ValidateSolanaAddress(solAddr));
        Assert.True(Web3AdapterBase.ValidateBitcoinAddress(btcAddr));
        Assert.True(Web3AdapterBase.ValidateTonAddress(tonAddr));
        Assert.True(Web3AdapterBase.ValidateSuiAddress(suiAddr));
        Assert.True(Web3AdapterBase.ValidateTronAddress(tronAddr));
        Assert.False(Web3AdapterBase.ValidateTronAddress(evmAddr));

        var evmStub = new StubEvmAdapter();
        Assert.Equal(Web3ChainFamily.Evm, evmStub.Family);
        Assert.True(evmStub.IsValidAddress(evmAddr));
        Assert.Equal($"https://etherscan.io/address/{evmAddr}", evmStub.BuildAddressExplorerUrl(Web3Chains.Ethereum, evmAddr));
        Assert.Equal("https://etherscan.io/tx/0xdead", evmStub.BuildTransactionExplorerUrl(Web3Chains.Ethereum, "0xdead"));

        foreach (var family in Enum.GetValues<Web3ChainFamily>())
        {
            var mock = new Web3MockAdapter(family);
            var account = await mock.ConnectAsync(mock.AvailableWallets[0]);
            Assert.True(mock.IsValidAddress(account.Address));
            var bal = await mock.GetBalanceAsync(account.Address, mock.CurrentChain.Id);
            Assert.True(bal.RawValue > BigInteger.Zero);
            var uri = await mock.GetWalletConnectUriAsync(mock.AvailableWallets[0]);
            Assert.StartsWith("wc:", uri, StringComparison.Ordinal);
        }

        // Web3ThemeToken Light vs Dark + [DesignToken]-generated patch override
        var lightTheme = ThemeEngine.Resolve();
        var darkTheme = ThemeEngine.Resolve(new ThemeConfig { Algorithms = [ThemeAlgorithm.Dark] });
        var lightToken = ThemeEngine.ResolveComponentToken<Web3ThemeToken>(in lightTheme);
        var darkToken = ThemeEngine.ResolveComponentToken<Web3ThemeToken>(in darkTheme);
        Assert.NotEqual(lightToken.ConnectButtonBg, darkToken.ConnectButtonBg);
        Assert.NotEqual(lightToken.ModalSidebarBg, darkToken.ModalSidebarBg);

        var customBg = ColorRgba.FromHex("#1A2B3C");
        var patch = new Web3ThemeTokenPatch { ConnectButtonBg = customBg };
        Assert.True(patch.HasAnyOverride);
        Assert.Equal(customBg, Web3ThemeToken.FromAlias(lightTheme.Alias, in patch).ConnectButtonBg);
    }

    private static void InScope(ReactiveScheduler scheduler, Action action)
    {
        using var _ = scheduler.EnterScope();
        action();
    }

    [Fact]
    public async Task Web3ConfigProviderAndConnector_ConnectsSwitchesChainsDisconnectsAndIsolatesSiblingContexts()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var root = arena.CreateNode(ElementTag.Root, "root");
        var cache = new StyleSheetCache();
        var theme = ThemeEngine.Resolve();
        var initialActive = arena.ActiveCount;

        var evmAdapter = new Web3MockAdapter(Web3ChainFamily.Evm);
        var solAdapter = new Web3MockAdapter(Web3ChainFamily.Solana);

        Web3Connector? evmConnector = null;
        Web3Connector? solConnector = null;

        var evmProvider = new Web3ConfigProvider
        {
            Adapter = evmAdapter,
            InitialChain = Web3Chains.Ethereum,
            Locale = Web3Locale.EnUS,
            DefaultSlot = (ref ComponentMountContext c, NodeId p, NodeId b, ref DisposableBag d) =>
            {
                evmConnector = new Web3Connector { ShowBalance = true, ShowChainSelector = true };
                c.MountChild(evmConnector, p, ref d, b);
            }
        };

        var solProvider = new Web3ConfigProvider
        {
            Adapter = solAdapter,
            InitialChain = Web3Chains.Solana,
            Locale = Web3Locale.ZhCN,
            DefaultSlot = (ref ComponentMountContext c, NodeId p, NodeId b, ref DisposableBag d) =>
            {
                solConnector = new Web3Connector { ShowBalance = true, ShowChainSelector = true };
                c.MountChild(solConnector, p, ref d, b);
            }
        };

        InScope(scheduler, () =>
        {
            evmProvider.Mount(arena, root);
            solProvider.Mount(arena, root);
            _ = Web3ThemeRegistry.ApplyWeb3Theme(arena, root, in theme, cache);
        });

        Assert.NotNull(evmConnector);
        Assert.NotNull(solConnector);
        Assert.NotNull(evmConnector!.ConnectButton);
        Assert.NotNull(solConnector!.ConnectButton);

        // Sibling providers remain strictly isolated via ConditionalWeakTable subtree scoping
        var resolvedEvmCtx = Web3Context.TryGetForNode(arena, evmConnector.RootNode);
        var resolvedSolCtx = Web3Context.TryGetForNode(arena, solConnector.RootNode);
        Assert.Same(evmProvider.ActiveContext, resolvedEvmCtx);
        Assert.Same(solProvider.ActiveContext, resolvedSolCtx);
        Assert.NotSame(resolvedEvmCtx, resolvedSolCtx);
        Assert.Equal("zh-CN", resolvedSolCtx!.Locale.Code);
        Assert.False(evmConnector.ConnectButton!.IsConnected);
        Assert.False(solConnector.ConnectButton!.IsConnected);

        // Connect EVM connector -> button updates, Solana sibling remains unaffected
        Web3Account? connectedEvent = null;
        Web3Chain? switchedEvent = null;
        var disconnectedFired = false;
        evmConnector.OnConnected = a => connectedEvent = a;
        evmConnector.OnChainSwitched = c => switchedEvent = c;
        evmConnector.OnDisconnected = () => disconnectedFired = true;

        var evmAccount = await evmConnector.ConnectWithWalletAsync(Web3Wallets.MetaMask);
        scheduler.FlushFrame();

        Assert.NotNull(evmAccount);
        Assert.Equal(evmAccount, connectedEvent);
        Assert.True(evmConnector.ConnectButton.IsConnected);
        Assert.Equal("vitalik.eth", evmConnector.ConnectButton.AccountLabel);
        Assert.Equal("2.5 ETH", evmConnector.ConnectButton.FormattedBalance);
        Assert.Equal("2.5 ETH", arena.GetText(evmConnector.ConnectButton.BalanceNode));
        Assert.False(solConnector.ConnectButton.IsConnected);

        // Switch EVM chain to Polygon (137) -> balance refreshes to MATIC
        var nextChain = await evmConnector.SwitchChainAsync(Web3Chains.Polygon.Id);
        scheduler.FlushFrame();

        Assert.Equal(Web3Chains.Polygon, nextChain);
        Assert.Equal(Web3Chains.Polygon, switchedEvent);
        Assert.Equal(Web3Chains.Polygon, evmConnector.ConnectButton.EffectiveChain);
        Assert.Equal("1250 MATIC", evmConnector.ConnectButton.FormattedBalance);
        Assert.Equal(Web3Chains.Solana, solConnector.ConnectButton.EffectiveChain);

        // Connect Solana sibling independently
        var solAccount = await solConnector.ConnectWithWalletAsync(Web3Wallets.Phantom);
        scheduler.FlushFrame();
        Assert.NotNull(solAccount);
        Assert.True(solConnector.ConnectButton.IsConnected);
        Assert.Equal("42.125 SOL", solConnector.ConnectButton.FormattedBalance);

        // Disconnect EVM sibling -> Solana remains connected
        await evmConnector.DisconnectAsync();
        scheduler.FlushFrame();
        Assert.True(disconnectedFired);
        Assert.False(evmConnector.ConnectButton.IsConnected);
        Assert.True(solConnector.ConnectButton.IsConnected);

        evmProvider.Unmount(arena);
        solProvider.Unmount(arena);
        Assert.Equal(initialActive, arena.ActiveCount);
    }

    [Fact]
    public async Task Web3ConnectModal_GroupsWalletsGeneratesQrCodeHandlesSelectionAndErrors()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var root = arena.CreateNode(ElementTag.Root, "root");
        var cache = new StyleSheetCache();
        var theme = ThemeEngine.Resolve();
        var initialActive = arena.ActiveCount;

        var adapter = new Web3MockAdapter(Web3ChainFamily.Evm);
        var selectedWallets = new List<string>();
        var closeCount = 0;

        var modal = new Web3ConnectModal
        {
            Adapter = adapter,
            WalletList = [Web3Wallets.MetaMask, Web3Wallets.WalletConnect, Web3Wallets.OkxWallet, Web3Wallets.Unisat],
            GroupOrder = ["More", "Popular", "Bitcoin"],
            Mode = Web3ConnectModalMode.Normal,
            OnSelectWallet = w => selectedWallets.Add(w.Id),
            OnClose = () => closeCount++
        };

        InScope(scheduler, () =>
        {
            modal.Mount(arena, root);
            modal.ApplyTheme(arena, in theme, cache);
        });

        // Group ordering respects GroupOrder
        var groups = modal.GetGroupedWallets();
        Assert.Equal(3, groups.Count);
        Assert.Equal("More", groups[0].Group);
        Assert.Equal("Popular", groups[1].Group);
        Assert.Equal("Bitcoin", groups[2].Group);

        // Opening modal in Normal mode mounts split pane & embedded AntQRCode
        modal.Open = true;
        scheduler.FlushFrame();

        var qrUri = await modal.SelectWalletAsync(Web3Wallets.WalletConnect);
        scheduler.FlushFrame();

        Assert.NotNull(qrUri);
        Assert.StartsWith("wc:walletconnect", qrUri, StringComparison.Ordinal);
        Assert.Contains("walletconnect", selectedWallets);
        Assert.NotNull(modal.ActiveQrCode);
        Assert.NotNull(modal.ActiveQrCode!.Matrix);
        Assert.Equal(qrUri, modal.ActiveQrCode.Value);
        Assert.True(VectorPathTable.For(arena).TryGet(arena, modal.ActiveQrCode.QrPathNode, out var qrSpec));
        Assert.True(qrSpec!.Layers[0].Path.VerbCount > 50);

        // Selecting a wallet without QR support removes the QR pane cleanly
        modal.SelectWallet(Web3Wallets.Unisat);
        scheduler.FlushFrame();
        Assert.Null(modal.ActiveQrCode);

        // Connection failure keeps modal open and shows error banner
        adapter.ShouldFailConnect = true;
        adapter.ConnectErrorMessage = "User rejected pairing.";
        modal.SelectWallet(Web3Wallets.MetaMask);
        var failed = await modal.ConnectSelectedWalletAsync();
        scheduler.FlushFrame();

        Assert.False(failed);
        Assert.True(modal.Open);
        Assert.Equal("User rejected pairing.", modal.ErrorMessage);
        Assert.False(modal.ErrorBannerNode.IsNone);
        Assert.True(arena.IsAlive(modal.ErrorBannerNode));

        // Retry succeeds, clears error, and closes modal
        adapter.ShouldFailConnect = false;
        var succeeded = await modal.ConnectSelectedWalletAsync();
        scheduler.FlushFrame();

        Assert.True(succeeded);
        Assert.False(modal.Open);
        Assert.Null(modal.ErrorMessage);
        Assert.Equal(1, closeCount);

        modal.Unmount(arena);
        Assert.Equal(initialActive, arena.ActiveCount);
    }

    [Fact]
    public void Web3AddressBrowserLinkCryptoPrice_RenderEllipsisCopyUrlAndFiatConversion()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var root = arena.CreateNode(ElementTag.Root, "root");
        var cache = new StyleSheetCache();
        var lightTheme = ThemeEngine.Resolve();
        var darkTheme = ThemeEngine.Resolve(new ThemeConfig { Algorithms = [ThemeAlgorithm.Dark] });
        var initialActive = arena.ActiveCount;

        using var scope = scheduler.EnterScope();

        // 1. Web3Address: ellipsis, custom format, tooltip metadata, and full-address copy via IClipboard
        const string fullAddr = "0x71C7656EC7ab88b098defB751B7401B5f6d8976F";
        var clipboard = new InMemoryClipboard();
        string? copiedPayload = null;

        var address = new Web3Address
        {
            Address = fullAddr,
            Ellipsis = true,
            HeadChars = 6,
            TailChars = 4,
            Copyable = true,
            Tooltip = true,
            Clipboard = clipboard,
            OnCopy = text => copiedPayload = text
        };
        address.Mount(arena, root);
        address.ApplyTheme(arena, in lightTheme, cache);

        Assert.Equal("0x71C7...976F", address.DisplayText);
        Assert.Equal("0x71C7...976F", arena.GetText(address.TextNode));
        Assert.Equal(fullAddr, StyleResolver.GetDataAttribute(arena, address.RootNode, "data-tooltip"));

        _ = arena.DispatchEvent(new RoutedEvent(EventKind.Click, address.CopyButtonNode));
        scheduler.FlushFrame();

        Assert.True(address.HasCopied);
        Assert.Equal(fullAddr, copiedPayload);
        Assert.True(clipboard.TryGetText(out var clipText));
        Assert.Equal(fullAddr, clipText);

        address.Format = raw => $"ETH:{raw[..6]}";
        scheduler.FlushFrame();
        Assert.Equal("ETH:0x71C7", arena.GetText(address.TextNode));

        // 2. Web3BrowserLink: address & tx URL resolution across chains + click navigation
        string? navigatedUrl = null;
        var link = new Web3BrowserLink
        {
            Address = fullAddr,
            Chain = Web3Chains.Ethereum,
            Type = Web3BrowserLinkType.Address,
            Ellipsis = true,
            OnNavigate = url => navigatedUrl = url
        };
        link.Mount(arena, root);
        link.ApplyTheme(arena, in lightTheme, cache);

        Assert.Equal($"https://etherscan.io/address/{fullAddr}", link.ResolvedUrl);
        Assert.Equal("0x71C7...976F", arena.GetText(link.LabelNode));
        _ = arena.DispatchEvent(new RoutedEvent(EventKind.Click, link.LinkNode));
        Assert.Equal($"https://etherscan.io/address/{fullAddr}", navigatedUrl);

        link.Chain = Web3Chains.Solana;
        link.Type = Web3BrowserLinkType.Transaction;
        link.TransactionHash = "5xTxSig9876543210abcdef";
        link.Name = "Inspect Solscan Tx";
        scheduler.FlushFrame();

        Assert.Equal("https://solscan.io/tx/5xTxSig9876543210abcdef", link.ResolvedUrl);
        Assert.Equal("Inspect Solscan Tx", arena.GetText(link.LabelNode));

        // 3. Web3CryptoPrice: exact BigInteger Wei precision + USD fiat display + dark theme switch
        var price = new Web3CryptoPrice
        {
            Value = BigInteger.Parse("1234567890000000000", CultureInfo.InvariantCulture),
            Decimals = 18,
            Symbol = "ETH",
            Fixed = 4,
            FiatUnitPriceUsd = 3200m,
            ShowFiat = true
        };
        price.Mount(arena, root);
        price.ApplyTheme(arena, in darkTheme, cache);

        Assert.Equal("1.2345", price.FormattedAmount);
        Assert.Equal("1.2345", arena.GetText(price.AmountNode));
        Assert.Equal("ETH", arena.GetText(price.SymbolNode));
        Assert.Equal("$3,950.62", price.FormattedFiat);
        Assert.Equal("($3,950.62)", arena.GetText(price.FiatNode));

        address.Unmount(arena);
        link.Unmount(arena);
        price.Unmount(arena);
        Assert.Equal(initialActive, arena.ActiveCount);
    }

    [Fact]
    public void Web3NftImageAndNftCard_RenderMetadataFallbackActionClickAndZeroLeakUnmount()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var root = arena.CreateNode(ElementTag.Root, "root");
        var cache = new StyleSheetCache();
        var theme = ThemeEngine.Resolve();
        var initialActive = arena.ActiveCount;

        using var scope = scheduler.EnterScope();

        // Web3NftImage error fallback & reset lifecycle
        var errorCount = 0;
        var nftImage = new Web3NftImage
        {
            ImageUrl = "https://cdn.example.com/punk-42.png",
            Name = "CryptoPunk #42",
            FallbackText = "Artwork Offline",
            OnError = () => errorCount++
        };
        nftImage.Mount(arena, root);
        nftImage.ApplyTheme(arena, in theme, cache);

        Assert.False(nftImage.HasError);
        Assert.False(nftImage.IsShowingFallback);
        Assert.Equal("ready", StyleResolver.GetDataAttribute(arena, nftImage.RootNode, "data-status"));

        nftImage.SimulateLoadError();
        scheduler.FlushFrame();

        Assert.True(nftImage.HasError);
        Assert.True(nftImage.IsShowingFallback);
        Assert.Equal(1, errorCount);
        Assert.Equal("error", StyleResolver.GetDataAttribute(arena, nftImage.RootNode, "data-status"));
        Assert.Equal("Artwork Offline", arena.GetText(nftImage.FallbackTextNode));

        nftImage.ResetError();
        scheduler.FlushFrame();
        Assert.False(nftImage.HasError);
        Assert.Equal("ready", StyleResolver.GetDataAttribute(arena, nftImage.RootNode, "data-status"));

        // Web3NftCard with metadata, price, footer slot, and action click
        var metadata = new Web3NftMetadata(
            Name: "Ant Genesis #777",
            CollectionName: "Ant Web3 Founders",
            TokenId: "777",
            Description: "Native GPU rendered NFT card.",
            ImageUrl: "https://cdn.example.com/ant-777.png",
            Price: Web3Balance.FromDecimal(1.5m, 18, "ETH", 3200m),
            OwnerAddress: "0x71C7656EC7ab88b098defB751B7401B5f6d8976F");

        Web3NftMetadata? clickedMetadata = null;
        var footerMounted = false;
        var card = new Web3NftCard
        {
            Metadata = metadata,
            ActionText = "Purchase NFT",
            ShowAction = true,
            FooterSlot = (ref ComponentMountContext c, NodeId p, NodeId b, ref DisposableBag d) =>
            {
                footerMounted = true;
                _ = c.CreateTextBefore(p, b, "Verified Collection");
            },
            OnActionClick = m => clickedMetadata = m
        };

        card.Mount(arena, root);
        card.ApplyTheme(arena, in theme, cache);

        Assert.True(footerMounted);
        Assert.Equal("Ant Genesis #777", arena.GetText(card.TitleNode));
        Assert.Equal("Ant Web3 Founders", arena.GetText(card.CollectionNode));
        Assert.Equal("777", StyleResolver.GetDataAttribute(arena, card.RootNode, "data-token-id"));

        _ = arena.DispatchEvent(new RoutedEvent(EventKind.Click, card.ActionButtonNode));
        Assert.NotNull(clickedMetadata);
        Assert.Equal("777", clickedMetadata!.TokenId);
        Assert.Equal("Ant Genesis #777", clickedMetadata.Name);

        // Zero-leak unmount verification
        card.Unmount(arena);
        nftImage.Unmount(arena);
        Assert.Equal(initialActive, arena.ActiveCount);
    }

    [Fact]
    public async Task Web3TokenSelectCryptoInputSwapAndPayPanel_ExecuteQuoteFlipMaxFillAndPaymentFlow()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var root = arena.CreateNode(ElementTag.Root, "root");
        var cache = new StyleSheetCache();
        var theme = ThemeEngine.Resolve();
        var initialActive = arena.ActiveCount;

        // 1. Web3TokenSelect: search filtering & selection
        Web3Token? chosenToken = null;
        var tokenSelect = new Web3TokenSelect
        {
            Tokens = Web3Tokens.All,
            OnChange = t => chosenToken = t
        };
        InScope(scheduler, () =>
        {
            tokenSelect.Mount(arena, root);
            tokenSelect.ApplyTheme(arena, in theme, cache);
        });

        tokenSelect.ToggleOpen();
        tokenSelect.SearchQuery = "sol";
        scheduler.FlushFrame();

        Assert.True(tokenSelect.Open);
        Assert.Single(tokenSelect.FilteredTokens);
        Assert.Equal("SOL", tokenSelect.FilteredTokens[0].Symbol);

        tokenSelect.SelectToken(tokenSelect.FilteredTokens[0]);
        scheduler.FlushFrame();

        Assert.Equal(Web3Tokens.SOL, tokenSelect.Value);
        Assert.Equal(Web3Tokens.SOL, chosenToken);
        Assert.False(tokenSelect.Open);
        Assert.Equal(string.Empty, tokenSelect.SearchQuery);

        // 2. Web3CryptoInput: MAX quick-fill + live USD estimate
        string? latestAmount = null;
        var cryptoInput = new Web3CryptoInput
        {
            SelectedToken = Web3Tokens.ETH,
            AvailableBalance = Web3Balance.FromDecimal(2.5m, 18, "ETH", 3200m),
            OnAmountChange = v => latestAmount = v
        };
        InScope(scheduler, () =>
        {
            cryptoInput.Mount(arena, root);
            cryptoInput.ApplyTheme(arena, in theme, cache);
        });

        Assert.True(cryptoInput.FillMax());
        scheduler.FlushFrame();

        Assert.Equal("2.5", cryptoInput.Value);
        Assert.Equal("2.5", latestAmount);
        Assert.Equal(8000m, cryptoInput.EstimatedUsdValue);
        Assert.Equal("~$8,000.00", cryptoInput.FormattedUsdEstimate);
        Assert.Equal("~$8,000.00", arena.GetText(cryptoInput.UsdEstimateNode));

        // 3. Web3Swap: quote computation, pair flip, and async swap execution
        Web3SwapQuote? executedQuote = null;
        var swap = new Web3Swap
        {
            FromToken = Web3Tokens.ETH,
            ToToken = Web3Tokens.USDC,
            FromAmount = "1",
            SlippagePercent = 0.5m,
            OnSwap = q => executedQuote = q
        };
        InScope(scheduler, () =>
        {
            swap.Mount(arena, root);
            swap.ApplyTheme(arena, in theme, cache);
        });

        var initialQuote = swap.CurrentQuote;
        Assert.NotNull(initialQuote);
        Assert.Equal(3200m, initialQuote!.ExchangeRate);
        Assert.True(initialQuote.ToAmount > 3190m);
        Assert.Equal(3.25m, initialQuote.EstimatedGasUsd);

        swap.FlipTokens();
        scheduler.FlushFrame();

        Assert.Equal(Web3Tokens.USDC, swap.FromToken);
        Assert.Equal(Web3Tokens.ETH, swap.ToToken);
        var flippedQuote = swap.CurrentQuote;
        Assert.NotNull(flippedQuote);
        Assert.True(flippedQuote!.ExchangeRate < 0.001m);

        var resultQuote = await swap.ExecuteSwapAsync();
        scheduler.FlushFrame();
        Assert.NotNull(resultQuote);
        Assert.Equal(resultQuote, executedQuote);
        Assert.False(swap.Swapping);

        // 4. Web3PayPanel: multi-chain checkout, embedded AntQRCode URI updates, and payment status lifecycle
        var observedPending = false;
        var shouldSucceed = false;
        var canceledCount = 0;

        var payPanel = new Web3PayPanel
        {
            Request = new Web3PaymentRequest(
                RecipientAddress: "0x71C7656EC7ab88b098defB751B7401B5f6d8976F",
                Token: Web3Tokens.USDC,
                Amount: 100m,
                Chain: Web3Chains.Ethereum,
                EstimatedGasNative: 0.0015m,
                Memo: "INV-2026"),
            OnCancel = () => canceledCount++
        };
        payPanel.OnPayAsync = (req, _) =>
        {
            observedPending = payPanel.Status == Web3PaymentStatus.Pending;
            return Task.FromResult(shouldSucceed);
        };

        InScope(scheduler, () =>
        {
            payPanel.Mount(arena, root);
            payPanel.ApplyTheme(arena, in theme, cache);
        });

        Assert.StartsWith("ethereum:0x71C7656EC7ab88b098defB751B7401B5f6d8976F@1?value=100&token=USDC&memo=INV-2026", payPanel.PaymentUri, StringComparison.Ordinal);
        Assert.NotNull(payPanel.ActiveQrCode);
        Assert.NotNull(payPanel.ActiveQrCode!.Matrix);
        Assert.Equal(payPanel.PaymentUri, payPanel.ActiveQrCode.Value);

        // Switch payment chain to Solana -> payment URI and QR code update reactively
        payPanel.SelectChain(Web3Chains.Solana);
        payPanel.SelectToken(Web3Tokens.SOL);
        scheduler.FlushFrame();

        Assert.StartsWith("solana:", payPanel.PaymentUri, StringComparison.Ordinal);
        Assert.Equal(payPanel.PaymentUri, payPanel.ActiveQrCode.Value);

        // Failed payment -> Cancel resets to Ready -> Confirmed payment
        var failResult = await payPanel.ExecutePaymentAsync();
        scheduler.FlushFrame();
        Assert.False(failResult);
        Assert.True(observedPending);
        Assert.Equal(Web3PaymentStatus.Failed, payPanel.Status);

        payPanel.Cancel();
        scheduler.FlushFrame();
        Assert.Equal(Web3PaymentStatus.Ready, payPanel.Status);
        Assert.Equal(1, canceledCount);

        shouldSucceed = true;
        var confirmResult = await payPanel.ExecutePaymentAsync();
        scheduler.FlushFrame();
        Assert.True(confirmResult);
        Assert.Equal(Web3PaymentStatus.Confirmed, payPanel.Status);
        Assert.Equal("confirmed", StyleResolver.GetDataAttribute(arena, payPanel.RootNode, "data-payment-status"));

        tokenSelect.Unmount(arena);
        cryptoInput.Unmount(arena);
        swap.Unmount(arena);
        payPanel.Unmount(arena);
        Assert.Equal(initialActive, arena.ActiveCount);
        Assert.Equal(0, VectorPathTable.TryGetFor(arena)?.Count ?? 0);
    }

    [Fact]
    public async Task Web3AuditRegressions_QrCodeZeroVecLeak_PayPanelWrap_ModalExplicitAdapterPriority_SimpleVertical()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var root = arena.CreateNode(ElementTag.Root, "root");
        var cache = new StyleSheetCache();
        var theme = ThemeEngine.Resolve();
        var baseNodes = arena.ActiveCount;

        // 1. P0-1: AntQRCode clears VectorPathTable on unmount (zero vector leaks in Web3PayPanel & Web3ConnectModal)
        var pay = new Web3PayPanel
        {
            Request = new Web3PaymentRequest("0x71C7656EC7ab88b098defB751B7401B5f6d8976F", Web3Tokens.USDC, 50m, Web3Chains.Ethereum, 0.001m, "M1")
        };
        InScope(scheduler, () =>
        {
            pay.Mount(arena, root);
            pay.ApplyTheme(arena, in theme, cache);
        });
        Assert.Equal(1, VectorPathTable.TryGetFor(arena)?.Count ?? 0);
        pay.Unmount(arena);
        Assert.Equal(0, VectorPathTable.TryGetFor(arena)?.Count ?? 0);

        // 2. P1-2: Explicit Adapter on Web3ConnectModal overrides ambient Web3ConfigProvider adapter
        var healthyAmbient = new Web3MockAdapter(Web3ChainFamily.Evm) { ShouldFailConnect = false };
        var failingExplicit = new Web3MockAdapter(Web3ChainFamily.Evm) { ShouldFailConnect = true, ConnectErrorMessage = "Explicit adapter error" };
        Web3ConnectModal? modal = null;
        var provider = new Web3ConfigProvider
        {
            Adapter = healthyAmbient,
            DefaultSlot = (ref ComponentMountContext c, NodeId p, NodeId b, ref DisposableBag d) =>
            {
                modal = new Web3ConnectModal
                {
                    Adapter = failingExplicit,
                    WalletList = [Web3Wallets.MetaMask, Web3Wallets.WalletConnect],
                    Mode = Web3ConnectModalMode.Simple,
                    Open = true
                };
                c.MountChild(modal, p, ref d, b);
            }
        };
        InScope(scheduler, () =>
        {
            provider.Mount(arena, root);
            _ = Web3ThemeRegistry.ApplyWeb3Theme(arena, root, in theme, cache);
        });
        Assert.NotNull(modal);
        modal!.SelectWallet(Web3Wallets.MetaMask);
        var ok = await modal.ConnectSelectedWalletAsync();
        scheduler.FlushFrame();
        Assert.False(ok);
        Assert.True(modal.Open);
        Assert.Equal("Explicit adapter error", modal.ErrorMessage);

        provider.Unmount(arena);
        Assert.Equal(baseNodes, arena.ActiveCount);
        Assert.Equal(0, VectorPathTable.TryGetFor(arena)?.Count ?? 0);
    }

    private sealed class StubEvmAdapter : EvmAdapterBase
    {
        public override IReadOnlyList<Web3Chain> SupportedChains => [Web3Chains.Ethereum];
        public override IReadOnlyList<Web3WalletMetadata> AvailableWallets => [Web3Wallets.MetaMask];

        public override Task<Web3Account> ConnectAsync(Web3WalletMetadata wallet, CancellationToken cancellationToken = default)
            => Task.FromResult(new Web3Account("0x71C7656EC7ab88b098defB751B7401B5f6d8976F"));

        public override Task DisconnectAsync(CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public override Task<Web3Chain> SwitchChainAsync(long chainId, CancellationToken cancellationToken = default)
            => Task.FromResult(Web3Chains.Ethereum);

        public override Task<Web3Balance> GetBalanceAsync(string address, long chainId, CancellationToken cancellationToken = default)
            => Task.FromResult(new Web3Balance(BigInteger.Zero, 18, "ETH"));

        public override Task<Web3NftMetadata?> GetNftMetadataAsync(string contractAddress, string tokenId, CancellationToken cancellationToken = default)
            => Task.FromResult<Web3NftMetadata?>(null);

        public override Task<string> GetWalletConnectUriAsync(Web3WalletMetadata wallet, CancellationToken cancellationToken = default)
            => Task.FromResult("wc:stub@2");
    }
}
