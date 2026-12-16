using System.Buffers.Binary;
using System.Globalization;

namespace WowUI.Tests;

/// <summary>Compares visible RGB channels of uncompressed Windows BMP screenshots.</summary>
internal static class VisualRegressionComparer
{
    internal readonly record struct Result(
        int TotalPixels, int MismatchedPixels, int MaxChannelDelta, double MaxMismatchRatio, byte[]? DiffBmp)
    {
        internal double MismatchRatio => (double)MismatchedPixels / TotalPixels;
        internal bool IsMatch => MismatchRatio <= MaxMismatchRatio;

        /// <summary>Reports raw counts as well as the threshold used to decide the verdict.</summary>
        public override string ToString() => string.Create(CultureInfo.InvariantCulture,
            $"{(IsMatch ? "MATCH" : "REGRESSION")} TotalPixels={TotalPixels} MismatchedPixels={MismatchedPixels} MismatchRatio={MismatchRatio:R} MaxMismatchRatio={MaxMismatchRatio:R} MaxChannelDelta={MaxChannelDelta}");
    }

    /// <summary>
    /// Tolerance and ratio limits are inclusive. BI_RGB's fourth byte is reserved, not an alpha channel.
    /// When requested, the diff retains the actual image's layout and marks all over-tolerance pixels.
    /// </summary>
    internal static Result Compare(ReadOnlySpan<byte> baseline, ReadOnlySpan<byte> actual,
        int channelTolerance = 4, double maxMismatchRatio = 0.002, bool generateDiff = false)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(channelTolerance);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(channelTolerance, 255);
        if (!double.IsFinite(maxMismatchRatio) || maxMismatchRatio is < 0 or > 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maxMismatchRatio));
        }

        var expected = BitmapLayout.Read(baseline, "baseline");
        var observed = BitmapLayout.Read(actual, "actual");
        if (expected.Width != observed.Width || expected.Height != observed.Height)
        {
            throw new InvalidDataException(
                $"BMP dimension mismatch: baseline {expected.Width}x{expected.Height}, actual {observed.Width}x{observed.Height}.");
        }

        var diff = generateDiff ? actual.ToArray() : null;
        var mismatches = 0;
        var maxDelta = 0;
        for (var y = 0; y < expected.Height; y++)
        {
            var a = expected.RowOffset(y);
            var b = observed.RowOffset(y);
            for (var x = 0; x < expected.Width; x++)
            {
                var blue = Math.Abs(baseline[a] - actual[b]);
                var green = Math.Abs(baseline[a + 1] - actual[b + 1]);
                var red = Math.Abs(baseline[a + 2] - actual[b + 2]);
                var delta = Math.Max(red, Math.Max(green, blue));
                maxDelta = Math.Max(maxDelta, delta);
                if (delta > channelTolerance)
                {
                    mismatches++;
                    if (diff is not null)
                    {
                        diff[b] = 255;
                        diff[b + 1] = 0;
                        diff[b + 2] = 255;
                    }
                }

                a += expected.BytesPerPixel;
                b += observed.BytesPerPixel;
            }
        }

        return new Result(expected.Width * expected.Height, mismatches, maxDelta, maxMismatchRatio, diff);
    }

    private readonly record struct BitmapLayout(
        int Width, int Height, int BytesPerPixel, int FirstRow, int RowStep)
    {
        internal int RowOffset(int y) => FirstRow + y * RowStep;

        internal static BitmapLayout Read(ReadOnlySpan<byte> bmp, string source)
        {
            const int fileHeaderSize = 14;
            const int infoHeaderSize = 40;
            if (bmp.Length < fileHeaderSize + infoHeaderSize || !bmp.StartsWith("BM"u8))
            {
                throw new InvalidDataException($"Invalid or truncated {source} BMP header.");
            }

            var offset = BinaryPrimitives.ReadUInt32LittleEndian(bmp[10..]);
            var headerSize = BinaryPrimitives.ReadUInt32LittleEndian(bmp[14..]);
            var width = BinaryPrimitives.ReadInt32LittleEndian(bmp[18..]);
            var signedHeight = BinaryPrimitives.ReadInt32LittleEndian(bmp[22..]);
            var planes = BinaryPrimitives.ReadUInt16LittleEndian(bmp[26..]);
            var bits = BinaryPrimitives.ReadUInt16LittleEndian(bmp[28..]);
            var compression = BinaryPrimitives.ReadUInt32LittleEndian(bmp[30..]);
            if (headerSize < infoHeaderSize || offset < fileHeaderSize + (long)headerSize ||
                planes != 1 || bits is not (24 or 32) || compression != 0)
            {
                throw new InvalidDataException($"Expected an uncompressed 24-bit or 32-bit BI_RGB {source} BMP.");
            }

            if (width <= 0 || signedHeight is 0 or int.MinValue)
            {
                throw new InvalidDataException($"Invalid {source} BMP dimensions.");
            }

            // Require whole padded rows to fit before narrowing to span indices, even for bogus dimensions.
            var height = Math.Abs(signedHeight);
            var bytesPerPixel = bits / 8;
            var stride = ((long)width * bytesPerPixel + 3) & ~3L;
            if (stride > (bmp.Length - (long)offset) / height)
            {
                throw new InvalidDataException($"Truncated {source} BMP pixel data.");
            }

            var step = (int)stride;
            return signedHeight < 0
                ? new(width, height, bytesPerPixel, (int)offset, step)
                : new(width, height, bytesPerPixel, (int)offset + (height - 1) * step, -step);
        }
    }

#if VISUAL_DIFF_CLI
    // Only the SDK file-based app launched by build/visual-diff.ps1 needs an entry point.
    private static int Main(string[] args)
    {
        try
        {
            var tolerance = int.Parse(args[2], CultureInfo.InvariantCulture);
            var ratio = double.Parse(args[3], CultureInfo.InvariantCulture);
            var result = Compare(File.ReadAllBytes(args[0]), File.ReadAllBytes(args[1]),
                tolerance, ratio, generateDiff: args.Length == 5);
            Console.WriteLine(result);
            if (result.DiffBmp is { } diff)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[4]))!);
                File.WriteAllBytes(args[4], diff);
            }

            return result.IsMatch ? 0 : 1;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {
            Console.Error.WriteLine($"Visual comparison failed: {ex.Message}");
            return 1;
        }
    }
#endif
}
