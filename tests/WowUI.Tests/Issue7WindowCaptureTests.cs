using System.Runtime.CompilerServices;
using WowUI.Core;
using WowUI.Desktop;
using WowUI.Platform.Abstractions;
using WowUI.Platform.Desktop;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Impeller;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// Headless unit &amp; regression tests for Issue #7:
/// 1. Cross-platform <see cref="CapturedFrame"/> pixel access and 24-bit BMP encoding;
/// 2. <see cref="VulkanSwapchainPixelDecoder"/> format decoding, memory type selection, and native ABI struct sizes;
/// 3. <see cref="Win32ScreenCaptureValidator"/> occlusion, multi-monitor bounds, opacity, and visibility checks;
/// 4. <see cref="WowUIDesktopSession.TryCaptureRenderedFrame"/> direct surface capture and explicit unsupported failure.
/// </summary>
public sealed class Issue7WindowCaptureTests
{
    private sealed class SurfaceCaptureTestBackend : IRenderBackend
    {
        private bool _captureArmed;
        private FrameCaptureResult? _captured;

        public bool SupportsSurfaceCapture => true;
        public string BackendName => nameof(SurfaceCaptureTestBackend);
        public RenderExecutionMode ExecutionMode => RenderExecutionMode.SingleThreaded;
        public int SubmittedFrames { get; private set; }

        public void RequestNextFrameCapture()
        {
            _captureArmed = true;
            _captured = null;
        }

        public void SubmitFrame(DisplayList displayList, float viewportWidth, float viewportHeight, float scaleFactor)
        {
            SubmittedFrames++;
            if (!_captureArmed) return;

            _captureArmed = false;
            var w = Math.Max(1, (int)MathF.Round(viewportWidth * scaleFactor));
            var h = Math.Max(1, (int)MathF.Round(viewportHeight * scaleFactor));
            var pixels = new byte[w * h * 4];
            var clear = displayList.ClearColorRgba;
            var r = (byte)((clear >> 16) & 0xFF);
            var g = (byte)((clear >> 8) & 0xFF);
            var b = (byte)(clear & 0xFF);
            var a = (byte)((clear >> 24) & 0xFF);

            for (var i = 0; i < pixels.Length; i += 4)
            {
                pixels[i] = b;
                pixels[i + 1] = g;
                pixels[i + 2] = r;
                pixels[i + 3] = a;
            }

            _captured = FrameCaptureResult.Success(new CapturedFrame(w, h, CapturedPixelFormat.Bgra8888, pixels));
        }

        public bool TryConsumeCapturedFrame(out FrameCaptureResult result)
        {
            if (_captured is { } cap)
            {
                _captured = null;
                result = cap;
                return cap.Succeeded;
            }

            result = FrameCaptureResult.Failure("No frame captured.");
            return false;
        }

        public GpuCacheStats GetCacheStats() => new(BackendName, 0, 0, 0, 0);
        public void Dispose() { }
    }

    [Fact]
    public void CapturedFrame_TryGetPixelRgba_AndSaveBmp24_HandlesOddWidthPaddingAndBothPixelFormats()
    {
        // Odd width = 3 exercises 4-byte BMP row stride padding (3 * 3 = 9 -> padded to 12 bytes/row).
        var bgra = new byte[3 * 2 * 4];
        // Pixel (0, 0): R=255, G=0, B=0, A=255
        bgra[0] = 0; bgra[1] = 0; bgra[2] = 255; bgra[3] = 255;
        // Pixel (1, 0): R=0, G=255, B=0, A=255
        bgra[4] = 0; bgra[5] = 255; bgra[6] = 0; bgra[7] = 255;
        // Pixel (2, 0): R=0, G=0, B=255, A=255
        bgra[8] = 255; bgra[9] = 0; bgra[10] = 0; bgra[11] = 255;
        // Pixel (1, 1): R=16, G=32, B=48, A=255
        bgra[16] = 48; bgra[17] = 32; bgra[18] = 16; bgra[19] = 255;

        var frame = new CapturedFrame(3, 2, CapturedPixelFormat.Bgra8888, bgra);
        Assert.True(frame.IsValid);
        Assert.True(frame.TryGetPixelRgba(0, 0, out var r0, out var g0, out var b0, out var a0));
        Assert.Equal((255, 0, 0, 255), (r0, g0, b0, a0));
        Assert.True(frame.TryGetPixelRgba(1, 1, out var r1, out var g1, out var b1, out var a1));
        Assert.Equal((16, 32, 48, 255), (r1, g1, b1, a1));
        Assert.False(frame.TryGetPixelRgba(-1, 0, out _, out _, out _, out _));
        Assert.False(frame.TryGetPixelRgba(3, 0, out _, out _, out _, out _));

        var tmpPath = Path.Combine(Path.GetTempPath(), $"wowui_capture_test_{Guid.NewGuid():N}.bmp");
        try
        {
            Assert.True(frame.TrySaveBmp24(tmpPath, out var err));
            Assert.Null(err);
            var bytes = File.ReadAllBytes(tmpPath);
            Assert.Equal(14 + 40 + 12 * 2, bytes.Length);
            Assert.Equal((byte)'B', bytes[0]);
            Assert.Equal((byte)'M', bytes[1]);
            Assert.Equal(3, BitConverter.ToInt32(bytes, 18));
            Assert.Equal(-2, BitConverter.ToInt32(bytes, 22));

            // Row 0, pixel 0 = BGR(0, 0, 255)
            Assert.Equal((0, 0, 255), (bytes[54], bytes[55], bytes[56]));
            // Row 0, pixel 1 = BGR(0, 255, 0)
            Assert.Equal((0, 255, 0), (bytes[57], bytes[58], bytes[59]));
            // Row 0, pixel 2 = BGR(255, 0, 0)
            Assert.Equal((255, 0, 0), (bytes[60], bytes[61], bytes[62]));
            // Row 1 (offset 54 + 12 = 66), pixel 1 (offset +3 = 69) = BGR(48, 32, 16)
            Assert.Equal((48, 32, 16), (bytes[69], bytes[70], bytes[71]));

            // RGBA8888 frame writes identical BGR bytes to BMP.
            var rgba = new byte[] { 10, 20, 30, 255 };
            var rgbaFrame = new CapturedFrame(1, 1, CapturedPixelFormat.Rgba8888, rgba);
            Assert.True(rgbaFrame.TrySaveBmp24(tmpPath, out err));
            Assert.Null(err);
            var rgbaBmp = File.ReadAllBytes(tmpPath);
            Assert.Equal((30, 20, 10), (rgbaBmp[54], rgbaBmp[55], rgbaBmp[56]));
        }
        finally
        {
            if (File.Exists(tmpPath)) File.Delete(tmpPath);
        }

        // Invalid frame rejected without writing file.
        var badFrame = new CapturedFrame(2, 2, CapturedPixelFormat.Bgra8888, new byte[4]);
        Assert.False(badFrame.IsValid);
        Assert.False(badFrame.TrySaveBmp24(tmpPath, out var badErr));
        Assert.False(string.IsNullOrWhiteSpace(badErr));
        Assert.False(File.Exists(tmpPath));
    }

    [Fact]
    public void VulkanSwapchainPixelDecoder_DecodesAllSupportedFormats_AndValidatesAbiAndMemorySelection()
    {
        // Verify exact Vulkan C ABI struct sizes.
        Assert.Equal(8, Unsafe.SizeOf<VkMemoryType>());
        Assert.Equal(16, Unsafe.SizeOf<VkMemoryHeap>());
        Assert.Equal(520, Unsafe.SizeOf<VkPhysicalDeviceMemoryProperties>());

        // BGRA8888 pass-through
        byte[] srcBgra = [11, 22, 33, 255];
        Assert.True(VulkanSwapchainPixelDecoder.TryDecodeToBgra8888(srcBgra, 1, 1, VulkanSwapchainPixelDecoder.VkFormatB8G8R8A8Unorm, out var outBgra, out var err));
        Assert.Null(err);
        Assert.Equal(srcBgra, outBgra);

        // RGBA8888 -> BGRA8888 swizzle
        byte[] srcRgba = [200, 100, 50, 255];
        Assert.True(VulkanSwapchainPixelDecoder.TryDecodeToBgra8888(srcRgba, 1, 1, VulkanSwapchainPixelDecoder.VkFormatR8G8B8A8Srgb, out var outSwizzled, out err));
        Assert.Null(err);
        Assert.Equal(new byte[] { 50, 100, 200, 255 }, outSwizzled);

        // A2B10G10R10 (R=1023, G=512, B=0, A=3)
        uint packedAbgr10 = 1023u | (512u << 10) | (0u << 20) | (3u << 30);
        var srcAbgr10 = BitConverter.GetBytes(packedAbgr10);
        Assert.True(VulkanSwapchainPixelDecoder.TryDecodeToBgra8888(srcAbgr10, 1, 1, VulkanSwapchainPixelDecoder.VkFormatA2B10G10R10UnormPack32, out var out10, out err));
        Assert.Null(err);
        Assert.Equal(0, out10[0]);   // B
        Assert.Equal(128, out10[1]); // G
        Assert.Equal(255, out10[2]); // R
        Assert.Equal(255, out10[3]); // A

        // A2R10G10B10 (B=1023, G=0, R=512, A=3)
        uint packedArgb10 = 1023u | (0u << 10) | (512u << 20) | (3u << 30);
        var srcArgb10 = BitConverter.GetBytes(packedArgb10);
        Assert.True(VulkanSwapchainPixelDecoder.TryDecodeToBgra8888(srcArgb10, 1, 1, VulkanSwapchainPixelDecoder.VkFormatA2R10G10B10UnormPack32, out var outArgb10, out err));
        Assert.Null(err);
        Assert.Equal(255, outArgb10[0]); // B
        Assert.Equal(0, outArgb10[1]);   // G
        Assert.Equal(128, outArgb10[2]); // R
        Assert.Equal(255, outArgb10[3]); // A

        // Unsupported format & truncated buffer rejected explicitly
        Assert.False(VulkanSwapchainPixelDecoder.IsSupportedFormat(999u));
        Assert.False(VulkanSwapchainPixelDecoder.TryDecodeToBgra8888(srcBgra, 1, 1, 999u, out _, out var unsupErr));
        Assert.Contains("999", unsupErr, StringComparison.Ordinal);
        Assert.False(VulkanSwapchainPixelDecoder.TryDecodeToBgra8888(srcBgra, 2, 2, VulkanSwapchainPixelDecoder.VkFormatB8G8R8A8Unorm, out _, out _));

        // Memory type selection prefers HOST_VISIBLE | HOST_COHERENT | HOST_CACHED over uncached/non-coherent
        VkMemoryType[] types =
        [
            new() { propertyFlags = 0x1u }, // DEVICE_LOCAL only
            new() { propertyFlags = VulkanSwapchainPixelDecoder.VkMemoryPropertyHostVisibleBit },
            new() { propertyFlags = VulkanSwapchainPixelDecoder.VkMemoryPropertyHostVisibleBit | VulkanSwapchainPixelDecoder.VkMemoryPropertyHostCoherentBit },
            new() { propertyFlags = VulkanSwapchainPixelDecoder.VkMemoryPropertyHostVisibleBit | VulkanSwapchainPixelDecoder.VkMemoryPropertyHostCoherentBit | VulkanSwapchainPixelDecoder.VkMemoryPropertyHostCachedBit }
        ];
        Assert.True(VulkanSwapchainPixelDecoder.TrySelectHostVisibleMemoryType(0b1111u, 4u, types, out var bestIdx, out var bestCoh));
        Assert.Equal(3u, bestIdx);
        Assert.True(bestCoh);

        // Falls back to HOST_VISIBLE | HOST_COHERENT when cached type is masked out
        Assert.True(VulkanSwapchainPixelDecoder.TrySelectHostVisibleMemoryType(0b0111u, 4u, types, out bestIdx, out bestCoh));
        Assert.Equal(2u, bestIdx);
        Assert.True(bestCoh);

        // Falls back to non-coherent HOST_VISIBLE when coherent is masked out
        Assert.True(VulkanSwapchainPixelDecoder.TrySelectHostVisibleMemoryType(0b0011u, 4u, types, out bestIdx, out bestCoh));
        Assert.Equal(1u, bestIdx);
        Assert.False(bestCoh);

        // Fails cleanly if only DEVICE_LOCAL is allowed
        Assert.False(VulkanSwapchainPixelDecoder.TrySelectHostVisibleMemoryType(0b0001u, 4u, types, out _, out _));
    }

    [Fact]
    public void Win32ScreenCaptureValidator_DetectsOcclusionMultiMonitorClippingOpacityAndHiddenWindows()
    {
        var monitorPrimary = new Win32ScreenRect(0, 0, 1920, 1080);
        var monitorSecondary = new Win32ScreenRect(1920, 0, 3840, 1440);
        Win32ScreenRect[] dualMonitors = [monitorPrimary, monitorSecondary];
        var windowA = new Win32ScreenRect(100, 100, 500, 400);

        // 1. Clean unoccluded on-screen opaque window -> PASS
        Assert.True(Win32ScreenCaptureValidator.TryValidateUnoccludedOnScreen(
            windowA, dualMonitors, [], isVisible: true, isMinimized: false, isCloaked: false, windowOpacity: 1f, out var reason));
        Assert.Null(reason);

        // 2. Issue #7 exact repro: Window B overlaps right half of Window A -> REJECT
        Win32ScreenRect[] overlappingB = [new Win32ScreenRect(300, 100, 700, 400)];
        Assert.False(Win32ScreenCaptureValidator.TryValidateUnoccludedOnScreen(
            windowA, dualMonitors, overlappingB, isVisible: true, isMinimized: false, isCloaked: false, windowOpacity: 1f, out reason));
        Assert.Contains("occluded", reason, StringComparison.OrdinalIgnoreCase);

        // 3. Adjacent non-overlapping Window B touching edge (Left == A.Right) -> PASS
        Win32ScreenRect[] adjacentB = [new Win32ScreenRect(500, 100, 900, 400)];
        Assert.True(Win32ScreenCaptureValidator.TryValidateUnoccludedOnScreen(
            windowA, dualMonitors, adjacentB, isVisible: true, isMinimized: false, isCloaked: false, windowOpacity: 1f, out reason));

        // 4. Window spanning cleanly across adjacent dual-monitor seam -> PASS
        var spanning = new Win32ScreenRect(1800, 100, 2200, 500);
        Assert.True(Win32ScreenCaptureValidator.TryValidateUnoccludedOnScreen(
            spanning, dualMonitors, [], isVisible: true, isMinimized: false, isCloaked: false, windowOpacity: 1f, out reason));

        // 5. Window extending into L-shaped dual-monitor dead corner [1800..2200, 900..1200] -> REJECT
        var deadCorner = new Win32ScreenRect(1800, 900, 2200, 1200);
        Assert.False(Win32ScreenCaptureValidator.TryValidateUnoccludedOnScreen(
            deadCorner, dualMonitors, [], isVisible: true, isMinimized: false, isCloaked: false, windowOpacity: 1f, out reason));
        Assert.Contains("monitor", reason, StringComparison.OrdinalIgnoreCase);

        // 6. Window extending off left edge -> REJECT
        var offLeft = new Win32ScreenRect(-10, 100, 390, 400);
        Assert.False(Win32ScreenCaptureValidator.TryValidateUnoccludedOnScreen(
            offLeft, dualMonitors, [], isVisible: true, isMinimized: false, isCloaked: false, windowOpacity: 1f, out reason));
        Assert.Contains("monitor", reason, StringComparison.OrdinalIgnoreCase);

        // 7. Translucent window (< 1.0) -> REJECT screen fallback because BitBlt blends underlying windows
        Assert.False(Win32ScreenCaptureValidator.TryValidateUnoccludedOnScreen(
            windowA, dualMonitors, [], isVisible: true, isMinimized: false, isCloaked: false, windowOpacity: 0.6f, out reason));
        Assert.Contains("opacity", reason, StringComparison.OrdinalIgnoreCase);

        // 8. Minimized / hidden / cloaked -> REJECT
        Assert.False(Win32ScreenCaptureValidator.TryValidateUnoccludedOnScreen(
            windowA, dualMonitors, [], isVisible: false, isMinimized: false, isCloaked: false, windowOpacity: 1f, out _));
        Assert.False(Win32ScreenCaptureValidator.TryValidateUnoccludedOnScreen(
            windowA, dualMonitors, [], isVisible: true, isMinimized: true, isCloaked: false, windowOpacity: 1f, out _));
        Assert.False(Win32ScreenCaptureValidator.TryValidateUnoccludedOnScreen(
            windowA, dualMonitors, [], isVisible: true, isMinimized: false, isCloaked: true, windowOpacity: 1f, out _));
    }

    [Fact]
    public void DesktopSession_TryCaptureRenderedFrame_UsesDirectSurfaceBackend_AndFailsClearlyWhenUnsupported()
    {
        // 1. Default HeadlessRenderBackend has SupportsSurfaceCapture == false -> fails explicitly, writes no file.
        var headlessBuilder = WowUIDesktopApplication.CreateSlimBuilder(["--headless"]);
        using var headlessApp = headlessBuilder.Build();
        using var headlessSession = headlessApp.CreateSession();
        Assert.False(headlessSession.Backend.SupportsSurfaceCapture);
        Assert.False(headlessSession.TryCaptureRenderedFrame(out var unsupportedRes));
        Assert.False(unsupportedRes.Succeeded);
        Assert.False(string.IsNullOrWhiteSpace(unsupportedRes.FailureReason));

        var missingBmp = Path.Combine(Path.GetTempPath(), $"wowui_headless_nocap_{Guid.NewGuid():N}.bmp");
        Assert.False(headlessSession.TryCaptureRenderedFrameBmp(missingBmp, out var bmpErr));
        Assert.False(string.IsNullOrWhiteSpace(bmpErr));
        Assert.False(File.Exists(missingBmp));

        // 2. Backend with SupportsSurfaceCapture == true -> renders & returns exact GPU surface pixels cleanly.
        using var win = new HeadlessDesktopWindow(160, 90, scaleFactor: 1f);
        using var host = DesktopPlatformHost.FromWindow(win);
        using var captureBackend = new SurfaceCaptureTestBackend();
        var options = new WowUIDesktopOptions { Headless = true, Width = 160, Height = 90 };
        using var session = new WowUIDesktopSession(
            win,
            captureBackend,
            host,
            headlessApp.Services,
            options,
            [],
            logger: null,
            dedicatedScheduler: new WowUI.Reactive.ReactiveScheduler(),
            installSyncContext: false);

        session.Pipeline.ClearColorRgba = 0xFF336699u; // A=255, R=0x33, G=0x66, B=0x99
        Assert.True(session.TryCaptureRenderedFrame(out var capRes));
        Assert.True(capRes.Succeeded);
        Assert.Equal(160, capRes.Frame.Width);
        Assert.Equal(90, capRes.Frame.Height);
        Assert.True(capRes.Frame.TryGetPixelRgba(80, 45, out var r, out var g, out var b, out var a));
        Assert.Equal((0x33, 0x66, 0x99, 0xFF), (r, g, b, a));

        var outBmp = Path.Combine(Path.GetTempPath(), $"wowui_surface_cap_{Guid.NewGuid():N}.bmp");
        try
        {
            Assert.True(session.TryCaptureRenderedFrameBmp(outBmp, out var saveErr));
            Assert.Null(saveErr);
            Assert.True(File.Exists(outBmp));
        }
        finally
        {
            if (File.Exists(outBmp)) File.Delete(outBmp);
        }
    }
}
