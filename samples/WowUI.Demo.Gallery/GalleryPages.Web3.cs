using System.Globalization;
using System.Numerics;
using WowUI.AntDesign;
using WowUI.AntDesign.Web3;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Style;

namespace WowUI.Demo.Gallery;

public sealed partial class GalleryApp
{
    private const string DemoEvmAddress = "0x71C7656EC7ab88b098defB751B7401B5f6d8976F";
    private const string DemoSolanaAddress = "7xKXtg2CW87d97TXJSDpbD5jBkheTqA83TZRuJosgAsU";
    private const string DemoBitcoinAddress = "bc1qxy2kgdygjrsqtzq2n0yrf2493p83kkfjhx0wlh";
    private const string DemoTonAddress = "UQCD39VS5jcptHL8vMjEXrzGaRcCVYto7HUn4bpAOg8xqEBI";
    private const string DemoSuiAddress = "0x0000000000000000000000000000000000000000000000000000000000000002";
    private const string DemoTronAddress = "TNPeeaaFB7K9cmo4uQpcU32zGK8G1NYqeL";

    // =========================================================================
    // Page 9: Ant Design Web3 (Web3ConfigProvider + All 12 Official Components)
    // =========================================================================
    private void MountWeb3Page(NodeId host)
    {
        MountPageBanner(
            host,
            "Ant Design Web3",
            "Web3ConfigProvider + 12 Multi-Chain Components · EVM, Solana, Bitcoin, TON, Sui & Tron · Exact BigInteger Wei Formatting & WalletConnect QR",
            "12 Components + Provider");

        var evmAdapter = new Web3MockAdapter(Web3ChainFamily.Evm);
        var solAdapter = new Web3MockAdapter(Web3ChainFamily.Solana);

        // Row 1: Turnkey Web3ConfigProvider + Web3Connector + Multi-Chain Sibling Isolation
        var row1 = Track(new AntRow
        {
            GutterHorizontal = 14f,
            Wrap = false,
            Children =
            [
                Track(new AntCol
                {
                    Span = 13,
                    Children =
                    [
                        Track(new AntCard
                        {
                            Title = "Web3ConfigProvider (EVM) · Web3Connector & Web3ConnectButton States",
                            Bordered = true,
                            Size = AntCardSize.Small,
                            DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag cardDisp) =>
                            {
                                _web3EvmProvider = Track(new Web3ConfigProvider
                                {
                                    Adapter = evmAdapter,
                                    InitialChain = Web3Chains.Ethereum,
                                    Locale = Web3Locale.EnUS,
                                    OnAccountChange = acct =>
                                    {
                                        if (acct is not null)
                                        {
                                            _messageApi?.Success($"EVM connected: {acct.Name ?? Web3Formatting.FormatAddress(acct.Address)}");
                                        }
                                        else
                                        {
                                            _messageApi?.Info("EVM wallet disconnected");
                                        }
                                        ThemeChanged?.Invoke();
                                    },
                                    OnChainChange = chain =>
                                    {
                                        _messageApi?.Info($"EVM network switched to {chain.Name}");
                                        ThemeChanged?.Invoke();
                                    },
                                    DefaultSlot = (ref ComponentMountContext wctx, NodeId wparent, NodeId wbefore, ref DisposableBag wdisp) =>
                                    {
                                        _web3EvmConnector = Track(new Web3Connector
                                        {
                                            ShowBalance = true,
                                            ShowChainSelector = true,
                                            ModalMode = Web3ConnectModalMode.Normal,
                                            OnConnected = _ => ThemeChanged?.Invoke(),
                                            OnDisconnected = () => ThemeChanged?.Invoke(),
                                            OnChainSwitched = _ => ThemeChanged?.Invoke(),
                                            OnError = err => _messageApi?.Error(err)
                                        });

                                        var quickBar = Track(new AntSpace
                                        {
                                            Size = AntSpaceSize.Small,
                                            Wrap = true,
                                            Children =
                                            [
                                                Track(new AntButton
                                                {
                                                    Text = "Quick Connect MetaMask",
                                                    Type = AntButtonType.Primary,
                                                    Size = AntButtonSize.Small,
                                                    Animations = _animations,
                                                    OnClick = () =>
                                                    {
                                                        using (_scheduler.EnterScope())
                                                        {
                                                            _ = _web3EvmConnector.ConnectWithWalletAsync(Web3Wallets.MetaMask);
                                                            _scheduler.FlushFrame();
                                                        }
                                                        ThemeChanged?.Invoke();
                                                    }
                                                }),
                                                Track(new AntButton
                                                {
                                                    Text = "Switch to Polygon",
                                                    Size = AntButtonSize.Small,
                                                    Animations = _animations,
                                                    OnClick = () =>
                                                    {
                                                        using (_scheduler.EnterScope())
                                                        {
                                                            _ = _web3EvmConnector.SwitchChainAsync(Web3Chains.Polygon.Id);
                                                            _scheduler.FlushFrame();
                                                        }
                                                        ThemeChanged?.Invoke();
                                                    }
                                                }),
                                                Track(new AntButton
                                                {
                                                    Text = "Disconnect",
                                                    Size = AntButtonSize.Small,
                                                    Animations = _animations,
                                                    OnClick = () =>
                                                    {
                                                        using (_scheduler.EnterScope())
                                                        {
                                                            _ = _web3EvmConnector.DisconnectAsync();
                                                            _scheduler.FlushFrame();
                                                        }
                                                        ThemeChanged?.Invoke();
                                                    }
                                                })
                                            ]
                                        });

                                        // Standalone Web3ConnectButton states (Disconnected, Connecting, Connected)
                                        var btnDisconnected = Track(new Web3ConnectButton
                                        {
                                            ConnectText = "Connect EVM Wallet",
                                            OnConnectClick = () => _messageApi?.Info("Standalone ConnectButton clicked")
                                        });
                                        var btnConnecting = Track(new Web3ConnectButton
                                        {
                                            Connecting = true
                                        });
                                        var btnConnected = Track(new Web3ConnectButton
                                        {
                                            Account = new Web3Account(DemoEvmAddress, Name: "vitalik.eth", Status: Web3AccountStatus.Connected),
                                            Balance = Web3Balance.FromDecimal(2.5m, 18, "ETH", 3200m),
                                            Chain = Web3Chains.Ethereum,
                                            ShowBalance = true,
                                            ShowChainSelector = true,
                                            OnProfileClick = acct => _messageApi?.Info($"Profile: {acct.Name ?? acct.Address}"),
                                            OnDisconnectClick = () => _messageApi?.Info("Standalone Disconnect clicked")
                                        });

                                        var stack = Track(new AntSpace
                                        {
                                            Direction = AntSpaceDirection.Vertical,
                                            Size = AntSpaceSize.Small,
                                            Children =
                                            [
                                                _web3EvmConnector,
                                                quickBar,
                                                Track(new AntDivider { Text = "Web3ConnectButton States", Orientation = AntDividerOrientation.Left, Plain = true }),
                                                Track(new AntSpace
                                                {
                                                    Size = AntSpaceSize.Small,
                                                    Align = AntSpaceAlign.Center,
                                                    Wrap = true,
                                                    Children = [btnDisconnected, btnConnecting, btnConnected]
                                                })
                                            ]
                                        });
                                        stack.Mount(wctx.Arena, wparent, wbefore);
                                    }
                                });
                                _web3EvmProvider.Mount(ctx.Arena, parent, before);
                            }
                        })
                    ]
                }),
                Track(new AntCol
                {
                    Span = 11,
                    Children =
                    [
                        Track(new AntCard
                        {
                            Title = "Isolated Sibling Web3ConfigProvider (Solana · zh-CN)",
                            Bordered = true,
                            Size = AntCardSize.Small,
                            DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag cardDisp) =>
                            {
                                _web3SolanaProvider = Track(new Web3ConfigProvider
                                {
                                    Adapter = solAdapter,
                                    InitialChain = Web3Chains.Solana,
                                    Locale = Web3Locale.ZhCN,
                                    DefaultSlot = (ref ComponentMountContext sctx, NodeId sparent, NodeId sbefore, ref DisposableBag sdisp) =>
                                    {
                                        _web3SolanaConnector = Track(new Web3Connector
                                        {
                                            ShowBalance = true,
                                            ShowChainSelector = true,
                                            ModalMode = Web3ConnectModalMode.Simple,
                                            OnConnected = acct =>
                                            {
                                                _messageApi?.Success($"Solana connected: {Web3Formatting.FormatAddress(acct.Address)}");
                                                ThemeChanged?.Invoke();
                                            },
                                            OnDisconnected = () =>
                                            {
                                                _messageApi?.Info("Solana disconnected");
                                                ThemeChanged?.Invoke();
                                            }
                                        });

                                        var solConnectBtn = Track(new AntButton
                                        {
                                            Text = "Connect Phantom (Solana)",
                                            Type = AntButtonType.Primary,
                                            Size = AntButtonSize.Small,
                                            Animations = _animations,
                                            OnClick = () =>
                                            {
                                                using (_scheduler.EnterScope())
                                                {
                                                    _ = _web3SolanaConnector.ConnectWithWalletAsync(Web3Wallets.Phantom);
                                                    _scheduler.FlushFrame();
                                                }
                                                ThemeChanged?.Invoke();
                                            }
                                        });

                                        var familiesRow = Track(new AntSpace
                                        {
                                            Size = AntSpaceSize.Small,
                                            Wrap = true,
                                            Children =
                                            [
                                                Track(new AntTag { Text = "EVM (6 Chains)", Color = AntTagColor.Primary }),
                                                Track(new AntTag { Text = "Solana", Color = AntTagColor.Success }),
                                                Track(new AntTag { Text = "Bitcoin", Color = AntTagColor.Warning }),
                                                Track(new AntTag { Text = "TON", Color = AntTagColor.Primary }),
                                                Track(new AntTag { Text = "Sui", CustomColor = ColorRgba.FromHex("#13C2C2") }),
                                                Track(new AntTag { Text = "Tron", Color = AntTagColor.Error })
                                            ]
                                        });

                                        var stack = Track(new AntSpace
                                        {
                                            Direction = AntSpaceDirection.Vertical,
                                            Size = AntSpaceSize.Small,
                                            Children =
                                            [
                                                Track(new AntParagraph
                                                {
                                                    Text = "Sibling Web3ConfigProvider subtrees are strictly isolated via ConditionalWeakTable: connecting Phantom here never affects the EVM provider on the left.",
                                                    Pipeline = _pipeline
                                                }),
                                                _web3SolanaConnector,
                                                solConnectBtn,
                                                Track(new AntDivider { Text = "12 Built-In Chains · 9 Wallets · 10 Tokens", Orientation = AntDividerOrientation.Left, Plain = true }),
                                                familiesRow
                                            ]
                                        });
                                        stack.Mount(sctx.Arena, sparent, sbefore);
                                    }
                                });
                                _web3SolanaProvider.Mount(ctx.Arena, parent, before);
                            }
                        })
                    ]
                })
            ]
        });
        row1.Mount(_arena, host);

        // Row 2: Standalone Web3ConnectModal (Normal Split-Pane + WalletConnect ISO/IEC 18004 QR vs Simple)
        var modalCard = Track(new AntCard
        {
            Title = "Web3ConnectModal · Grouped Wallets & WalletConnect QR",
            Bordered = true,
            Size = AntCardSize.Small,
            Extra = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
            {
                var controls = Track(new AntSpace
                {
                    Size = AntSpaceSize.Small,
                    Children =
                    [
                        Track(new AntButton
                        {
                            Text = "Normal (QR)",
                            Type = AntButtonType.Primary,
                            Size = AntButtonSize.Small,
                            OnClick = () =>
                            {
                                if (_web3StandaloneModal is null) return;
                                using (_scheduler.EnterScope())
                                {
                                    _web3StandaloneModal.Mode = Web3ConnectModalMode.Normal;
                                    _web3StandaloneModal.Open = true;
                                    _web3StandaloneModal.SelectWallet(Web3Wallets.WalletConnect);
                                    _scheduler.FlushFrame();
                                }
                                ApplyCurrentTheme();
                                ThemeChanged?.Invoke();
                            }
                        }),
                        Track(new AntButton
                        {
                            Text = "Simple Mode",
                            Size = AntButtonSize.Small,
                            OnClick = () =>
                            {
                                if (_web3StandaloneModal is null) return;
                                using (_scheduler.EnterScope())
                                {
                                    _web3StandaloneModal.Mode = Web3ConnectModalMode.Simple;
                                    _web3StandaloneModal.Open = true;
                                    _scheduler.FlushFrame();
                                }
                                ApplyCurrentTheme();
                                ThemeChanged?.Invoke();
                            }
                        }),
                        Track(new AntButton
                        {
                            Text = "Test Error Banner",
                            Danger = true,
                            Size = AntButtonSize.Small,
                            OnClick = () =>
                            {
                                if (_web3StandaloneModal is null) return;
                                using (_scheduler.EnterScope())
                                {
                                    _web3StandaloneModal.Open = true;
                                    _web3StandaloneModal.SetError("User rejected WalletConnect pairing request.");
                                    _scheduler.FlushFrame();
                                }
                                ThemeChanged?.Invoke();
                            }
                        })
                    ]
                });
                controls.Mount(ctx.Arena, parent, before);
            },
            DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
            {
                _web3StandaloneModal = Track(new Web3ConnectModal
                {
                    Adapter = evmAdapter,
                    WalletList = [Web3Wallets.MetaMask, Web3Wallets.WalletConnect, Web3Wallets.OkxWallet, Web3Wallets.CoinbaseWallet, Web3Wallets.Unisat],
                    GroupOrder = ["Popular", "Multi-Chain", "Bitcoin", "More"],
                    Mode = Web3ConnectModalMode.Normal,
                    Open = true,
                    SelectedWallet = Web3Wallets.WalletConnect,
                    OnSelectWallet = w =>
                    {
                        _messageApi?.Info($"Selected wallet: {w.Name}");
                        ThemeChanged?.Invoke();
                    },
                    OnConnectWalletAsync = wallet =>
                    {
                        _messageApi?.Success($"Paired with {wallet.Name}!");
                        ThemeChanged?.Invoke();
                        return Task.CompletedTask;
                    },
                    OnClose = () =>
                    {
                        _messageApi?.Info("ConnectModal closed (click Normal or Simple Mode to reopen)");
                        ThemeChanged?.Invoke();
                    }
                });
                _web3StandaloneModal.Mount(ctx.Arena, parent, before);
            }
        });
        modalCard.Mount(_arena, host);

        // Row 3: Web3Address + Web3BrowserLink + Web3CryptoPrice + Web3TokenSelect + Web3CryptoInput
        var row3 = Track(new AntRow
        {
            GutterHorizontal = 14f,
            Wrap = false,
            Children =
            [
                Track(new AntCol
                {
                    Span = 12,
                    Children =
                    [
                        Track(new AntCard
                        {
                            Title = "Web3Address & Web3BrowserLink · 6 Chain Families",
                            Bordered = true,
                            Size = AntCardSize.Small,
                            DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag cardDisp) =>
                            {
                                _web3AddressDemo = Track(new Web3Address
                                {
                                    Address = DemoEvmAddress,
                                    Ellipsis = true,
                                    Copyable = true,
                                    Tooltip = true,
                                    Clipboard = _clipboard,
                                    OnCopy = addr => _messageApi?.Success($"Copied {Web3Formatting.FormatAddress(addr)}")
                                });

                                var solAddress = Track(new Web3Address
                                {
                                    Address = DemoSolanaAddress,
                                    Ellipsis = true,
                                    Copyable = true,
                                    Clipboard = _clipboard,
                                    OnCopy = _ => _messageApi?.Success("Copied Solana Base58 address")
                                });

                                var btcAddress = Track(new Web3Address
                                {
                                    Address = DemoBitcoinAddress,
                                    Ellipsis = true,
                                    Copyable = true,
                                    Clipboard = _clipboard,
                                    OnCopy = _ => _messageApi?.Success("Copied Bitcoin Bech32 address")
                                });

                                _web3LinkDemo = Track(new Web3BrowserLink
                                {
                                    Address = DemoEvmAddress,
                                    Chain = Web3Chains.Ethereum,
                                    Type = Web3BrowserLinkType.Address,
                                    Ellipsis = true,
                                    OnNavigate = url => _messageApi?.Info($"Explorer: {url}")
                                });

                                var stack = Track(new AntSpace
                                {
                                    Direction = AntSpaceDirection.Vertical,
                                    Size = AntSpaceSize.Small,
                                    Children =
                                    [
                                        Track(new AntSpace
                                        {
                                            Size = AntSpaceSize.Small,
                                            Wrap = true,
                                            Children = [_web3AddressDemo, solAddress, btcAddress]
                                        }),
                                        Track(new AntDivider { Text = "Multi-Chain Block Explorer Links", Orientation = AntDividerOrientation.Left, Plain = true }),
                                        Track(new AntSpace
                                        {
                                            Size = AntSpaceSize.Small,
                                            Wrap = true,
                                            Children =
                                            [
                                                _web3LinkDemo,
                                                Track(new Web3BrowserLink { TransactionHash = "5xTxSig9876543210abcdef", Chain = Web3Chains.Solana, Type = Web3BrowserLinkType.Transaction, Name = "Solscan Tx", OnNavigate = url => _messageApi?.Info(url) }),
                                                Track(new Web3BrowserLink { Address = DemoBitcoinAddress, Chain = Web3Chains.Bitcoin, Name = "Mempool BTC", OnNavigate = url => _messageApi?.Info(url) }),
                                                Track(new Web3BrowserLink { Address = DemoTonAddress, Chain = Web3Chains.Ton, Name = "Tonviewer", OnNavigate = url => _messageApi?.Info(url) }),
                                                Track(new Web3BrowserLink { Address = DemoSuiAddress, Chain = Web3Chains.Sui, Type = Web3BrowserLinkType.Token, Name = "Suiscan Coin", OnNavigate = url => _messageApi?.Info(url) }),
                                                Track(new Web3BrowserLink { Address = DemoTronAddress, Chain = Web3Chains.Tron, Name = "Tronscan", OnNavigate = url => _messageApi?.Info(url) })
                                            ]
                                        })
                                    ]
                                });
                                stack.Mount(ctx.Arena, parent, before);
                            }
                        })
                    ]
                }),
                Track(new AntCol
                {
                    Span = 12,
                    Children =
                    [
                        Track(new AntCard
                        {
                            Title = "Web3CryptoPrice, Web3TokenSelect & Web3CryptoInput",
                            Bordered = true,
                            Size = AntCardSize.Small,
                            DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag cardDisp) =>
                            {
                                _web3PriceDemo = Track(new Web3CryptoPrice
                                {
                                    Value = BigInteger.Parse("2500000000000000000", CultureInfo.InvariantCulture),
                                    Decimals = 18,
                                    Symbol = "ETH",
                                    Fixed = 4,
                                    FiatUnitPriceUsd = 3200m,
                                    ShowFiat = true
                                });

                                _web3TokenSelectDemo = Track(new Web3TokenSelect
                                {
                                    Tokens = Web3Tokens.All,
                                    Value = Web3Tokens.ETH,
                                    OnChange = tok =>
                                    {
                                        _messageApi?.Info($"Selected token: {tok.Symbol} ({tok.Name})");
                                        ThemeChanged?.Invoke();
                                    }
                                });

                                _web3CryptoInputDemo = Track(new Web3CryptoInput
                                {
                                    Label = "Deposit Amount",
                                    Tokens = Web3Tokens.All,
                                    SelectedToken = Web3Tokens.ETH,
                                    Value = "1.25",
                                    AvailableBalance = Web3Balance.FromDecimal(2.5m, 18, "ETH", 3200m),
                                    OnAmountChange = _ => ThemeChanged?.Invoke(),
                                    OnTokenChange = tok => _messageApi?.Info($"Input token -> {tok.Symbol}")
                                });

                                var stack = Track(new AntSpace
                                {
                                    Direction = AntSpaceDirection.Vertical,
                                    Size = AntSpaceSize.Small,
                                    Children =
                                    [
                                        Track(new AntSpace
                                        {
                                            Size = AntSpaceSize.Middle,
                                            Align = AntSpaceAlign.Center,
                                            Wrap = true,
                                            Children =
                                            [
                                                _web3PriceDemo,
                                                Track(new Web3CryptoPrice { Balance = Web3Balance.FromDecimal(42.125m, 9, "SOL", 180m), ShowFiat = true }),
                                                Track(new Web3CryptoPrice { Balance = Web3Balance.FromDecimal(0.35m, 8, "BTC", 96000m), ShowFiat = true })
                                            ]
                                        }),
                                        Track(new AntSpace
                                        {
                                            Size = AntSpaceSize.Middle,
                                            Align = AntSpaceAlign.Center,
                                            Wrap = true,
                                            Children =
                                            [
                                                Track(new AntText { Text = "TokenSelect:", Type = AntTypographyType.Secondary, Pipeline = _pipeline }),
                                                _web3TokenSelectDemo
                                            ]
                                        }),
                                        _web3CryptoInputDemo
                                    ]
                                });
                                stack.Mount(ctx.Arena, parent, before);
                            }
                        })
                    ]
                })
            ]
        });
        row3.Mount(_arena, host);

        // Row 4: DeFi Web3Swap & Multi-Chain Web3PayPanel
        var row4 = Track(new AntRow
        {
            GutterHorizontal = 14f,
            Wrap = false,
            Children =
            [
                Track(new AntCol
                {
                    Span = 12,
                    Children =
                    [
                        Track(new AntCard
                        {
                            Title = "Web3Swap · DEX Quote, Flip Pair & Execution",
                            Bordered = true,
                            Size = AntCardSize.Small,
                            DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag cardDisp) =>
                            {
                                _web3SwapDemo = Track(new Web3Swap
                                {
                                    Tokens = Web3Tokens.All,
                                    FromToken = Web3Tokens.ETH,
                                    ToToken = Web3Tokens.USDC,
                                    FromAmount = "1.5",
                                    FromBalance = Web3Balance.FromDecimal(2.5m, 18, "ETH", 3200m),
                                    ToBalance = Web3Balance.FromDecimal(4800m, 6, "USDC", 1m),
                                    SlippagePercent = 0.5m,
                                    OnSwap = quote =>
                                    {
                                        _messageApi?.Success($"Swapped {quote.FromAmount:0.####} {quote.FromToken.Symbol} → {quote.ToAmount:0.##} {quote.ToToken.Symbol}");
                                        ThemeChanged?.Invoke();
                                    }
                                });
                                _web3SwapDemo.Mount(ctx.Arena, parent, before);
                            }
                        })
                    ]
                }),
                Track(new AntCol
                {
                    Span = 12,
                    Children =
                    [
                        Track(new AntCard
                        {
                            Title = "Web3PayPanel · Multi-Chain Checkout & Dynamic Payment QR",
                            Bordered = true,
                            Size = AntCardSize.Small,
                            DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag cardDisp) =>
                            {
                                _web3PayPanelDemo = Track(new Web3PayPanel
                                {
                                    Request = new Web3PaymentRequest(
                                        RecipientAddress: DemoEvmAddress,
                                        Token: Web3Tokens.USDC,
                                        Amount: 100m,
                                        Chain: Web3Chains.Ethereum,
                                        EstimatedGasNative: 0.0015m,
                                        Memo: "WOWUI-2026"),
                                    OnPayAsync = (req, _) =>
                                    {
                                        _messageApi?.Success($"Confirmed {req.Amount} {req.Token.Symbol} on {req.Chain.Name}!");
                                        ThemeChanged?.Invoke();
                                        return Task.FromResult(true);
                                    },
                                    OnCancel = () =>
                                    {
                                        _messageApi?.Info("Payment reset to Ready");
                                        ThemeChanged?.Invoke();
                                    }
                                });
                                _web3PayPanelDemo.Mount(ctx.Arena, parent, before);
                            }
                        })
                    ]
                })
            ]
        });
        row4.Mount(_arena, host);

        // Row 5: Web3NftCard & Web3NftImage (with interactive Fallback Error toggle)
        var nftCard = Track(new AntCard
        {
            Title = "Web3NftCard & Web3NftImage · Metadata, Pricing, FooterSlot & Error Fallback",
            Bordered = true,
            Size = AntCardSize.Small,
            Extra = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
            {
                Track(new AntButton
                {
                    Text = "Toggle NftImage Error Fallback",
                    Size = AntButtonSize.Small,
                    Animations = _animations,
                    OnClick = () =>
                    {
                        if (_web3NftImageDemo is null) return;
                        using (_scheduler.EnterScope())
                        {
                            if (_web3NftImageDemo.HasError)
                            {
                                _web3NftImageDemo.ResetError();
                            }
                            else
                            {
                                _web3NftImageDemo.SimulateLoadError();
                            }
                            _scheduler.FlushFrame();
                        }
                        ThemeChanged?.Invoke();
                    }
                }).Mount(ctx.Arena, parent, before);
            },
            DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
            {
                _web3NftCardDemo = Track(new Web3NftCard
                {
                    Metadata = new Web3NftMetadata(
                        Name: "WowUI Genesis #777",
                        CollectionName: "Ant Web3 Founders",
                        TokenId: "777",
                        Description: "Zero-reflection Native AOT NFT collectible rendered on Vulkan GPU.",
                        ImageUrl: "https://cdn.wowui.dev/nft-777.png",
                        Price: Web3Balance.FromDecimal(1.5m, 18, "ETH", 3200m),
                        OwnerAddress: DemoEvmAddress),
                    ImageWidth = 240f,
                    ImageHeight = 160f,
                    ActionText = "Purchase NFT",
                    ShowAction = true,
                    FooterSlot = (ref ComponentMountContext fctx, NodeId fparent, NodeId fbefore, ref DisposableBag _) =>
                    {
                        Track(new AntTag { Text = "Verified ERC-721", Color = AntTagColor.Success }).Mount(fctx.Arena, fparent, fbefore);
                    },
                    OnActionClick = m => _messageApi?.Success($"Order placed for {m?.Name ?? "NFT"}")
                });

                var nftCardSol = Track(new Web3NftCard
                {
                    Metadata = new Web3NftMetadata(
                        Name: "Impeller Pass #108",
                        CollectionName: "Solana GPU Guild",
                        TokenId: "108",
                        Description: "Cross-chain membership token with Metaplex metadata.",
                        ImageUrl: "https://cdn.wowui.dev/sol-108.png",
                        Price: Web3Balance.FromDecimal(12.5m, 9, "SOL", 180m),
                        OwnerAddress: DemoSolanaAddress),
                    ImageWidth = 240f,
                    ImageHeight = 160f,
                    ActionText = "Collect on Solana",
                    ShowAction = true,
                    OnActionClick = m => _messageApi?.Info($"Inspecting {m?.Name ?? "NFT"}")
                });

                _web3NftImageDemo = Track(new Web3NftImage
                {
                    ImageUrl = "https://cdn.wowui.dev/punk-42.png",
                    Name = "Standalone Web3NftImage #42",
                    Width = 220f,
                    Height = 180f,
                    FallbackText = "IPFS Gateway Offline",
                    OnError = () => _messageApi?.Warning("Web3NftImage entered graceful fallback state")
                });

                var loadingNftImage = Track(new Web3NftImage
                {
                    Name = "Loading Artwork",
                    Width = 220f,
                    Height = 180f,
                    Loading = true
                });

                var row = Track(new AntSpace
                {
                    Size = AntSpaceSize.Middle,
                    Align = AntSpaceAlign.Start,
                    Wrap = true,
                    Children = [_web3NftCardDemo, nftCardSol, _web3NftImageDemo, loadingNftImage]
                });
                row.Mount(ctx.Arena, parent, before);
            }
        });
        nftCard.Mount(_arena, host);
    }
}
