using System.Globalization;
using System.Numerics;
using System.Text;

namespace WowUI.AntDesign.Web3;

/// <summary>
/// Deterministic, zero-reflection, AOT-safe formatting utilities for multi-chain addresses,
/// exact <see cref="BigInteger"/> token balances, fiat conversions, explorer URLs, and payment URIs.
/// </summary>
public static class Web3Formatting
{
    /// <summary>
    /// Truncates a blockchain address with middle ellipsis (e.g. <c>0x71C7...976F</c>),
    /// preserving short addresses unmodified. Supports EVM, Solana Base58, Bitcoin Bech32/Base58, TON, Sui, and TRON formats.
    /// </summary>
    public static string FormatAddress(string? address, int headChars = 6, int tailChars = 4)
    {
        if (string.IsNullOrWhiteSpace(address))
        {
            return string.Empty;
        }

        var trimmed = address.Trim();
        var head = Math.Max(0, headChars);
        var tail = Math.Max(0, tailChars);
        if (head == 0 && tail == 0)
        {
            return trimmed;
        }

        if (trimmed.Length <= head + tail + 3)
        {
            return trimmed;
        }

        var span = trimmed.AsSpan();
        return string.Concat(span.Slice(0, head), "...", span.Slice(span.Length - tail));
    }

    /// <summary>
    /// Formats a raw base-unit <see cref="BigInteger"/> balance (Wei, Lamports, Satoshis, etc.) into an exact decimal
    /// string using <see cref="BigInteger.DivRem(BigInteger, BigInteger)"/> without floating-point rounding drift.
    /// </summary>
    public static string FormatTokenAmount(
        BigInteger rawValue,
        int decimals,
        int fixedDecimals = 4,
        bool trimTrailingZeros = true)
    {
        var safeDecimals = Math.Max(0, decimals);
        var safeFixed = Math.Max(0, fixedDecimals);
        var isNegative = rawValue.Sign < 0;
        var absValue = BigInteger.Abs(rawValue);

        if (safeDecimals == 0)
        {
            var intPart = absValue.ToString(CultureInfo.InvariantCulture);
            if (!trimTrailingZeros && safeFixed > 0)
            {
                var zeros = new string('0', safeFixed);
                return isNegative && !absValue.IsZero ? $"-{intPart}.{zeros}" : $"{intPart}.{zeros}";
            }
            return isNegative && !absValue.IsZero ? $"-{intPart}" : intPart;
        }

        var divisor = Pow10(safeDecimals);
        var (whole, remainder) = BigInteger.DivRem(absValue, divisor);
        var wholeText = whole.ToString(CultureInfo.InvariantCulture);

        if (safeFixed == 0)
        {
            return isNegative && !whole.IsZero ? $"-{wholeText}" : wholeText;
        }

        var remainderText = remainder.ToString(CultureInfo.InvariantCulture);
        if (remainderText.Length < safeDecimals)
        {
            remainderText = remainderText.PadLeft(safeDecimals, '0');
        }

        string fracText;
        if (safeFixed < safeDecimals)
        {
            fracText = remainderText.Substring(0, safeFixed);
        }
        else if (safeFixed > safeDecimals)
        {
            fracText = remainderText.PadRight(safeFixed, '0');
        }
        else
        {
            fracText = remainderText;
        }

        if (trimTrailingZeros)
        {
            fracText = fracText.TrimEnd('0');
        }

        var hasNonZero = !whole.IsZero || HasNonZeroDigit(fracText);
        var prefix = isNegative && hasNonZero ? "-" : string.Empty;
        return fracText.Length == 0
            ? $"{prefix}{wholeText}"
            : $"{prefix}{wholeText}.{fracText}";
    }

    /// <summary>
    /// Converts a raw <see cref="BigInteger"/> token balance into a <see cref="decimal"/> whole-token quantity
    /// using exact <see cref="BigInteger.DivRem(BigInteger, BigInteger)"/> splitting.
    /// </summary>
    public static decimal ToDecimalAmount(BigInteger rawValue, int decimals)
    {
        if (rawValue.IsZero)
        {
            return 0m;
        }

        var safeDecimals = Math.Max(0, decimals);
        var isNegative = rawValue.Sign < 0;
        var absValue = BigInteger.Abs(rawValue);

        if (safeDecimals == 0)
        {
            var clamped = ClampBigIntegerToDecimal(absValue);
            return isNegative ? -clamped : clamped;
        }

        var divisor = Pow10(safeDecimals);
        var (whole, remainder) = BigInteger.DivRem(absValue, divisor);

        // Preserve up to 18 fractional digits cleanly inside System.Decimal's 28-29 digit precision.
        var fracStr = remainder.ToString(CultureInfo.InvariantCulture).PadLeft(safeDecimals, '0');
        var keepDigits = Math.Min(safeDecimals, 18);
        var truncatedFrac = fracStr.Substring(0, keepDigits);

        var combinedText = string.Concat(
            isNegative ? "-" : string.Empty,
            whole.ToString(CultureInfo.InvariantCulture),
            ".",
            truncatedFrac);

        if (decimal.TryParse(combinedText, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed))
        {
            return parsed;
        }

        var fallback = ClampBigIntegerToDecimal(whole);
        return isNegative ? -fallback : fallback;
    }

    /// <summary>
    /// Converts a <see cref="decimal"/> token amount into an exact base-unit <see cref="BigInteger"/> scaled by <c>10^decimals</c>.
    /// </summary>
    public static BigInteger FromDecimalAmount(decimal amount, int decimals)
    {
        if (amount == 0m)
        {
            return BigInteger.Zero;
        }

        var safeDecimals = Math.Max(0, decimals);
        var isNegative = amount < 0m;
        var absText = Math.Abs(amount).ToString("0.############################", CultureInfo.InvariantCulture);
        var dot = absText.IndexOf('.');

        string wholePart;
        string fracPart;
        if (dot >= 0)
        {
            wholePart = absText.Substring(0, dot);
            fracPart = absText.Substring(dot + 1);
        }
        else
        {
            wholePart = absText;
            fracPart = string.Empty;
        }

        if (fracPart.Length > safeDecimals)
        {
            fracPart = fracPart.Substring(0, safeDecimals);
        }
        else if (fracPart.Length < safeDecimals)
        {
            fracPart = fracPart.PadRight(safeDecimals, '0');
        }

        var digits = string.Concat(wholePart, fracPart).TrimStart('0');
        if (digits.Length == 0)
        {
            return BigInteger.Zero;
        }

        var magnitude = BigInteger.Parse(digits, CultureInfo.InvariantCulture);
        return isNegative ? -magnitude : magnitude;
    }

    /// <summary>
    /// Formats the fiat equivalent of a raw <see cref="BigInteger"/> token balance at <paramref name="fiatUnitPrice"/>.
    /// </summary>
    public static string FormatFiatValue(
        BigInteger rawValue,
        int decimals,
        decimal fiatUnitPrice,
        string currencySymbol = "$")
    {
        var tokenAmount = ToDecimalAmount(rawValue, decimals);
        var fiat = Math.Round(tokenAmount * fiatUnitPrice, 2, MidpointRounding.AwayFromZero);
        var symbol = currencySymbol ?? "$";
        if (fiat < 0m)
        {
            return string.Create(CultureInfo.InvariantCulture, $"-{symbol}{Math.Abs(fiat):N2}");
        }
        return string.Create(CultureInfo.InvariantCulture, $"{symbol}{fiat:N2}");
    }

    /// <summary>
    /// Builds a block explorer URL tailored to <paramref name="chain"/>'s <see cref="Web3ChainFamily"/>
    /// (Etherscan, Polygonscan, Solscan, Mempool.space, Tonviewer, Suiscan, Tronscan).
    /// </summary>
    public static string BuildExplorerUrl(Web3Chain chain, string value, Web3BrowserLinkType type)
    {
        ArgumentNullException.ThrowIfNull(chain);
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var baseUrl = (chain.ExplorerBaseUrl ?? string.Empty).Trim().TrimEnd('/');
        var trimmedValue = value.Trim();
        if (baseUrl.Length == 0)
        {
            return trimmedValue;
        }

        return chain.Family switch
        {
            Web3ChainFamily.Solana => type switch
            {
                Web3BrowserLinkType.Transaction => $"{baseUrl}/tx/{trimmedValue}",
                Web3BrowserLinkType.Token => $"{baseUrl}/token/{trimmedValue}",
                _ => $"{baseUrl}/account/{trimmedValue}"
            },
            Web3ChainFamily.Bitcoin => type switch
            {
                Web3BrowserLinkType.Transaction => $"{baseUrl}/tx/{trimmedValue}",
                _ => $"{baseUrl}/address/{trimmedValue}"
            },
            Web3ChainFamily.Ton => type switch
            {
                Web3BrowserLinkType.Transaction => $"{baseUrl}/transaction/{trimmedValue}",
                _ => $"{baseUrl}/{trimmedValue}"
            },
            Web3ChainFamily.Sui => type switch
            {
                Web3BrowserLinkType.Transaction => $"{baseUrl}/tx/{trimmedValue}",
                Web3BrowserLinkType.Token => $"{baseUrl}/coin/{trimmedValue}",
                _ => $"{baseUrl}/account/{trimmedValue}"
            },
            Web3ChainFamily.Tron => type switch
            {
                Web3BrowserLinkType.Transaction => $"{baseUrl}/transaction/{trimmedValue}",
                Web3BrowserLinkType.Token => $"{baseUrl}/token20/{trimmedValue}",
                _ => $"{baseUrl}/address/{trimmedValue}"
            },
            _ => type switch
            {
                Web3BrowserLinkType.Transaction => $"{baseUrl}/tx/{trimmedValue}",
                Web3BrowserLinkType.Token => $"{baseUrl}/token/{trimmedValue}",
                _ => $"{baseUrl}/address/{trimmedValue}"
            }
        };
    }

    /// <summary>
    /// Builds a deterministic multi-chain payment URI (EIP-681, Solana Pay, BIP-21, TON transfer, Sui, or TRON)
    /// suitable for QR code encoding in <see cref="Web3PayPanel"/>.
    /// </summary>
    public static string BuildPaymentUri(Web3PaymentRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var inv = CultureInfo.InvariantCulture;
        var recipient = request.RecipientAddress?.Trim() ?? string.Empty;
        var amountText = request.Amount.ToString("0.########", inv);
        var sb = new StringBuilder(128);

        switch (request.Chain.Family)
        {
            case Web3ChainFamily.Solana:
                sb.Append("solana:").Append(recipient).Append("?amount=").Append(amountText);
                if (!string.IsNullOrWhiteSpace(request.Token.ContractAddress))
                {
                    sb.Append("&spl-token=").Append(request.Token.ContractAddress);
                }
                else
                {
                    sb.Append("&token=").Append(request.Token.Symbol);
                }
                break;

            case Web3ChainFamily.Bitcoin:
                sb.Append("bitcoin:").Append(recipient).Append("?amount=").Append(amountText);
                break;

            case Web3ChainFamily.Ton:
                var nanoAmount = FromDecimalAmount(request.Amount, request.Token.Decimals);
                sb.Append("ton://transfer/").Append(recipient)
                  .Append("?amount=").Append(nanoAmount.ToString(inv));
                break;

            case Web3ChainFamily.Sui:
                sb.Append("sui:").Append(recipient)
                  .Append("?amount=").Append(amountText)
                  .Append("&coin=").Append(request.Token.Symbol);
                break;

            case Web3ChainFamily.Tron:
                sb.Append("tron:").Append(recipient)
                  .Append("?amount=").Append(amountText)
                  .Append("&token=").Append(request.Token.Symbol);
                break;

            default:
                sb.Append("ethereum:").Append(recipient)
                  .Append('@').Append(request.Chain.Id.ToString(inv))
                  .Append("?value=").Append(amountText)
                  .Append("&token=").Append(request.Token.Symbol);
                break;
        }

        if (!string.IsNullOrWhiteSpace(request.Memo))
        {
            sb.Append("&memo=").Append(Uri.EscapeDataString(request.Memo.Trim()));
        }

        return sb.ToString();
    }

    private static BigInteger Pow10(int exponent) => BigInteger.Pow(10, exponent);

    private static bool HasNonZeroDigit(string text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] != '0')
            {
                return true;
            }
        }
        return false;
    }

    private static decimal ClampBigIntegerToDecimal(BigInteger value)
    {
        var max = new BigInteger(decimal.MaxValue);
        return value >= max ? decimal.MaxValue : (decimal)value;
    }
}
