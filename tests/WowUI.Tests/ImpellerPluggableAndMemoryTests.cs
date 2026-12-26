using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Avalonia.NImpeller;
using Microsoft.Extensions.DependencyInjection;
using Sdcb.SimdCodecs.Png;
using WowUI.Core;
using WowUI.Hosting;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Impeller;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

public sealed class ImpellerPluggableAndMemoryTests
{
    private sealed class MinimalTestBuilder : IWowUIBuilder
    {
        public IServiceCollection Services { get; } = new ServiceCollection();
    }

    private sealed class TrackingFontStream(byte[] source, bool canSeek, Action onDisposed) : Stream
    {
        private int _position;
        private bool _disposed;

        public override bool CanRead => !_disposed;
        public override bool CanSeek => !_disposed && canSeek;
        public override bool CanWrite => false;
        public override long Length => canSeek ? source.Length : throw new NotSupportedException();

        public override long Position
        {
            get => canSeek ? _position : throw new NotSupportedException();
            set
            {
                if (!canSeek) throw new NotSupportedException();
                _position = Math.Clamp((int)value, 0, source.Length);
            }
        }

        public override void Flush() { }

        public override int Read(byte[] buffer, int offset, int count)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var remaining = source.Length - _position;
            if (remaining <= 0) return 0;
            // Limit per-read chunk for non-seekable mode to exercise multi-chunk pooled growth
            var toCopy = Math.Min(count, canSeek ? remaining : Math.Min(remaining, 7000));
            source.AsSpan(_position, toCopy).CopyTo(buffer.AsSpan(offset, toCopy));
            _position += toCopy;
            return toCopy;
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            if (!canSeek) throw new NotSupportedException();
            var next = origin switch
            {
                SeekOrigin.Begin => offset,
                SeekOrigin.Current => _position + offset,
                SeekOrigin.End => source.Length + offset,
                _ => throw new ArgumentOutOfRangeException(nameof(origin))
            };
            Position = next;
            return _position;
        }

        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (!_disposed)
            {
                _disposed = true;
                if (disposing)
                {
                    onDisposed();
                }
            }
            base.Dispose(disposing);
        }
    }

    private sealed class NativeOnlyVulkanCaptureProvider(string platformLabel = "Linux-Wayland")
        : INativeVulkanSurfaceProvider, INativeVulkanSwapchainCaptureHost
    {
        private long _nextSurface = 0x3000;
        private ulong _armedSurface;
        private int _armedW;
        private int _armedH;
        private FrameCaptureResult? _captured;

        public string PlatformLabel => platformLabel;
        public int CreateSurfaceCount { get; private set; }
        public int ForgetCount { get; private set; }

        public nint GetInstanceProcAddr(nint instance, nint namePtr) => 0x7100;

        public nint CreateVulkanSurface(nint vkInstance)
        {
            CreateSurfaceCount++;
            return unchecked((nint)Interlocked.Increment(ref _nextSurface));
        }

        public void RegisterDeviceInfo(nint vkInstance, nint physicalDevice, nint logicalDevice, uint graphicsQueueFamilyIndex) { }

        public bool IsSurfaceCaptureSupported(ulong vkSurface) => vkSurface != 0;

        public void ArmSurfaceCapture(ulong vkSurface, int visibleWidth, int visibleHeight)
        {
            _armedSurface = vkSurface;
            _armedW = visibleWidth;
            _armedH = visibleHeight;
        }

        public void CancelSurfaceCapture(ulong vkSurface)
        {
            if (_armedSurface == vkSurface) _armedSurface = 0;
        }

        public void CompleteSimulatedCapture(byte r, byte g, byte b)
        {
            if (_armedSurface == 0) return;
            var w = Math.Max(1, _armedW);
            var h = Math.Max(1, _armedH);
            var bgra = new byte[w * h * 4];
            for (var i = 0; i < bgra.Length; i += 4)
            {
                bgra[i] = b;
                bgra[i + 1] = g;
                bgra[i + 2] = r;
                bgra[i + 3] = 255;
            }
            _captured = FrameCaptureResult.Success(new CapturedFrame(w, h, CapturedPixelFormat.Bgra8888, bgra));
            _armedSurface = 0;
        }

        public bool TryConsumeSurfaceCapture(ulong vkSurface, out FrameCaptureResult result)
        {
            if (_captured is { } done)
            {
                _captured = null;
                result = done;
                return done.Succeeded;
            }
            result = FrameCaptureResult.Failure("No frame captured.");
            return false;
        }

        public void ForgetSurface(ulong vkSurface)
        {
            ForgetCount++;
            if (_armedSurface == vkSurface) _armedSurface = 0;
        }

        public void Dispose() { }
    }

    private sealed class NativeOnlyMetalDrawableSource : INativeMetalDrawableSource
    {
        private long _nextDrawable = 0x9000;
        public int AcquiredCount { get; private set; }
        public int ReleasedCount { get; private set; }
        public (int Width, int Height, float Scale) LastResize { get; private set; }

        public bool TryAcquireNextDrawable(out nint metalDrawable, out int physicalWidth, out int physicalHeight)
        {
            AcquiredCount++;
            metalDrawable = unchecked((nint)Interlocked.Increment(ref _nextDrawable));
            physicalWidth = LastResize.Width;
            physicalHeight = LastResize.Height;
            return true;
        }

        public void ReleaseDrawable(nint metalDrawable) => ReleasedCount++;

        public void OnDrawableResize(int physicalWidth, int physicalHeight, float scaleFactor)
            => LastResize = (physicalWidth, physicalHeight, scaleFactor);

        public void Dispose() { }
    }

    private sealed class NativeOnlyOpenGlesProvider : INativeOpenGlesFramebufferProvider
    {
        public ulong FramebufferHandle { get; init; } = 11UL;
        public NativeSurfacePixelFormat SurfacePixelFormat { get; init; } = NativeSurfacePixelFormat.Bgra8888;
        public int MakeCurrentCalls { get; private set; }
        public int ReleaseCurrentCalls { get; private set; }
        public int SwapBuffersCalls { get; private set; }

        public nint GetProcAddress(string procName) => string.IsNullOrEmpty(procName) ? 0 : 0x6200;

        public bool MakeCurrent()
        {
            MakeCurrentCalls++;
            return true;
        }

        public void ReleaseCurrent() => ReleaseCurrentCalls++;

        public void SwapBuffers() => SwapBuffersCalls++;

        public void Dispose() { }
    }

    private sealed class PluggableTestRuntime : IImpellerSurfaceTestRuntime
    {
        private long _nextContext = 0x100;
        private long _nextSwapchain = 0x4000;

        public bool FailVulkanContext { get; set; }
        public NativeOnlyVulkanCaptureProvider? ActiveCaptureProvider { get; set; }
        public int VulkanContextCreates { get; private set; }
        public int VulkanSwapchainCreates { get; private set; }
        public int VulkanPresents { get; private set; }
        public int MetalContextCreates { get; private set; }
        public int MetalPresents { get; private set; }
        public int GlesContextCreates { get; private set; }
        public int GlesPresents { get; private set; }
        public int ContextDisposes { get; private set; }
        public ImpellerPixelFormat LastGlesPixelFormat { get; private set; }

        public bool TryCreateVulkanContext(Func<nint, nint, nint> procResolver, bool enableValidation, out nint contextHandle, out nint vkInstance)
        {
            if (FailVulkanContext)
            {
                contextHandle = 0;
                vkInstance = 0;
                return false;
            }
            _ = procResolver(0, 0);
            VulkanContextCreates++;
            contextHandle = unchecked((nint)Interlocked.Increment(ref _nextContext));
            vkInstance = 0xA000 + VulkanContextCreates;
            return true;
        }

        public bool TryCreateVulkanSwapchain(nint contextHandle, nint vkSurfaceKhr, out nint swapchainHandle)
        {
            VulkanSwapchainCreates++;
            swapchainHandle = unchecked((nint)Interlocked.Increment(ref _nextSwapchain));
            return true;
        }

        public void DisposeVulkanSwapchain(nint swapchainHandle) { }

        public bool TryDrawAndPresentVulkanSwapchain(nint swapchainHandle, int commandCount, int physicalWidth, int physicalHeight)
        {
            VulkanPresents++;
            ActiveCaptureProvider?.CompleteSimulatedCapture(0x16, 0x77, 0xFF);
            return swapchainHandle != 0;
        }

        public void DestroyVulkanSurfaceOnFailure(IVulkanSurfaceProvider provider, nint vkInstance, nint vkSurfaceKhr) { }

        public bool TryCreateMetalContext(out nint contextHandle)
        {
            MetalContextCreates++;
            contextHandle = unchecked((nint)Interlocked.Increment(ref _nextContext));
            return true;
        }

        public bool TryWrapDrawAndPresentMetalDrawable(nint contextHandle, nint metalDrawable, int commandCount, int physicalWidth, int physicalHeight)
        {
            MetalPresents++;
            return contextHandle != 0 && metalDrawable != 0;
        }

        public bool TryCreateOpenGlesContext(Func<string, nint> glProcResolver, out nint contextHandle)
        {
            _ = glProcResolver("glGetString");
            GlesContextCreates++;
            contextHandle = unchecked((nint)Interlocked.Increment(ref _nextContext));
            return true;
        }

        public bool TryWrapDrawAndPresentOpenGlesFbo(
            nint contextHandle,
            ulong fboHandle,
            ImpellerPixelFormat pixelFormat,
            int physicalWidth,
            int physicalHeight,
            int commandCount)
        {
            LastGlesPixelFormat = pixelFormat;
            GlesPresents++;
            return contextHandle != 0;
        }

        public void DisposeContext(nint contextHandle)
        {
            if (contextHandle != 0) ContextDisposes++;
        }
    }

    private sealed class ImpellerDerivedGlesProbe : IOpenGlesFramebufferProvider
    {
        public ulong FramebufferHandle => 1UL;
        public ImpellerPixelFormat PixelFormat { get; init; } = (Avalonia.NImpeller.ImpellerPixelFormat)1;
        public nint GetProcAddress(string procName) => 0;
        public bool MakeCurrent() => true;
        public void SwapBuffers() { }
        public void Dispose() { }
    }

    [Fact]
    public void FontRegistration_FromStream_ZeroRetention_DisposesImmediatelyAndSupportsLazyDeduplicatedLoading()
    {
        Assert.Throws<ArgumentException>(() => FontRegistration.FromStream("  ", static () => Stream.Null));
        Assert.Throws<ArgumentNullException>(() => FontRegistration.FromStream("StreamSans", null!));

        // Deterministic DeduplicationKey with and without deduplicationId
        var regDefaultA = FontRegistration.FromStream("StreamSans", static () => new MemoryStream([1, 2, 3]), weight: 600, style: TextFontStyle.Italic);
        var regDefaultB = FontRegistration.FromStream("StreamSans", static () => new MemoryStream([4, 5, 6]), weight: 600, style: TextFontStyle.Italic);
        var regExplicitId = FontRegistration.FromStream("StreamSans", static () => new MemoryStream([1, 2, 3]), weight: 600, style: TextFontStyle.Italic, deduplicationId: "v2");
        var regMetadata = new FontRegistration("StreamSans", Weight: 600, Style: TextFontStyle.Italic);

        Assert.Equal(regDefaultA.DeduplicationKey, regDefaultB.DeduplicationKey);
        Assert.NotEqual(regDefaultA.DeduplicationKey, regExplicitId.DeduplicationKey);
        Assert.NotEqual(regDefaultA.DeduplicationKey, regMetadata.DeduplicationKey);
        Assert.Contains("|stream:v2|", regExplicitId.DeduplicationKey, StringComparison.Ordinal);

        var eagerOpens = 0;
        var eagerDisposes = 0;
        var lazyOpens = 0;
        var lazyDisposes = 0;

        [MethodImpl(MethodImplOptions.NoInlining)]
        (ImpellerRenderBackend Backend, WeakReference EagerBufferRef, WeakReference LazyBufferRef) CreateBackendWithStreamFonts()
        {
            WeakReference? eagerWeak = null;
            WeakReference? lazyWeak = null;

            var eagerReg = FontRegistration.FromStream(
                "EagerStreamSans",
                () =>
                {
                    eagerOpens++;
                    // > 85 KB buffer (LOH-sized) created transiently and released as soon as the stream disposes
                    var transientLohBytes = new byte[96 * 1024];
                    transientLohBytes[0] = 0x4F;
                    transientLohBytes[^1] = 0x54;
                    eagerWeak = new WeakReference(transientLohBytes);
                    return new TrackingFontStream(transientLohBytes, canSeek: true, () => eagerDisposes++);
                },
                lazyLoad: false,
                scriptCoverage: FontScriptCoverage.Latin,
                deduplicationId: "eager-sans-1");

            var lazyReg = FontRegistration.FromStream(
                "LazyStreamCjk",
                () =>
                {
                    lazyOpens++;
                    // Non-seekable > 85 KB stream exercising multi-chunk ArrayPool<byte>.Shared reading
                    var transientCjkBytes = new byte[100 * 1024];
                    transientCjkBytes[0] = 0xAA;
                    lazyWeak = new WeakReference(transientCjkBytes);
                    return new TrackingFontStream(transientCjkBytes, canSeek: false, () => lazyDisposes++);
                },
                lazyLoad: true,
                scriptCoverage: FontScriptCoverage.Cjk,
                deduplicationId: "lazy-cjk-1");

            var backend = new ImpellerRenderBackend(
                ImpellerGraphicsApi.Vulkan,
                RenderExecutionMode.SingleThreaded,
                new FontRegistryOptions
                {
                    PrimaryFamily = "EagerStreamSans",
                    IncludeSystemDefaultFonts = false,
                    DefaultFallbackChain = ["EagerStreamSans", "LazyStreamCjk"],
                    CustomFonts = [eagerReg, lazyReg]
                });

            Assert.Equal(1, eagerOpens);
            Assert.Equal(1, eagerDisposes);
            Assert.Equal(0, lazyOpens);
            Assert.Equal(1, backend.RegisteredFontCount);
            Assert.Equal(1, backend.DeferredFontCount);

            // Trigger lazy CJK stream materialization on demand
            _ = backend.TextMeasurer.Measure(new TextMeasureRequest("中文流式字体", 16f));
            Assert.Equal(1, lazyOpens);
            Assert.Equal(1, lazyDisposes);
            Assert.True(backend.IsCjkFontLoaded);
            Assert.Equal(2, backend.RegisteredFontCount);
            Assert.Equal(0, backend.DeferredFontCount);
            Assert.Equal(100 * 1024L, backend.LazyFontBytesLoaded);

            // Re-registering the same deterministic key is a no-op (does not re-open stream)
            Assert.True(backend.RegisterFont(lazyReg));
            Assert.Equal(1, lazyOpens);

            return (backend, eagerWeak!, lazyWeak!);
        }

        var (streamBackend, eagerRef, lazyRef) = CreateBackendWithStreamFonts();
        using (streamBackend)
        {
            for (var attempt = 0; attempt < 3 && (eagerRef.IsAlive || lazyRef.IsAlive); attempt++)
            {
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
                GC.WaitForPendingFinalizers();
            }

            Assert.False(eagerRef.IsAlive);
            Assert.False(lazyRef.IsAlive);
        }
    }

    [Fact]
    public void DecodedImage_CreateFromOwnedBuffer_Resize_AndDecodeDownscaled_EliminateRedundantCopiesAndOversizedBuffers()
    {
        var owned = new byte[4 * 4 * 4];
        owned[0] = 22;
        owned[1] = 119;
        owned[2] = 255;
        owned[3] = 255;

        var direct = DecodedImage.CreateFromOwnedBuffer(4, 4, owned, isPremultiplied: true, ImageFormatKind.Png);
        Assert.True(MemoryMarshal.TryGetArray(direct.Rgba8888Memory, out var directSeg));
        Assert.Same(owned, directSeg.Array);
        Assert.Equal(ImageFormatKind.Png, direct.SourceFormat);

        var defensive = new DecodedImage(4, 4, owned);
        Assert.True(MemoryMarshal.TryGetArray(defensive.Rgba8888Memory, out var copySeg));
        Assert.NotSame(owned, copySeg.Array);

        Assert.Throws<ArgumentNullException>(() => DecodedImage.CreateFromOwnedBuffer(2, 2, null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => DecodedImage.CreateFromOwnedBuffer(0, 2, new byte[8]));
        Assert.Throws<ArgumentException>(() => DecodedImage.CreateFromOwnedBuffer(2, 2, new byte[12]));

        // Identity resize returns same immutable instance with zero allocation
        Assert.Same(direct, direct.Resize(4, 4));
        Assert.Throws<ArgumentOutOfRangeException>(() => direct.Resize(0, 4));
        Assert.Throws<ArgumentOutOfRangeException>(() => direct.Resize(4, -1));

        // >2x downscale uses full area-averaging box integration (outer border = 200, center 2x2 = 0 -> exact mean of 16 px = 150)
        var boxPixels = new byte[4 * 4 * 4];
        for (var y = 0; y < 4; y++)
        {
            for (var x = 0; x < 4; x++)
            {
                var isCenter = x is 1 or 2 && y is 1 or 2;
                var val = isCenter ? (byte)0 : (byte)200;
                var idx = (y * 4 + x) * 4;
                boxPixels[idx] = val;
                boxPixels[idx + 1] = val;
                boxPixels[idx + 2] = val;
                boxPixels[idx + 3] = 255;
            }
        }
        var boxSrc = DecodedImage.CreateFromOwnedBuffer(4, 4, boxPixels);
        var box1x1 = boxSrc.Resize(1, 1);
        Assert.Equal((1, 1), (box1x1.Width, box1x1.Height));
        Assert.Equal((150, 150, 150, 255), (box1x1.Rgba8888Pixels[0], box1x1.Rgba8888Pixels[1], box1x1.Rgba8888Pixels[2], box1x1.Rgba8888Pixels[3]));

        // Bilinear path (<=2x and upscale) + straight-alpha fringe prevention next to transparent pixel
        byte[] twoByOneStraight =
        [
            220, 100, 40, 255,
            0, 0, 0, 0
        ];
        var straightImg = new DecodedImage(2, 1, twoByOneStraight, isPremultiplied: false);
        var upscaled = straightImg.Resize(4, 2);
        Assert.False(upscaled.IsPremultiplied);
        Assert.Equal((4, 2), (upscaled.Width, upscaled.Height));
        // Semi-transparent interpolated pixel preserves RGB=(220, 100, 40) without dark fringe bleeding from (0,0,0,0)
        Assert.InRange(upscaled.Rgba8888Pixels[4], 218, 222);
        Assert.InRange(upscaled.Rgba8888Pixels[5], 98, 102);
        Assert.InRange(upscaled.Rgba8888Pixels[6], 38, 42);

        // SimdCodecsImageDecoder.DecodeDownscaled & TryDecodeDownscaled
        var rawWide = new byte[256 * 128 * 4];
        for (var i = 0; i < rawWide.Length; i += 4)
        {
            rawWide[i] = 22;
            rawWide[i + 1] = 119;
            rawWide[i + 2] = 255;
            rawWide[i + 3] = 255;
        }
        var pngWide = PngWriter.Encode(rawWide, 256, 128);
        var decoder = SimdCodecsImageDecoder.Default;

        var downscaled = decoder.DecodeDownscaled(pngWide, maxWidth: 64, maxHeight: 64);
        Assert.Equal((64, 32), (downscaled.Width, downscaled.Height));
        Assert.Equal(64L * 32L * 4L, downscaled.ByteSize);
        Assert.Equal((22, 119, 255, 255), (downscaled.Rgba8888Pixels[0], downscaled.Rgba8888Pixels[1], downscaled.Rgba8888Pixels[2], downscaled.Rgba8888Pixels[3]));

        // Within bounds: decodes directly without upscaling
        Assert.True(decoder.TryDecodeDownscaled(pngWide, maxWidth: 512, maxHeight: 512, out var unscaled));
        Assert.NotNull(unscaled);
        Assert.Equal((256, 128), (unscaled!.Width, unscaled.Height));

        // Invalid dimensions and invalid/corrupt streams
        Assert.False(decoder.TryDecodeDownscaled(pngWide, 0, 64, out _));
        Assert.False(decoder.TryDecodeDownscaled([1, 2, 3, 4], 64, 64, out _));
        Assert.False(decoder.TryDecodeDownscaled(pngWide.AsSpan(0, 12), 64, 64, out _));
        Assert.Throws<ArgumentOutOfRangeException>(() => decoder.DecodeDownscaled(pngWide, 0, 64));
        Assert.Throws<NotSupportedException>(() => decoder.DecodeDownscaled([1, 2, 3, 4], 64, 64));
        Assert.Throws<InvalidDataException>(() => decoder.DecodeDownscaled(pngWide.AsSpan(0, 12), 64, 64));
    }

    [Fact]
    public void ImageSourceRegistry_EvictIfUnchanged_ProtectsConcurrentReplacementsAndKeepsIdlePipelineClean()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var layout = new FlexLayoutEngine();
        using var backend = new ImpellerRenderBackend(ImpellerGraphicsApi.Vulkan, RenderExecutionMode.SingleThreaded);
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);

        Assert.False(pipeline.Images.EvictCpuPixelsAfterGpuUpload);
        pipeline.Images.EvictCpuPixelsAfterGpuUpload = true;
        Assert.True(pipeline.Images.EvictCpuPixelsAfterGpuUpload);

        var root = arena.CreateNode(ElementTag.Root, "Root");
        var imgNode = arena.CreateNode(ElementTag.Image, "CardImg");
        arena.GetLayoutSpec(imgNode) = new NodeLayoutSpec { HasExplicitWidth = true, Width = 64f, HasExplicitHeight = true, Height = 64f };
        arena.AppendChild(root, imgNode);

        var key = ImageKey.FromUri("evict://hero");
        var img1 = DecodedImage.CreateFromOwnedBuffer(16, 16, new byte[16 * 16 * 4]);
        var img2 = DecodedImage.CreateFromOwnedBuffer(16, 16, new byte[16 * 16 * 4]);

        pipeline.Images.Register(key, img1);
        pipeline.SetNodeImage(imgNode, key);
        Assert.False(pipeline.TickFrame(root, 200f, 200f).Skipped);
        Assert.False(pipeline.NeedsFrame(root, 200f, 200f));

        // Stale ContentId must NOT evict when key was already replaced by img2
        pipeline.Images.Register(key, img2);
        Assert.False(pipeline.Images.EvictIfUnchanged(key, img1.ContentId));
        Assert.Equal(1, pipeline.Images.Count);
        Assert.Equal(img2.ByteSize, pipeline.Images.TotalDecodedBytes);

        Assert.False(pipeline.TickFrame(root, 200f, 200f).Skipped);
        var versionBeforeEvict = pipeline.Images.MutationVersion;

        // Matching ContentId releases CPU buffer while keeping MutationVersion and idle frame-skip intact
        Assert.True(pipeline.Images.EvictIfUnchanged(key, img2.ContentId));
        Assert.Equal(0, pipeline.Images.Count);
        Assert.Equal(0L, pipeline.Images.TotalDecodedBytes);
        Assert.Equal(versionBeforeEvict, pipeline.Images.MutationVersion);
        Assert.False(pipeline.NeedsFrame(root, 200f, 200f));
    }

    [Fact]
    public void UseImpeller_AndImpellerRenderBackendFactory_SupportAllNativeSurfaceKindsFallbackAndSurfaceContracts()
    {
        // 1. PlatformSurfaceContracts inherit INative* contracts and bridge OpenGL ES pixel format
        IOpenGlesFramebufferProvider glesProbe = new ImpellerDerivedGlesProbe { PixelFormat = (Avalonia.NImpeller.ImpellerPixelFormat)1 };
        INativeOpenGlesFramebufferProvider nativeGlesView = glesProbe;
        Assert.Equal(NativeSurfacePixelFormat.Bgra8888, nativeGlesView.SurfacePixelFormat);
        Assert.True(typeof(INativeVulkanSurfaceProvider).IsAssignableFrom(typeof(IVulkanSurfaceProvider)));
        Assert.True(typeof(INativeVulkanSwapchainCaptureHost).IsAssignableFrom(typeof(IVulkanSwapchainCaptureHost)));
        Assert.True(typeof(INativeMetalDrawableSource).IsAssignableFrom(typeof(IMetalDrawableSource)));

        // 2. builder.UseImpeller(...) registers IWowUIRenderBackendFactory in DI and configures options
        var builder = new MinimalTestBuilder();
        builder.UseImpeller(o =>
        {
            o.GraphicsApi = ImpellerGraphicsApi.Vulkan;
            o.ExecutionMode = RenderExecutionMode.SingleThreaded;
        });

        using var sp = builder.Services.BuildServiceProvider();
        var diFactory = sp.GetRequiredService<IWowUIRenderBackendFactory>();
        Assert.Equal("NImpeller", diFactory.EngineName);

        var createOpts = new RenderBackendCreationOptions(
            ExecutionMode: RenderExecutionMode.DualThreadPipelined,
            Fonts: FontRegistryOptions.Default,
            MaxTextureCacheBytes: 12L * 1024L * 1024L,
            TrimCachesOnMinimize: false,
            PreferUncappedPresentMode: true);

        using (var headlessBackend = Assert.IsType<ImpellerRenderBackend>(
            diFactory.CreateBackend(NativeRenderSurface.CreateHeadless(800, 600, 1.25f), in createOpts)))
        {
            Assert.False(headlessBackend.IsNativeGpuActive);
            Assert.Equal(RenderExecutionMode.SingleThreaded, headlessBackend.ExecutionMode);
            Assert.Equal(12L * 1024L * 1024L, headlessBackend.MaxTextureCacheBytes);
            Assert.False(headlessBackend.TrimCachesOnMinimize);
            Assert.True(headlessBackend.PreferUncappedPresentMode);

            var dl = new DisplayList();
            dl.DrawText(
                new LayoutRect(8, 8, 200, 30),
                "Shadow Text",
                16f,
                0xFF111111u,
                new TextParagraphStyle { TextShadow = new TextShadowToken(1f, 2f, 6f, new ColorRgba(0, 0, 0, 128)) });
            headlessBackend.SubmitFrame(dl, 800f, 600f, 1.25f);
            Assert.Equal(1, headlessBackend.CompletedFrames);
            headlessBackend.TrimMemory(clearDisplayListCaches: true, clearTextures: true);
            Assert.Equal(0, headlessBackend.CachedBlurImageFilterCount);
        }

        // 3. Pure INativeVulkanSurfaceProvider + INativeVulkanSwapchainCaptureHost attach, capture, detach, and factory reattach
        var vkRuntime = new PluggableTestRuntime();
        using var vkProvider1 = new NativeOnlyVulkanCaptureProvider("Linux-Wayland");
        using var vkProvider2 = new NativeOnlyVulkanCaptureProvider("Linux-Wayland");
        vkRuntime.ActiveCaptureProvider = vkProvider1;

        var testFactory = new ImpellerRenderBackendFactory(
            new ImpellerRenderBackendOptions { ExecutionMode = RenderExecutionMode.SingleThreaded },
            vkRuntime);

        using (var vkBackend = Assert.IsType<ImpellerRenderBackend>(
            testFactory.CreateBackend(
                NativeRenderSurface.CreateVulkan(vkProvider1, 1280, 720, 1.5f),
                new RenderBackendCreationOptions(ExecutionMode: RenderExecutionMode.SingleThreaded))))
        {
            Assert.True(vkBackend.IsNativeGpuActive);
            Assert.Equal(ImpellerSurfaceKind.Vulkan, vkBackend.ActiveSurfaceKind);
            Assert.True(vkBackend.SupportsSurfaceCapture);

            var frame = new DisplayList();
            frame.DrawRect(new LayoutRect(0, 0, 100, 50), 0xFF1677FFu);
            vkBackend.RequestNextFrameCapture();
            vkBackend.SubmitFrame(frame, 853f, 480f, 1.5f);
            Assert.Equal(1, vkBackend.GpuPresentedFrames);
            Assert.True(vkBackend.TryConsumeCapturedFrame(out var cap) && cap.Succeeded);
            Assert.Equal((1280, 720), (cap.Frame.Width, cap.Frame.Height));

            // Detach & reattach through IWowUIRenderBackendFactory.AttachSurface preserves live Vulkan context
            vkBackend.DetachSurfaceKeepContext();
            Assert.True(vkBackend.IsContextAlive);
            Assert.False(vkBackend.HasAttachedSurface);
            Assert.Equal(1, vkProvider1.ForgetCount);

            vkRuntime.ActiveCaptureProvider = vkProvider2;
            testFactory.AttachSurface(vkBackend, NativeRenderSurface.CreateVulkan(vkProvider2, 1920, 1080, 2f));
            Assert.True(vkBackend.IsNativeGpuActive);
            Assert.Equal(1, vkRuntime.VulkanContextCreates);
            Assert.Equal(2, vkRuntime.VulkanSwapchainCreates);
            Assert.Equal(1, vkBackend.SurfaceReattachCount);
        }

        // 4. Vulkan failure with OpenGlesFallbackFactory seamlessly falls back to OpenGL ES and reattaches on GLES
        var fallbackRuntime = new PluggableTestRuntime { FailVulkanContext = true };
        var fallbackFactory = new ImpellerRenderBackendFactory(
            new ImpellerRenderBackendOptions { ExecutionMode = RenderExecutionMode.SingleThreaded },
            fallbackRuntime);
        using var failingVk = new NativeOnlyVulkanCaptureProvider("Android");
        using var fallbackGles = new NativeOnlyOpenGlesProvider { SurfacePixelFormat = NativeSurfacePixelFormat.Bgra8888 };

        using (var fbBackend = Assert.IsType<ImpellerRenderBackend>(
            fallbackFactory.CreateBackend(
                NativeRenderSurface.CreateVulkan(failingVk, 1080, 2400, 3f, () => fallbackGles),
                new RenderBackendCreationOptions(ExecutionMode: RenderExecutionMode.SingleThreaded))))
        {
            Assert.True(fbBackend.IsNativeGpuActive);
            Assert.Equal(ImpellerSurfaceKind.OpenGLES, fbBackend.ActiveSurfaceKind);
            Assert.Equal(1, fallbackRuntime.GlesContextCreates);

            var frame = new DisplayList();
            frame.DrawRect(new LayoutRect(0, 0, 80, 80), 0xFF52C41Au);
            fbBackend.SubmitFrame(frame, 360f, 800f, 3f);
            Assert.Equal(1, fallbackRuntime.GlesPresents);
            Assert.Equal((Avalonia.NImpeller.ImpellerPixelFormat)1, fallbackRuntime.LastGlesPixelFormat);
            Assert.Equal(1, fallbackGles.SwapBuffersCalls);

            fbBackend.DetachSurfaceKeepContext();
            fallbackFactory.AttachSurface(fbBackend, NativeRenderSurface.CreateVulkan(failingVk, 1080, 2400, 3f, () => fallbackGles));
            Assert.True(fbBackend.IsNativeGpuActive);
            Assert.Equal(1, fallbackRuntime.GlesContextCreates);
            Assert.Equal(1, fbBackend.SurfaceReattachCount);
        }

        // 5. Pure INativeMetalDrawableSource attach, present, detach, and factory reattach
        var metalRuntime = new PluggableTestRuntime();
        var metalFactory = new ImpellerRenderBackendFactory(
            new ImpellerRenderBackendOptions { ExecutionMode = RenderExecutionMode.SingleThreaded },
            metalRuntime);
        using var metalSource = new NativeOnlyMetalDrawableSource();

        using (var metalBackend = Assert.IsType<ImpellerRenderBackend>(
            metalFactory.CreateBackend(
                NativeRenderSurface.CreateMetal(metalSource, 1170, 2532, 3f),
                new RenderBackendCreationOptions(ExecutionMode: RenderExecutionMode.SingleThreaded))))
        {
            Assert.True(metalBackend.IsNativeGpuActive);
            Assert.Equal(ImpellerSurfaceKind.Metal, metalBackend.ActiveSurfaceKind);
            Assert.Equal((1170, 2532, 3f), metalSource.LastResize);

            var frame = new DisplayList();
            frame.DrawRect(new LayoutRect(0, 0, 50, 50), 0xFFFAAD14u);
            metalBackend.SubmitFrame(frame, 390f, 844f, 3f);
            Assert.Equal(1, metalRuntime.MetalPresents);
            Assert.Equal(1, metalSource.AcquiredCount);
            Assert.Equal(1, metalSource.ReleasedCount);

            metalBackend.DetachSurfaceKeepContext();
            metalFactory.AttachSurface(metalBackend, NativeRenderSurface.CreateMetal(metalSource, 2532, 1170, 3f));
            Assert.True(metalBackend.IsNativeGpuActive);
            Assert.Equal(1, metalRuntime.MetalContextCreates);
            Assert.Equal(1, metalBackend.SurfaceReattachCount);
        }

        // 6. Direct NativeRenderSurface.CreateOpenGles attach, present, detach, and factory reattach
        var directGlesRuntime = new PluggableTestRuntime();
        var directGlesFactory = new ImpellerRenderBackendFactory(
            new ImpellerRenderBackendOptions { ExecutionMode = RenderExecutionMode.SingleThreaded },
            directGlesRuntime);
        using var directGlesProvider = new NativeOnlyOpenGlesProvider { SurfacePixelFormat = NativeSurfacePixelFormat.Rgba8888 };

        using (var glesBackend = Assert.IsType<ImpellerRenderBackend>(
            directGlesFactory.CreateBackend(
                NativeRenderSurface.CreateOpenGles(directGlesProvider, 1280, 720, 2f),
                new RenderBackendCreationOptions(ExecutionMode: RenderExecutionMode.SingleThreaded))))
        {
            Assert.True(glesBackend.IsNativeGpuActive);
            Assert.Equal(ImpellerSurfaceKind.OpenGLES, glesBackend.ActiveSurfaceKind);

            var frame = new DisplayList();
            frame.DrawRect(new LayoutRect(0, 0, 40, 40), 0xFF1677FFu);
            glesBackend.SubmitFrame(frame, 640f, 360f, 2f);
            Assert.Equal(1, directGlesRuntime.GlesPresents);
            Assert.Equal(ImpellerPixelFormat.kImpellerPixelFormatRGBA8888, directGlesRuntime.LastGlesPixelFormat);

            glesBackend.DetachSurfaceKeepContext();
            directGlesFactory.AttachSurface(glesBackend, NativeRenderSurface.CreateOpenGles(directGlesProvider, 720, 1280, 2f));
            Assert.True(glesBackend.IsNativeGpuActive);
            Assert.Equal(1, directGlesRuntime.GlesContextCreates);
            Assert.Equal(1, glesBackend.SurfaceReattachCount);
        }
    }
}
