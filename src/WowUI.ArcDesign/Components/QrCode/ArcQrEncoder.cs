using System.Text;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>ISO/IEC 18004 Reed-Solomon error correction level for <see cref="ArcQrCode"/>.</summary>
public enum ArcQrErrorLevel : byte
{
    /// <summary>~7% codeword recovery capacity.</summary>
    L = 0,

    /// <summary>~15% codeword recovery capacity (default).</summary>
    M = 1,

    /// <summary>~25% codeword recovery capacity.</summary>
    Q = 2,

    /// <summary>~30% codeword recovery capacity.</summary>
    H = 3
}

/// <summary>Immutable ISO/IEC 18004 QR module matrix produced by <see cref="ArcQrEncoder"/>.</summary>
public sealed class ArcQrMatrix
{
    private readonly bool[] _modules;

    internal ArcQrMatrix(int version, int size, bool[] modules)
    {
        Version = version;
        Size = size;
        _modules = modules;
    }

    /// <summary>ISO/IEC 18004 symbol version (<c>1..10</c>).</summary>
    public int Version { get; }

    /// <summary>Matrix side length in modules (<c>17 + 4 * Version</c>).</summary>
    public int Size { get; }

    /// <summary>Total number of dark modules in the matrix.</summary>
    public int DarkModuleCount
    {
        get
        {
            var count = 0;
            for (var i = 0; i < _modules.Length; i++)
            {
                if (_modules[i]) count++;
            }
            return count;
        }
    }

    /// <summary>Returns <see langword="true"/> when module <c>(x, y)</c> is dark.</summary>
    public bool GetModule(int x, int y)
        => (uint)x < (uint)Size && (uint)y < (uint)Size && _modules[y * Size + x];

    /// <summary>
    /// Builds a single resolution-independent native GPU <see cref="VectorPath"/> of all dark modules
    /// surrounded by <paramref name="quietZoneModules"/>, merging horizontal runs to minimize path verbs.
    /// </summary>
    public VectorPath ToVectorPath(int quietZoneModules = 2)
    {
        var q = Math.Max(0, quietZoneModules);
        var builder = new VectorPathBuilder(Size * Size);

        for (var y = 0; y < Size; y++)
        {
            var rowOffset = y * Size;
            var x = 0;
            while (x < Size)
            {
                if (!_modules[rowOffset + x])
                {
                    x++;
                    continue;
                }

                var runStart = x;
                while (x < Size && _modules[rowOffset + x])
                {
                    x++;
                }

                float left = runStart + q;
                float right = x + q;
                float top = y + q;
                float bottom = top + 1f;

                builder.MoveTo(left, top)
                    .LineTo(right, top)
                    .LineTo(right, bottom)
                    .LineTo(left, bottom)
                    .Close();
            }
        }

        return builder.Build();
    }
}

/// <summary>
/// Pure-C#, zero-dependency, Native AOT safe ISO/IEC 18004 QR Code encoder supporting UTF-8 byte mode,
/// Versions 1–10, Error Correction Levels L/M/Q/H, GF(256) Reed-Solomon ECC, finder/timing/alignment patterns,
/// BCH format/version information, and 8-mask penalty selection.
/// </summary>
public static class ArcQrEncoder
{
    private readonly record struct VersionEcSpec(int TotalCodewords, int EcPerBlock, int NumBlocks);

    // Indexed by [version 1..10, level L=0..H=3]
    private static readonly VersionEcSpec[,] EcTable =
    {
        { default, default, default, default },
        { new(26, 7, 1),   new(26, 10, 1),  new(26, 13, 1),  new(26, 17, 1) },
        { new(44, 10, 1),  new(44, 16, 1),  new(44, 22, 1),  new(44, 28, 1) },
        { new(70, 15, 1),  new(70, 26, 1),  new(70, 18, 2),  new(70, 22, 2) },
        { new(100, 20, 1), new(100, 18, 2), new(100, 26, 2), new(100, 16, 4) },
        { new(134, 26, 1), new(134, 24, 2), new(134, 18, 4), new(134, 22, 4) },
        { new(172, 18, 2), new(172, 16, 4), new(172, 24, 4), new(172, 28, 4) },
        { new(196, 20, 2), new(196, 18, 4), new(196, 18, 6), new(196, 26, 5) },
        { new(242, 24, 2), new(242, 22, 4), new(242, 22, 6), new(242, 26, 6) },
        { new(292, 30, 2), new(292, 22, 5), new(292, 20, 8), new(292, 24, 8) },
        { new(346, 18, 4), new(346, 26, 5), new(346, 24, 8), new(346, 28, 8) }
    };

    private static readonly int[][] AlignmentCenters =
    [
        [],
        [],
        [6, 18],
        [6, 22],
        [6, 26],
        [6, 30],
        [6, 34],
        [6, 22, 38],
        [6, 24, 42],
        [6, 26, 46],
        [6, 28, 50]
    ];

    // ISO/IEC 18004 format indicator bits for L=01, M=00, Q=11, H=10
    private static readonly int[] FormatEcBits = [1, 0, 3, 2];

    /// <summary>Encodes <paramref name="text"/> in UTF-8 byte mode into a deterministic <see cref="ArcQrMatrix"/>.</summary>
    public static ArcQrMatrix Encode(string? text, ArcQrErrorLevel level = ArcQrErrorLevel.M)
    {
        var payload = Encoding.UTF8.GetBytes(text ?? string.Empty);
        var lvl = Math.Clamp((int)level, 0, 3);

        var version = -1;
        for (var v = 1; v <= 10; v++)
        {
            var spec = EcTable[v, lvl];
            var dataBytesCap = spec.TotalCodewords - spec.EcPerBlock * spec.NumBlocks;
            var headerBits = v <= 9 ? 4 + 8 : 4 + 16;
            var neededBytes = (headerBits + payload.Length * 8 + 7) / 8;
            if (neededBytes <= dataBytesCap)
            {
                version = v;
                break;
            }
        }

        if (version < 0)
        {
            // Gracefully fit Version 10 capacity rather than throwing during UI rendering.
            version = 10;
            var maxSpec = EcTable[version, lvl];
            var maxCap = maxSpec.TotalCodewords - maxSpec.EcPerBlock * maxSpec.NumBlocks - 3;
            if (payload.Length > maxCap)
            {
                Array.Resize(ref payload, Math.Max(0, maxCap));
            }
        }

        var ecSpec = EcTable[version, lvl];
        var dataCodewordsCount = ecSpec.TotalCodewords - ecSpec.EcPerBlock * ecSpec.NumBlocks;
        var dataCodewords = BuildByteModeCodewords(payload, version, dataCodewordsCount);
        var allCodewords = AppendReedSolomonAndInterleave(dataCodewords, ecSpec);

        var size = 17 + version * 4;
        var modules = new bool[size * size];
        var isFunction = new bool[size * size];

        DrawFunctionPatterns(modules, isFunction, size, version, lvl);
        DrawCodewords(modules, isFunction, size, allCodewords);

        var bestMask = 0;
        var bestPenalty = int.MaxValue;
        for (var mask = 0; mask < 8; mask++)
        {
            ApplyMask(modules, isFunction, size, mask);
            DrawFormatBits(modules, isFunction, size, lvl, mask);
            var penalty = ComputePenalty(modules, size);
            if (penalty < bestPenalty)
            {
                bestPenalty = penalty;
                bestMask = mask;
            }
            ApplyMask(modules, isFunction, size, mask);
        }

        ApplyMask(modules, isFunction, size, bestMask);
        DrawFormatBits(modules, isFunction, size, lvl, bestMask);

        return new ArcQrMatrix(version, size, modules);
    }

    private static byte[] BuildByteModeCodewords(byte[] payload, int version, int dataCodewordsCount)
    {
        var bits = new List<bool>(dataCodewordsCount * 8);
        AppendBits(bits, 0b0100, 4);
        AppendBits(bits, payload.Length, version <= 9 ? 8 : 16);
        for (var i = 0; i < payload.Length; i++)
        {
            AppendBits(bits, payload[i], 8);
        }

        var capacityBits = dataCodewordsCount * 8;
        var terminator = Math.Min(4, capacityBits - bits.Count);
        AppendBits(bits, 0, terminator);
        while ((bits.Count & 7) != 0)
        {
            bits.Add(false);
        }

        var result = new byte[dataCodewordsCount];
        var byteIdx = 0;
        for (var i = 0; i < bits.Count; i += 8)
        {
            byte b = 0;
            for (var k = 0; k < 8; k++)
            {
                if (bits[i + k]) b |= (byte)(1 << (7 - k));
            }
            result[byteIdx++] = b;
        }

        byte pad = 0xEC;
        while (byteIdx < dataCodewordsCount)
        {
            result[byteIdx++] = pad;
            pad = pad == 0xEC ? (byte)0x11 : (byte)0xEC;
        }

        return result;
    }

    private static void AppendBits(List<bool> bits, int val, int count)
    {
        for (var i = count - 1; i >= 0; i--)
        {
            bits.Add(((val >> i) & 1) != 0);
        }
    }

    private static byte[] AppendReedSolomonAndInterleave(byte[] data, VersionEcSpec spec)
    {
        var numBlocks = spec.NumBlocks;
        var ecLen = spec.EcPerBlock;
        var numShortBlocks = numBlocks - (spec.TotalCodewords % numBlocks);
        var shortBlockTotalLen = spec.TotalCodewords / numBlocks;
        var shortDataLen = shortBlockTotalLen - ecLen;

        var rsDiv = ComputeReedSolomonDivisor(ecLen);
        var dataBlocks = new byte[numBlocks][];
        var ecBlocks = new byte[numBlocks][];

        var offset = 0;
        for (var b = 0; b < numBlocks; b++)
        {
            var len = shortDataLen + (b < numShortBlocks ? 0 : 1);
            var block = new byte[len];
            Array.Copy(data, offset, block, 0, len);
            offset += len;
            dataBlocks[b] = block;
            ecBlocks[b] = ComputeReedSolomonRemainder(block, rsDiv);
        }

        var result = new byte[spec.TotalCodewords];
        var outIdx = 0;
        var maxDataLen = shortDataLen + (numShortBlocks < numBlocks ? 1 : 0);
        for (var i = 0; i < maxDataLen; i++)
        {
            for (var b = 0; b < numBlocks; b++)
            {
                if (i < dataBlocks[b].Length)
                {
                    result[outIdx++] = dataBlocks[b][i];
                }
            }
        }
        for (var i = 0; i < ecLen; i++)
        {
            for (var b = 0; b < numBlocks; b++)
            {
                result[outIdx++] = ecBlocks[b][i];
            }
        }

        return result;
    }

    private static byte[] ComputeReedSolomonDivisor(int degree)
    {
        var result = new byte[degree];
        result[degree - 1] = 1;
        byte root = 1;
        for (var i = 0; i < degree; i++)
        {
            for (var j = 0; j < degree; j++)
            {
                result[j] = GfMul(result[j], root);
                if (j + 1 < degree) result[j] ^= result[j + 1];
            }
            root = GfMul(root, 0x02);
        }
        return result;
    }

    private static byte[] ComputeReedSolomonRemainder(byte[] data, byte[] divisor)
    {
        var rem = new byte[divisor.Length];
        for (var i = 0; i < data.Length; i++)
        {
            var factor = (byte)(data[i] ^ rem[0]);
            Array.Copy(rem, 1, rem, 0, rem.Length - 1);
            rem[^1] = 0;
            for (var j = 0; j < divisor.Length; j++)
            {
                rem[j] ^= GfMul(divisor[j], factor);
            }
        }
        return rem;
    }

    private static byte GfMul(byte x, byte y)
    {
        var z = 0;
        for (var i = 7; i >= 0; i--)
        {
            z = (z << 1) ^ ((z >> 7) * 0x11D);
            z ^= ((y >> i) & 1) * x;
        }
        return (byte)z;
    }

    private static void SetFunctionModule(bool[] modules, bool[] isFunc, int size, int x, int y, bool dark)
    {
        if ((uint)x >= (uint)size || (uint)y >= (uint)size) return;
        modules[y * size + x] = dark;
        isFunc[y * size + x] = true;
    }

    private static void DrawFunctionPatterns(bool[] modules, bool[] isFunc, int size, int version, int lvl)
    {
        // Timing lines
        for (var i = 0; i < size; i++)
        {
            SetFunctionModule(modules, isFunc, size, 6, i, (i & 1) == 0);
            SetFunctionModule(modules, isFunc, size, i, 6, (i & 1) == 0);
        }

        // Three 7x7 finder patterns + 1px white separators
        DrawFinder(modules, isFunc, size, 3, 3);
        DrawFinder(modules, isFunc, size, size - 4, 3);
        DrawFinder(modules, isFunc, size, 3, size - 4);

        // Alignment patterns for V2..V10
        var centers = AlignmentCenters[version];
        for (var i = 0; i < centers.Length; i++)
        {
            for (var j = 0; j < centers.Length; j++)
            {
                if ((i == 0 && j == 0) || (i == 0 && j == centers.Length - 1) || (i == centers.Length - 1 && j == 0))
                {
                    continue;
                }
                DrawAlignment(modules, isFunc, size, centers[i], centers[j]);
            }
        }

        // Reserve format bits (filled per mask) and version bits (V7..V10)
        DrawFormatBits(modules, isFunc, size, lvl, 0);
        if (version >= 7)
        {
            DrawVersionBits(modules, isFunc, size, version);
        }
    }

    private static void DrawFinder(bool[] modules, bool[] isFunc, int size, int cx, int cy)
    {
        for (var dy = -4; dy <= 4; dy++)
        {
            for (var dx = -4; dx <= 4; dx++)
            {
                var dist = Math.Max(Math.Abs(dx), Math.Abs(dy));
                var dark = dist != 2 && dist != 4;
                SetFunctionModule(modules, isFunc, size, cx + dx, cy + dy, dark);
            }
        }
    }

    private static void DrawAlignment(bool[] modules, bool[] isFunc, int size, int cx, int cy)
    {
        for (var dy = -2; dy <= 2; dy++)
        {
            for (var dx = -2; dx <= 2; dx++)
            {
                var dist = Math.Max(Math.Abs(dx), Math.Abs(dy));
                SetFunctionModule(modules, isFunc, size, cx + dx, cy + dy, dist != 1);
            }
        }
    }

    private static void DrawFormatBits(bool[] modules, bool[] isFunc, int size, int lvl, int mask)
    {
        var data = (FormatEcBits[lvl] << 3) | mask;
        var rem = data;
        for (var i = 0; i < 10; i++)
        {
            rem = (rem << 1) ^ ((rem >> 9) * 0x537);
        }
        var bits = ((data << 10) | rem) ^ 0x5412;

        for (var i = 0; i <= 5; i++) SetFunctionModule(modules, isFunc, size, 8, i, ((bits >> i) & 1) != 0);
        SetFunctionModule(modules, isFunc, size, 8, 7, ((bits >> 6) & 1) != 0);
        SetFunctionModule(modules, isFunc, size, 8, 8, ((bits >> 7) & 1) != 0);
        SetFunctionModule(modules, isFunc, size, 7, 8, ((bits >> 8) & 1) != 0);
        for (var i = 9; i < 15; i++) SetFunctionModule(modules, isFunc, size, 14 - i, 8, ((bits >> i) & 1) != 0);

        for (var i = 0; i < 8; i++) SetFunctionModule(modules, isFunc, size, size - 1 - i, 8, ((bits >> i) & 1) != 0);
        for (var i = 8; i < 15; i++) SetFunctionModule(modules, isFunc, size, 8, size - 15 + i, ((bits >> i) & 1) != 0);
        SetFunctionModule(modules, isFunc, size, 8, size - 8, true);
    }

    private static void DrawVersionBits(bool[] modules, bool[] isFunc, int size, int version)
    {
        var rem = version;
        for (var i = 0; i < 12; i++)
        {
            rem = (rem << 1) ^ ((rem >> 11) * 0x1F25);
        }
        var bits = (version << 12) | rem;
        for (var i = 0; i < 18; i++)
        {
            var bit = ((bits >> i) & 1) != 0;
            var a = size - 11 + (i % 3);
            var b = i / 3;
            SetFunctionModule(modules, isFunc, size, a, b, bit);
            SetFunctionModule(modules, isFunc, size, b, a, bit);
        }
    }

    private static void DrawCodewords(bool[] modules, bool[] isFunc, int size, byte[] data)
    {
        var bitIdx = 0;
        var totalBits = data.Length * 8;
        for (var right = size - 1; right >= 1; right -= 2)
        {
            if (right == 6) right = 5;
            for (var vert = 0; vert < size; vert++)
            {
                for (var j = 0; j < 2; j++)
                {
                    var x = right - j;
                    var upward = ((right + 1) & 2) == 0;
                    var y = upward ? size - 1 - vert : vert;
                    if (!isFunc[y * size + x] && bitIdx < totalBits)
                    {
                        modules[y * size + x] = ((data[bitIdx >> 3] >> (7 - (bitIdx & 7))) & 1) != 0;
                        bitIdx++;
                    }
                }
            }
        }
    }

    private static void ApplyMask(bool[] modules, bool[] isFunc, int size, int mask)
    {
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                if (isFunc[y * size + x]) continue;
                var invert = mask switch
                {
                    0 => ((x + y) & 1) == 0,
                    1 => (y & 1) == 0,
                    2 => x % 3 == 0,
                    3 => (x + y) % 3 == 0,
                    4 => ((x / 3 + y / 2) & 1) == 0,
                    5 => (x * y) % 2 + (x * y) % 3 == 0,
                    6 => (((x * y) % 2 + (x * y) % 3) & 1) == 0,
                    7 => (((x + y) % 2 + (x * y) % 3) & 1) == 0,
                    _ => false
                };
                if (invert) modules[y * size + x] = !modules[y * size + x];
            }
        }
    }

    private static int ComputePenalty(bool[] modules, int size)
    {
        var penalty = 0;

        for (var y = 0; y < size; y++)
        {
            var runColor = false;
            var runLen = 0;
            for (var x = 0; x < size; x++)
            {
                var c = modules[y * size + x];
                if (x == 0 || c != runColor)
                {
                    runColor = c;
                    runLen = 1;
                }
                else
                {
                    runLen++;
                    if (runLen == 5) penalty += 3;
                    else if (runLen > 5) penalty++;
                }
            }
        }

        for (var x = 0; x < size; x++)
        {
            var runColor = false;
            var runLen = 0;
            for (var y = 0; y < size; y++)
            {
                var c = modules[y * size + x];
                if (y == 0 || c != runColor)
                {
                    runColor = c;
                    runLen = 1;
                }
                else
                {
                    runLen++;
                    if (runLen == 5) penalty += 3;
                    else if (runLen > 5) penalty++;
                }
            }
        }

        for (var y = 0; y < size - 1; y++)
        {
            for (var x = 0; x < size - 1; x++)
            {
                var c = modules[y * size + x];
                if (c == modules[y * size + x + 1]
                    && c == modules[(y + 1) * size + x]
                    && c == modules[(y + 1) * size + x + 1])
                {
                    penalty += 3;
                }
            }
        }

        return penalty;
    }
}
