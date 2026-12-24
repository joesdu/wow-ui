using System.Buffers.Binary;
using WowUI.AntDesign;
using WowUI.ArcDesign;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Platform.Abstractions;
using WowUI.Platform.Browser;
using WowUI.Platform.Desktop;
using WowUI.Platform.Desktop.Linux;
using WowUI.Platform.Desktop.MacOs;
using WowUI.Platform.Mobile.Android;
using WowUI.Platform.Mobile.Ios;
using WowUI.Rendering.Abstractions;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// Headless, deterministic unit tests for GitHub Issue #10: cross-platform desktop clipboard image read/write,
/// non-breaking <see cref="IClipboard"/> defaults, Win32 DIB/DIBV5 &lt;-&gt; PNG codec, macOS UTI negotiation,
/// Linux Wayland/X11 MIME &amp; CLI builders, and paste-image / text-fallback integration without clobbering the host OS clipboard.
/// </summary>
public sealed class ClipboardImageTests
{
    private sealed class MinimalLegacyTextClipboard : IClipboard
    {
        private string? _text;

        public bool TryGetText(out string text)
        {
            if (_text is not null)
            {
                text = _text;
                return true;
            }
            text = string.Empty;
            return false;
        }

        public bool SetText(string text)
        {
            _text = text;
            return true;
        }

        public bool Clear()
        {
            _text = null;
            return true;
        }
    }

    /// <summary>
    /// Simulates a clipboard simultaneously offering both image and text (e.g. copied from a browser or Word)
    /// or injecting an async image read failure while text remains readable.
    /// </summary>
    private sealed class DualPayloadTestClipboard : IClipboard
    {
        public string? Text { get; set; }
        public ClipboardImageReadResult NextImageResult { get; set; } = ClipboardImageReadResult.NoImage();
        public bool IsImageSupported { get; set; } = true;
        public bool YieldAsyncOnImageRead { get; set; }
        public int ImageReadCalls { get; private set; }
        public int TextReadCalls { get; private set; }

        public bool TryGetText(out string text)
        {
            TextReadCalls++;
            if (Text is not null)
            {
                text = Text;
                return true;
            }
            text = string.Empty;
            return false;
        }

        public bool SetText(string text)
        {
            Text = text;
            return true;
        }

        public bool Clear()
        {
            Text = null;
            NextImageResult = ClipboardImageReadResult.NoImage();
            return true;
        }

        public ValueTask<bool> HasImageAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(IsImageSupported && NextImageResult.IsSuccess);
        }

        public ValueTask<ClipboardImageReadResult> GetImageAsync(CancellationToken cancellationToken = default)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return ValueTask.FromResult(ClipboardImageReadResult.Cancelled());
            }

            ImageReadCalls++;
            if (!IsImageSupported)
            {
                return ValueTask.FromResult(ClipboardImageReadResult.Unsupported("Unsupported"));
            }

            if (YieldAsyncOnImageRead)
            {
                return GetImageDelayedAsync(cancellationToken);
            }

            return ValueTask.FromResult(NextImageResult);
        }

        private async ValueTask<ClipboardImageReadResult> GetImageDelayedAsync(CancellationToken cancellationToken)
        {
            await Task.Yield();
            return cancellationToken.IsCancellationRequested
                ? ClipboardImageReadResult.Cancelled()
                : NextImageResult;
        }
    }

    private static byte[] MakePatternRgba(int width, int height, bool includeAlpha)
    {
        var pixels = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var i = (y * width + x) * 4;
                pixels[i] = (byte)((x * 53 + y * 19 + 17) & 0xFF);     // R
                pixels[i + 1] = (byte)((x * 29 + y * 71 + 43) & 0xFF); // G
                pixels[i + 2] = (byte)((x * 89 + y * 13 + 97) & 0xFF); // B
                pixels[i + 3] = includeAlpha
                    ? (byte)((x + y) % 3 == 0 ? 0 : (x + y) % 3 == 1 ? 128 : 255)
                    : (byte)255;
            }
        }
        return pixels;
    }

    private static byte[] MakeSamplePng(int width = 5, int height = 3, bool includeAlpha = true)
        => ClipboardPngCodec.EncodeRgbaToPng(MakePatternRgba(width, height, includeAlpha), width, height);

    private static byte[] WrapDibAsBmpFile(ReadOnlySpan<byte> dib)
    {
        var bmp = new byte[Win32DibCodec.BitmapFileHeaderSize + dib.Length];
        bmp[0] = (byte)'B';
        bmp[1] = (byte)'M';
        BinaryPrimitives.WriteUInt32LittleEndian(bmp.AsSpan(2, 4), (uint)bmp.Length);
        var headerSize = BinaryPrimitives.ReadUInt32LittleEndian(dib.Slice(0, 4));
        var compression = BinaryPrimitives.ReadUInt32LittleEndian(dib.Slice(16, 4));
        var extraMasks = headerSize == Win32DibCodec.BitmapInfoHeaderSize && compression == Win32DibCodec.BiBitfields ? 12u : 0u;
        BinaryPrimitives.WriteUInt32LittleEndian(bmp.AsSpan(10, 4), (uint)Win32DibCodec.BitmapFileHeaderSize + headerSize + extraMasks);
        dib.CopyTo(bmp.AsSpan(Win32DibCodec.BitmapFileHeaderSize));
        return bmp;
    }

    [Fact]
    public async Task DefaultIClipboardAndExistingNonDesktopBackends_GracefullyDegradeAsUnsupported()
    {
        var sampleImage = ClipboardImage.FromPng(MakeSamplePng(4, 2));
        using var cancelledCts = new CancellationTokenSource();
        cancelledCts.Cancel();

        IClipboard[] clipboards =
        [
            new MinimalLegacyTextClipboard(),
            new BrowserClipboard(new InMemoryBrowserJsHost()),
            new AndroidClipboard(),
            new IosClipboard()
        ];

        foreach (var clipboard in clipboards)
        {
            Assert.False(clipboard.IsImageSupported);
            Assert.False(await clipboard.HasImageAsync());

            var read = await clipboard.GetImageAsync();
            Assert.Equal(ClipboardImageStatus.Unsupported, read.Status);
            Assert.True(read.IsUnsupported);
            Assert.False(read.IsSuccess);
            Assert.Null(read.Image);
            Assert.False(string.IsNullOrWhiteSpace(read.ErrorMessage));

            var write = await clipboard.SetImageAsync(sampleImage);
            Assert.Equal(ClipboardImageStatus.Unsupported, write.Status);
            Assert.True(write.IsUnsupported);
            Assert.False(write.IsSuccess);
            Assert.False(string.IsNullOrWhiteSpace(write.ErrorMessage));

            var cancelledRead = await clipboard.GetImageAsync(cancelledCts.Token);
            Assert.Equal(ClipboardImageStatus.Cancelled, cancelledRead.Status);
            Assert.True(cancelledRead.IsCancelled);

            var cancelledWrite = await clipboard.SetImageAsync(sampleImage, cancelledCts.Token);
            Assert.Equal(ClipboardImageStatus.Cancelled, cancelledWrite.Status);
            Assert.True(cancelledWrite.IsCancelled);

            // Existing plain text contract remains 100% intact.
            Assert.True(clipboard.SetText("hello-text"));
            Assert.True(clipboard.TryGetText(out var text));
            Assert.Equal("hello-text", text);
        }
    }

    [Fact]
    public void ClipboardImage_DefensiveCopiesBytes_AndProbesFormatAndDimensions()
    {
        var rawPng = MakeSamplePng(7, 4);
        var originalFirstByte = rawPng[0];
        var image = new ClipboardImage(rawPng, ClipboardImageFormat.Unknown);

        // Mutating caller buffer must never affect ClipboardImage internals.
        rawPng[0] ^= 0xFF;
        Assert.Equal(originalFirstByte, image.Span[0]);
        Assert.Equal(ClipboardImageFormat.Png, image.Format);
        Assert.Equal("image/png", image.MimeType);
        Assert.Equal(7, image.Width);
        Assert.Equal(4, image.Height);

        // Mutating ToArray() copy must never affect ClipboardImage internals.
        var copy = image.ToArray();
        copy[0] ^= 0xFF;
        Assert.Equal(originalFirstByte, image.Span[0]);

        // BMP header probing works for both bottom-up and top-down BMPs.
        var bmpBytes = WrapDibAsBmpFile(Win32DibCodec.EncodeRgbaToDib24(MakePatternRgba(9, 6, includeAlpha: false), 9, 6));
        var bmpImage = new ClipboardImage(bmpBytes, ClipboardImageFormat.Unknown);
        Assert.Equal(ClipboardImageFormat.Bmp, bmpImage.Format);
        Assert.Equal("image/bmp", bmpImage.MimeType);
        Assert.Equal(9, bmpImage.Width);
        Assert.Equal(6, bmpImage.Height);

        // MIME helpers normalize aliases and parameters.
        Assert.True(ClipboardImage.TryParseMimeType("image/png; charset=binary", out var parsedPng));
        Assert.Equal(ClipboardImageFormat.Png, parsedPng);
        Assert.True(ClipboardImage.TryParseMimeType("image/x-MS-bmp", out var parsedBmp));
        Assert.Equal(ClipboardImageFormat.Bmp, parsedBmp);
        Assert.False(ClipboardImage.TryParseMimeType("text/plain", out _));

        // Validation guards.
        Assert.Throws<ArgumentException>(() => new ClipboardImage(ReadOnlySpan<byte>.Empty));
        Assert.Throws<ArgumentNullException>(() => new ClipboardImage((byte[])null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => ClipboardImage.FromPng(MakeSamplePng(2, 2), width: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => ClipboardImage.FromPng(MakeSamplePng(2, 2), height: -1));
    }

    [Fact]
    public async Task InMemoryClipboard_HandlesRoundTrip_MutualExclusion_Faults_Unsupported_AndCancellation()
    {
        var clipboard = new InMemoryClipboard();
        Assert.True(clipboard.IsImageSupported);
        Assert.False(await clipboard.HasImageAsync());

        // Empty clipboard -> NoImage (distinct from Failed/Unsupported).
        var emptyRead = await clipboard.GetImageAsync();
        Assert.Equal(ClipboardImageStatus.NoImage, emptyRead.Status);
        Assert.True(emptyRead.IsNoImage);
        Assert.Null(emptyRead.Image);

        // Text-only clipboard -> NoImage.
        Assert.True(clipboard.SetText("plain text"));
        Assert.False(await clipboard.HasImageAsync());
        var textOnlyRead = await clipboard.GetImageAsync();
        Assert.Equal(ClipboardImageStatus.NoImage, textOnlyRead.Status);

        // Writing an image clears stored text (mutual exclusion).
        var pngBytes = MakeSamplePng(6, 5);
        var image = ClipboardImage.FromPng(pngBytes);
        var writeResult = await clipboard.SetImageAsync(image);
        Assert.True(writeResult.IsSuccess);
        Assert.False(clipboard.TryGetText(out _));
        Assert.True(await clipboard.HasImageAsync());

        var readResult = await clipboard.GetImageAsync();
        Assert.True(readResult.IsSuccess);
        Assert.NotNull(readResult.Image);
        Assert.Equal(ClipboardImageFormat.Png, readResult.Image!.Format);
        Assert.Equal("image/png", readResult.Image.MimeType);
        Assert.Equal(6, readResult.Image.Width);
        Assert.Equal(5, readResult.Image.Height);
        Assert.Equal(pngBytes, readResult.Image.ToArray());

        // Writing text clears stored image (mutual exclusion).
        Assert.True(clipboard.SetText("back to text"));
        Assert.False(await clipboard.HasImageAsync());
        Assert.Equal(ClipboardImageStatus.NoImage, (await clipboard.GetImageAsync()).Status);
        Assert.True(clipboard.TryGetText(out var restoredText));
        Assert.Equal("back to text", restoredText);

        // Clear wipes both text and image.
        Assert.True((await clipboard.SetImageAsync(image)).IsSuccess);
        Assert.True(clipboard.Clear());
        Assert.False(await clipboard.HasImageAsync());
        Assert.False(clipboard.TryGetText(out _));

        // Fault injection paths.
        clipboard.SimulatedImageWriteFailure = "Simulated write lock";
        var failedWrite = await clipboard.SetImageAsync(image);
        Assert.True(failedWrite.IsFailed);
        Assert.Equal("Simulated write lock", failedWrite.ErrorMessage);
        clipboard.SimulatedImageWriteFailure = null;

        Assert.True((await clipboard.SetImageAsync(image)).IsSuccess);
        clipboard.SimulatedImageReadFailure = "Simulated decode error";
        var failedRead = await clipboard.GetImageAsync();
        Assert.True(failedRead.IsFailed);
        Assert.Equal("Simulated decode error", failedRead.ErrorMessage);
        clipboard.SimulatedImageReadFailure = null;

        // Unsupported simulation.
        clipboard.IsImageSupported = false;
        Assert.False(await clipboard.HasImageAsync());
        Assert.True((await clipboard.GetImageAsync()).IsUnsupported);
        Assert.True((await clipboard.SetImageAsync(image)).IsUnsupported);
        clipboard.IsImageSupported = true;

        // Cancellation returns Cancelled without mutating state or counting reads/writes.
        var readsBefore = clipboard.ImageReadCount;
        var writesBefore = clipboard.ImageWriteCount;
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.True((await clipboard.GetImageAsync(cts.Token)).IsCancelled);
        Assert.True((await clipboard.SetImageAsync(image, cts.Token)).IsCancelled);
        Assert.Equal(readsBefore, clipboard.ImageReadCount);
        Assert.Equal(writesBefore, clipboard.ImageWriteCount);

        // Headless DesktopPlatformHost also exposes image-capable InMemoryClipboard.
        using var host = new DesktopPlatformHost();
        Assert.True(host.Clipboard.IsImageSupported);
        Assert.True((await host.Clipboard.SetImageAsync(image)).IsSuccess);
        Assert.True((await host.Clipboard.GetImageAsync()).IsSuccess);
    }

    [Fact]
    public void ClipboardPngCodec_EncodesSpecCompliantPng_RoundTripsExactPixels_AndTrimsWin32HeapPadding()
    {
        const int w = 5;
        const int h = 3;
        var srcRgba = MakePatternRgba(w, h, includeAlpha: true);

        var png = ClipboardPngCodec.EncodeRgbaToPng(srcRgba, w, h);
        Assert.True(ClipboardPngCodec.TryValidatePngHeader(png, out var headerW, out var headerH));
        Assert.Equal((w, h), (headerW, headerH));

        // Verify exact IEND chunk and IEEE CRC32 (0xAE426082).
        Assert.Equal(png.Length, ClipboardPngCodec.FindPngExactByteLength(png));
        Assert.Equal(0xAE426082u, BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(png.Length - 4, 4)));

        // Round-trip through both ClipboardPngCodec and SimdCodecsImageDecoder.
        Assert.True(ClipboardPngCodec.TryDecodePngToRgba(png, out var decodedRgba, out var decW, out var decH));
        Assert.Equal((w, h), (decW, decH));
        Assert.Equal(srcRgba, decodedRgba);

        var simdDecoded = SimdCodecsImageDecoder.Default.Decode(png, premultiplyAlpha: false);
        Assert.Equal(w, simdDecoded.Width);
        Assert.Equal(h, simdDecoded.Height);
        Assert.Equal(srcRgba, simdDecoded.Rgba8888Pixels.ToArray());

        // Trailing Win32 GlobalSize heap padding after IEND is stripped cleanly.
        var padded = new byte[png.Length + 12];
        png.CopyTo(padded, 0);
        padded[^1] = 0xDE;
        Assert.Equal(png.Length, ClipboardPngCodec.FindPngExactByteLength(padded));
        var trimmed = ClipboardPngCodec.TrimTrailingBytesAfterIend(padded);
        Assert.Equal(png, trimmed);

        // Truncated/corrupt streams fail cleanly.
        Assert.False(ClipboardPngCodec.TryValidatePngHeader(png.AsSpan(0, 10), out _, out _));
        Assert.Equal(-1, ClipboardPngCodec.FindPngExactByteLength(png.AsSpan(0, png.Length - 5)));
        Assert.False(ClipboardPngCodec.TryDecodePngToRgba("not-a-png"u8, out _, out _, out _));
    }

    [Fact]
    public void Win32DibCodec_CfDib24_BottomUpAndTopDown_HandlesOddWidthPaddingAndWhiteCompositing()
    {
        // Odd width 5 => 5*3 = 15 bytes -> padded to 16-byte stride (1 pad byte per row).
        const int w = 5;
        const int h = 3;
        var opaqueSrc = MakePatternRgba(w, h, includeAlpha: false);

        var dib24 = Win32DibCodec.EncodeRgbaToDib24(opaqueSrc, w, h);
        Assert.Equal(Win32DibCodec.BitmapInfoHeaderSize, BinaryPrimitives.ReadInt32LittleEndian(dib24.AsSpan(0, 4)));
        Assert.Equal(w, BinaryPrimitives.ReadInt32LittleEndian(dib24.AsSpan(4, 4)));
        Assert.Equal(h, BinaryPrimitives.ReadInt32LittleEndian(dib24.AsSpan(8, 4))); // bottom-up
        Assert.Equal(24, BinaryPrimitives.ReadUInt16LittleEndian(dib24.AsSpan(14, 2)));
        Assert.Equal(Win32DibCodec.BiRgb, BinaryPrimitives.ReadUInt32LittleEndian(dib24.AsSpan(16, 4)));
        Assert.Equal(Win32DibCodec.BitmapInfoHeaderSize + 16 * h, dib24.Length);

        Assert.True(Win32DibCodec.TryDecodeDibToPng(dib24, out var png, out var decW, out var decH));
        Assert.Equal((w, h), (decW, decH));
        Assert.True(ClipboardPngCodec.TryDecodePngToRgba(png, out var roundTripped, out _, out _));
        Assert.Equal(opaqueSrc, roundTripped);

        // Verify translucent alpha compositing onto white for mspaint 24bpp compatibility.
        var alphaSrc = new byte[]
        {
            200, 100, 0, 255,   // opaque -> exact (200, 100, 0)
            10, 20, 30, 0,      // transparent -> white (255, 255, 255)
            0, 0, 255, 128      // 50% blue over white -> (127, 127, 255)
        };
        var alphaDib24 = Win32DibCodec.EncodeRgbaToDib24(alphaSrc, 3, 1);
        Assert.True(Win32DibCodec.TryDecodeDibToRgba(alphaDib24, out var alphaOut, out var aw, out var ah));
        Assert.Equal((3, 1), (aw, ah));
        Assert.Equal([200, 100, 0, 255], alphaOut[0..4]);
        Assert.Equal([255, 255, 255, 255], alphaOut[4..8]);
        Assert.Equal([127, 127, 255, 255], alphaOut[8..12]);

        // Top-down 24bpp DIB (negative biHeight).
        var topDown = new byte[Win32DibCodec.BitmapInfoHeaderSize + 8 * 2]; // width=2 -> stride=8
        BinaryPrimitives.WriteInt32LittleEndian(topDown.AsSpan(0, 4), Win32DibCodec.BitmapInfoHeaderSize);
        BinaryPrimitives.WriteInt32LittleEndian(topDown.AsSpan(4, 4), 2);
        BinaryPrimitives.WriteInt32LittleEndian(topDown.AsSpan(8, 4), -2); // top-down
        BinaryPrimitives.WriteUInt16LittleEndian(topDown.AsSpan(12, 2), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(topDown.AsSpan(14, 2), 24);
        // Row 0 (top): (10,20,30), (40,50,60) stored as BGR
        topDown[40] = 30; topDown[41] = 20; topDown[42] = 10;
        topDown[43] = 60; topDown[44] = 50; topDown[45] = 40;
        // Row 1 (bottom): (70,80,90), (100,110,120) stored as BGR
        topDown[48] = 90; topDown[49] = 80; topDown[50] = 70;
        topDown[51] = 120; topDown[52] = 110; topDown[53] = 100;

        Assert.True(Win32DibCodec.TryDecodeDibToRgba(topDown, out var tdPixels, out var tdW, out var tdH));
        Assert.Equal((2, 2), (tdW, tdH));
        Assert.Equal(
            new byte[]
            {
                10, 20, 30, 255, 40, 50, 60, 255,
                70, 80, 90, 255, 100, 110, 120, 255
            },
            tdPixels);
    }

    [Fact]
    public void Win32DibCodec_CfDib32_DistinguishesOpaqueZeroAlphaScreenshotsFromTrueAlpha()
    {
        const int w = 4;
        const int h = 2;

        // 1. Standard Windows GDI 32bpp BI_RGB screenshot where EVERY pixel has alpha == 0 (including black pixel).
        var gdiZeroAlpha = MakePatternRgba(w, h, includeAlpha: false);
        for (var i = 3; i < gdiZeroAlpha.Length; i += 4) gdiZeroAlpha[i] = 0;
        gdiZeroAlpha[0] = 0; gdiZeroAlpha[1] = 0; gdiZeroAlpha[2] = 0; gdiZeroAlpha[3] = 0;

        foreach (var topDown in new[] { false, true })
        {
            var dib32 = Win32DibCodec.EncodeRgbaToDib32(gdiZeroAlpha, w, h, topDown);
            Assert.True(Win32DibCodec.TryDecodeDibToPng(dib32, out var png, out var decW, out var decH));
            Assert.Equal((w, h), (decW, decH));
            Assert.True(ClipboardPngCodec.TryDecodePngToRgba(png, out var decoded, out _, out _));

            for (var i = 0; i < decoded.Length; i += 4)
            {
                Assert.Equal(gdiZeroAlpha[i], decoded[i]);
                Assert.Equal(gdiZeroAlpha[i + 1], decoded[i + 1]);
                Assert.Equal(gdiZeroAlpha[i + 2], decoded[i + 2]);
                Assert.Equal(255, decoded[i + 3]); // Normalized to opaque 255!
            }
        }

        // 2. 32bpp BI_RGB DIB with genuine alpha channel (mix of 0, 128, 255) preserves exact alpha!
        var realAlpha = MakePatternRgba(w, h, includeAlpha: true);
        foreach (var topDown in new[] { false, true })
        {
            var dib32Alpha = Win32DibCodec.EncodeRgbaToDib32(realAlpha, w, h, topDown);
            Assert.True(Win32DibCodec.TryDecodeDibToPng(dib32Alpha, out var png, out _, out _));
            Assert.True(ClipboardPngCodec.TryDecodePngToRgba(png, out var decoded, out _, out _));
            Assert.Equal(realAlpha, decoded);
        }
    }

    [Fact]
    public void Win32DibCodec_CfDibV5_BiBitfields_DuplicateMasksQuirk_BmpFile_AndInvalidGuards()
    {
        const int w = 4;
        const int h = 3;
        var srcAlpha = MakePatternRgba(w, h, includeAlpha: true);

        // 1. Standard CF_DIBV5 round-trip preserves exact RGBA including transparent and semi-transparent pixels.
        var dibV5 = Win32DibCodec.EncodeRgbaToDibV5(srcAlpha, w, h);
        Assert.Equal(Win32DibCodec.BitmapV5HeaderSize, BinaryPrimitives.ReadInt32LittleEndian(dibV5.AsSpan(0, 4)));
        Assert.Equal(Win32DibCodec.BiBitfields, BinaryPrimitives.ReadUInt32LittleEndian(dibV5.AsSpan(16, 4)));
        Assert.Equal(0xFF000000u, BinaryPrimitives.ReadUInt32LittleEndian(dibV5.AsSpan(52, 4)));
        Assert.Equal(Win32DibCodec.LcsSrgb, BinaryPrimitives.ReadUInt32LittleEndian(dibV5.AsSpan(56, 4)));
        Assert.Equal(Win32DibCodec.LcsGmImages, BinaryPrimitives.ReadUInt32LittleEndian(dibV5.AsSpan(108, 4)));

        Assert.True(Win32DibCodec.TryDecodeDibToPng(dibV5, out var png, out var decW, out var decH));
        Assert.Equal((w, h), (decW, decH));
        Assert.True(ClipboardPngCodec.TryDecodePngToRgba(png, out var decoded, out _, out _));
        Assert.Equal(srcAlpha, decoded);

        // 2. Windows GDI CF_DIBV5 + BI_BITFIELDS duplicate 12-byte mask quirk right after the 124-byte header.
        var quirky = new byte[dibV5.Length + 12];
        dibV5.AsSpan(0, Win32DibCodec.BitmapV5HeaderSize).CopyTo(quirky);
        BinaryPrimitives.WriteUInt32LittleEndian(quirky.AsSpan(124, 4), 0x00FF0000u);
        BinaryPrimitives.WriteUInt32LittleEndian(quirky.AsSpan(128, 4), 0x0000FF00u);
        BinaryPrimitives.WriteUInt32LittleEndian(quirky.AsSpan(132, 4), 0x000000FFu);
        dibV5.AsSpan(Win32DibCodec.BitmapV5HeaderSize).CopyTo(quirky.AsSpan(Win32DibCodec.BitmapV5HeaderSize + 12));
        Assert.True(Win32DibCodec.TryDecodeDibToRgba(quirky, out var quirkyDecoded, out var qw, out var qh));
        Assert.Equal((w, h), (qw, qh));
        Assert.Equal(srcAlpha, quirkyDecoded);

        // 3. CF_DIBV5 with custom swapped bitfields (R=low byte, B=high byte, AlphaMask=0 -> opaque 255).
        var customMasks = new byte[Win32DibCodec.BitmapV5HeaderSize + 8]; // 2x1 top-down
        BinaryPrimitives.WriteInt32LittleEndian(customMasks.AsSpan(0, 4), Win32DibCodec.BitmapV5HeaderSize);
        BinaryPrimitives.WriteInt32LittleEndian(customMasks.AsSpan(4, 4), 2);
        BinaryPrimitives.WriteInt32LittleEndian(customMasks.AsSpan(8, 4), -1);
        BinaryPrimitives.WriteUInt16LittleEndian(customMasks.AsSpan(12, 2), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(customMasks.AsSpan(14, 2), 32);
        BinaryPrimitives.WriteUInt32LittleEndian(customMasks.AsSpan(16, 4), Win32DibCodec.BiBitfields);
        BinaryPrimitives.WriteUInt32LittleEndian(customMasks.AsSpan(40, 4), 0x000000FFu); // R
        BinaryPrimitives.WriteUInt32LittleEndian(customMasks.AsSpan(44, 4), 0x0000FF00u); // G
        BinaryPrimitives.WriteUInt32LittleEndian(customMasks.AsSpan(48, 4), 0x00FF0000u); // B
        BinaryPrimitives.WriteUInt32LittleEndian(customMasks.AsSpan(52, 4), 0x00000000u); // A = none
        BinaryPrimitives.WriteUInt32LittleEndian(customMasks.AsSpan(124, 4), 0x00332211u); // R=0x11, G=0x22, B=0x33
        BinaryPrimitives.WriteUInt32LittleEndian(customMasks.AsSpan(128, 4), 0x00CCBBAAu); // R=0xAA, G=0xBB, B=0xCC
        Assert.True(Win32DibCodec.TryDecodeDibToRgba(customMasks, out var customOut, out _, out _));
        Assert.Equal(new byte[] { 0x11, 0x22, 0x33, 255, 0xAA, 0xBB, 0xCC, 255 }, customOut);

        // 4. CF_DIBV5 opaque screenshot with all-zero alpha bytes -> normalized to opaque 255.
        var zeroAlphaV5Src = MakePatternRgba(2, 2, includeAlpha: false);
        for (var i = 3; i < zeroAlphaV5Src.Length; i += 4) zeroAlphaV5Src[i] = 0;
        var zeroAlphaV5 = Win32DibCodec.EncodeRgbaToDibV5(zeroAlphaV5Src, 2, 2);
        Assert.True(Win32DibCodec.TryDecodeDibToRgba(zeroAlphaV5, out var opaqueV5Out, out _, out _));
        for (var i = 3; i < opaqueV5Out.Length; i += 4)
        {
            Assert.Equal(255, opaqueV5Out[i]);
        }

        // 5. Full BMP file ("BM" + BITMAPFILEHEADER + DIB) converts to valid PNG via TryDecodeBmpToPng & TryEnsurePngBytes.
        var bmpFile = WrapDibAsBmpFile(dibV5);
        Assert.True(Win32DibCodec.TryDecodeBmpToPng(bmpFile, out var bmpPng, out var bw, out var bh));
        Assert.Equal((w, h), (bw, bh));
        Assert.True(ClipboardPngCodec.TryDecodePngToRgba(bmpPng, out var bmpRgba, out _, out _));
        Assert.Equal(srcAlpha, bmpRgba);

        var bmpClipImage = new ClipboardImage(bmpFile, ClipboardImageFormat.Bmp);
        Assert.True(ClipboardPngCodec.TryEnsurePngBytes(bmpClipImage, out var ensuredPng, out var ew, out var eh, out var err));
        Assert.Null(err);
        Assert.Equal((w, h), (ew, eh));
        Assert.True(ClipboardPngCodec.TryValidatePngHeader(ensuredPng, out _, out _));

        // 6. Malformed / truncated / overflow DIBs fail safely without throwing.
        Assert.False(Win32DibCodec.TryDecodeDibToRgba(ReadOnlySpan<byte>.Empty, out _, out _, out _));
        Assert.False(Win32DibCodec.TryDecodeDibToRgba(dibV5.AsSpan(0, 60), out _, out _, out _));
        Assert.False(Win32DibCodec.TryDecodeBmpToRgba("NOTABMP"u8, out _, out _, out _));

        var badHeight = dibV5.ToArray();
        BinaryPrimitives.WriteInt32LittleEndian(badHeight.AsSpan(8, 4), int.MinValue);
        Assert.False(Win32DibCodec.TryDecodeDibToRgba(badHeight, out _, out _, out _));
    }

    [Fact]
    public async Task MacOsClipboard_UtiNegotiation_PngValidation_AndNonMacPlatformGuards()
    {
        Assert.Equal("public.png", MacOsClipboard.PasteboardTypePng);
        Assert.Equal("public.tiff", MacOsClipboard.PasteboardTypeTiff);
        Assert.Equal(4u, MacOsClipboard.BitmapImageFileTypePng);

        // Prefers public.png over public.tiff regardless of order.
        Assert.Equal(
            MacOsClipboard.PasteboardTypePng,
            MacOsClipboard.SelectPreferredImageUti(["public.utf8-plain-text", "public.tiff", "public.png"]));

        // Falls back to public.tiff when public.png is absent.
        Assert.Equal(
            MacOsClipboard.PasteboardTypeTiff,
            MacOsClipboard.SelectPreferredImageUti(["public.utf8-plain-text", "PUBLIC.TIFF"]));

        // Returns null when no supported image UTI is offered.
        Assert.Null(MacOsClipboard.SelectPreferredImageUti(["public.utf8-plain-text", "public.html", ""]));
        Assert.Null(MacOsClipboard.SelectPreferredImageUti(null));

        // Validates PNG payload headers.
        var validPng = MakeSamplePng(3, 2);
        Assert.True(MacOsClipboard.TryValidatePngPayload(validPng, out var w, out var h));
        Assert.Equal((3, 2), (w, h));
        Assert.False(MacOsClipboard.TryValidatePngPayload("plain text"u8, out _, out _));

        if (!OperatingSystem.IsMacOS())
        {
            var mac = new MacOsClipboard();
            Assert.False(mac.IsImageSupported);
            Assert.False(await mac.HasImageAsync());
            Assert.True((await mac.GetImageAsync()).IsUnsupported);
            Assert.True((await mac.SetImageAsync(ClipboardImage.FromPng(validPng))).IsUnsupported);

            using var cts = new CancellationTokenSource();
            cts.Cancel();
            Assert.True((await mac.GetImageAsync(cts.Token)).IsCancelled);
            Assert.True((await mac.SetImageAsync(ClipboardImage.FromPng(validPng), cts.Token)).IsCancelled);
        }
    }

    [Fact]
    public async Task LinuxClipboard_MimeSelection_CommandBuilders_ListTypesClassification_AndNonLinuxGuards()
    {
        // Backend image capability: Wayland wl-clipboard & X11 xclip supported; xsel & None unsupported.
        Assert.True(LinuxClipboard.SupportsImage(LinuxClipboardBackend.WaylandWlClipboard));
        Assert.True(LinuxClipboard.SupportsImage(LinuxClipboardBackend.X11Xclip));
        Assert.False(LinuxClipboard.SupportsImage(LinuxClipboardBackend.X11Xsel));
        Assert.False(LinuxClipboard.SupportsImage(LinuxClipboardBackend.None));

        // Command builders for Wayland wl-clipboard.
        Assert.True(LinuxClipboard.TryBuildListTypesCommand(LinuxClipboardBackend.WaylandWlClipboard, out var wlList));
        Assert.Equal("wl-paste", wlList.FileName);
        Assert.Equal(["--list-types"], wlList.Arguments);

        Assert.True(LinuxClipboard.TryBuildReadImageCommand(LinuxClipboardBackend.WaylandWlClipboard, "image/png", out var wlRead));
        Assert.Equal("wl-paste", wlRead.FileName);
        Assert.Equal(["--no-newline", "--type", "image/png"], wlRead.Arguments);

        Assert.True(LinuxClipboard.TryBuildWriteImageCommand(LinuxClipboardBackend.WaylandWlClipboard, "image/png", out var wlWrite));
        Assert.Equal("wl-copy", wlWrite.FileName);
        Assert.Equal(["--type", "image/png"], wlWrite.Arguments);

        // Command builders for X11 xclip.
        Assert.True(LinuxClipboard.TryBuildListTypesCommand(LinuxClipboardBackend.X11Xclip, out var xclipList));
        Assert.Equal("xclip", xclipList.FileName);
        Assert.Equal(["-selection", "clipboard", "-t", "TARGETS", "-o"], xclipList.Arguments);

        Assert.True(LinuxClipboard.TryBuildReadImageCommand(LinuxClipboardBackend.X11Xclip, "image/x-MS-bmp", out var xclipRead));
        Assert.Equal("xclip", xclipRead.FileName);
        Assert.Equal(["-selection", "clipboard", "-t", "image/x-MS-bmp", "-o"], xclipRead.Arguments);

        Assert.True(LinuxClipboard.TryBuildWriteImageCommand(LinuxClipboardBackend.X11Xclip, "image/png", out var xclipWrite));
        Assert.Equal("xclip", xclipWrite.FileName);
        Assert.Equal(["-selection", "clipboard", "-t", "image/png", "-i"], xclipWrite.Arguments);

        // xsel & None return false cleanly for all binary image commands.
        Assert.False(LinuxClipboard.TryBuildListTypesCommand(LinuxClipboardBackend.X11Xsel, out _));
        Assert.False(LinuxClipboard.TryBuildReadImageCommand(LinuxClipboardBackend.X11Xsel, "image/png", out _));
        Assert.False(LinuxClipboard.TryBuildWriteImageCommand(LinuxClipboardBackend.X11Xsel, "image/png", out _));
        Assert.False(LinuxClipboard.TryBuildListTypesCommand(LinuxClipboardBackend.None, out _));
        Assert.False(LinuxClipboard.TryBuildReadImageCommand(LinuxClipboardBackend.WaylandWlClipboard, " ", out _));

        // MIME target selection prioritizes image/png, falls back to BMP variants while preserving exact atom casing.
        Assert.Equal("image/png", LinuxClipboard.SelectPreferredImageMimeTarget("TARGETS\ntext/plain\nimage/bmp\nimage/png\n"));
        Assert.Equal("image/bmp", LinuxClipboard.SelectPreferredImageMimeTarget("TARGETS\nimage/x-MS-bmp\nimage/bmp\n"));
        Assert.Equal("image/x-MS-bmp", LinuxClipboard.SelectPreferredImageMimeTarget("TARGETS\nUTF8_STRING\nimage/x-MS-bmp\n"));
        Assert.Null(LinuxClipboard.SelectPreferredImageMimeTarget("TARGETS\nUTF8_STRING\ntext/plain;charset=utf-8\n"));
        Assert.Null(LinuxClipboard.SelectPreferredImageMimeTarget(string.Empty));

        // Distinguishes empty clipboard / missing TARGETS (NoImage) from display connection errors (Failed).
        Assert.True(LinuxClipboard.IsNoImageListTypesResult(1, "Nothing is copied"));
        Assert.True(LinuxClipboard.IsNoImageListTypesResult(1, "Error: target TARGETS not available"));
        Assert.True(LinuxClipboard.IsNoImageListTypesResult(1, "No selection"));
        Assert.False(LinuxClipboard.IsNoImageListTypesResult(1, "Error: Can't open display: :0"));
        Assert.False(LinuxClipboard.IsNoImageListTypesResult(0, "Nothing is copied"));

        if (!OperatingSystem.IsLinux())
        {
            var linux = new LinuxClipboard(LinuxDisplayServer.Wayland);
            Assert.False(linux.IsImageSupported);
            Assert.False(await linux.HasImageAsync());
            Assert.True((await linux.GetImageAsync()).IsUnsupported);
            Assert.True((await linux.SetImageAsync(ClipboardImage.FromPng(MakeSamplePng(2, 2)))).IsUnsupported);

            using var cts = new CancellationTokenSource();
            cts.Cancel();
            Assert.True((await linux.GetImageAsync(cts.Token)).IsCancelled);
            Assert.True((await linux.SetImageAsync(ClipboardImage.FromPng(MakeSamplePng(2, 2)), cts.Token)).IsCancelled);
        }
    }

    [Fact]
    public async Task Win32Clipboard_ReportsCapabilityAndHonorsPreCancellationWithoutTouchingOsClipboard()
    {
        var win32 = new Win32Clipboard();
        Assert.Equal(OperatingSystem.IsWindows(), win32.IsImageSupported);

        // Pre-cancelled token exits immediately before OpenClipboard/EmptyClipboard so host clipboard is untouched.
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var read = await win32.GetImageAsync(cts.Token);
        Assert.Equal(ClipboardImageStatus.Cancelled, read.Status);
        Assert.True(read.IsCancelled);

        var write = await win32.SetImageAsync(ClipboardImage.FromPng(MakeSamplePng(2, 2)), cts.Token);
        Assert.Equal(ClipboardImageStatus.Cancelled, write.Status);
        Assert.True(write.IsCancelled);
    }

    [Fact]
    public async Task TextEditModel_PasteImage_PreventsDuplicatePaste_FallsBackToText_AndLeavesCjkImeUnaffected()
    {
        var screenshot = ClipboardImage.FromPng(MakeSamplePng(8, 6));
        var dual = new DualPayloadTestClipboard
        {
            Text = "fallback text",
            NextImageResult = ClipboardImageReadResult.Ok(screenshot)
        };

        var model = new TextEditModel("Draft: ");
        var receivedImages = new List<ClipboardImage>();

        // 1. Typing, navigation, and CJK IME composition NEVER poll clipboard images in background.
        Assert.True(model.BeginComposition());
        Assert.True(model.UpdateComposition("zhongwen", 8));
        Assert.True(model.CommitComposition("中文输入😀"));
        Assert.Equal("Draft: 中文输入😀", model.Text);
        Assert.Equal(0, dual.ImageReadCalls);

        // 2. Without OnPasteImage, Ctrl+V & Cmd+V paste plain text directly and never read images.
        Assert.True(model.HandleKeyDown(VirtualKey.V, KeyModifiers.Control, dual));
        Assert.Equal("Draft: 中文输入😀fallback text", model.Text);
        Assert.Equal(0, dual.ImageReadCalls);

        Assert.True(model.HandleKeyDown(VirtualKey.V, KeyModifiers.Meta, dual));
        Assert.Equal("Draft: 中文输入😀fallback textfallback text", model.Text);
        Assert.Equal(0, dual.ImageReadCalls);

        // 3. With OnPasteImage consuming the screenshot -> prevents duplicate text paste even when clipboard holds both!
        model.SetText("Chat: ");
        model.OnPasteImage = img =>
        {
            receivedImages.Add(img);
            return true;
        };
        Assert.True(model.HandleKeyDown(VirtualKey.V, KeyModifiers.Control, dual));
        Assert.Single(receivedImages);
        Assert.Equal(8, receivedImages[0].Width);
        Assert.Equal(6, receivedImages[0].Height);
        Assert.Equal("Chat: ", model.Text); // No duplicate text inserted!
        Assert.Equal(1, dual.ImageReadCalls);

        // Cmd+V also routes through the exact same paste handler on macOS.
        Assert.True(model.HandleKeyDown(VirtualKey.V, KeyModifiers.Meta, dual));
        Assert.Equal(2, receivedImages.Count);
        Assert.Equal("Chat: ", model.Text);

        // 4. When OnPasteImage declines (returns false) -> cleanly falls back to text paste.
        model.OnPasteImage = _ => false;
        Assert.True(model.HandleKeyDown(VirtualKey.V, KeyModifiers.Control, dual));
        Assert.Equal("Chat: fallback text", model.Text);

        // 5. When image read returns Failed -> cleanly falls back to text paste (never blocks normal text!).
        model.SetText("Retry: ");
        model.OnPasteImage = img => { receivedImages.Add(img); return true; };
        dual.NextImageResult = ClipboardImageReadResult.Failed("OS clipboard locked");
        Assert.True(model.HandleKeyDown(VirtualKey.V, KeyModifiers.Control, dual));
        Assert.Equal("Retry: fallback text", model.Text);

        // 6. When clipboard contains only text (NoImage) -> cleanly pastes CJK text.
        model.SetText("Msg: ");
        dual.Text = "你好，世界！";
        dual.NextImageResult = ClipboardImageReadResult.NoImage();
        Assert.True(model.HandleKeyDown(VirtualKey.V, KeyModifiers.Control, dual));
        Assert.Equal("Msg: 你好，世界！", model.Text);

        // 7. When clipboard does not support images -> skips image read and falls back to text.
        var readsBeforeUnsupported = dual.ImageReadCalls;
        dual.IsImageSupported = false;
        model.SetText("Legacy: ");
        Assert.True(model.HandleKeyDown(VirtualKey.V, KeyModifiers.Control, dual));
        Assert.Equal("Legacy: 你好，世界！", model.Text);
        Assert.Equal(readsBeforeUnsupported, dual.ImageReadCalls);

        // 8. Async PasteAsync handles delayed async backends, fallback, and cancellation cleanly.
        dual.IsImageSupported = true;
        dual.YieldAsyncOnImageRead = true;
        dual.NextImageResult = ClipboardImageReadResult.Ok(screenshot);
        model.SetText("Async: ");
        var asyncImages = new List<ClipboardImage>();

        var imgOutcome = await model.PasteAsync(dual, async img =>
        {
            await Task.Yield();
            asyncImages.Add(img);
            return true;
        });
        Assert.Equal(ClipboardPasteOutcome.ImageHandled, imgOutcome);
        Assert.Single(asyncImages);
        Assert.Equal("Async: ", model.Text);

        dual.NextImageResult = ClipboardImageReadResult.Failed("codec error");
        var fallbackOutcome = await model.PasteAsync(dual, _ => true);
        Assert.Equal(ClipboardPasteOutcome.TextInserted, fallbackOutcome);
        Assert.Equal("Async: 你好，世界！", model.Text);

        using var cancelledCts = new CancellationTokenSource();
        cancelledCts.Cancel();
        var cancelledOutcome = await model.PasteAsync(dual, _ => true, cancelledCts.Token);
        Assert.Equal(ClipboardPasteOutcome.Cancelled, cancelledOutcome);
    }

    [Fact]
    public async Task InputControls_AntAndArc_SupportScreenshotPaste_TextFallback_AndPreventDefaultSuppression()
    {
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var clipboard = new InMemoryClipboard();
        var screenshot = ClipboardImage.FromPng(MakeSamplePng(10, 4));
        Assert.True((await clipboard.SetImageAsync(screenshot)).IsSuccess);

        using var antInput = new AntInput();
        using var antArea = new AntTextArea();
        using var arcInput = new ArcInput();
        using var arcArea = new ArcTextarea();

        _ = antInput.Mount(arena, root);
        _ = antArea.Mount(arena, root);
        _ = arcInput.Mount(arena, root);
        _ = arcArea.Mount(arena, root);

        antInput.Clipboard = clipboard;
        antArea.Clipboard = clipboard;
        arcInput.Clipboard = clipboard;
        arcArea.Clipboard = clipboard;

        var pastedCount = 0;
        antInput.OnPasteImage = img => { pastedCount += img.Width == 10 ? 1 : 0; return true; };
        antArea.OnPasteImage = img => { pastedCount += img.Width == 10 ? 1 : 0; return true; };
        arcInput.OnPasteImage = img => { pastedCount += img.Width == 10 ? 1 : 0; return true; };
        arcArea.OnPasteImage = img => { pastedCount += img.Width == 10 ? 1 : 0; return true; };

        // 1. Ctrl+V / Cmd+V on each control receives the screenshot without polluting text value.
        arena.DispatchEvent(new RoutedEvent(EventKind.KeyDown, antInput.InputNode) { KeyCode = (ushort)VirtualKey.V, Modifiers = KeyModifiers.Control });
        arena.DispatchEvent(new RoutedEvent(EventKind.KeyDown, antArea.InputNode) { KeyCode = (ushort)VirtualKey.V, Modifiers = KeyModifiers.Meta });
        arena.DispatchEvent(new RoutedEvent(EventKind.KeyDown, arcInput.InputNode) { KeyCode = (ushort)VirtualKey.V, Modifiers = KeyModifiers.Control });
        arena.DispatchEvent(new RoutedEvent(EventKind.KeyDown, arcArea.InputNode) { KeyCode = (ushort)VirtualKey.V, Modifiers = KeyModifiers.Meta });

        Assert.Equal(4, pastedCount);
        Assert.Equal(string.Empty, antInput.Value);
        Assert.Equal(string.Empty, antArea.TextValue);
        Assert.Equal(string.Empty, arcInput.Value ?? string.Empty);
        Assert.Equal(string.Empty, arcArea.Value ?? string.Empty);

        // 2. Switching clipboard to Chinese text falls back cleanly to normal text insertion.
        Assert.True(clipboard.SetText("中文粘贴正常"));
        arena.DispatchEvent(new RoutedEvent(EventKind.KeyDown, antInput.InputNode) { KeyCode = (ushort)VirtualKey.V, Modifiers = KeyModifiers.Control });
        arena.DispatchEvent(new RoutedEvent(EventKind.KeyDown, arcArea.InputNode) { KeyCode = (ushort)VirtualKey.V, Modifiers = KeyModifiers.Control });
        Assert.Equal("中文粘贴正常", antInput.Value);
        Assert.Equal("中文粘贴正常", arcArea.Value);

        // 3. Respecting evt.IsDefaultPrevented prevents duplicate paste when an app intercepts KeyDown itself.
        var prePrevented = new RoutedEvent(EventKind.KeyDown, antInput.InputNode) { KeyCode = (ushort)VirtualKey.V, Modifiers = KeyModifiers.Control };
        prePrevented.PreventDefault();
        arena.DispatchEvent(prePrevented);
        Assert.Equal("中文粘贴正常", antInput.Value);
    }
}
