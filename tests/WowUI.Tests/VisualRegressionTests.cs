using System.Buffers.Binary;
using Xunit;

namespace WowUI.Tests;

/// <summary>Headless screenshot fixtures with explicit visual row order and BGR storage.</summary>
public sealed class VisualRegressionTests
{
    /// <summary>Identical screenshots need no output buffer unless requested.</summary>
    [Fact]
    public void Compare_IdenticalImages_HasNoDifferences()
    {
        var image = Bmp(2, -2, 24, [0x1677FF, 0x112233, 0xFFFFFF, 0]);
        var result = VisualRegressionComparer.Compare(image, image, 0, 0);

        Assert.True(result.IsMatch);
        Assert.Equal(4, result.TotalPixels);
        Assert.Equal(0, result.MismatchedPixels);
        Assert.Equal(0d, result.MismatchRatio);
        Assert.Equal(0, result.MaxChannelDelta);
        Assert.Null(result.DiffBmp);
    }

    /// <summary>Per-channel tolerance is inclusive even when several channels vary together.</summary>
    [Fact]
    public void Compare_NoiseWithinTolerance_ReportsPeakWithoutMarkingPixels()
    {
        var baseline = Bmp(2, -1, 24, [0x102030, 0xFFFFFF]);
        var actual = Bmp(2, -1, 24, [0x141D32, 0xFFFCFB]);
        var result = VisualRegressionComparer.Compare(baseline, actual, 4, 0, generateDiff: true);

        Assert.True(result.IsMatch);
        Assert.Equal(4, result.MaxChannelDelta);
        Assert.Equal(0, result.MismatchedPixels);
        Assert.Equal(actual, result.DiffBmp);
    }

    /// <summary>A changed accent color must fail and only that pixel becomes magenta.</summary>
    [Fact]
    public void Compare_ChangedStyleColor_FailsWithMagentaDiff()
    {
        var baseline = Bmp(2, -2, 24, [0xFFFFFF, 0x1677FF, 0, 0x123456]);
        var actual = Bmp(2, 2, 32, [0xFFFFFF, 0xFF4D4F, 0, 0x123456]);
        var result = VisualRegressionComparer.Compare(baseline, actual, generateDiff: true);

        Assert.False(result.IsMatch);
        Assert.Equal(1, result.MismatchedPixels);
        Assert.Equal(0.25, result.MismatchRatio);
        Assert.True(result.MismatchRatio > result.MaxMismatchRatio);
        Assert.Equal(233, result.MaxChannelDelta);
        Assert.Equal(Bmp(2, 2, 32, [0xFFFFFF, 0xFF00FF, 0, 0x123456]), result.DiffBmp);
        Assert.True(VisualRegressionComparer.Compare(baseline, actual, maxMismatchRatio: 0.25).IsMatch);
    }

    /// <summary>The default 0.2 percent budget admits exactly one changed pixel in 500.</summary>
    [Fact]
    public void Compare_DefaultBudget_CountsSingleChannelChangesOncePerPixel()
    {
        var colors = new int[500];
        var baseline = Bmp(500, -1, 24, colors);
        colors[0] = 0x000500;
        var atLimit = VisualRegressionComparer.Compare(baseline, Bmp(500, -1, 24, colors));
        Assert.True(atLimit.IsMatch);
        Assert.Equal(1, atLimit.MismatchedPixels);

        colors[^1] = 0x000005;
        var aboveLimit = VisualRegressionComparer.Compare(baseline, Bmp(500, -1, 24, colors));
        Assert.False(aboveLimit.IsMatch);
        Assert.Equal(2, aboveLimit.MismatchedPixels);
    }

    /// <summary>Equal pixel counts do not make differently shaped screenshots comparable.</summary>
    [Fact]
    public void Compare_DimensionMismatch_ReportsBothSizes()
    {
        var baseline = Bmp(2, -1, 24, [0, 0]);
        var actual = Bmp(1, -2, 24, [0, 0]);
        var error = Assert.Throws<InvalidDataException>(() => VisualRegressionComparer.Compare(baseline, actual));
        Assert.Contains("dimension mismatch: baseline 2x1, actual 1x2", error.Message, StringComparison.Ordinal);
    }

    /// <summary>Win32 captures use a negative height, BGR triples and DWORD-aligned rows.</summary>
    [Theory]
    [InlineData(24)]
    [InlineData(32)]
    public void Compare_TopDownCaptureAndBottomUpBitmap_IgnorePaddingAndReservedBytes(int bits)
    {
        ReadOnlySpan<int> colors = [0x1677FF, 0x00FF00, 0xFF0000, 0x0000FF, 0x112233, 0xFFFFFF];
        var topDown = Bmp(3, -2, 24, colors);
        var bottomUp = Bmp(3, 2, bits, colors);
        bottomUp[^1] = 0xA5;
        var result = VisualRegressionComparer.Compare(topDown, bottomUp, 0, 0);

        Assert.True(result.IsMatch);
        Assert.Equal(6, result.TotalPixels);
        Assert.Equal(0, result.MaxChannelDelta);
    }

    /// <summary>Reject malformed input before indexing or allocating a diff buffer.</summary>
    [Fact]
    public void Compare_InvalidOrTruncatedBmp_ThrowsInvalidData()
    {
        var baseline = Bmp(1, -1, 24, [0]);
        var invalid = baseline[..^1];
        Assert.Throws<InvalidDataException>(() => VisualRegressionComparer.Compare(baseline, invalid));
        invalid = baseline.ToArray();
        BinaryPrimitives.WriteInt32LittleEndian(invalid.AsSpan(18), int.MaxValue);
        Assert.Throws<InvalidDataException>(() => VisualRegressionComparer.Compare(baseline, invalid));
        invalid = baseline.ToArray();
        invalid[30] = 1;
        Assert.Throws<InvalidDataException>(() => VisualRegressionComparer.Compare(baseline, invalid));
    }

    private static byte[] Bmp(int width, int signedHeight, int bits, ReadOnlySpan<int> colors)
    {
        const int pixelOffset = 54;
        var height = Math.Abs(signedHeight);
        var stride = ((width * bits + 31) / 32) * 4;
        var bmp = new byte[pixelOffset + stride * height];
        using var stream = new MemoryStream(bmp);
        using var writer = new BinaryWriter(stream);
        writer.Write((byte)'B');
        writer.Write((byte)'M');
        writer.Write(bmp.Length);
        writer.Write(0);
        writer.Write(pixelOffset);
        writer.Write(40);
        writer.Write(width);
        writer.Write(signedHeight);
        writer.Write((ushort)1);
        writer.Write((ushort)bits);
        writer.Write(0);
        writer.Write(stride * height);
        for (var row = 0; row < height; row++)
        {
            stream.Position = pixelOffset + row * stride;
            var y = signedHeight < 0 ? row : height - 1 - row;
            foreach (var rgb in colors.Slice(y * width, width))
            {
                writer.Write((byte)rgb);
                writer.Write((byte)(rgb >> 8));
                writer.Write((byte)(rgb >> 16));
                if (bits == 32)
                {
                    writer.Write((byte)0);
                }
            }
        }

        return bmp;
    }
}
