namespace WowUI.AntDesign.Web3;

/// <summary>
/// Localization strings consumed by Ant Design Web3 components (<see cref="EnUS"/> and <see cref="ZhCN"/> presets).
/// </summary>
public sealed class Web3Locale
{
    /// <summary>BCP-47 locale tag (e.g. <c>"en-US"</c>, <c>"zh-CN"</c>).</summary>
    public string Code { get; init; } = "en-US";

    /// <summary>Label for the disconnected connect wallet button.</summary>
    public string ConnectWallet { get; init; } = "Connect Wallet";

    /// <summary>Label displayed while a wallet connection is pending.</summary>
    public string Connecting { get; init; } = "Connecting...";

    /// <summary>Label for disconnecting the active wallet.</summary>
    public string Disconnect { get; init; } = "Disconnect";

    /// <summary>Label for switching blockchain networks.</summary>
    public string SwitchChain { get; init; } = "Switch Network";

    /// <summary>Default title for <see cref="Web3ConnectModal"/>.</summary>
    public string SelectWallet { get; init; } = "Connect Wallet";

    /// <summary>Instruction heading above WalletConnect QR codes.</summary>
    public string ScanQrCode { get; init; } = "Scan QR Code with Mobile Wallet";

    /// <summary>Label for installing a wallet extension or app.</summary>
    public string GetWallet { get; init; } = "Get Wallet";

    /// <summary>Label for installed browser extension badge.</summary>
    public string ExtensionAvailable { get; init; } = "Extension";

    /// <summary>Label for QR pairing support badge.</summary>
    public string QrSupported { get; init; } = "QR Code";

    /// <summary>Button text to copy a full address to the clipboard.</summary>
    public string CopyAddress { get; init; } = "Copy";

    /// <summary>Feedback text displayed after an address is copied.</summary>
    public string Copied { get; init; } = "Copied";

    /// <summary>Accessible hint for opening an explorer link.</summary>
    public string ViewOnExplorer { get; init; } = "View on Explorer";

    /// <summary>Fallback text displayed when an NFT image fails to load or has no URL.</summary>
    public string NftFallback { get; init; } = "NFT Artwork Unavailable";

    /// <summary>Label for available token balance.</summary>
    public string Balance { get; init; } = "Balance";

    /// <summary>Quick-fill maximum balance button text.</summary>
    public string Max { get; init; } = "MAX";

    /// <summary>Placeholder for token selection trigger.</summary>
    public string SelectToken { get; init; } = "Select Token";

    /// <summary>Placeholder for token dropdown search input.</summary>
    public string SearchTokens { get; init; } = "Search token name or symbol...";

    /// <summary>Input pane heading in <see cref="Web3Swap"/>.</summary>
    public string From { get; init; } = "From";

    /// <summary>Output pane heading in <see cref="Web3Swap"/>.</summary>
    public string To { get; init; } = "To";

    /// <summary>Swap action button label.</summary>
    public string Swap { get; init; } = "Swap";

    /// <summary>Swap in-progress label.</summary>
    public string Swapping { get; init; } = "Swapping...";

    /// <summary>Quote exchange rate label.</summary>
    public string ExchangeRate { get; init; } = "Rate";

    /// <summary>Quote price impact label.</summary>
    public string PriceImpact { get; init; } = "Price Impact";

    /// <summary>Estimated network gas fee label.</summary>
    public string EstimatedGas { get; init; } = "Estimated Gas";

    /// <summary>Slippage tolerance label.</summary>
    public string Slippage { get; init; } = "Slippage";

    /// <summary>Pay button label in <see cref="Web3PayPanel"/>.</summary>
    public string PayNow { get; init; } = "Pay Now";

    /// <summary>Cancel button label in <see cref="Web3PayPanel"/>.</summary>
    public string Cancel { get; init; } = "Cancel";

    /// <summary>Payment status text while pending.</summary>
    public string PaymentPending { get; init; } = "Confirming Payment...";

    /// <summary>Payment status text after confirmation.</summary>
    public string PaymentConfirmed { get; init; } = "Payment Confirmed";

    /// <summary>Payment status text after failure.</summary>
    public string PaymentFailed { get; init; } = "Payment Failed";

    /// <summary>Recipient address heading in <see cref="Web3PayPanel"/>.</summary>
    public string Recipient { get; init; } = "Recipient";

    /// <summary>Network selector heading in <see cref="Web3PayPanel"/>.</summary>
    public string Network { get; init; } = "Network";

    /// <summary>English (United States) default locale.</summary>
    public static Web3Locale EnUS { get; } = new();

    /// <summary>Simplified Chinese (<c>zh-CN</c>) locale preset.</summary>
    public static Web3Locale ZhCN { get; } = new()
    {
        Code = "zh-CN",
        ConnectWallet = "连接钱包",
        Connecting = "连接中...",
        Disconnect = "断开连接",
        SwitchChain = "切换网络",
        SelectWallet = "选择钱包",
        ScanQrCode = "使用手机钱包扫码连接",
        GetWallet = "获取钱包",
        ExtensionAvailable = "插件",
        QrSupported = "扫码",
        CopyAddress = "复制",
        Copied = "已复制",
        ViewOnExplorer = "在区块浏览器查看",
        NftFallback = "NFT 图片暂不可用",
        Balance = "余额",
        Max = "最大",
        SelectToken = "选择代币",
        SearchTokens = "搜索代币名称或符号...",
        From = "支付",
        To = "获得",
        Swap = "兑换",
        Swapping = "兑换中...",
        ExchangeRate = "汇率",
        PriceImpact = "价格影响",
        EstimatedGas = "预估 Gas",
        Slippage = "滑点容差",
        PayNow = "立即支付",
        Cancel = "取消",
        PaymentPending = "支付确认中...",
        PaymentConfirmed = "支付已确认",
        PaymentFailed = "支付失败",
        Recipient = "收款地址",
        Network = "网络"
    };

    /// <summary>Resolves the closest built-in <see cref="Web3Locale"/> preset for a BCP-47 <paramref name="culture"/> tag.</summary>
    public static Web3Locale FromCulture(string? culture)
    {
        if (string.IsNullOrWhiteSpace(culture))
        {
            return EnUS;
        }

        var span = culture.AsSpan().Trim();
        var sep = span.IndexOfAny('-', '_');
        var primary = sep >= 0 ? span[..sep] : span;
        return primary.Equals("zh", StringComparison.OrdinalIgnoreCase) ? ZhCN : EnUS;
    }
}
