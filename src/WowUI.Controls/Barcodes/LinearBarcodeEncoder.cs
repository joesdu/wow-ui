using System.Globalization;
using System.Text;

namespace WowUI.Controls;

/// <summary>Supported 1D and 2D barcode symbologies.</summary>
public enum BarcodeSymbology : byte
{
    Code128 = 0,
    Code39 = 1,
    Ean13 = 2,
    Ean8 = 3,
    UpcA = 4,
    Itf = 5,
    Codabar = 6,
    DataMatrix = 7,
    QrCode = 8
}

/// <summary>Rendering orientation for 1D and 2D barcodes.</summary>
public enum BarcodeOrientation : byte
{
    Horizontal = 0,
    Vertical = 1
}

/// <summary>Human-readable caption placement relative to barcode bars/modules.</summary>
public enum BarcodeTextPosition : byte
{
    None = 0,
    Bottom = 1,
    Top = 2
}

/// <summary>Configuration options for <see cref="BarcodeEncoder"/>.</summary>
public sealed record BarcodeEncodeOptions(
    BarcodeSymbology Symbology = BarcodeSymbology.Code128,
    int QuietZoneModules = 4,
    bool IncludeChecksum = false,
    int WideToNarrowRatio = 3,
    BarcodeOrientation Orientation = BarcodeOrientation.Horizontal,
    bool ShowText = true,
    BarcodeTextPosition TextPosition = BarcodeTextPosition.Bottom);

/// <summary>
/// Pure-managed, zero-dependency 1D barcode encoder implementing ISO/IEC 15417 (Code 128 Auto A/B/C),
/// ISO/IEC 16388 (Code 39 + optional Mod-43), ISO/IEC 15420 / GS1 (EAN-13, EAN-8, UPC-A),
/// ISO/IEC 16390 (ITF / Interleaved 2 of 5), and ANSI/AIM BC3 (Codabar).
/// </summary>
public static class LinearBarcodeEncoder
{
    // ISO/IEC 15417 Code 128 bar/space width patterns for values 0..106 (106 = 7-element Stop pattern "2331112")
    private static readonly string[] Code128Patterns =
    [
        "212222", "222122", "222221", "121223", "121322", "131222", "122213", "122312", "132212", "221213",
        "221312", "231212", "112232", "122132", "122231", "113222", "123122", "123221", "223211", "221132",
        "221231", "213212", "223112", "312131", "311222", "321122", "321221", "312212", "322112", "322211",
        "212123", "212321", "232121", "111323", "131123", "131321", "112313", "132113", "132311", "211313",
        "231113", "231311", "112133", "112331", "132131", "113123", "113321", "133121", "313121", "211331",
        "231131", "213113", "213311", "213131", "311123", "311321", "331121", "312113", "312311", "332111",
        "314111", "221411", "431111", "111224", "111422", "121124", "121421", "141122", "141221", "112214",
        "112412", "122114", "122411", "142112", "142211", "241211", "221114", "413111", "241112", "134111",
        "111242", "121142", "121241", "114212", "124112", "124211", "411212", "421112", "421211", "212141",
        "214121", "412121", "111143", "111341", "131141", "114113", "114311", "411113", "411311", "113141",
        "114131", "311141", "411131", "211412", "211214", "211232", "2331112"
    ];

    private const string Code39Alphabet = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ-. $/+%";

    // 9-element wide(1)/narrow(0) masks for Code 39 characters 0..42 + '*'
    private static readonly ushort[] Code39Patterns =
    [
        0b000110100, 0b100100001, 0b001100001, 0b101100000, 0b000110001, 0b100110000, 0b001110000, 0b000100101, 0b100100100, 0b001100100, // 0-9
        0b100001001, 0b001001001, 0b101001000, 0b000011001, 0b100011000, 0b001011000, 0b000001101, 0b100001100, 0b001001100, 0b000011100, // A-J
        0b100000011, 0b001000011, 0b101000010, 0b000010011, 0b100010010, 0b001010010, 0b000000111, 0b100000110, 0b001000110, 0b000010110, // K-T
        0b110000001, 0b011000001, 0b111000000, 0b010010001, 0b110010000, 0b011010000, 0b010000101, 0b110000100, 0b011000100,             // U-2(W..Z,-..)
        0b010101000, 0b010100010, 0b010001010, 0b000101010 // $ / + %
    ];
    private const ushort Code39StarPattern = 0b010010100;

    // EAN / UPC 7-bit L, G, R encodings for digits 0..9
    private static readonly string[] EanLeftOddL = ["0001101", "0011001", "0010011", "0111101", "0100011", "0110001", "0101111", "0111011", "0110111", "0001011"];
    private static readonly string[] EanLeftEvenG = ["0100111", "0110011", "0011011", "0100001", "0011101", "0111001", "0000101", "0010001", "0001001", "0010111"];
    private static readonly string[] EanRightR = ["1110010", "1100110", "1101100", "1000010", "1011100", "1001110", "1010000", "1000100", "1001000", "1110100"];
    private static readonly string[] Ean13ParityTable = ["LLLLLL", "LLGLGG", "LLGGLG", "LLGGGL", "LGLLGG", "LGGLLG", "LGGGLL", "LGLGLG", "LGLGGL", "LGGLGL"];

    // ITF 5-element width weights (0=narrow, 1=wide) for digits 0..9
    private static readonly string[] ItfDigitWeights = ["00110", "10001", "01001", "11000", "00101", "10100", "01100", "00011", "10010", "01010"];

    private const string CodabarAlphabet = "0123456789-$:/.+ABCD";
    private static readonly string[] CodabarPatterns =
    [
        "0000011", "0000110", "0001001", "1100000", "0010010", "1000010", "0100001", "0100100", "0110000", "1001000",
        "0001100", "0011000", "1000101", "1010001", "1010100", "0010101",
        "0011010", "0101001", "0001011", "0001110"
    ];

    /// <summary>Computes the standard GS1 Modulo-10 check digit for numeric EAN/UPC/GTIN/ITF payloads.</summary>
    public static char ComputeGs1Mod10CheckDigit(ReadOnlySpan<char> digits)
    {
        var sum = 0;
        var weight3 = true;
        for (var i = digits.Length - 1; i >= 0; i--)
        {
            var d = digits[i] - '0';
            sum += weight3 ? d * 3 : d;
            weight3 = !weight3;
        }
        var mod = sum % 10;
        var check = mod == 0 ? 0 : 10 - mod;
        return (char)('0' + check);
    }

    /// <summary>Verifies whether <paramref name="digitsWithCheck"/> ends with a valid GS1 Modulo-10 check digit.</summary>
    public static bool VerifyGs1Mod10(ReadOnlySpan<char> digitsWithCheck)
    {
        if (digitsWithCheck.Length < 2) return false;
        for (var i = 0; i < digitsWithCheck.Length; i++)
        {
            if (digitsWithCheck[i] is < '0' or > '9') return false;
        }
        return ComputeGs1Mod10CheckDigit(digitsWithCheck[..^1]) == digitsWithCheck[^1];
    }

    public static bool TryEncodeCode128(string? text, out bool[] bars, out string normalizedText, out string? error)
    {
        normalizedText = text ?? string.Empty;
        if (string.IsNullOrEmpty(text))
        {
            bars = [];
            error = "Code 128 payload cannot be empty.";
            return false;
        }

        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] > 127)
            {
                bars = [];
                error = $"Code 128 supports ASCII 0..127; unsupported character U+{(int)text[i]:X4} at index {i}.";
                return false;
            }
        }

        var codes = new List<int>(text.Length + 4);
        var pos = 0;
        char activeSet;
        var leadingDigits = CountConsecutiveDigits(text, 0);
        if (leadingDigits >= 4 || (leadingDigits == text.Length && leadingDigits >= 2 && leadingDigits % 2 == 0))
        {
            activeSet = 'C';
            codes.Add(105); // Start C
        }
        else if (NeedsCodeSetA(text[0]))
        {
            activeSet = 'A';
            codes.Add(103); // Start A
        }
        else
        {
            activeSet = 'B';
            codes.Add(104); // Start B
        }

        while (pos < text.Length)
        {
            var runDigits = CountConsecutiveDigits(text, pos);
            if (activeSet == 'C')
            {
                if (runDigits >= 2)
                {
                    var pairVal = ((text[pos] - '0') * 10) + (text[pos + 1] - '0');
                    codes.Add(pairVal);
                    pos += 2;
                    continue;
                }
                if (NeedsCodeSetA(text[pos]))
                {
                    codes.Add(101); // Switch to A
                    activeSet = 'A';
                }
                else
                {
                    codes.Add(100); // Switch to B
                    activeSet = 'B';
                }
            }

            if (runDigits >= 4 && activeSet != 'C')
            {
                if (runDigits % 2 == 1)
                {
                    // Encode one char in current set so remaining digit run is even
                    codes.Add(EncodeSingleAb(text[pos], activeSet));
                    pos++;
                }
                codes.Add(99); // Switch to C
                activeSet = 'C';
                continue;
            }

            if (activeSet == 'B' && NeedsCodeSetA(text[pos]))
            {
                codes.Add(101); // Code A
                activeSet = 'A';
            }
            else if (activeSet == 'A' && text[pos] >= 96)
            {
                codes.Add(100); // Code B
                activeSet = 'B';
            }

            codes.Add(EncodeSingleAb(text[pos], activeSet));
            pos++;
        }

        var checksum = codes[0];
        for (var i = 1; i < codes.Count; i++)
        {
            checksum += i * codes[i];
        }
        codes.Add(checksum % 103);
        codes.Add(106); // Stop

        var modules = new List<bool>(codes.Count * 11 + 2);
        for (var i = 0; i < codes.Count; i++)
        {
            var pat = Code128Patterns[codes[i]];
            var isBar = true;
            for (var p = 0; p < pat.Length; p++)
            {
                var w = pat[p] - '0';
                for (var k = 0; k < w; k++) modules.Add(isBar);
                isBar = !isBar;
            }
        }

        bars = modules.ToArray();
        error = null;
        return true;
    }

    public static bool TryEncodeCode39(
        string? text,
        bool includeMod43Checksum,
        int wideRatio,
        out bool[] bars,
        out string normalizedText,
        out string? error)
    {
        if (string.IsNullOrEmpty(text))
        {
            bars = [];
            normalizedText = string.Empty;
            error = "Code 39 payload cannot be empty.";
            return false;
        }

        var upper = text.ToUpperInvariant().Trim('*');
        if (upper.Length == 0)
        {
            bars = [];
            normalizedText = string.Empty;
            error = "Code 39 payload must contain at least one non-delimiter character.";
            return false;
        }

        var sum = 0;
        for (var i = 0; i < upper.Length; i++)
        {
            var idx = Code39Alphabet.IndexOf(upper[i], StringComparison.Ordinal);
            if (idx < 0)
            {
                bars = [];
                normalizedText = upper;
                error = $"Character '{upper[i]}' is not valid in Code 39 (allowed: 0-9, A-Z, - . space $ / + %).";
                return false;
            }
            sum += idx;
        }

        var full = includeMod43Checksum ? upper + Code39Alphabet[sum % 43] : upper;
        normalizedText = $"*{full}*";
        var wide = Math.Clamp(wideRatio, 2, 3);

        var modules = new List<bool>(normalizedText.Length * (6 + (3 * wide) + 1));
        for (var i = 0; i < normalizedText.Length; i++)
        {
            if (i > 0) modules.Add(false); // Inter-character narrow space
            var ch = normalizedText[i];
            var mask = ch == '*' ? Code39StarPattern : Code39Patterns[Code39Alphabet.IndexOf(ch, StringComparison.Ordinal)];
            var isBar = true;
            for (var bit = 8; bit >= 0; bit--)
            {
                var w = ((mask >> bit) & 1) != 0 ? wide : 1;
                for (var k = 0; k < w; k++) modules.Add(isBar);
                isBar = !isBar;
            }
        }

        bars = modules.ToArray();
        error = null;
        return true;
    }

    public static bool TryEncodeEan13(string? digits, out bool[] bars, out string normalizedText, out string? error)
    {
        if (!TryNormalizeFixedDigits(digits, 12, 13, "EAN-13", out normalizedText, out error))
        {
            bars = [];
            return false;
        }

        var firstDigit = normalizedText[0] - '0';
        var parity = Ean13ParityTable[firstDigit];
        var sb = new StringBuilder(95);
        sb.Append("101");
        for (var i = 0; i < 6; i++)
        {
            var d = normalizedText[i + 1] - '0';
            sb.Append(parity[i] == 'L' ? EanLeftOddL[d] : EanLeftEvenG[d]);
        }
        sb.Append("01010");
        for (var i = 0; i < 6; i++)
        {
            var d = normalizedText[i + 7] - '0';
            sb.Append(EanRightR[d]);
        }
        sb.Append("101");

        bars = BitStringToBoolArray(sb);
        return true;
    }

    public static bool TryEncodeEan8(string? digits, out bool[] bars, out string normalizedText, out string? error)
    {
        if (!TryNormalizeFixedDigits(digits, 7, 8, "EAN-8", out normalizedText, out error))
        {
            bars = [];
            return false;
        }

        var sb = new StringBuilder(67);
        sb.Append("101");
        for (var i = 0; i < 4; i++) sb.Append(EanLeftOddL[normalizedText[i] - '0']);
        sb.Append("01010");
        for (var i = 4; i < 8; i++) sb.Append(EanRightR[normalizedText[i] - '0']);
        sb.Append("101");

        bars = BitStringToBoolArray(sb);
        return true;
    }

    public static bool TryEncodeUpcA(string? digits, out bool[] bars, out string normalizedText, out string? error)
    {
        if (!TryNormalizeFixedDigits(digits, 11, 12, "UPC-A", out normalizedText, out error))
        {
            bars = [];
            return false;
        }

        var sb = new StringBuilder(95);
        sb.Append("101");
        for (var i = 0; i < 6; i++) sb.Append(EanLeftOddL[normalizedText[i] - '0']);
        sb.Append("01010");
        for (var i = 6; i < 12; i++) sb.Append(EanRightR[normalizedText[i] - '0']);
        sb.Append("101");

        bars = BitStringToBoolArray(sb);
        return true;
    }

    public static bool TryEncodeItf(
        string? digits,
        bool includeMod10Checksum,
        int wideRatio,
        out bool[] bars,
        out string normalizedText,
        out string? error)
    {
        if (string.IsNullOrWhiteSpace(digits))
        {
            bars = [];
            normalizedText = string.Empty;
            error = "ITF payload cannot be empty.";
            return false;
        }

        var trimmed = digits.Trim();
        for (var i = 0; i < trimmed.Length; i++)
        {
            if (trimmed[i] is < '0' or > '9')
            {
                bars = [];
                normalizedText = trimmed;
                error = $"ITF requires numeric digits 0-9; found '{trimmed[i]}'.";
                return false;
            }
        }

        var working = includeMod10Checksum ? trimmed + ComputeGs1Mod10CheckDigit(trimmed) : trimmed;
        if (working.Length % 2 == 1)
        {
            working = "0" + working;
        }
        normalizedText = working;

        var wide = Math.Clamp(wideRatio, 2, 3);
        var modules = new List<bool>(8 + (working.Length * (3 + 2 * wide)));
        // Start: narrow bar, narrow space, narrow bar, narrow space (1010)
        modules.AddRange([true, false, true, false]);

        for (var i = 0; i < working.Length; i += 2)
        {
            var barPat = ItfDigitWeights[working[i] - '0'];
            var spacePat = ItfDigitWeights[working[i + 1] - '0'];
            for (var e = 0; e < 5; e++)
            {
                var bw = barPat[e] == '1' ? wide : 1;
                var sw = spacePat[e] == '1' ? wide : 1;
                for (var k = 0; k < bw; k++) modules.Add(true);
                for (var k = 0; k < sw; k++) modules.Add(false);
            }
        }

        // Stop: wide bar, narrow space, narrow bar
        for (var k = 0; k < wide; k++) modules.Add(true);
        modules.Add(false);
        modules.Add(true);

        bars = modules.ToArray();
        error = null;
        return true;
    }

    public static bool TryEncodeCodabar(
        string? text,
        int wideRatio,
        out bool[] bars,
        out string normalizedText,
        out string? error)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            bars = [];
            normalizedText = string.Empty;
            error = "Codabar payload cannot be empty.";
            return false;
        }

        var upper = text.Trim().ToUpperInvariant();
        var hasStart = upper[0] is 'A' or 'B' or 'C' or 'D';
        var hasStop = upper.Length > 1 && upper[^1] is 'A' or 'B' or 'C' or 'D';
        if (!hasStart && !hasStop)
        {
            upper = $"A{upper}A";
        }
        else if (!hasStart || !hasStop)
        {
            bars = [];
            normalizedText = upper;
            error = "Codabar must either specify both Start and Stop symbols (A/B/C/D) or omit both.";
            return false;
        }

        for (var i = 1; i < upper.Length - 1; i++)
        {
            var idx = CodabarAlphabet.IndexOf(upper[i], StringComparison.Ordinal);
            if (idx is < 0 or >= 16)
            {
                bars = [];
                normalizedText = upper;
                error = $"Character '{upper[i]}' is not valid inside Codabar data body (allowed: 0-9 - $ : / . +).";
                return false;
            }
        }

        normalizedText = upper;
        var wide = Math.Clamp(wideRatio, 2, 3);
        var modules = new List<bool>(upper.Length * 12);

        for (var i = 0; i < upper.Length; i++)
        {
            if (i > 0) modules.Add(false); // Narrow inter-character space
            var pat = CodabarPatterns[CodabarAlphabet.IndexOf(upper[i], StringComparison.Ordinal)];
            var isBar = true;
            for (var p = 0; p < 7; p++)
            {
                var w = pat[p] == '1' ? wide : 1;
                for (var k = 0; k < w; k++) modules.Add(isBar);
                isBar = !isBar;
            }
        }

        bars = modules.ToArray();
        error = null;
        return true;
    }

    private static bool TryNormalizeFixedDigits(
        string? raw,
        int lenWithoutCheck,
        int lenWithCheck,
        string label,
        out string normalized,
        out string? error)
    {
        normalized = raw?.Trim() ?? string.Empty;
        if (normalized.Length != lenWithoutCheck && normalized.Length != lenWithCheck)
        {
            error = string.Create(CultureInfo.InvariantCulture, $"{label} requires {lenWithoutCheck} digits (or {lenWithCheck} digits with check digit), got {normalized.Length}.");
            return false;
        }

        for (var i = 0; i < normalized.Length; i++)
        {
            if (normalized[i] is < '0' or > '9')
            {
                error = $"{label} allows digits 0-9 only; found '{normalized[i]}'.";
                return false;
            }
        }

        if (normalized.Length == lenWithoutCheck)
        {
            normalized += ComputeGs1Mod10CheckDigit(normalized);
            error = null;
            return true;
        }

        var expected = ComputeGs1Mod10CheckDigit(normalized.AsSpan(0, lenWithoutCheck));
        if (normalized[^1] != expected)
        {
            error = $"{label} check digit mismatch: expected '{expected}', got '{normalized[^1]}'.";
            return false;
        }

        error = null;
        return true;
    }

    private static bool[] BitStringToBoolArray(StringBuilder sb)
    {
        var arr = new bool[sb.Length];
        for (var i = 0; i < sb.Length; i++) arr[i] = sb[i] == '1';
        return arr;
    }

    private static int CountConsecutiveDigits(string s, int start)
    {
        var c = 0;
        while (start + c < s.Length && s[start + c] is >= '0' and <= '9') c++;
        return c;
    }

    private static bool NeedsCodeSetA(char ch) => ch < 32;

    private static int EncodeSingleAb(char ch, char set)
        => set == 'A'
            ? (ch < 32 ? ch + 64 : ch - 32)
            : (ch - 32);
}
