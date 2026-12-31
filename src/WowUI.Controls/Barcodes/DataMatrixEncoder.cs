using System.Text;

namespace WowUI.Controls;

/// <summary>
/// Pure-managed ISO/IEC 16022 Data Matrix ECC 200 2D matrix encoder (square symbols <c>10×10</c> through <c>44×44</c>).
/// Implements ASCII / digit-pair / Upper-Shift codeword compaction, 253-state randomized padding,
/// GF(256) (<c>0x12D</c>) Reed-Solomon ECC 200 check codewords, Utah L-shape module placement,
/// and solid L-finder + alternating timing borders with zero external dependencies.
/// </summary>
public static class DataMatrixEncoder
{
    private readonly record struct SymbolSpec(
        int SymbolSize,
        int RegionDataRows,
        int RegionDataCols,
        int RegionsPerSide,
        int DataCodewords,
        int EccCodewords);

    // Standard ISO/IEC 16022 ECC 200 square symbol specifications (10x10 up to 44x44, single RS block)
    private static readonly SymbolSpec[] SquareSpecs =
    [
        new(10, 8, 8, 1, 3, 5),
        new(12, 10, 10, 1, 5, 7),
        new(14, 12, 12, 1, 8, 10),
        new(16, 14, 14, 1, 12, 12),
        new(18, 16, 16, 1, 18, 14),
        new(20, 18, 18, 1, 22, 18),
        new(22, 20, 20, 1, 30, 20),
        new(24, 22, 22, 1, 36, 24),
        new(26, 24, 24, 1, 44, 28),
        new(32, 14, 14, 2, 62, 36),
        new(36, 16, 16, 2, 86, 42),
        new(40, 18, 18, 2, 114, 48),
        new(44, 20, 20, 2, 144, 56)
    ];

    private static readonly byte[] GfExp = new byte[512];
    private static readonly byte[] GfLog = new byte[256];

    static DataMatrixEncoder()
    {
        // ISO/IEC 16022 ECC 200 Galois Field GF(256) with primitive polynomial x^8 + x^5 + x^3 + x^2 + 1 (0x12D = 301)
        var x = 1;
        for (var i = 0; i < 255; i++)
        {
            GfExp[i] = (byte)x;
            GfExp[i + 255] = (byte)x;
            GfLog[x] = (byte)i;
            x <<= 1;
            if (x >= 256) x ^= 0x12D;
        }
        GfExp[510] = GfExp[0];
    }

    public static bool TryEncode(string? text, out bool[] matrix, out int size, out string? error)
    {
        if (string.IsNullOrEmpty(text))
        {
            matrix = [];
            size = 0;
            error = "Data Matrix payload cannot be empty.";
            return false;
        }

        var isLatin1 = true;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] > 0xFF)
            {
                isLatin1 = false;
                break;
            }
        }

        List<byte> dataWords;
        if (isLatin1)
        {
            // ISO/IEC 16022 default character interpretation is ISO/IEC 8859-1 (Latin-1).
            var latin1 = new byte[text.Length];
            for (var i = 0; i < text.Length; i++) latin1[i] = (byte)text[i];
            dataWords = EncodeAsciiCodewords(latin1, prependUtf8Eci: false);
        }
        else
        {
            // Prepend ECI 000026 (UTF-8: codeword 241 followed by 26 + 1 = 27) for characters beyond Latin-1.
            var utf8 = Encoding.UTF8.GetBytes(text);
            dataWords = EncodeAsciiCodewords(utf8, prependUtf8Eci: true);
        }

        SymbolSpec? chosen = null;
        for (var i = 0; i < SquareSpecs.Length; i++)
        {
            if (dataWords.Count <= SquareSpecs[i].DataCodewords)
            {
                chosen = SquareSpecs[i];
                break;
            }
        }

        if (chosen is not { } spec)
        {
            matrix = [];
            size = 0;
            error = $"Payload ({dataWords.Count} codewords) exceeds built-in 44x44 Data Matrix capacity (144 codewords).";
            return false;
        }

        // Pad remaining data codewords (first pad = 129, subsequent = 253-state randomized pad)
        if (dataWords.Count < spec.DataCodewords)
        {
            dataWords.Add(129);
            while (dataWords.Count < spec.DataCodewords)
            {
                var pos1Based = dataWords.Count + 1;
                var pseudo = ((149 * pos1Based) % 253) + 1;
                var tmp = 129 + pseudo;
                dataWords.Add((byte)(tmp <= 254 ? tmp : tmp - 254));
            }
        }

        var eccWords = ComputeReedSolomonEcc200(dataWords, spec.EccCodewords);
        var allCodewords = new byte[spec.DataCodewords + spec.EccCodewords];
        for (var i = 0; i < spec.DataCodewords; i++) allCodewords[i] = dataWords[i];
        for (var i = 0; i < spec.EccCodewords; i++) allCodewords[spec.DataCodewords + i] = eccWords[i];

        // Place codewords into logical data mapping matrix using ISO/IEC 16022 Annex F Utah algorithm
        var mapRows = spec.RegionDataRows * spec.RegionsPerSide;
        var mapCols = spec.RegionDataCols * spec.RegionsPerSide;
        var placement = PlaceModulesAnnexF(allCodewords, mapRows, mapCols);

        // Assemble final symbol with L-finder solid edges and alternating timing tracks around each sub-region
        size = spec.SymbolSize;
        matrix = new bool[size * size];
        var subSymbolRows = spec.RegionDataRows + 2;
        var subSymbolCols = spec.RegionDataCols + 2;

        for (var ry = 0; ry < spec.RegionsPerSide; ry++)
        {
            for (var rx = 0; rx < spec.RegionsPerSide; rx++)
            {
                var symOriginY = ry * subSymbolRows;
                var symOriginX = rx * subSymbolCols;

                // Top alternating timing row (even columns dark) & Bottom solid finder row (all dark)
                for (var c = 0; c < subSymbolCols; c++)
                {
                    matrix[(symOriginY * size) + symOriginX + c] = (c % 2) == 0;
                    matrix[((symOriginY + subSymbolRows - 1) * size) + symOriginX + c] = true;
                }

                // Left solid finder column (all dark) & Right alternating timing column (odd rows dark)
                for (var r = 0; r < subSymbolRows; r++)
                {
                    matrix[((symOriginY + r) * size) + symOriginX] = true;
                    matrix[((symOriginY + r) * size) + symOriginX + subSymbolCols - 1] = (r % 2) == 1;
                }

                // Copy interior data modules
                for (var dr = 0; dr < spec.RegionDataRows; dr++)
                {
                    for (var dc = 0; dc < spec.RegionDataCols; dc++)
                    {
                        var bit = placement[((ry * spec.RegionDataRows + dr) * mapCols) + (rx * spec.RegionDataCols + dc)];
                        matrix[((symOriginY + 1 + dr) * size) + (symOriginX + 1 + dc)] = bit == 1;
                    }
                }
            }
        }

        error = null;
        return true;
    }

    private static List<byte> EncodeAsciiCodewords(ReadOnlySpan<byte> input, bool prependUtf8Eci)
    {
        var list = new List<byte>(input.Length + (prependUtf8Eci ? 2 : 0));
        if (prependUtf8Eci)
        {
            list.Add(241); // ECI Mode
            list.Add(27);  // ECI 000026 (UTF-8) => 26 + 1
        }
        var i = 0;
        while (i < input.Length)
        {
            if (i + 1 < input.Length
                && input[i] is >= (byte)'0' and <= (byte)'9'
                && input[i + 1] is >= (byte)'0' and <= (byte)'9')
            {
                var pair = ((input[i] - '0') * 10) + (input[i + 1] - '0');
                list.Add((byte)(pair + 130));
                i += 2;
                continue;
            }

            var b = input[i++];
            if (b < 128)
            {
                list.Add((byte)(b + 1));
            }
            else
            {
                list.Add(235); // Upper Shift
                list.Add((byte)(b - 127));
            }
        }
        return list;
    }

    private static byte[] ComputeReedSolomonEcc200(List<byte> data, int eccCount)
    {
        // Generator polynomial g(x) = prod_{i=1..eccCount} (x + 2^i) over GF(256) (0x12D)
        var gen = new byte[eccCount + 1];
        gen[0] = 1;
        for (var i = 1; i <= eccCount; i++)
        {
            gen[i] = 1;
            var root = GfExp[i];
            for (var j = i - 1; j > 0; j--)
            {
                gen[j] = (byte)(gen[j - 1] ^ GfMul(gen[j], root));
            }
            gen[0] = GfMul(gen[0], root);
        }

        var ecc = new byte[eccCount];
        for (var i = 0; i < data.Count; i++)
        {
            var feedback = (byte)(data[i] ^ ecc[eccCount - 1]);
            for (var j = eccCount - 1; j > 0; j--)
            {
                ecc[j] = (byte)(ecc[j - 1] ^ GfMul(feedback, gen[j]));
            }
            ecc[0] = GfMul(feedback, gen[0]);
        }

        Array.Reverse(ecc);
        return ecc;
    }

    private static byte GfMul(byte a, byte b)
        => (a == 0 || b == 0) ? (byte)0 : GfExp[GfLog[a] + GfLog[b]];

    private static sbyte[] PlaceModulesAnnexF(byte[] codewords, int numRows, int numCols)
    {
        var map = new sbyte[numRows * numCols];
        Array.Fill(map, (sbyte)-1);

        void Module(int r, int c, int cwIdx, int bitIndexFromMsb)
        {
            if (r < 0)
            {
                r += numRows;
                c += 4 - ((numRows + 4) % 8);
            }
            if (c < 0)
            {
                c += numCols;
                r += 4 - ((numCols + 4) % 8);
            }
            var bit = cwIdx < codewords.Length ? ((codewords[cwIdx] >> (8 - bitIndexFromMsb)) & 1) : 0;
            map[(r * numCols) + c] = (sbyte)bit;
        }

        void Utah(int r, int c, int cwIdx)
        {
            Module(r - 2, c - 2, cwIdx, 1);
            Module(r - 2, c - 1, cwIdx, 2);
            Module(r - 1, c - 2, cwIdx, 3);
            Module(r - 1, c - 1, cwIdx, 4);
            Module(r - 1, c, cwIdx, 5);
            Module(r, c - 2, cwIdx, 6);
            Module(r, c - 1, cwIdx, 7);
            Module(r, c, cwIdx, 8);
        }

        void Corner1(int cwIdx)
        {
            Module(numRows - 1, 0, cwIdx, 1);
            Module(numRows - 1, 1, cwIdx, 2);
            Module(numRows - 1, 2, cwIdx, 3);
            Module(0, numCols - 2, cwIdx, 4);
            Module(0, numCols - 1, cwIdx, 5);
            Module(1, numCols - 1, cwIdx, 6);
            Module(2, numCols - 1, cwIdx, 7);
            Module(3, numCols - 1, cwIdx, 8);
        }

        void Corner2(int cwIdx)
        {
            Module(numRows - 3, 0, cwIdx, 1);
            Module(numRows - 2, 0, cwIdx, 2);
            Module(numRows - 1, 0, cwIdx, 3);
            Module(0, numCols - 4, cwIdx, 4);
            Module(0, numCols - 3, cwIdx, 5);
            Module(0, numCols - 2, cwIdx, 6);
            Module(0, numCols - 1, cwIdx, 7);
            Module(1, numCols - 1, cwIdx, 8);
        }

        void Corner3(int cwIdx)
        {
            Module(numRows - 3, 0, cwIdx, 1);
            Module(numRows - 2, 0, cwIdx, 2);
            Module(numRows - 1, 0, cwIdx, 3);
            Module(0, numCols - 2, cwIdx, 4);
            Module(0, numCols - 1, cwIdx, 5);
            Module(1, numCols - 1, cwIdx, 6);
            Module(2, numCols - 1, cwIdx, 7);
            Module(3, numCols - 1, cwIdx, 8);
        }

        void Corner4(int cwIdx)
        {
            Module(numRows - 1, 0, cwIdx, 1);
            Module(numRows - 1, numCols - 1, cwIdx, 2);
            Module(0, numCols - 3, cwIdx, 3);
            Module(0, numCols - 2, cwIdx, 4);
            Module(0, numCols - 1, cwIdx, 5);
            Module(1, numCols - 3, cwIdx, 6);
            Module(1, numCols - 2, cwIdx, 7);
            Module(1, numCols - 1, cwIdx, 8);
        }

        var row = 4;
        var col = 0;
        var idx = 0;

        do
        {
            if (row == numRows && col == 0) Corner1(idx++);
            if (row == numRows - 2 && col == 0 && (numCols % 4) != 0) Corner2(idx++);
            if (row == numRows - 2 && col == 0 && (numCols % 8) == 4) Corner3(idx++);
            if (row == numRows + 4 && col == 2 && (numCols % 8) == 0) Corner4(idx++);

            do
            {
                if (row < numRows && col >= 0 && map[(row * numCols) + col] < 0)
                {
                    Utah(row, col, idx++);
                }
                row -= 2;
                col += 2;
            } while (row >= 0 && col < numCols);

            row += 1;
            col += 3;

            do
            {
                if (row >= 0 && col < numCols && map[(row * numCols) + col] < 0)
                {
                    Utah(row, col, idx++);
                }
                row += 2;
                col -= 2;
            } while (row < numRows && col >= 0);

            row += 3;
            col += 1;
        } while (row < numRows || col < numCols);

        // Fixed bottom-right untouched corner pattern when unoccupied
        if (map[(numRows * numCols) - 1] < 0)
        {
            map[(numRows * numCols) - 1] = 1;
            map[(numRows * numCols) - numCols - 2] = 1;
        }

        for (var i = 0; i < map.Length; i++)
        {
            if (map[i] < 0) map[i] = 0;
        }
        return map;
    }
}
