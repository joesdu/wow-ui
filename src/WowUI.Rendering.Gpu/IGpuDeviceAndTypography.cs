using System.Numerics;
using System.Runtime.InteropServices;
using WowUI.Layout;
using WowUI.Rendering.Abstractions;

namespace WowUI.Rendering.Gpu;

/// <summary>Shader primitive kind encoded into <c>GpuPrimitiveInstance.V6.Z</c>.</summary>
internal enum GpuPrimitiveKind : int
{
    /// <summary>Filled rounded or sharp rectangle (<c>V2</c> = premultiplied RGBA, <c>V1</c> = 4 corner radii).</summary>
    SolidRRect = 0,

    /// <summary>Stroked rounded or sharp border (<c>Solid</c>, <c>Dashed</c>, <c>Dotted</c>, <c>Double</c>).</summary>
    BorderRRect = 1,

    /// <summary>Oriented line segment (<c>Solid</c>, <c>Dashed</c>, <c>Dotted</c>).</summary>
    LineSegment = 2,

    /// <summary>Linear gradient rounded rectangle (2-stop inline or multi-stop RGBA atlas ramp row).</summary>
    LinearGradientRRect = 3,

    /// <summary>Radial gradient rounded rectangle (2-stop inline or multi-stop RGBA atlas ramp row).</summary>
    RadialGradientRRect = 4,

    /// <summary>Analytical 2D Gaussian-convolved rounded rectangle box-shadow (outer or inset, 0 offscreen passes).</summary>
    BoxShadowRRect = 5,

    /// <summary>Single-channel coverage alpha mask sampled from the R8 Glyph &amp; Vector Atlas, tinted by <c>V2</c>.</summary>
    AlphaMaskQuad = 6,

    /// <summary>Premultiplied RGBA8 quad sampled from the Color Atlas, an uploaded <see cref="DecodedImage"/> texture, or an offscreen <c>SaveLayer</c>.</summary>
    RgbaTextureQuad = 7
}

/// <summary>Texture resource bound to slot 0 for a <see cref="GpuDrawBatch"/>.</summary>
internal enum GpuBatchTextureKind : byte
{
    /// <summary>No external texture (or default R8/RGBA atlases only).</summary>
    AtlasOnly = 0,

    /// <summary>External uploaded <see cref="DecodedImage"/> GPU texture identified by <see cref="GpuDrawBatch.TextureHandle"/>.</summary>
    ExternalImage = 1,

    /// <summary>Transient offscreen <c>SaveLayer</c> render target identified by <see cref="GpuDrawBatch.OffscreenLayerIndex"/>.</summary>
    OffscreenLayer = 2
}

/// <summary>
/// 128-byte (8 x <see cref="Vector4"/>) ABI-stable GPU primitive instance shared identically across C#,
/// Direct3D 11 HLSL (<c>StructuredBuffer&lt;GpuPrimitiveInstance&gt;</c>), Apple Metal MSL, and Vulkan/GLES SPIR-V/GLSL.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
internal struct GpuPrimitiveInstance
{
    /// <summary><c>(LocalX, LocalY, Width, Height)</c> in local unscaled coordinates.</summary>
    public Vector4 V0;

    /// <summary><c>(RadiusTopLeft, RadiusTopRight, RadiusBottomRight, RadiusBottomLeft)</c> in local units.</summary>
    public Vector4 V1;

    /// <summary>Primary premultiplied RGBA color <c>(R, G, B, A)</c> in <c>[0..1]</c>.</summary>
    public Vector4 V2;

    /// <summary>Secondary premultiplied RGBA color <c>(R, G, B, A)</c> (gradient stop 1 or auxiliary color).</summary>
    public Vector4 V3;

    /// <summary>
    /// Auxiliary parameters by kind:
    /// <list type="bullet">
    /// <item>Atlas/Texture (<see cref="GpuPrimitiveKind.AlphaMaskQuad"/> / <see cref="GpuPrimitiveKind.RgbaTextureQuad"/>): <c>(U0, V0, U1, V1)</c></item>
    /// <item>LinearGradient: <c>(StartX, StartY, EndX, EndY)</c> in local coordinates</item>
    /// <item>RadialGradient: <c>(CenterX, CenterY, RadiusX, RadiusY)</c> in local coordinates</item>
    /// <item>BoxShadow: <c>(BlurSigma, Spread, IsInset ? 1 : 0, BoxRadius)</c></item>
    /// <item>Border/Line: <c>(StrokeWidth, StyleCode [0=Solid,1=Dashed,2=Dotted,3=Double], DashPeriod, LineEndYOffset)</c></item>
    /// </list>
    /// </summary>
    public Vector4 V4;

    /// <summary>2x2 affine linear matrix <c>(M11, M12, M21, M22)</c> mapping local units directly to physical pixels.</summary>
    public Vector4 V5;

    /// <summary><c>(TransPhysX, TransPhysY, (float)Kind, ExtraParam)</c> where <c>ExtraParam</c> carries ramp V-coord (<c>&gt;= 0</c> uses ramp, <c>&lt; 0</c> uses inline 2-stop) or image corner radius.</summary>
    public Vector4 V6;

    /// <summary>Axis-aligned physical-pixel clip rectangle <c>(ClipLeft, ClipTop, ClipRight, ClipBottom)</c>.</summary>
    public Vector4 V7;
}

/// <summary>
/// 80-byte (5 x <see cref="Vector4"/>) uniform constant block uploaded per draw batch.
/// Carries viewport dimensions and up to one active rounded/difference secondary clip region.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
internal struct GpuBatchUniforms
{
    /// <summary><c>(ViewportWidthPx, ViewportHeightPx, 2 / ViewportWidthPx, -2 / ViewportHeightPx)</c>.</summary>
    public Vector4 Viewport;

    /// <summary>Secondary clip rectangle in physical pixels <c>(X, Y, Width, Height)</c>.</summary>
    public Vector4 SecondaryClipRect;

    /// <summary>4-corner radii in physical pixels for <see cref="SecondaryClipRect"/>.</summary>
    public Vector4 SecondaryClipRadii;

    /// <summary><c>(ClipMode [0=None, 1=IntersectRRect, 2=DifferenceRectOrRRect], LinearSamplerFlag [1=Linear, 0=Nearest], Reserved, Reserved)</c>.</summary>
    public Vector4 Options;

    /// <summary>Difference-inner or nested clip rectangle <c>(X, Y, Width, Height)</c> when both an outer intersect and an inner difference clip are active simultaneously.</summary>
    public Vector4 TertiaryDiffRect;
}

/// <summary>Contiguous slice of <see cref="GpuPrimitiveInstance"/> items sharing texture bindings and secondary clip state.</summary>
internal readonly record struct GpuDrawBatch(
    int InstanceStart,
    int InstanceCount,
    GpuBatchTextureKind TextureKind,
    ulong TextureHandle,
    int OffscreenLayerIndex,
    bool UseNearestSampling,
    GpuBatchUniforms Uniforms);

/// <summary>Describes an offscreen <c>1x</c> RGBA8 <c>PushSaveLayer</c> compositing pass executed prior to batches referencing it.</summary>
internal readonly record struct GpuOffscreenLayerPass(
    int LayerIndex,
    int PhysicalWidth,
    int PhysicalHeight,
    int BatchStart,
    int BatchCount);

/// <summary>Atlas allocation returned by <see cref="IGpuGlyphAtlasSink"/> for a rasterized glyph or vector path mask.</summary>
internal readonly record struct GpuAtlasRegion(
    float U0,
    float V0,
    float U1,
    float V1,
    int PixelWidth,
    int PixelHeight,
    bool IsColorRgba);

/// <summary>Positioned physical-pixel glyph quad emitted by an <see cref="IGpuTextEngine"/>.</summary>
internal readonly record struct PositionedGlyphQuad(
    float PhysX,
    float PhysY,
    float PhysWidth,
    float PhysHeight,
    float U0,
    float V0,
    float U1,
    float V1,
    uint ColorRgba,
    bool IsColorGlyph);

/// <summary>Positioned logical or physical rectangle for span backgrounds, underlines, overlines, or strikethroughs.</summary>
internal readonly record struct PositionedDecorationRect(
    float PhysX,
    float PhysY,
    float PhysWidth,
    float PhysHeight,
    uint ColorRgba);

/// <summary>Sink interface letting <see cref="IGpuTextEngine"/> cache and pack rasterized glyph bitmaps into the shared GPU atlas.</summary>
internal interface IGpuGlyphAtlasSink
{
    /// <summary>Looks up a previously packed glyph by <paramref name="glyphCacheKey"/>.</summary>
    bool TryGetGlyph(ulong glyphCacheKey, out GpuAtlasRegion region);

    /// <summary>Inserts an 8-bit grayscale alpha glyph bitmap (<c>width * height</c> bytes) under <paramref name="glyphCacheKey"/>.</summary>
    bool TryInsertAlphaGlyph(ulong glyphCacheKey, int width, int height, ReadOnlySpan<byte> alphaPixels, out GpuAtlasRegion region);

    /// <summary>Inserts a premultiplied RGBA8888 color glyph bitmap (<c>width * height * 4</c> bytes) under <paramref name="glyphCacheKey"/>.</summary>
    bool TryInsertColorGlyph(ulong glyphCacheKey, int width, int height, ReadOnlySpan<byte> premulRgbaPixels, out GpuAtlasRegion region);
}

/// <summary>Platform text shaping, measurement, caret hit-testing, and glyph rasterization engine for <c>WowUI.Rendering.Gpu</c>.</summary>
internal interface IGpuTextEngine : IDisposable
{
    FontRegistryOptions FontOptions { get; }
    int RegisteredFontCount { get; }
    int DeferredFontCount { get; }
    bool IsCjkLoaded { get; }
    bool IsEmojiLoaded { get; }
    IReadOnlyList<string> GetRegisteredFamilies();
    FontRegistryMetrics GetFontMetrics();
    bool RegisterFont(FontRegistration registration);
    bool EnsureCjkFontsLoaded();
    bool EnsureEmojiFontsLoaded();

    TextMetrics MeasureText(in TextMeasureRequest request);
    RichTextMetrics MeasureRichText(string? plainText, float defaultFontSize, float maxWidth, TextParagraphStyle? style);
    TextCaretGeometry MeasureCaret(string text, int utf16CaretIndex, float fontSize, float maxWidth, TextParagraphStyle? style);
    int MeasureSelectionRects(string text, int utf16Start, int utf16End, float fontSize, float maxWidth, TextParagraphStyle? style, Span<LayoutRect> destination);
    int HitTestCaretIndex(string text, float x, float y, float fontSize, float maxWidth, TextParagraphStyle? style);

    /// <summary>
    /// Shapes and rasterizes <paramref name="text"/> (including rich <see cref="TextParagraphStyle.Spans"/>, ellipsis,
    /// alignment, baseline placement, decorations, and CJK/Emoji fallback) into physical-pixel <paramref name="outputGlyphs"/>
    /// and <paramref name="outputDecorations"/> positioned relative to physical draw box <paramref name="drawBoxPhys"/>.
    /// </summary>
    void LayoutAndRasterizeParagraph(
        string text,
        LayoutRect drawBoxPhys,
        float defaultFontSizeLogical,
        uint defaultColorRgba,
        float scaleFactor,
        TextParagraphStyle? style,
        IGpuGlyphAtlasSink atlas,
        List<PositionedGlyphQuad> outputGlyphs,
        List<PositionedDecorationRect> outputDecorations);

    void TrimCaches();
}

/// <summary>
/// Platform-native <c>1x</c> hardware GPU device HAL (Direct3D 11 on Windows, Metal on macOS/iOS, Vulkan 1x on Linux/Android).
/// Zero MSAA offscreen buffers and zero depth/stencil attachments.
/// </summary>
internal interface IGpuDeviceBackend : IDisposable
{
    string ApiName { get; }
    string PlatformLabel { get; }
    bool IsLiveHardware { get; }
    bool HasLiveDeviceContext => IsLiveHardware;
    uint DeviceGeneration => 1u;
    bool SupportsFrameCapture { get; }

    void PrepareFrameContext() { }
    void OnSurfaceChanged(int physicalWidth, int physicalHeight, float scaleFactor, int backingPhysicalWidth = 0, int backingPhysicalHeight = 0);
    void SetPreferUncappedPresent(bool preferUncapped);
    void DetachSurface();
    void AttachOrReattachSurface(in NativeRenderSurface surface);

    void SyncR8Atlas(int width, int height, ReadOnlySpan<byte> fullPixels, int dirtyX, int dirtyY, int dirtyW, int dirtyH, uint version);
    void SyncRgbaAtlas(int width, int height, ReadOnlySpan<byte> fullPixels, int dirtyX, int dirtyY, int dirtyW, int dirtyH, uint version);

    ulong UploadTexture(ulong existingHandle, int width, int height, ReadOnlySpan<byte> premultipliedRgba8888);
    void ReleaseTexture(ulong textureHandle);

    bool RenderAndPresent(
        ReadOnlySpan<GpuPrimitiveInstance> rootInstances,
        ReadOnlySpan<GpuDrawBatch> allBatches,
        int rootBatchStart,
        int rootBatchCount,
        ReadOnlySpan<GpuPrimitiveInstance> offscreenInstances,
        ReadOnlySpan<GpuOffscreenLayerPass> offscreenPasses,
        uint clearColorRgba,
        int viewportPhysicalWidth,
        int viewportPhysicalHeight,
        bool captureFrame,
        out FrameCaptureResult capturedFrame);

    void TrimMemory();
}
