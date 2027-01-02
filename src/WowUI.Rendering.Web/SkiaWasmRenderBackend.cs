using System.Buffers.Binary;
using System.Diagnostics;
using System.Numerics;
using SkiaSharp;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Rendering.Abstractions;
using WowUI.Style;

namespace WowUI.Rendering.Web;

/// <summary>Active surface mode used by <see cref="SkiaWasmRenderBackend"/>.</summary>
public enum SkiaWasmSurfaceMode : byte
{
    /// <summary>CPU raster RGBA8888 <see cref="SKSurface"/> with zero-copy linear memory exposure (browser 2D canvas fallback and desktop/headless tests).</summary>
    CpuRaster = 0,

    /// <summary>Hardware-accelerated WebGL2 / OpenGL ES <see cref="GRContext"/> + <see cref="SKSurface"/> (Skwasm GPU target in browser WASM).</summary>
    WebGl2Gpu = 1
}

/// <summary>
/// Primary WebAssembly rendering backend (Confirmed D-01: Skwasm / SkiaSharp 3.119.4) implementing both
/// <see cref="IRenderBackend"/> and <see cref="IRichTextMeasurer"/> over WowUI's platform-agnostic
/// <see cref="DisplayList"/> IR.
/// <para>
/// Supports both hardware WebGL2 GPU surfaces (<see cref="GRContext.CreateGl"/> + <see cref="SKSurface"/>) in browser WASM
/// and CPU raster RGBA8888 <see cref="SKSurface"/> with zero-copy <see cref="ReadOnlySpan{T}"/> pixel access,
/// PNG/BMP snapshot export, version-keyed <see cref="SKPicture"/> RepaintBoundary caching, and LRU <see cref="SKImage"/> textures.
/// </para>
/// </summary>
public sealed class SkiaWasmRenderBackend : IRenderBackend, IRichTextMeasurer, ITextCaretMeasurer
{
    private const float UnconstrainedParagraphWidth = 100_000f;
    private const int MaxCachedParagraphs = 512;
    private const int MaxCachedMeasures = 1024;

    private readonly record struct CachedSkiaLayer(uint Version, SKPicture Picture, int CommandCount, SKRect CullRect);
    private readonly record struct MeasureCacheKey(
        string Text,
        float FontSize,
        int FontWeight,
        float LineHeight,
        string Family,
        int MaxWidthQuarterPx,
        long FontEpoch,
        float LetterSpacing,
        CssWordBreak WordBreak,
        CssOverflowWrap OverflowWrap,
        CssFontStyle FontStyle);

    private readonly record struct StyledToken(
        string Text,
        SKTypeface Typeface,
        float FontSize,
        uint ColorRgba,
        uint BackgroundRgba,
        float LineHeightMultiplier,
        TextDecorations Decorations,
        uint DecorationColorRgba,
        bool IsNewline);

    private readonly record struct LaidOutRun(
        string Text,
        SKTypeface Typeface,
        float FontSize,
        float XOffset,
        float Width,
        float Ascent,
        float Descent,
        uint ColorRgba,
        uint BackgroundRgba,
        TextDecorations Decorations,
        uint DecorationColorRgba,
        float UnderlinePosition,
        float UnderlineThickness,
        float StrikeoutPosition,
        float StrikeoutThickness);

    private sealed class LaidOutLine
    {
        public List<LaidOutRun> Runs { get; } = [with(4)];
        public float Width;
        public float Height;
        public float Ascent;
        public float Descent;
        public float BaselineOffset;
        public float IdeographicOffset;
    }

    private sealed class LaidOutParagraph
    {
        public List<LaidOutLine> Lines { get; } = [with(2)];
        public float MaxLineWidth;
        public float TotalHeight;
        public float FirstLineAlphabeticBaseline;
        public float FirstLineIdeographicBaseline;
        public float MinIntrinsicWidth;
        public float MaxIntrinsicWidth;
        public bool DidExceedMaxLines;
        public TextAlignment Alignment;
        public float LetterSpacing;
    }

    private sealed class ParagraphCacheKey : IEquatable<ParagraphCacheKey>
    {
        private readonly string _text;
        private readonly float _fontSize;
        private readonly uint _colorRgba;
        private readonly int _layoutWidthQuarterPx;
        private readonly long _fontEpoch;
        private readonly int _fontWeight;
        private readonly TextFontStyle _fontStyle;
        private readonly float _lineHeight;
        private readonly uint _maxLines;
        private readonly string? _ellipsis;
        private readonly string? _fontFamily;
        private readonly TextAlignment _alignment;
        private readonly TextDecorations _decorations;
        private readonly uint _decorationColorRgba;
        private readonly float _letterSpacing;
        private readonly CssWordBreak _wordBreak;
        private readonly CssOverflowWrap _overflowWrap;
        private readonly string[]? _fallbackChain;
        private readonly TextSpanRun[]? _spans;
        private readonly int _hashCode;

        public ParagraphCacheKey(string text, float fontSize, uint colorRgba, int layoutWidthQuarterPx, long fontEpoch, TextParagraphStyle? style)
        {
            _text = text;
            _fontSize = fontSize;
            _colorRgba = colorRgba;
            _layoutWidthQuarterPx = layoutWidthQuarterPx;
            _fontEpoch = fontEpoch;
            _fontWeight = style is { FontWeight: > 0 } ? style.FontWeight : 400;
            _fontStyle = style?.FontStyle ?? TextFontStyle.Normal;
            _lineHeight = style?.LineHeight ?? 0f;
            _maxLines = style?.MaxLines ?? 0u;
            _ellipsis = style?.Ellipsis;
            _fontFamily = style?.FontFamily;
            _alignment = style?.Alignment ?? TextAlignment.Left;
            _decorations = style?.Decorations ?? TextDecorations.None;
            _decorationColorRgba = style?.DecorationColorRgba ?? 0u;
            _letterSpacing = style?.LetterSpacing ?? 0f;
            _wordBreak = style?.WordBreak ?? CssWordBreak.Normal;
            _overflowWrap = style?.OverflowWrap ?? CssOverflowWrap.Normal;

            if (style?.FontFallbackChain is { Count: > 0 } fc)
            {
                _fallbackChain = new string[fc.Count];
                for (var i = 0; i < fc.Count; i++) _fallbackChain[i] = fc[i];
            }

            if (style?.Spans is { Count: > 0 } sp)
            {
                _spans = new TextSpanRun[sp.Count];
                for (var i = 0; i < sp.Count; i++) _spans[i] = sp[i];
            }

            var hc = new HashCode();
            hc.Add(_text, StringComparer.Ordinal);
            hc.Add(_fontSize);
            hc.Add(_colorRgba);
            hc.Add(_layoutWidthQuarterPx);
            hc.Add(_fontEpoch);
            hc.Add(_fontWeight);
            hc.Add(_fontStyle);
            hc.Add(_lineHeight);
            hc.Add(_maxLines);
            hc.Add(_ellipsis, StringComparer.Ordinal);
            hc.Add(_fontFamily, StringComparer.OrdinalIgnoreCase);
            hc.Add(_alignment);
            hc.Add(_decorations);
            hc.Add(_decorationColorRgba);
            hc.Add(_letterSpacing);
            hc.Add(_wordBreak);
            hc.Add(_overflowWrap);
            if (_fallbackChain is not null)
            {
                for (var i = 0; i < _fallbackChain.Length; i++) hc.Add(_fallbackChain[i], StringComparer.OrdinalIgnoreCase);
            }
            if (_spans is not null)
            {
                for (var i = 0; i < _spans.Length; i++) hc.Add(_spans[i]);
            }
            _hashCode = hc.ToHashCode();
        }

        public bool Equals(ParagraphCacheKey? other)
        {
            if (other is null) return false;
            if (ReferenceEquals(this, other)) return true;
            if (_hashCode != other._hashCode
                || _layoutWidthQuarterPx != other._layoutWidthQuarterPx
                || _fontEpoch != other._fontEpoch
                || _colorRgba != other._colorRgba
                || _fontWeight != other._fontWeight
                || _fontStyle != other._fontStyle
                || _maxLines != other._maxLines
                || _alignment != other._alignment
                || _decorations != other._decorations
                || _decorationColorRgba != other._decorationColorRgba
                || _fontSize != other._fontSize
                || _lineHeight != other._lineHeight
                || _letterSpacing != other._letterSpacing
                || _wordBreak != other._wordBreak
                || _overflowWrap != other._overflowWrap
                || !string.Equals(_text, other._text, StringComparison.Ordinal)
                || !string.Equals(_ellipsis, other._ellipsis, StringComparison.Ordinal)
                || !string.Equals(_fontFamily, other._fontFamily, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if ((_fallbackChain?.Length ?? 0) != (other._fallbackChain?.Length ?? 0)) return false;
            if (_fallbackChain is not null && other._fallbackChain is not null)
            {
                for (var i = 0; i < _fallbackChain.Length; i++)
                {
                    if (!string.Equals(_fallbackChain[i], other._fallbackChain[i], StringComparison.OrdinalIgnoreCase)) return false;
                }
            }

            if ((_spans?.Length ?? 0) != (other._spans?.Length ?? 0)) return false;
            if (_spans is not null && other._spans is not null)
            {
                for (var i = 0; i < _spans.Length; i++)
                {
                    if (_spans[i] != other._spans[i]) return false;
                }
            }

            return true;
        }

        public override bool Equals(object? obj) => obj is ParagraphCacheKey other && Equals(other);
        public override int GetHashCode() => _hashCode;
    }

    private sealed class SkiaTextMeasurer(SkiaWasmRenderBackend backend) : ITextMeasurer
    {
        public bool IsNativeBacked => !backend.IsDisposed;
        public TextMetrics Measure(in TextMeasureRequest request) => backend.MeasureTextCached(in request);
    }

    private readonly bool _ownsFontManager;
    private readonly SkiaTextMeasurer _textMeasurer;
    private readonly Dictionary<uint, CachedSkiaLayer> _pictureLayerCache = [];
    private readonly Dictionary<ParagraphCacheKey, LaidOutParagraph> _paragraphCache = [];
    private readonly Dictionary<MeasureCacheKey, TextMetrics> _textMetricsCache = [];
    private readonly List<ScriptFontRun> _scriptRunScratch = [with(8)];

    private readonly SKPaint _fillPaint = new()
    {
        Style = SKPaintStyle.Fill,
        IsAntialias = true
    };

    private readonly SKPaint _strokePaint = new()
    {
        Style = SKPaintStyle.Stroke,
        IsAntialias = true
    };
    private readonly SKPaint _pathStrokePaint = new()
    {
        Style = SKPaintStyle.Stroke,
        IsAntialias = true
    };
    private readonly Dictionary<(uint PathId, VectorFillRule FillRule), SKPath> _pathCache = [];

    private readonly SKPaint _textPaint = new()
    {
        Style = SKPaintStyle.Fill,
        IsAntialias = true
    };

    private readonly SKPaint _decoPaint = new()
    {
        Style = SKPaintStyle.Stroke,
        IsAntialias = true
    };
    private readonly Dictionary<(CssBorderStyle Style, int StrokeQ), SKPathEffect> _dashPathEffectCache = [];

    // Active surface resources (CPU raster or WebGL2 GPU)
    private GRGlInterface? _glInterface;
    private GRContext? _grContext;
    private GRBackendRenderTarget? _glRenderTarget;
    private uint _glFramebufferId;
    private int _glSampleCount;
    private int _glStencilBits = 8;

    private SKSurface? _surface;
    private SKPixmap? _surfacePixmap;
    private bool _isSurfaceMinimized;
    private long _displayListCacheHits;
    private long _displayListCacheMisses;
    private bool _captureNextFramePending;
    private bool _hasCapturedFrameResult;
    private FrameCaptureResult _capturedFrameResult;

    internal event Action? Disposing;

    /// <summary>Creates a new Skwasm / SkiaSharp rendering backend.</summary>
    public SkiaWasmRenderBackend(
        FontRegistryOptions? fontOptions = null,
        long maxTextureCacheBytes = SkiaTextureCache.DefaultMaxBytes,
        SkiaFontManager? sharedFontManager = null)
    {
        if (sharedFontManager is not null)
        {
            FontManager = sharedFontManager;
            _ownsFontManager = false;
        }
        else
        {
            FontManager = new SkiaFontManager(fontOptions);
            _ownsFontManager = true;
        }

        TextureCache = new SkiaTextureCache(maxTextureCacheBytes);
        _textMeasurer = new SkiaTextMeasurer(this);
    }

    /// <inheritdoc />
    public string BackendName => SurfaceMode == SkiaWasmSurfaceMode.WebGl2Gpu
        ? "Skwasm (SkiaSharp WebGL2 GPU)"
        : "Skwasm (SkiaSharp CPU Raster)";

    /// <inheritdoc />
    public RenderExecutionMode ExecutionMode => RenderExecutionMode.SingleThreaded;

    /// <inheritdoc />
    public ITextMeasurer TextMeasurer => _textMeasurer;

    /// <inheritdoc />
    public IRichTextMeasurer RichTextMeasurer => this;

    /// <inheritdoc />
    public ITextCaretMeasurer? CaretMeasurer => this;

    /// <summary>Font manager backing glyph shaping and web font registration.</summary>
    public SkiaFontManager FontManager { get; }

    /// <summary>LRU <see cref="SKImage"/> texture cache backing <see cref="DisplayListCommandKind.DrawImage"/>.</summary>
    public SkiaTextureCache TextureCache { get; }

    /// <summary>Current rendering surface mode (<see cref="SkiaWasmSurfaceMode.WebGl2Gpu"/> or <see cref="SkiaWasmSurfaceMode.CpuRaster"/>).</summary>
    public SkiaWasmSurfaceMode SurfaceMode { get; private set; } = SkiaWasmSurfaceMode.CpuRaster;

    /// <summary>True when a hardware WebGL2 / OpenGL ES <see cref="GRContext"/> surface is attached.</summary>
    public bool IsWebGl2Active => SurfaceMode == SkiaWasmSurfaceMode.WebGl2Gpu && _grContext is not null && _surface is not null;

    /// <summary>True once <see cref="Dispose"/> has been called.</summary>
    public bool IsDisposed { get; private set; }

    /// <summary>Current physical pixel width of the active Skia surface.</summary>
    public int SurfacePhysicalWidth { get; private set; }

    /// <summary>Current physical pixel height of the active Skia surface.</summary>
    public int SurfacePhysicalHeight { get; private set; }

    /// <summary>Current HiDPI scale factor (<c>devicePixelRatio</c>).</summary>
    public float SurfaceScaleFactor { get; private set; } = 1f;

    /// <summary>Total frames submitted and rasterized.</summary>
    public int SubmittedFrames { get; private set; }

    /// <summary>Number of draw commands in the most recently submitted frame.</summary>
    public int LastCommandCount { get; private set; }

    /// <summary>Duration in milliseconds of the most recent frame rasterization.</summary>
    public double LastRasterMs { get; private set; }

    /// <summary>
    /// Zero-copy view over the most recently rendered RGBA8888 premultiplied pixel buffer when running in
    /// <see cref="SkiaWasmSurfaceMode.CpuRaster"/> mode (empty if no frame has been rendered yet or in WebGL2 GPU mode).
    /// </summary>
    public ReadOnlySpan<byte> PixelBufferRgba =>
        !IsDisposed && _surfacePixmap is not null
            ? _surfacePixmap.GetPixelSpan()
            : ReadOnlySpan<byte>.Empty;

    /// <summary>
    /// Raw native address of the RGBA8888 pixel buffer in linear memory for zero-copy WASM <c>HEAPU8</c> blitting
    /// (zero when no CPU raster surface is active).
    /// </summary>
    public nint PixelBufferAddress => !IsDisposed && _surfacePixmap is not null ? _surfacePixmap.GetPixels() : 0;

    /// <summary>Byte stride per scanline of the active CPU raster surface (<c>SurfacePhysicalWidth * 4</c>).</summary>
    public int PixelBufferRowBytes => !IsDisposed && _surfacePixmap is not null ? _surfacePixmap.RowBytes : 0;

    /// <summary>
    /// Optional callback invoked at the end of every <see cref="SubmitFrame"/> once Skia has flushed the frame,
    /// allowing browser hosts to blit linear memory pixels or present the WebGL2 framebuffer.
    /// </summary>
    public event Action<int, int, float>? FramePresented;

    /// <summary>
    /// Attempts to attach a Skwasm WebGL2 / OpenGL ES <see cref="GRContext"/> surface wrapping the specified framebuffer.
    /// Returns <see langword="false"/> without throwing when no active GL/WebGL2 context exists (leaving CPU raster active).
    /// </summary>
    public bool TryAttachWebGl2Surface(
        int physicalWidth,
        int physicalHeight,
        float scaleFactor = 1f,
        uint framebufferId = 0u,
        int sampleCount = 0,
        int stencilBits = 8,
        GRGlGetProcedureAddressDelegate? glProcLoader = null)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        if (physicalWidth <= 0 || physicalHeight <= 0)
        {
            return false;
        }

        GRGlInterface? glInterface = null;
        GRContext? grContext = null;
        GRBackendRenderTarget? renderTarget = null;
        SKSurface? gpuSurface = null;

        try
        {
            glInterface = glProcLoader is not null
                ? GRGlInterface.Create(glProcLoader)
                : GRGlInterface.Create();
            if (glInterface is null || !glInterface.Validate())
            {
                glInterface?.Dispose();
                return false;
            }

            grContext = GRContext.CreateGl(glInterface);
            if (grContext is null)
            {
                glInterface.Dispose();
                return false;
            }

            var fbInfo = new GRGlFramebufferInfo(framebufferId, SKColorType.Rgba8888.ToGlSizedFormat());
            renderTarget = new GRBackendRenderTarget(physicalWidth, physicalHeight, sampleCount, stencilBits, fbInfo);
            gpuSurface = SKSurface.Create(grContext, renderTarget, GRSurfaceOrigin.BottomLeft, SKColorType.Rgba8888);
            if (gpuSurface is null)
            {
                renderTarget.Dispose();
                grContext.Dispose();
                glInterface.Dispose();
                return false;
            }

            ReleaseSurfaceResources();

            _glInterface = glInterface;
            _grContext = grContext;
            _glRenderTarget = renderTarget;
            _glFramebufferId = framebufferId;
            _glSampleCount = sampleCount;
            _glStencilBits = stencilBits;
            _surface = gpuSurface;
            SurfaceMode = SkiaWasmSurfaceMode.WebGl2Gpu;
            SurfacePhysicalWidth = physicalWidth;
            SurfacePhysicalHeight = physicalHeight;
            SurfaceScaleFactor = MathF.Max(0.5f, scaleFactor);
            _isSurfaceMinimized = false;
            return true;
        }
        catch
        {
            gpuSurface?.Dispose();
            renderTarget?.Dispose();
            grContext?.Dispose();
            glInterface?.Dispose();
            return false;
        }
    }

    /// <summary>Detaches any active WebGL2 GPU surface and reverts cleanly to CPU raster mode.</summary>
    public void DetachWebGl2Surface()
    {
        if (IsDisposed) return;
        if (SurfaceMode != SkiaWasmSurfaceMode.WebGl2Gpu) return;
        ReleaseSurfaceResources();
        SurfaceMode = SkiaWasmSurfaceMode.CpuRaster;
    }

    /// <summary>Invalidates all cached paragraph layouts and text metrics (called automatically after web fonts load).</summary>
    public void InvalidateTextCaches()
    {
        _paragraphCache.Clear();
        _textMetricsCache.Clear();
    }

    /// <summary>
    /// Disposes and clears cached <see cref="SKPicture"/> repaint-boundary layers while keeping the active
    /// <see cref="SKSurface"/>, shaped paragraph cache, text metrics cache, and decoded textures warm.
    /// </summary>
    public void InvalidateLayerCache()
    {
        if (IsDisposed || _pictureLayerCache.Count == 0) return;
        foreach (var layer in _pictureLayerCache.Values)
        {
            layer.Picture.Dispose();
        }
        _pictureLayerCache.Clear();
    }

    /// <inheritdoc />
    public bool RegisterFontBytes(
        string familyAlias,
        ReadOnlySpan<byte> fontBytes,
        int weight = 400,
        TextFontStyle style = TextFontStyle.Normal,
        FontScriptCoverage coverage = FontScriptCoverage.All)
    {
        if (IsDisposed || string.IsNullOrWhiteSpace(familyAlias) || fontBytes.IsEmpty)
        {
            return false;
        }

        var loaded = FontManager.RegisterFontBytes(familyAlias, fontBytes, weight, style, coverage);
        if (loaded)
        {
            InvalidateTextCaches();
        }
        return loaded;
    }

    /// <inheritdoc />
    public bool SupportsSurfaceCapture => !IsDisposed && _surface is not null && SurfacePhysicalWidth > 0 && SurfacePhysicalHeight > 0;

    /// <inheritdoc />
    public void RequestNextFrameCapture()
    {
        if (IsDisposed) return;
        _hasCapturedFrameResult = false;
        _capturedFrameResult = default;
        _captureNextFramePending = true;
    }

    /// <inheritdoc />
    public bool TryConsumeCapturedFrame(out FrameCaptureResult result)
    {
        if (_hasCapturedFrameResult)
        {
            result = _capturedFrameResult;
            _hasCapturedFrameResult = false;
            _capturedFrameResult = default;
            return result.Succeeded;
        }

        result = FrameCaptureResult.Failure("No SkiaWasm surface capture has completed yet.");
        return false;
    }

    /// <inheritdoc />
    public bool TryCapturePresentedFrame(out FrameCaptureResult result)
    {
        if (IsDisposed || _surface is null || SurfacePhysicalWidth <= 0 || SurfacePhysicalHeight <= 0)
        {
            result = FrameCaptureResult.Failure("SkiaWasm surface is not initialized or minimized.");
            return false;
        }

        var totalBytes = checked(SurfacePhysicalWidth * SurfacePhysicalHeight * 4);
        var span = PixelBufferRgba;
        if (!span.IsEmpty && span.Length >= totalBytes)
        {
            var bgra = new byte[totalBytes];
            for (var i = 0; i + 3 < totalBytes; i += 4)
            {
                bgra[i] = span[i + 2];
                bgra[i + 1] = span[i + 1];
                bgra[i + 2] = span[i];
                bgra[i + 3] = span[i + 3];
            }
            result = FrameCaptureResult.Success(new CapturedFrame(SurfacePhysicalWidth, SurfacePhysicalHeight, CapturedPixelFormat.Bgra8888, bgra));
            return true;
        }

        using var readback = new SKBitmap(SurfacePhysicalWidth, SurfacePhysicalHeight, SKColorType.Bgra8888, SKAlphaType.Premul);
        if (_surface.ReadPixels(readback.Info, readback.GetPixels(), readback.RowBytes, 0, 0))
        {
            var copy = readback.GetPixelSpan().ToArray();
            result = FrameCaptureResult.Success(new CapturedFrame(SurfacePhysicalWidth, SurfacePhysicalHeight, CapturedPixelFormat.Bgra8888, copy));
            return true;
        }

        result = FrameCaptureResult.Failure("Failed to read pixels from SkiaWasm surface.");
        return false;
    }

    /// <inheritdoc />
    public void OnSurfaceChanged(int physicalWidth, int physicalHeight, float scaleFactor = 1f)
    {
        if (IsDisposed) return;

        var clampedScale = MathF.Max(0.5f, scaleFactor);
        SurfaceScaleFactor = clampedScale;

        if (physicalWidth <= 0 || physicalHeight <= 0)
        {
            _isSurfaceMinimized = true;
            SurfacePhysicalWidth = 0;
            SurfacePhysicalHeight = 0;
            return;
        }

        _isSurfaceMinimized = false;
        if (_surface is not null && physicalWidth == SurfacePhysicalWidth && physicalHeight == SurfacePhysicalHeight)
        {
            return;
        }

        EnsureSurface(physicalWidth, physicalHeight);
    }

    /// <inheritdoc />
    public void SubmitFrame(DisplayList displayList, float viewportWidth, float viewportHeight, float scaleFactor)
    {
        ArgumentNullException.ThrowIfNull(displayList);
        ObjectDisposedException.ThrowIf(IsDisposed, this);

        if (_isSurfaceMinimized || viewportWidth <= 0f || viewportHeight <= 0f)
        {
            return;
        }

        var t0 = Stopwatch.GetTimestamp();
        var clampedScale = MathF.Max(0.5f, scaleFactor);
        SurfaceScaleFactor = clampedScale;

        // Prefer explicit physical surface dimensions reported by OnSurfaceChanged to avoid 1px floating-point
        // Ceiling(viewportWidth * scale) drift (e.g. 1366 / 1.5 * 1.5 -> 1367) causing unnecessary SKSurface rebuilds.
        var targetPhysWidth = SurfacePhysicalWidth > 0
            ? SurfacePhysicalWidth
            : Math.Max(1, (int)MathF.Ceiling(viewportWidth * clampedScale));
        var targetPhysHeight = SurfacePhysicalHeight > 0
            ? SurfacePhysicalHeight
            : Math.Max(1, (int)MathF.Ceiling(viewportHeight * clampedScale));

        EnsureSurface(targetPhysWidth, targetPhysHeight);
        if (_surface is null)
        {
            return;
        }

        RetireCachedLayers(displayList);

        var canvas = _surface.Canvas;
        canvas.Clear(ToSkColor(displayList.ClearColorRgba));

        var rootSave = canvas.Save();
        try
        {
            canvas.Scale(clampedScale, clampedScale);
            ReplayCommands(displayList, displayList, canvas);
        }
        finally
        {
            canvas.RestoreToCount(rootSave);
        }

        _surface.Flush();
        _grContext?.Flush();

        SubmittedFrames++;
        LastCommandCount = displayList.CommandCount;
        LastRasterMs = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;

        if (_captureNextFramePending)
        {
            _captureNextFramePending = false;
            _ = TryCapturePresentedFrame(out _capturedFrameResult);
            _hasCapturedFrameResult = true;
        }

        FramePresented?.Invoke(SurfacePhysicalWidth, SurfacePhysicalHeight, clampedScale);
    }

    /// <inheritdoc />
    public void Flush()
    {
        if (IsDisposed) return;
        _surface?.Flush();
        _grContext?.Flush();
    }

    /// <summary>Samples a single RGBA8888 pixel from the most recent CPU raster frame (returns transparent black if out of bounds).</summary>
    public (byte R, byte G, byte B, byte A) SamplePixelRgba(int x, int y)
    {
        if (IsDisposed || _surfacePixmap is null) return (0, 0, 0, 0);
        if ((uint)x >= (uint)SurfacePhysicalWidth || (uint)y >= (uint)SurfacePhysicalHeight)
        {
            return (0, 0, 0, 0);
        }

        var span = _surfacePixmap.GetPixelSpan();
        var offset = (y * _surfacePixmap.RowBytes) + (x * 4);
        if (offset + 3 >= span.Length) return (0, 0, 0, 0);
        return (span[offset], span[offset + 1], span[offset + 2], span[offset + 3]);
    }

    private static readonly SKPngEncoderOptions FastLosslessPngOptions =
        new(SKPngEncoderFilterFlags.Sub, zLibLevel: 1);

    /// <summary>Encodes the most recent rendered Skia surface as lossless PNG bytes in memory.</summary>
    public byte[]? EncodeSnapshotPngBytes()
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        if (_surface is null || SurfacePhysicalWidth <= 0 || SurfacePhysicalHeight <= 0)
        {
            return null;
        }

        // Fast lossless path: peek surface pixels directly without copying into a snapshot image
        // and encode with Sub filter + zLib level 1 (~5-8x faster than default AllFilters/level 6).
        using var pixmap = _surface.PeekPixels();
        if (pixmap is not null)
        {
            using var fastData = pixmap.Encode(FastLosslessPngOptions);
            if (fastData is not null)
            {
                return fastData.ToArray();
            }
        }

        using var snapshot = _surface.Snapshot();
        if (snapshot is null) return null;
        using var data = snapshot.Encode(SKEncodedImageFormat.Png, 100);
        return data?.ToArray();
    }

    /// <summary>Encodes the most recent rendered Skia surface as a lossless PNG file at <paramref name="path"/>.</summary>
    public bool SaveSnapshotPng(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var bytes = EncodeSnapshotPngBytes();
        if (bytes is null || bytes.Length == 0)
        {
            return false;
        }

        var fullPath = Path.GetFullPath(path);
        var dir = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        File.WriteAllBytes(fullPath, bytes);
        return true;
    }

    /// <summary>
    /// Writes the most recent rendered frame as an uncompressed 32-bit BI_RGB Windows BMP file at <paramref name="path"/>
    /// (compatible with <c>VisualRegressionComparer</c> and <c>build/visual-diff.ps1</c>).
    /// </summary>
    public bool SaveSnapshotBmp(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        if (_surface is null || SurfacePhysicalWidth <= 0 || SurfacePhysicalHeight <= 0)
        {
            return false;
        }

        var width = SurfacePhysicalWidth;
        var height = SurfacePhysicalHeight;
        var pixelBytes = width * height * 4;
        SKBitmap? readbackBitmap = null;
        ReadOnlySpan<byte> rgba;
        int rowBytes;

        if (_surfacePixmap is not null)
        {
            rgba = _surfacePixmap.GetPixelSpan();
            rowBytes = _surfacePixmap.RowBytes;
        }
        else
        {
            var info = new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul);
            readbackBitmap = new SKBitmap(info);
            if (!_surface.ReadPixels(info, readbackBitmap.GetPixels(), readbackBitmap.RowBytes, 0, 0))
            {
                readbackBitmap.Dispose();
                return false;
            }
            rgba = readbackBitmap.GetPixelSpan();
            rowBytes = readbackBitmap.RowBytes;
        }

        try
        {
            const int headerSize = 14 + 40;
            var fileBytes = new byte[headerSize + pixelBytes];
            var dst = fileBytes.AsSpan();

            // BITMAPFILEHEADER (14 bytes)
            dst[0] = (byte)'B';
            dst[1] = (byte)'M';
            BinaryPrimitives.WriteUInt32LittleEndian(dst[2..], (uint)fileBytes.Length);
            BinaryPrimitives.WriteUInt32LittleEndian(dst[10..], headerSize);

            // BITMAPINFOHEADER (40 bytes), top-down (negative height) 32-bit BI_RGB BGRA
            BinaryPrimitives.WriteUInt32LittleEndian(dst[14..], 40u);
            BinaryPrimitives.WriteInt32LittleEndian(dst[18..], width);
            BinaryPrimitives.WriteInt32LittleEndian(dst[22..], -height);
            BinaryPrimitives.WriteUInt16LittleEndian(dst[26..], 1);
            BinaryPrimitives.WriteUInt16LittleEndian(dst[28..], 32);
            BinaryPrimitives.WriteUInt32LittleEndian(dst[30..], 0u); // BI_RGB
            BinaryPrimitives.WriteUInt32LittleEndian(dst[34..], (uint)pixelBytes);

            var outIdx = headerSize;
            for (var y = 0; y < height; y++)
            {
                var rowStart = y * rowBytes;
                for (var x = 0; x < width; x++)
                {
                    var s = rowStart + (x * 4);
                    var r = rgba[s];
                    var g = rgba[s + 1];
                    var b = rgba[s + 2];
                    var a = rgba[s + 3];
                    dst[outIdx++] = b;
                    dst[outIdx++] = g;
                    dst[outIdx++] = r;
                    dst[outIdx++] = a;
                }
            }

            var fullPath = Path.GetFullPath(path);
            var dir = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            File.WriteAllBytes(fullPath, fileBytes);
            return true;
        }
        finally
        {
            readbackBitmap?.Dispose();
        }
    }

    /// <inheritdoc />
    public RichTextMetrics MeasureRichText(string? plainText, float defaultFontSize, float maxWidth, TextParagraphStyle? style)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);

        var fontSize = defaultFontSize > 0f ? defaultFontSize : 14f;
        var hasConstraint = float.IsFinite(maxWidth) && maxWidth > 0f;
        var layoutWidth = hasConstraint ? maxWidth : UnconstrainedParagraphWidth;
        var hasSpans = style?.Spans is { Count: > 0 };
        var effectivePlain = hasSpans ? TextParagraphStyle.ConcatenateSpans(style!.Spans!) : (plainText ?? string.Empty);

        EnsureFontsForParagraph(effectivePlain, style);

        if (effectivePlain.Length == 0)
        {
            var tf = FontManager.ResolveTypeface(style?.FontFamily, style is { FontWeight: > 0 } ? style.FontWeight : 400, style?.FontStyle ?? TextFontStyle.Normal);
            ComputeLineMetrics(tf, fontSize, style?.LineHeight ?? 0f, out var lineH, out var baseline, out var ideo, out _, out _);
            return new RichTextMetrics(
                Width: 0f,
                Height: lineH,
                AlphabeticBaseline: baseline,
                IdeographicBaseline: ideo,
                LineCount: 1,
                MinIntrinsicWidth: 0f,
                MaxIntrinsicWidth: 0f,
                DidExceedMaxLines: false);
        }

        var para = GetOrBuildParagraph(effectivePlain, fontSize, colorRgba: 0xFF000000u, layoutWidth, style);
        var clampedWidth = hasConstraint ? MathF.Min(layoutWidth, para.MaxLineWidth) : para.MaxLineWidth;
        return new RichTextMetrics(
            Width: clampedWidth,
            Height: para.TotalHeight,
            AlphabeticBaseline: para.FirstLineAlphabeticBaseline,
            IdeographicBaseline: para.FirstLineIdeographicBaseline,
            LineCount: Math.Max(1, para.Lines.Count),
            MinIntrinsicWidth: para.MinIntrinsicWidth,
            MaxIntrinsicWidth: para.MaxIntrinsicWidth,
            DidExceedMaxLines: para.DidExceedMaxLines);
    }

    /// <inheritdoc />
    public GpuCacheStats GetCacheStats()
    {
        var cachedLayers = _pictureLayerCache.Count;
        var cachedDisplayLists = cachedLayers > 0 ? cachedLayers : (SubmittedFrames > 0 ? 1 : 0);
        var cachedParagraphs = _paragraphCache.Count;
        var cachedTextures = TextureCache.Count;
        var textureBytes = TextureCache.CurrentBytes;
        var surfaceBytes = (long)SurfacePhysicalWidth * SurfacePhysicalHeight * 4L;
        return new GpuCacheStats(
            BackendName: BackendName,
            CachedDisplayLists: cachedDisplayLists,
            CachedParagraphs: cachedParagraphs,
            CachedTextures: cachedTextures,
            EstimatedGpuMemoryBytes: surfaceBytes + textureBytes + (cachedParagraphs * 1024L) + (cachedLayers * 2048L) + (LastCommandCount * 64L),
            DisplayListCacheHits: _displayListCacheHits,
            DisplayListCacheMisses: _displayListCacheMisses,
            TextureCacheBytes: textureBytes,
            TextureCacheMaxBytes: TextureCache.MaxBytes,
            TextureCacheHits: TextureCache.Hits,
            TextureCacheMisses: TextureCache.Misses,
            TextureCacheEvictions: TextureCache.Evictions);
    }

    /// <summary>Disposes all Skia surfaces, cached <see cref="SKPicture"/> layers, <see cref="SKImage"/> textures, paints, and owned typefaces.</summary>
    public void Dispose()
    {
        if (IsDisposed) return;
        IsDisposed = true;
        Disposing?.Invoke();
        Disposing = null;

        foreach (var layer in _pictureLayerCache.Values)
        {
            layer.Picture.Dispose();
        }
        _pictureLayerCache.Clear();

        _paragraphCache.Clear();
        _textMetricsCache.Clear();
        TextureCache.Dispose();

        ReleaseSurfaceResources();

        _fillPaint.Dispose();
        _strokePaint.Dispose();
        foreach (var effect in _dashPathEffectCache.Values)
        {
            effect.Dispose();
        }
        _dashPathEffectCache.Clear();
        _pathStrokePaint.Dispose();
        _textPaint.Dispose();
        _decoPaint.Dispose();
        foreach (var cachedPath in _pathCache.Values)
        {
            cachedPath.Dispose();
        }
        _pathCache.Clear();

        if (_ownsFontManager)
        {
            FontManager.Dispose();
        }
    }

    private TextMetrics MeasureTextCached(in TextMeasureRequest request)
    {
        if (IsDisposed) return EstimatedTextMeasurer.Instance.Measure(in request);

        var fontSize = request.FontSize > 0f ? request.FontSize : 14f;
        var hasConstraint = float.IsFinite(request.MaxWidth) && request.MaxWidth > 0f;
        var widthBucket = hasConstraint ? Math.Max(1, (int)MathF.Ceiling(request.MaxWidth * 4f)) : -1;
        var family = string.IsNullOrEmpty(request.FontFamily) ? FontManager.PrimaryFamily : request.FontFamily;
        var text = request.Text ?? string.Empty;

        var fallbackChain = FontFallbackResolver.BuildFallbackChain(
            request.FontFamily,
            explicitFallbackChain: null,
            FontManager.Options.DefaultFallbackChain,
            FontManager.PrimaryFamily);
        if (FontManager.EnsureFontsLoadedFor(text.AsSpan(), fallbackChain))
        {
            InvalidateTextCaches();
        }

        var key = new MeasureCacheKey(
            text,
            fontSize,
            request.FontWeight,
            request.LineHeight,
            family,
            widthBucket,
            FontManager.FontEpoch,
            request.LetterSpacing,
            request.WordBreak,
            request.OverflowWrap,
            request.FontStyle);
        if (_textMetricsCache.TryGetValue(key, out var cached))
        {
            return cached;
        }

        var style = request.FontWeight != 400
            || request.FontStyle != CssFontStyle.Normal
            || request.LineHeight > 0f
            || !string.IsNullOrEmpty(request.FontFamily)
            || request.LetterSpacing != 0f
            || request.WordBreak != CssWordBreak.Normal
            || request.OverflowWrap != CssOverflowWrap.Normal
            ? new TextParagraphStyle
            {
                FontWeight = request.FontWeight,
                FontStyle = request.FontStyle == CssFontStyle.Italic ? TextFontStyle.Italic : TextFontStyle.Normal,
                LineHeight = request.LineHeight,
                FontFamily = request.FontFamily,
                LetterSpacing = request.LetterSpacing,
                WordBreak = request.WordBreak,
                OverflowWrap = request.OverflowWrap
            }
            : null;

        var rich = MeasureRichText(text, fontSize, request.MaxWidth, style);
        var measured = new TextMetrics(
            Width: rich.Width,
            Height: rich.Height,
            AlphabeticBaseline: rich.AlphabeticBaseline,
            LineCount: rich.LineCount,
            MinIntrinsicWidth: rich.MinIntrinsicWidth,
            MaxIntrinsicWidth: rich.MaxIntrinsicWidth);

        if (_textMetricsCache.Count >= MaxCachedMeasures)
        {
            _textMetricsCache.Clear();
        }
        _textMetricsCache[key] = measured;
        return measured;
    }

    private void EnsureSurface(int physicalWidth, int physicalHeight)
    {
        if (_surface is not null
            && physicalWidth == SurfacePhysicalWidth
            && physicalHeight == SurfacePhysicalHeight)
        {
            return;
        }

        if (SurfaceMode == SkiaWasmSurfaceMode.WebGl2Gpu && _grContext is not null)
        {
            _surfacePixmap?.Dispose();
            _surfacePixmap = null;
            _surface?.Dispose();
            _surface = null;
            _glRenderTarget?.Dispose();
            _glRenderTarget = null;

            var fbInfo = new GRGlFramebufferInfo(_glFramebufferId, SKColorType.Rgba8888.ToGlSizedFormat());
            _glRenderTarget = new GRBackendRenderTarget(physicalWidth, physicalHeight, _glSampleCount, _glStencilBits, fbInfo);
            _surface = SKSurface.Create(_grContext, _glRenderTarget, GRSurfaceOrigin.BottomLeft, SKColorType.Rgba8888);
            if (_surface is not null)
            {
                SurfacePhysicalWidth = physicalWidth;
                SurfacePhysicalHeight = physicalHeight;
                return;
            }

            // Fallback cleanly to CPU raster if WebGL2 surface resize failed
            ReleaseSurfaceResources();
            SurfaceMode = SkiaWasmSurfaceMode.CpuRaster;
        }

        _surfacePixmap?.Dispose();
        _surfacePixmap = null;
        _surface?.Dispose();
        _surface = null;

        var info = new SKImageInfo(physicalWidth, physicalHeight, SKColorType.Rgba8888, SKAlphaType.Premul);
        _surface = SKSurface.Create(info)
            ?? throw new InvalidOperationException($"SkiaSharp failed to allocate {physicalWidth}x{physicalHeight} RGBA8888 SKSurface.");
        _surfacePixmap = _surface.PeekPixels();
        SurfacePhysicalWidth = physicalWidth;
        SurfacePhysicalHeight = physicalHeight;
    }

    private void ReleaseSurfaceResources()
    {
        _surfacePixmap?.Dispose();
        _surfacePixmap = null;
        _surface?.Dispose();
        _surface = null;
        _glRenderTarget?.Dispose();
        _glRenderTarget = null;
        _grContext?.Dispose();
        _grContext = null;
        _glInterface?.Dispose();
        _glInterface = null;
        SurfacePhysicalWidth = 0;
        SurfacePhysicalHeight = 0;
    }

    private void ReplayCommands(DisplayList rootFrameList, DisplayList currentList, SKCanvas canvas)
    {
        var commands = currentList.Commands;
        for (var i = 0; i < commands.Count; i++)
        {
            var cmd = commands[i];
            switch (cmd.Kind)
            {
                case DisplayListCommandKind.PushTransform:
                    canvas.Save();
                    canvas.Translate(cmd.Rect.X, cmd.Rect.Y);
                    break;

                case DisplayListCommandKind.PushTransformMatrix:
                {
                    canvas.Save();
                    var skMatrix = ToSkMatrix(cmd.Transform);
                    canvas.Concat(in skMatrix);
                    break;
                }

                case DisplayListCommandKind.PopTransform:
                    canvas.Restore();
                    break;

                case DisplayListCommandKind.PushClipRect:
                    canvas.Save();
                    canvas.ClipRect(ToSkRect(cmd.Rect), ToSkClipOp(cmd.ClipOp), antialias: true);
                    break;

                case DisplayListCommandKind.PushClipRRect:
                {
                    canvas.Save();
                    using var clipRRect = ToSkRoundRect(cmd.Rect, cmd.Radius);
                    canvas.ClipRoundRect(clipRRect, ToSkClipOp(cmd.ClipOp), antialias: true);
                    break;
                }

                case DisplayListCommandKind.PopClip:
                    canvas.Restore();
                    break;

                case DisplayListCommandKind.PushSaveLayer:
                {
                    var alpha = (byte)MathF.Round(Math.Clamp(cmd.Opacity, 0f, 1f) * 255f);
                    using var layerPaint = new SKPaint
                    {
                        Color = new SKColor(255, 255, 255, alpha),
                        IsAntialias = true
                    };
                    if (cmd.Rect.Width > 0f && cmd.Rect.Height > 0f)
                    {
                        canvas.SaveLayer(ToSkRect(cmd.Rect), layerPaint);
                    }
                    else
                    {
                        canvas.SaveLayer(layerPaint);
                    }
                    break;
                }

                case DisplayListCommandKind.PopSaveLayer:
                    canvas.Restore();
                    break;

                case DisplayListCommandKind.DrawRect:
                    if (cmd.Rect.Width > 0f && cmd.Rect.Height > 0f && (cmd.ColorRgba >> 24) != 0)
                    {
                        _fillPaint.Color = ToSkColor(cmd.ColorRgba);
                        canvas.DrawRect(ToSkRect(cmd.Rect), _fillPaint);
                    }
                    break;

                case DisplayListCommandKind.DrawRRect:
                    if (cmd.Rect.Width > 0f && cmd.Rect.Height > 0f && (cmd.ColorRgba >> 24) != 0)
                    {
                        _fillPaint.Color = ToSkColor(cmd.ColorRgba);
                        if (cmd.CornerRadii.HasAnyOverride)
                        {
                            using var rr = ToSkCornerRoundRect(cmd.Rect, cmd.Radius, cmd.CornerRadii);
                            canvas.DrawRoundRect(rr, _fillPaint);
                        }
                        else if (cmd.Radius > 0f)
                        {
                            using var rr = ToSkRoundRect(cmd.Rect, cmd.Radius);
                            canvas.DrawRoundRect(rr, _fillPaint);
                        }
                        else
                        {
                            canvas.DrawRect(ToSkRect(cmd.Rect), _fillPaint);
                        }
                    }
                    break;

                case DisplayListCommandKind.DrawBorderRRect:
                    DrawBorderRRectCommand(canvas, in cmd);
                    break;

                case DisplayListCommandKind.DrawLine:
                    DrawLineCommand(canvas, in cmd);
                    break;

                case DisplayListCommandKind.DrawBoxShadow:
                    DrawBoxShadowCommand(canvas, in cmd);
                    break;

                case DisplayListCommandKind.DrawBackdropBlurRRect:
                    DrawBackdropBlurRRectCommand(canvas, in cmd);
                    break;

                case DisplayListCommandKind.DrawLinearGradientRRect:
                    if (cmd.Gradient is LinearGradientBrush linearGrad)
                    {
                        DrawLinearGradientCommand(canvas, in cmd, linearGrad);
                    }
                    break;

                case DisplayListCommandKind.DrawRadialGradientRRect:
                    if (cmd.Gradient is RadialGradientBrush radialGrad)
                    {
                        DrawRadialGradientCommand(canvas, in cmd, radialGrad);
                    }
                    break;

                case DisplayListCommandKind.DrawImage:
                    DrawImageCommand(rootFrameList, canvas, in cmd);
                    break;

                case DisplayListCommandKind.DrawPath:
                    DrawPathCommand(canvas, in cmd);
                    break;

                case DisplayListCommandKind.DrawText:
                    DrawTextCommand(canvas, in cmd);
                    break;

                case DisplayListCommandKind.DrawLayer:
                    DrawLayerCommand(rootFrameList, canvas, in cmd);
                    break;
            }
        }
    }

    private void DrawLayerCommand(DisplayList rootFrameList, SKCanvas canvas, in DisplayListCommand cmd)
    {
        var picture = GetOrBuildPictureLayer(rootFrameList, cmd.LayerId, cmd.LayerVersion, cmd.Rect);
        if (picture is null) return;

        canvas.Save();
        canvas.Translate(cmd.Rect.X, cmd.Rect.Y);

        var opacity = Math.Clamp(cmd.Opacity, 0f, 1f);
        if (opacity < 0.999f)
        {
            var alpha = (byte)MathF.Round(opacity * 255f);
            using var opacityPaint = new SKPaint
            {
                Color = new SKColor(255, 255, 255, alpha),
                IsAntialias = true
            };
            canvas.DrawPicture(picture, opacityPaint);
        }
        else
        {
            canvas.DrawPicture(picture);
        }

        canvas.Restore();
    }

    private SKPicture? GetOrBuildPictureLayer(DisplayList rootFrameList, uint layerId, uint layerVersion, LayoutRect layerRect)
    {
        if (_pictureLayerCache.TryGetValue(layerId, out var cached) && cached.Version == layerVersion)
        {
            _displayListCacheHits++;
            return cached.Picture;
        }

        if (!rootFrameList.TryGetLayer(layerId, out var layerIr) || layerIr is null)
        {
            return cached.Picture;
        }

        _displayListCacheMisses++;
        // Use a generous cull rect so overflowing shadows/transforms inside translucent RepaintBoundary layers are not clipped.
        var pad = MathF.Max(1024f, MathF.Max(layerRect.Width, layerRect.Height));
        var cullRect = new SKRect(
            -pad,
            -pad,
            MathF.Max(1f, layerRect.Width) + pad,
            MathF.Max(1f, layerRect.Height) + pad);

        using var recorder = new SKPictureRecorder();
        var recordCanvas = recorder.BeginRecording(cullRect);
        ReplayCommands(rootFrameList, layerIr, recordCanvas);
        var built = recorder.EndRecording();
        if (built is null) return null;

        if (_pictureLayerCache.TryGetValue(layerId, out var stale))
        {
            stale.Picture.Dispose();
        }
        _pictureLayerCache[layerId] = new CachedSkiaLayer(layerVersion, built, layerIr.CommandCount, cullRect);
        return built;
    }

    private void RetireCachedLayers(DisplayList frameDisplayList)
    {
        var retired = frameDisplayList.RetiredLayerIds;
        for (var i = 0; i < retired.Count; i++)
        {
            if (_pictureLayerCache.Remove(retired[i], out var removed))
            {
                removed.Picture.Dispose();
            }
        }
    }

    private SKPathEffect GetOrCreateDashEffect(CssBorderStyle style, float strokeWidth)
    {
        var strokeQ = Math.Max(1, (int)MathF.Round(strokeWidth * 4f));
        var key = (style, strokeQ);
        if (_dashPathEffectCache.TryGetValue(key, out var cached))
        {
            return cached;
        }

        if (_dashPathEffectCache.Count >= 128)
        {
            foreach (var existing in _dashPathEffectCache.Values) existing.Dispose();
            _dashPathEffectCache.Clear();
        }

        var intervals = style == CssBorderStyle.Dotted
            ? new[] { 0.01f, MathF.Max(2f, strokeWidth * 2f) }
            : new[] { MathF.Max(3f, strokeWidth * 3f), MathF.Max(2f, strokeWidth * 2f) };
        var effect = SKPathEffect.CreateDash(intervals, 0f);
        _dashPathEffectCache[key] = effect;
        return effect;
    }

    private void DrawBorderRRectCommand(SKCanvas canvas, in DisplayListCommand cmd)
    {
        if (cmd.BorderStyle == CssBorderStyle.None || cmd.Rect.Width <= 0f || cmd.Rect.Height <= 0f || (cmd.ColorRgba >> 24) == 0)
        {
            return;
        }

        var w = MathF.Max(1f, cmd.StrokeWidth);
        _strokePaint.Color = ToSkColor(cmd.ColorRgba);

        if (cmd.BorderStyle == CssBorderStyle.Double)
        {
            var lineW = MathF.Max(1f, w / 3f);
            var outerInset = lineW * 0.5f;
            var innerInset = MathF.Max(outerInset + (lineW * 2f), w - (lineW * 0.5f));
            _strokePaint.StrokeWidth = lineW;
            _strokePaint.StrokeCap = SKStrokeCap.Butt;
            _strokePaint.PathEffect = null;
            var outerW = cmd.Rect.Width - (outerInset * 2f);
            var outerH = cmd.Rect.Height - (outerInset * 2f);
            if (outerW > 0.5f && outerH > 0.5f)
            {
                DrawStrokeRectOrRRect(
                    canvas,
                    new LayoutRect(cmd.Rect.X + outerInset, cmd.Rect.Y + outerInset, outerW, outerH),
                    MathF.Max(0f, cmd.Radius - outerInset));
            }
            var innerW = cmd.Rect.Width - (innerInset * 2f);
            var innerH = cmd.Rect.Height - (innerInset * 2f);
            if (innerW > 0.5f && innerH > 0.5f)
            {
                DrawStrokeRectOrRRect(
                    canvas,
                    new LayoutRect(cmd.Rect.X + innerInset, cmd.Rect.Y + innerInset, innerW, innerH),
                    MathF.Max(0f, cmd.Radius - innerInset));
            }
            return;
        }

        _strokePaint.StrokeWidth = w;
        if (cmd.BorderStyle is CssBorderStyle.Dashed or CssBorderStyle.Dotted)
        {
            _strokePaint.StrokeCap = cmd.BorderStyle == CssBorderStyle.Dotted ? SKStrokeCap.Round : SKStrokeCap.Butt;
            _strokePaint.PathEffect = GetOrCreateDashEffect(cmd.BorderStyle, w);
            DrawStrokeRectOrRRect(canvas, cmd.Rect, cmd.Radius);
            _strokePaint.PathEffect = null;
            _strokePaint.StrokeCap = SKStrokeCap.Butt;
            return;
        }

        _strokePaint.StrokeCap = SKStrokeCap.Butt;
        _strokePaint.PathEffect = null;
        DrawStrokeRectOrRRect(canvas, cmd.Rect, cmd.Radius, cmd.CornerRadii);
    }

    private void DrawStrokeRectOrRRect(SKCanvas canvas, LayoutRect rect, float radius, CornerRadii corners = default)
    {
        if (corners.HasAnyOverride)
        {
            using var rr = ToSkCornerRoundRect(rect, radius, corners);
            canvas.DrawRoundRect(rr, _strokePaint);
        }
        else if (radius > 0f)
        {
            using var rr = ToSkRoundRect(rect, radius);
            canvas.DrawRoundRect(rr, _strokePaint);
        }
        else
        {
            canvas.DrawRect(ToSkRect(rect), _strokePaint);
        }
    }

    private static SKRoundRect ToSkCornerRoundRect(LayoutRect rect, float fallbackRadius, CornerRadii corners)
    {
        var tl = MathF.Max(0f, corners.ResolveTopLeft(fallbackRadius));
        var tr = MathF.Max(0f, corners.ResolveTopRight(fallbackRadius));
        var br = MathF.Max(0f, corners.ResolveBottomRight(fallbackRadius));
        var bl = MathF.Max(0f, corners.ResolveBottomLeft(fallbackRadius));
        var rr = new SKRoundRect();
        rr.SetRectRadii(ToSkRect(rect), [new SKPoint(tl, tl), new SKPoint(tr, tr), new SKPoint(br, br), new SKPoint(bl, bl)]);
        return rr;
    }

    private void DrawLineCommand(SKCanvas canvas, in DisplayListCommand cmd)
    {
        if (cmd.BorderStyle == CssBorderStyle.None || (cmd.ColorRgba >> 24) == 0)
        {
            return;
        }

        var x1 = cmd.Rect.X;
        var y1 = cmd.Rect.Y;
        var x2 = x1 + cmd.Rect.Width;
        var y2 = y1 + cmd.Rect.Height;
        var w = MathF.Max(1f, cmd.StrokeWidth);
        _strokePaint.Color = ToSkColor(cmd.ColorRgba);

        if (cmd.BorderStyle == CssBorderStyle.Double)
        {
            var lineW = MathF.Max(1f, w / 3f);
            var offset = MathF.Max(lineW, (w - lineW) * 0.5f);
            _strokePaint.StrokeWidth = lineW;
            _strokePaint.StrokeCap = SKStrokeCap.Butt;
            _strokePaint.PathEffect = null;
            var dx = x2 - x1;
            var dy = y2 - y1;
            var len = MathF.Sqrt((dx * dx) + (dy * dy));
            if (len > 0.001f)
            {
                var nx = -dy / len * offset;
                var ny = dx / len * offset;
                canvas.DrawLine(x1 + nx, y1 + ny, x2 + nx, y2 + ny, _strokePaint);
                canvas.DrawLine(x1 - nx, y1 - ny, x2 - nx, y2 - ny, _strokePaint);
            }
            return;
        }

        _strokePaint.StrokeWidth = w;
        if (cmd.BorderStyle is CssBorderStyle.Dashed or CssBorderStyle.Dotted)
        {
            _strokePaint.StrokeCap = cmd.BorderStyle == CssBorderStyle.Dotted ? SKStrokeCap.Round : SKStrokeCap.Butt;
            _strokePaint.PathEffect = GetOrCreateDashEffect(cmd.BorderStyle, w);
            canvas.DrawLine(x1, y1, x2, y2, _strokePaint);
            _strokePaint.PathEffect = null;
            _strokePaint.StrokeCap = SKStrokeCap.Butt;
            return;
        }

        _strokePaint.StrokeCap = SKStrokeCap.Butt;
        _strokePaint.PathEffect = null;
        canvas.DrawLine(x1, y1, x2, y2, _strokePaint);
    }

    private static void DrawBackdropBlurRRectCommand(SKCanvas canvas, in DisplayListCommand cmd)
    {
        if (cmd.BlurRadius <= 0.05f || cmd.Rect.Width <= 0f || cmd.Rect.Height <= 0f)
        {
            return;
        }

        var opacity = Math.Clamp(cmd.Opacity, 0f, 1f);
        if (opacity <= 0.001f)
        {
            return;
        }

        var sigma = cmd.BlurRadius;
        using var blurFilter = SKImageFilter.CreateBlur(sigma, sigma, SKShaderTileMode.Clamp);
        if (blurFilter is null)
        {
            return;
        }

        SKPaint? opacityPaint = null;
        var saveCount = canvas.Save();
        try
        {
            var bounds = ToSkRect(cmd.Rect);
            if (cmd.CornerRadii.HasAnyOverride)
            {
                using var rr = ToSkCornerRoundRect(cmd.Rect, cmd.Radius, cmd.CornerRadii);
                canvas.ClipRoundRect(rr, SKClipOperation.Intersect, antialias: true);
            }
            else if (cmd.Radius > 0f)
            {
                using var rr = ToSkRoundRect(cmd.Rect, cmd.Radius);
                canvas.ClipRoundRect(rr, SKClipOperation.Intersect, antialias: true);
            }
            else
            {
                canvas.ClipRect(bounds, SKClipOperation.Intersect, antialias: true);
            }

            if (opacity < 0.999f)
            {
                var alpha = (byte)MathF.Round(opacity * 255f);
                opacityPaint = new SKPaint
                {
                    Color = new SKColor(255, 255, 255, alpha),
                    IsAntialias = true
                };
            }

            var pad = MathF.Ceiling(sigma * 3f);
            var paddedBounds = new SKRect(bounds.Left - pad, bounds.Top - pad, bounds.Right + pad, bounds.Bottom + pad);
            var rec = new SKCanvasSaveLayerRec
            {
                Bounds = paddedBounds,
                Backdrop = blurFilter,
                Paint = opacityPaint
            };
            canvas.SaveLayer(rec);
        }
        finally
        {
            canvas.RestoreToCount(saveCount);
            opacityPaint?.Dispose();
        }
    }

    private static void DrawBoxShadowCommand(SKCanvas canvas, in DisplayListCommand cmd)
    {
        var shadow = cmd.BoxShadow;
        if (!shadow.IsVisible || cmd.Rect.Width <= 0f || cmd.Rect.Height <= 0f)
        {
            return;
        }

        var elemRect = ToSkRect(cmd.Rect);
        var elemRadius = MathF.Max(0f, cmd.Radius);
        var blurRadius = MathF.Max(0f, shadow.BlurRadius);
        var sigma = blurRadius * 0.5f;

        using var shadowPaint = new SKPaint
        {
            Style = SKPaintStyle.Fill,
            IsAntialias = true,
            Color = ToSkColor(shadow.ColorRgba)
        };

        SKMaskFilter? blurFilter = null;
        try
        {
            if (sigma > 0.001f)
            {
                blurFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, sigma);
                shadowPaint.MaskFilter = blurFilter;
            }

            if (!shadow.Inset)
            {
                var spread = shadow.SpreadRadius;
                var sw = cmd.Rect.Width + (spread * 2f);
                var sh = cmd.Rect.Height + (spread * 2f);
                if (sw <= 0f || sh <= 0f) return;

                var shadowRect = new LayoutRect(
                    cmd.Rect.X + shadow.OffsetX - spread,
                    cmd.Rect.Y + shadow.OffsetY - spread,
                    sw,
                    sh);
                var shadowRadius = BoxShadowEffect.ComputeSpreadCornerRadius(elemRadius, spread);

                canvas.Save();
                if (elemRadius > 0f)
                {
                    using var clipRRect = ToSkRoundRect(cmd.Rect, elemRadius);
                    canvas.ClipRoundRect(clipRRect, SKClipOperation.Difference, antialias: true);
                }
                else
                {
                    canvas.ClipRect(elemRect, SKClipOperation.Difference, antialias: true);
                }

                if (shadowRadius > 0f)
                {
                    using var shadowRRect = ToSkRoundRect(shadowRect, shadowRadius);
                    canvas.DrawRoundRect(shadowRRect, shadowPaint);
                }
                else
                {
                    canvas.DrawRect(ToSkRect(shadowRect), shadowPaint);
                }

                canvas.Restore();
                return;
            }

            // Inset box-shadow: clip to element interior and draw blurred inverse ring around cutout hole.
            var insetSpread = shadow.SpreadRadius;
            var holeW = cmd.Rect.Width - (insetSpread * 2f);
            var holeH = cmd.Rect.Height - (insetSpread * 2f);

            canvas.Save();
            if (elemRadius > 0f)
            {
                using var clipRRect = ToSkRoundRect(cmd.Rect, elemRadius);
                canvas.ClipRoundRect(clipRRect, SKClipOperation.Intersect, antialias: true);
            }
            else
            {
                canvas.ClipRect(elemRect, SKClipOperation.Intersect, antialias: true);
            }

            if (holeW <= 0f || holeH <= 0f)
            {
                shadowPaint.MaskFilter = null;
                canvas.DrawRect(elemRect, shadowPaint);
                canvas.Restore();
                return;
            }

            var holeRect = new LayoutRect(
                cmd.Rect.X + shadow.OffsetX + insetSpread,
                cmd.Rect.Y + shadow.OffsetY + insetSpread,
                holeW,
                holeH);
            var holeRadius = insetSpread >= 0f
                ? (elemRadius > 0f ? MathF.Max(0f, elemRadius - insetSpread) : 0f)
                : BoxShadowEffect.ComputeSpreadCornerRadius(elemRadius, -insetSpread);

            var pad = MathF.Max(32f, (blurRadius * 3f) + MathF.Abs(shadow.OffsetX) + MathF.Abs(shadow.OffsetY) + MathF.Abs(insetSpread) + 16f);
            var outerLeft = MathF.Min(cmd.Rect.X, holeRect.X) - pad;
            var outerTop = MathF.Min(cmd.Rect.Y, holeRect.Y) - pad;
            var outerRight = MathF.Max(cmd.Rect.Right, holeRect.Right) + pad;
            var outerBottom = MathF.Max(cmd.Rect.Bottom, holeRect.Bottom) + pad;

            using var outerRRect = new SKRoundRect(new SKRect(outerLeft, outerTop, outerRight, outerBottom), 0f);
            using var innerRRect = ToSkRoundRect(holeRect, holeRadius);
            canvas.DrawRoundRectDifference(outerRRect, innerRRect, shadowPaint);
            canvas.Restore();
        }
        finally
        {
            shadowPaint.MaskFilter = null;
            blurFilter?.Dispose();
        }
    }

    private static void DrawLinearGradientCommand(SKCanvas canvas, in DisplayListCommand cmd, LinearGradientBrush gradient)
    {
        var stops = gradient.StopsSpan;
        if (stops.Length < 2 || cmd.Rect.Width <= 0f || cmd.Rect.Height <= 0f)
        {
            return;
        }

        gradient.ResolvePoints(cmd.Rect, out var sx, out var sy, out var ex, out var ey);
        if (MathF.Abs(ex - sx) < 0.0005f && MathF.Abs(ey - sy) < 0.0005f)
        {
            ey = sy + 0.001f;
        }

        var count = stops.Length;
        var colors = new SKColor[count];
        var offsets = new float[count];
        for (var i = 0; i < count; i++)
        {
            colors[i] = ToSkColor(stops[i].ColorRgba);
            offsets[i] = stops[i].Offset;
        }

        using var shader = SKShader.CreateLinearGradient(
            new SKPoint(sx, sy),
            new SKPoint(ex, ey),
            colors,
            offsets,
            ToSkShaderTileMode(gradient.TileMode));
        using var gradPaint = new SKPaint
        {
            Style = SKPaintStyle.Fill,
            IsAntialias = true,
            Shader = shader
        };

        if (cmd.Radius > 0f)
        {
            using var rr = ToSkRoundRect(cmd.Rect, cmd.Radius);
            canvas.DrawRoundRect(rr, gradPaint);
        }
        else
        {
            canvas.DrawRect(ToSkRect(cmd.Rect), gradPaint);
        }
    }

    private static void DrawRadialGradientCommand(SKCanvas canvas, in DisplayListCommand cmd, RadialGradientBrush gradient)
    {
        var stops = gradient.StopsSpan;
        if (stops.Length < 2 || cmd.Rect.Width <= 0f || cmd.Rect.Height <= 0f)
        {
            return;
        }

        gradient.ResolveGeometry(cmd.Rect, out var cx, out var cy, out var radius);
        var count = stops.Length;
        var colors = new SKColor[count];
        var offsets = new float[count];
        for (var i = 0; i < count; i++)
        {
            colors[i] = ToSkColor(stops[i].ColorRgba);
            offsets[i] = stops[i].Offset;
        }

        using var shader = SKShader.CreateRadialGradient(
            new SKPoint(cx, cy),
            radius,
            colors,
            offsets,
            ToSkShaderTileMode(gradient.TileMode));
        using var gradPaint = new SKPaint
        {
            Style = SKPaintStyle.Fill,
            IsAntialias = true,
            Shader = shader
        };

        if (cmd.Radius > 0f)
        {
            using var rr = ToSkRoundRect(cmd.Rect, cmd.Radius);
            canvas.DrawRoundRect(rr, gradPaint);
        }
        else
        {
            canvas.DrawRect(ToSkRect(cmd.Rect), gradPaint);
        }
    }

    private void DrawPathCommand(SKCanvas canvas, in DisplayListCommand cmd)
    {
        var layer = cmd.VectorPath;
        var path = layer.Path;
        if (path is null || path.VerbCount == 0) return;
        if (cmd.Rect.Width <= 0f || cmd.Rect.Height <= 0f) return;

        var vw = layer.ViewBoxWidth > 0f ? layer.ViewBoxWidth : cmd.Rect.Width;
        var vh = layer.ViewBoxHeight > 0f ? layer.ViewBoxHeight : cmd.Rect.Height;
        if (vw <= 0f || vh <= 0f) return;

        var opacity = Math.Clamp(layer.Opacity * Math.Clamp(cmd.Opacity, 0f, 1f), 0f, 1f);
        if (opacity <= 0.001f) return;

        var fillRgba = ScalePathColorAlpha(layer.FillRgba, opacity);
        var strokeRgba = ScalePathColorAlpha(layer.StrokeRgba, opacity);
        var hasFill = (fillRgba >> 24) != 0;
        var hasStroke = (strokeRgba >> 24) != 0 && layer.StrokeWidth > 0f;
        if (!hasFill && !hasStroke) return;

        var skPath = GetOrCreateSkPath(path, layer.FillRule);

        canvas.Save();
        canvas.Translate(cmd.Rect.X, cmd.Rect.Y);
        canvas.Scale(cmd.Rect.Width / vw, cmd.Rect.Height / vh);
        if (layer.ViewBoxX != 0f || layer.ViewBoxY != 0f)
        {
            canvas.Translate(-layer.ViewBoxX, -layer.ViewBoxY);
        }

        if (hasFill)
        {
            _fillPaint.Color = ToSkColor(fillRgba);
            canvas.DrawPath(skPath, _fillPaint);
        }

        if (hasStroke)
        {
            _pathStrokePaint.Color = ToSkColor(strokeRgba);
            _pathStrokePaint.StrokeWidth = layer.StrokeWidth;
            _pathStrokePaint.StrokeCap = layer.StrokeCap switch
            {
                VectorStrokeCap.Round => SKStrokeCap.Round,
                VectorStrokeCap.Square => SKStrokeCap.Square,
                _ => SKStrokeCap.Butt
            };
            _pathStrokePaint.StrokeJoin = layer.StrokeJoin switch
            {
                VectorStrokeJoin.Round => SKStrokeJoin.Round,
                VectorStrokeJoin.Bevel => SKStrokeJoin.Bevel,
                _ => SKStrokeJoin.Miter
            };
            canvas.DrawPath(skPath, _pathStrokePaint);
        }

        canvas.Restore();
    }

    private SKPath GetOrCreateSkPath(VectorPath path, VectorFillRule fillRule)
    {
        var key = (path.PathId, fillRule);
        if (_pathCache.TryGetValue(key, out var cached))
        {
            return cached;
        }

        if (_pathCache.Count >= 1024)
        {
            foreach (var existing in _pathCache.Values) existing.Dispose();
            _pathCache.Clear();
        }

        using var builder = new SKPathBuilder
        {
            FillType = fillRule == VectorFillRule.EvenOdd ? SKPathFillType.EvenOdd : SKPathFillType.Winding
        };

        var verbs = path.Verbs;
        var pts = path.Points;
        var pi = 0;
        for (var i = 0; i < verbs.Length; i++)
        {
            switch (verbs[i])
            {
                case VectorPathVerb.MoveTo:
                    builder.MoveTo(pts[pi], pts[pi + 1]);
                    pi += 2;
                    break;
                case VectorPathVerb.LineTo:
                    builder.LineTo(pts[pi], pts[pi + 1]);
                    pi += 2;
                    break;
                case VectorPathVerb.QuadTo:
                    builder.QuadTo(pts[pi], pts[pi + 1], pts[pi + 2], pts[pi + 3]);
                    pi += 4;
                    break;
                case VectorPathVerb.CubicTo:
                    builder.CubicTo(pts[pi], pts[pi + 1], pts[pi + 2], pts[pi + 3], pts[pi + 4], pts[pi + 5]);
                    pi += 6;
                    break;
                case VectorPathVerb.Close:
                    builder.Close();
                    break;
            }
        }

        var skPath = builder.Detach();
        _pathCache[key] = skPath;
        return skPath;
    }

    private static uint ScalePathColorAlpha(uint argb, float opacity)
    {
        if (opacity >= 0.999f) return argb;
        var a = (uint)MathF.Round(((argb >> 24) & 0xFFu) * Math.Clamp(opacity, 0f, 1f));
        return (a << 24) | (argb & 0x00FF_FFFFu);
    }

    private void DrawImageCommand(DisplayList rootFrameList, SKCanvas canvas, in DisplayListCommand cmd)
    {
        if (cmd.Rect.Width <= 0f || cmd.Rect.Height <= 0f)
        {
            return;
        }

        var image = ResolveCommandImage(rootFrameList, in cmd, out var version);
        if (image is null || image.Width <= 0 || image.Height <= 0)
        {
            return;
        }

        ImageFitCalculator.ComputeSourceAndDestRects(
            image.Width,
            image.Height,
            cmd.Rect,
            cmd.ImageFit,
            out var srcRect,
            out var dstRect);
        if (srcRect.Width <= 0f || srcRect.Height <= 0f || dstRect.Width <= 0f || dstRect.Height <= 0f)
        {
            return;
        }

        var skImage = TextureCache.GetOrUpload(cmd.ImageKey, version, image, out var isTransient);
        if (skImage is null) return;

        try
        {
            var alpha = (byte)MathF.Round(Math.Clamp(cmd.Opacity, 0f, 1f) * 255f);
            using var imgPaint = new SKPaint
            {
                Color = new SKColor(255, 255, 255, alpha),
                IsAntialias = true
            };

            var sampling = cmd.ImageSampling == ImageSampling.Nearest
                ? new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None)
                : new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None);

            var clipRadius = MathF.Max(0f, cmd.Radius);
            var needsClip = clipRadius > 0f || cmd.ImageFit is ImageFit.Cover or ImageFit.None;
            if (needsClip)
            {
                canvas.Save();
                if (clipRadius > 0f)
                {
                    using var clipRRect = ToSkRoundRect(cmd.Rect, clipRadius);
                    canvas.ClipRoundRect(clipRRect, SKClipOperation.Intersect, antialias: true);
                }
                else
                {
                    canvas.ClipRect(ToSkRect(cmd.Rect), SKClipOperation.Intersect, antialias: true);
                }
            }

            canvas.DrawImage(skImage, ToSkRect(srcRect), ToSkRect(dstRect), sampling, imgPaint);

            if (needsClip)
            {
                canvas.Restore();
            }
        }
        finally
        {
            if (isTransient)
            {
                skImage.Dispose();
            }
        }
    }

    private static DecodedImage? ResolveCommandImage(DisplayList rootFrameList, in DisplayListCommand cmd, out uint version)
    {
        if (cmd.Image is not null)
        {
            version = cmd.ImageVersion == 0u ? 1u : cmd.ImageVersion;
            return cmd.Image;
        }

        if (rootFrameList.ImageRegistry is not null
            && rootFrameList.ImageRegistry.TryGet(cmd.ImageKey, out var registered, out var regVersion)
            && registered is not null)
        {
            version = cmd.ImageVersion != 0u ? cmd.ImageVersion : regVersion;
            return registered;
        }

        version = cmd.ImageVersion;
        return null;
    }

    private void DrawTextCommand(SKCanvas canvas, in DisplayListCommand cmd)
    {
        var hasSpans = cmd.TextStyle?.Spans is { Count: > 0 };
        if (!hasSpans && string.IsNullOrEmpty(cmd.Text))
        {
            return;
        }

        var fontSize = cmd.FontSize > 0f ? cmd.FontSize : 14f;
        var layoutWidth = cmd.Rect.Width > 0f ? MathF.Ceiling(cmd.Rect.Width) : UnconstrainedParagraphWidth;
        var plainText = hasSpans ? TextParagraphStyle.ConcatenateSpans(cmd.TextStyle!.Spans!) : (cmd.Text ?? string.Empty);

        EnsureFontsForParagraph(plainText, cmd.TextStyle);
        var paragraph = GetOrBuildParagraph(plainText, fontSize, cmd.ColorRgba, layoutWidth, cmd.TextStyle);
        if (paragraph.Lines.Count == 0)
        {
            return;
        }

        var drawY = cmd.TextStyle is { BaselineAlignment: not TextBaselineAlignment.Top } ts
            ? TextBaselineAligner.ComputeParagraphDrawY(
                cmd.Rect.Y,
                cmd.Rect.Height,
                ts.BaselineAlignment,
                ts.TargetBaselineOffset,
                paragraph.TotalHeight,
                paragraph.FirstLineAlphabeticBaseline,
                paragraph.FirstLineIdeographicBaseline)
            : cmd.Rect.Y;

        var boxWidth = cmd.Rect.Width > 0f ? cmd.Rect.Width : paragraph.MaxLineWidth;
        var letterSpacing = paragraph.LetterSpacing;
        var textShadow = cmd.TextStyle?.TextShadow ?? TextShadowToken.None;
        var hasShadow = textShadow.HasShadow && (textShadow.Color.Packed >> 24) != 0;

        if (hasShadow)
        {
            using var shadowPaint = new SKPaint
            {
                Style = SKPaintStyle.Fill,
                IsAntialias = true,
                Color = ToSkColor(textShadow.Color.Packed)
            };
            SKMaskFilter? shadowBlur = null;
            try
            {
                var sigma = MathF.Max(0f, textShadow.BlurRadius) * 0.5f;
                if (sigma > 0.001f)
                {
                    shadowBlur = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, sigma);
                    shadowPaint.MaskFilter = shadowBlur;
                }

                var shadowCurY = drawY;
                for (var lineIdx = 0; lineIdx < paragraph.Lines.Count; lineIdx++)
                {
                    var line = paragraph.Lines[lineIdx];
                    var alignOffsetX = paragraph.Alignment switch
                    {
                        TextAlignment.Center => MathF.Max(0f, (boxWidth - line.Width) * 0.5f),
                        TextAlignment.Right or TextAlignment.End => MathF.Max(0f, boxWidth - line.Width),
                        _ => 0f
                    };
                    var baselineY = shadowCurY + line.BaselineOffset;
                    for (var runIdx = 0; runIdx < line.Runs.Count; runIdx++)
                    {
                        var run = line.Runs[runIdx];
                        if ((run.ColorRgba >> 24) == 0 || string.IsNullOrEmpty(run.Text)) continue;
                        var runX = cmd.Rect.X + alignOffsetX + run.XOffset;
                        using var font = CreateSkFont(run.Typeface, run.FontSize);
                        DrawRunText(canvas, run.Text, runX + textShadow.OffsetX, baselineY + textShadow.OffsetY, font, shadowPaint, letterSpacing);
                    }
                    shadowCurY += line.Height;
                }
            }
            finally
            {
                shadowBlur?.Dispose();
            }
        }

        var curY = drawY;
        for (var lineIdx = 0; lineIdx < paragraph.Lines.Count; lineIdx++)
        {
            var line = paragraph.Lines[lineIdx];
            var alignOffsetX = paragraph.Alignment switch
            {
                TextAlignment.Center => MathF.Max(0f, (boxWidth - line.Width) * 0.5f),
                TextAlignment.Right or TextAlignment.End => MathF.Max(0f, boxWidth - line.Width),
                _ => 0f
            };

            var baselineY = curY + line.BaselineOffset;
            for (var runIdx = 0; runIdx < line.Runs.Count; runIdx++)
            {
                var run = line.Runs[runIdx];
                var runX = cmd.Rect.X + alignOffsetX + run.XOffset;

                if ((run.BackgroundRgba >> 24) != 0)
                {
                    _fillPaint.Color = ToSkColor(run.BackgroundRgba);
                    canvas.DrawRect(new SKRect(runX, curY, runX + run.Width, curY + line.Height), _fillPaint);
                }

                if ((run.ColorRgba >> 24) != 0 && !string.IsNullOrEmpty(run.Text))
                {
                    using var font = CreateSkFont(run.Typeface, run.FontSize);
                    _textPaint.Color = ToSkColor(run.ColorRgba);
                    DrawRunText(canvas, run.Text, runX, baselineY, font, _textPaint, letterSpacing);
                }

                if (run.Decorations != TextDecorations.None && run.Width > 0f)
                {
                    var decoColor = run.DecorationColorRgba != 0u ? run.DecorationColorRgba : run.ColorRgba;
                    if ((decoColor >> 24) != 0)
                    {
                        _decoPaint.Color = ToSkColor(decoColor);
                        if ((run.Decorations & TextDecorations.Underline) != 0)
                        {
                            _decoPaint.StrokeWidth = MathF.Max(1f, run.UnderlineThickness);
                            var uy = baselineY + run.UnderlinePosition;
                            canvas.DrawLine(runX, uy, runX + run.Width, uy, _decoPaint);
                        }
                        if ((run.Decorations & TextDecorations.Overline) != 0)
                        {
                            _decoPaint.StrokeWidth = MathF.Max(1f, run.UnderlineThickness);
                            var oy = baselineY - run.Ascent;
                            canvas.DrawLine(runX, oy, runX + run.Width, oy, _decoPaint);
                        }
                        if ((run.Decorations & TextDecorations.LineThrough) != 0)
                        {
                            _decoPaint.StrokeWidth = MathF.Max(1f, run.StrikeoutThickness);
                            var sy = baselineY + run.StrikeoutPosition;
                            canvas.DrawLine(runX, sy, runX + run.Width, sy, _decoPaint);
                        }
                    }
                }
            }

            curY += line.Height;
        }
    }

    private void EnsureFontsForParagraph(string plainText, TextParagraphStyle? style)
    {
        var baseChain = FontFallbackResolver.BuildFallbackChain(
            style?.FontFamily,
            style?.FontFallbackChain,
            FontManager.Options.DefaultFallbackChain,
            FontManager.PrimaryFamily);

        var loadedAny = false;
        if (style?.Spans is { Count: > 0 } spans)
        {
            for (var i = 0; i < spans.Count; i++)
            {
                var span = spans[i];
                var spanChain = !string.IsNullOrWhiteSpace(span.FontFamily)
                    ? FontFallbackResolver.BuildFallbackChain(span.FontFamily, style.FontFallbackChain, FontManager.Options.DefaultFallbackChain, FontManager.PrimaryFamily)
                    : baseChain;
                if (FontManager.EnsureFontsLoadedFor(span.Text.AsSpan(), spanChain))
                {
                    loadedAny = true;
                }
            }
        }
        else if (!string.IsNullOrEmpty(plainText))
        {
            loadedAny = FontManager.EnsureFontsLoadedFor(plainText.AsSpan(), baseChain);
        }

        if (loadedAny)
        {
            InvalidateTextCaches();
        }
    }

    private LaidOutParagraph GetOrBuildParagraph(
        string plainText,
        float fontSize,
        uint colorRgba,
        float layoutWidth,
        TextParagraphStyle? style)
    {
        var widthQuarterPx = layoutWidth >= UnconstrainedParagraphWidth * 0.5f
            ? -1
            : Math.Max(1, (int)MathF.Ceiling(layoutWidth * 4f));
        var key = new ParagraphCacheKey(plainText, fontSize, colorRgba, widthQuarterPx, FontManager.FontEpoch, style);
        if (_paragraphCache.TryGetValue(key, out var cached))
        {
            return cached;
        }

        if (_paragraphCache.Count >= MaxCachedParagraphs)
        {
            _paragraphCache.Clear();
        }

        var built = BuildParagraph(plainText, fontSize, colorRgba, layoutWidth, style);
        _paragraphCache[key] = built;
        return built;
    }

    private LaidOutParagraph BuildParagraph(
        string plainText,
        float fontSize,
        uint colorRgba,
        float layoutWidth,
        TextParagraphStyle? style)
    {
        var baseSize = fontSize > 0f ? fontSize : 14f;
        var baseWeight = style is { FontWeight: > 0 } ? style.FontWeight : 400;
        var baseFontStyle = style?.FontStyle ?? TextFontStyle.Normal;
        var baseLineHeight = style?.LineHeight ?? 0f;
        var maxLines = style?.MaxLines ?? 0u;
        var ellipsis = style?.Ellipsis;
        var alignment = style?.Alignment ?? TextAlignment.Left;
        var baseDecorations = style?.Decorations ?? TextDecorations.None;
        var baseDecoColor = style is { DecorationColorRgba: not 0u } ? style.DecorationColorRgba : colorRgba;
        var letterSpacing = style?.LetterSpacing ?? 0f;
        var wordBreak = style?.WordBreak ?? CssWordBreak.Normal;
        var overflowWrap = style?.OverflowWrap ?? CssOverflowWrap.Normal;

        var defaultChain = FontFallbackResolver.BuildFallbackChain(
            style?.FontFamily,
            style?.FontFallbackChain,
            FontManager.Options.DefaultFallbackChain,
            FontManager.PrimaryFamily);

        var tokens = new List<StyledToken>(16);
        if (style?.Spans is { Count: > 0 } spans)
        {
            for (var i = 0; i < spans.Count; i++)
            {
                var span = spans[i];
                if (string.IsNullOrEmpty(span.Text)) continue;

                var runColor = span.ColorRgba != 0u ? span.ColorRgba : colorRgba;
                var runSize = span.FontSize > 0f ? span.FontSize : baseSize;
                var runWeight = span.FontWeight > 0 ? span.FontWeight : baseWeight;
                var runStyle = span.FontStyle != TextFontStyle.Normal ? span.FontStyle : baseFontStyle;
                var runLineHeight = span.LineHeight > 0f ? span.LineHeight : baseLineHeight;
                var runDeco = span.Decorations != TextDecorations.None ? span.Decorations : baseDecorations;
                var runDecoColor = span.DecorationColorRgba != 0u
                    ? span.DecorationColorRgba
                    : (span.Decorations != TextDecorations.None ? runColor : baseDecoColor);
                var runChain = !string.IsNullOrWhiteSpace(span.FontFamily)
                    ? FontFallbackResolver.BuildFallbackChain(span.FontFamily, style.FontFallbackChain, FontManager.Options.DefaultFallbackChain, FontManager.PrimaryFamily)
                    : defaultChain;

                TokenizeInto(tokens, span.Text, runChain, runSize, runWeight, runStyle, runColor, span.BackgroundRgba, runLineHeight, runDeco, runDecoColor, wordBreak);
            }
        }
        else if (!string.IsNullOrEmpty(plainText))
        {
            TokenizeInto(tokens, plainText, defaultChain, baseSize, baseWeight, baseFontStyle, colorRgba, 0u, baseLineHeight, baseDecorations, baseDecoColor, wordBreak);
        }

        var paragraph = new LaidOutParagraph { Alignment = alignment, LetterSpacing = letterSpacing };
        var effectiveMaxW = float.IsFinite(layoutWidth) && layoutWidth > 0f && layoutWidth < UnconstrainedParagraphWidth * 0.5f
            ? layoutWidth
            : float.PositiveInfinity;

        var currentLine = new LaidOutLine();
        var currentLineWidth = 0f;
        var currentUnwrappedLineWidth = 0f;
        var maxIntrinsicWidth = 0f;
        var minIntrinsicWidth = 0f;
        var unwrappedHasToken = false;

        void CommitLine(LaidOutLine line)
        {
            if (line.Runs.Count == 0)
            {
                var fallbackTf = FontManager.ResolveTypeface(style?.FontFamily, baseWeight, baseFontStyle);
                ComputeLineMetrics(fallbackTf, baseSize, baseLineHeight, out var lh, out var bl, out var ideo, out var asc, out var desc);
                line.Height = lh;
                line.BaselineOffset = bl;
                line.IdeographicOffset = ideo;
                line.Ascent = asc;
                line.Descent = desc;
            }
            paragraph.Lines.Add(line);
        }

        var breakAll = wordBreak == CssWordBreak.BreakAll;
        var minIntrinsicByChar = breakAll || overflowWrap == CssOverflowWrap.Anywhere;

        for (var i = 0; i < tokens.Count; i++)
        {
            var tok = tokens[i];
            if (tok.IsNewline)
            {
                if (currentUnwrappedLineWidth > maxIntrinsicWidth) maxIntrinsicWidth = currentUnwrappedLineWidth;
                currentUnwrappedLineWidth = 0f;
                unwrappedHasToken = false;
                CommitLine(currentLine);
                currentLine = new LaidOutLine();
                currentLineWidth = 0f;
                continue;
            }

            using var font = CreateSkFont(tok.Typeface, tok.FontSize);
            var tokenWidth = MeasureStringWidth(font, tok.Text, letterSpacing);
            var unwrappedGap = (letterSpacing != 0f && unwrappedHasToken) ? letterSpacing : 0f;
            currentUnwrappedLineWidth += unwrappedGap + tokenWidth;
            unwrappedHasToken = true;

            if (!string.IsNullOrWhiteSpace(tok.Text))
            {
                var candidateMinW = minIntrinsicByChar
                    ? MeasureMaxClusterWidth(font, tok.Text.AsSpan())
                    : tokenWidth;
                if (candidateMinW > minIntrinsicWidth)
                {
                    minIntrinsicWidth = candidateMinW;
                }
            }

            var interTokenGap = (letterSpacing != 0f && currentLine.Runs.Count > 0) ? letterSpacing : 0f;

            // Under word-break: break-all, break directly across the remaining line space without pushing the whole word to a new line.
            if (breakAll
                && float.IsFinite(effectiveMaxW)
                && currentLineWidth + interTokenGap + tokenWidth > effectiveMaxW + 0.01f
                && !string.IsNullOrWhiteSpace(tok.Text)
                && tok.Text.Length > 1
                && FontFallbackResolver.TryReadEmojiClusterLength(tok.Text.AsSpan(), 0) != tok.Text.Length)
            {
                var remaining = tok.Text.AsSpan();
                while (!remaining.IsEmpty)
                {
                    var gap = (letterSpacing != 0f && currentLine.Runs.Count > 0) ? letterSpacing : 0f;
                    var avail = effectiveMaxW - (currentLineWidth + gap);
                    var fitCount = avail > 0.01f ? FindFittingPrefixLength(font, remaining, avail, letterSpacing) : 0;
                    if (fitCount <= 0)
                    {
                        if (currentLine.Runs.Count > 0)
                        {
                            CommitLine(currentLine);
                            currentLine = new LaidOutLine();
                            currentLineWidth = 0f;
                            continue;
                        }
                        fitCount = remaining.Length > 1 && char.IsHighSurrogate(remaining[0]) && char.IsLowSurrogate(remaining[1]) ? 2 : 1;
                    }

                    var piece = remaining[..fitCount].ToString();
                    var pieceW = MeasureStringWidth(font, piece, letterSpacing);
                    var startX = currentLineWidth + gap;
                    AppendRunToLine(currentLine, tok, piece, startX, pieceW, font);
                    currentLineWidth = startX + pieceW;
                    remaining = remaining[fitCount..];

                    if (!remaining.IsEmpty)
                    {
                        CommitLine(currentLine);
                        currentLine = new LaidOutLine();
                        currentLineWidth = 0f;
                    }
                }
                continue;
            }

            if (float.IsFinite(effectiveMaxW) && currentLine.Runs.Count > 0 && currentLineWidth + interTokenGap + tokenWidth > effectiveMaxW + 0.01f)
            {
                CommitLine(currentLine);
                currentLine = new LaidOutLine();
                currentLineWidth = 0f;
                interTokenGap = 0f;

                // Trim leading spaces at wrap boundary
                if (string.IsNullOrWhiteSpace(tok.Text))
                {
                    continue;
                }
            }

            // If a single token is wider than effectiveMaxW, break by characters so long words / CJK strings wrap cleanly
            // without ever splitting an indivisible emoji grapheme cluster or UTF-16 surrogate pair.
            if (float.IsFinite(effectiveMaxW)
                && tokenWidth > effectiveMaxW + 0.01f
                && tok.Text.Length > 1
                && FontFallbackResolver.TryReadEmojiClusterLength(tok.Text.AsSpan(), 0) != tok.Text.Length)
            {
                var remaining = tok.Text.AsSpan();
                while (!remaining.IsEmpty)
                {
                    var gap = (letterSpacing != 0f && currentLine.Runs.Count > 0) ? letterSpacing : 0f;
                    var fitCount = FindFittingPrefixLength(font, remaining, MathF.Max(1f, effectiveMaxW - (currentLineWidth + gap)), letterSpacing);
                    if (fitCount <= 0)
                    {
                        if (currentLine.Runs.Count > 0)
                        {
                            CommitLine(currentLine);
                            currentLine = new LaidOutLine();
                            currentLineWidth = 0f;
                            continue;
                        }
                        fitCount = remaining.Length > 1 && char.IsHighSurrogate(remaining[0]) && char.IsLowSurrogate(remaining[1]) ? 2 : 1;
                    }

                    var piece = remaining[..fitCount].ToString();
                    var pieceW = MeasureStringWidth(font, piece, letterSpacing);
                    var startX = currentLineWidth + gap;
                    AppendRunToLine(currentLine, tok, piece, startX, pieceW, font);
                    currentLineWidth = startX + pieceW;
                    remaining = remaining[fitCount..];

                    if (!remaining.IsEmpty)
                    {
                        CommitLine(currentLine);
                        currentLine = new LaidOutLine();
                        currentLineWidth = 0f;
                    }
                }
                continue;
            }

            var runStartX = currentLineWidth + interTokenGap;
            AppendRunToLine(currentLine, tok, tok.Text, runStartX, tokenWidth, font);
            currentLineWidth = runStartX + tokenWidth;
        }

        if (currentUnwrappedLineWidth > maxIntrinsicWidth) maxIntrinsicWidth = currentUnwrappedLineWidth;
        if (currentLine.Runs.Count > 0 || paragraph.Lines.Count == 0)
        {
            CommitLine(currentLine);
        }

        if (maxLines > 0 && paragraph.Lines.Count > (int)maxLines)
        {
            paragraph.DidExceedMaxLines = true;
            paragraph.Lines.RemoveRange((int)maxLines, paragraph.Lines.Count - (int)maxLines);

            if (!string.IsNullOrEmpty(ellipsis) && paragraph.Lines.Count > 0)
            {
                ApplyEllipsis(paragraph.Lines[^1], ellipsis, effectiveMaxW, baseSize, baseWeight, baseFontStyle, colorRgba, style?.FontFamily, letterSpacing);
            }
        }

        // Coalesce adjacent runs with identical visual properties on each line for optimal Skia DrawText batching
        var totalHeight = 0f;
        var maxLineWidth = 0f;
        for (var l = 0; l < paragraph.Lines.Count; l++)
        {
            var line = paragraph.Lines[l];
            if (letterSpacing == 0f)
            {
                CoalesceRuns(line);
            }
            if (line.Width > maxLineWidth) maxLineWidth = line.Width;
            totalHeight += line.Height;
        }

        paragraph.MaxLineWidth = maxLineWidth;
        paragraph.TotalHeight = totalHeight;
        paragraph.MinIntrinsicWidth = minIntrinsicWidth;
        paragraph.MaxIntrinsicWidth = maxIntrinsicWidth;
        if (paragraph.Lines.Count > 0)
        {
            paragraph.FirstLineAlphabeticBaseline = paragraph.Lines[0].BaselineOffset;
            paragraph.FirstLineIdeographicBaseline = paragraph.Lines[0].IdeographicOffset;
        }

        return paragraph;
    }

    private void TokenizeInto(
        List<StyledToken> destination,
        string text,
        IReadOnlyList<string> fallbackChain,
        float fontSize,
        int fontWeight,
        TextFontStyle fontStyle,
        uint colorRgba,
        uint backgroundRgba,
        float lineHeightMultiplier,
        TextDecorations decorations,
        uint decorationColorRgba,
        CssWordBreak wordBreak = CssWordBreak.Normal)
    {
        var keepAll = wordBreak == CssWordBreak.KeepAll;
        _scriptRunScratch.Clear();
        FontFallbackResolver.SegmentTextByScript(
            text.AsSpan(),
            fallbackChain,
            FontManager.GetFamilyCoverage,
            _scriptRunScratch,
            FontManager.PrimaryFamily);

        for (var s = 0; s < _scriptRunScratch.Count; s++)
        {
            var seg = _scriptRunScratch[s];
            var tf = FontManager.ResolveTypeface(seg.FontFamily, fontWeight, fontStyle, preferCjk: seg.RequiresCjk, preferEmoji: seg.RequiresEmoji);
            var span = text.AsSpan(seg.Start, seg.Length);

            if (seg.RequiresEmoji)
            {
                // Tokenize color emoji runs on grapheme cluster boundaries so surrogate pairs, skin tones,
                // regional indicator flags, keycaps, and ZWJ chains are never split across wraps or runs.
                var epos = 0;
                while (epos < span.Length)
                {
                    var clusterLen = FontFallbackResolver.TryReadEmojiClusterLength(span, epos);
                    if (clusterLen <= 0)
                    {
                        clusterLen = char.IsHighSurrogate(span[epos]) && epos + 1 < span.Length && char.IsLowSurrogate(span[epos + 1]) ? 2 : 1;
                    }

                    var clusterStr = span.Slice(epos, clusterLen).ToString();
                    var glyphTf = EnsureGlyphTypeface(tf, seg.FontFamily, fontWeight, fontStyle, clusterStr, isEmojiCluster: true);
                    destination.Add(new StyledToken(clusterStr, glyphTf, fontSize, colorRgba, backgroundRgba, lineHeightMultiplier, decorations, decorationColorRgba, IsNewline: false));
                    epos += clusterLen;
                }
                continue;
            }

            var pos = 0;
            while (pos < span.Length)
            {
                var c = span[pos];
                if (c == '\r')
                {
                    pos++;
                    if (pos < span.Length && span[pos] == '\n') pos++;
                    destination.Add(new StyledToken(string.Empty, tf, fontSize, colorRgba, backgroundRgba, lineHeightMultiplier, decorations, decorationColorRgba, IsNewline: true));
                    continue;
                }
                if (c == '\n')
                {
                    pos++;
                    destination.Add(new StyledToken(string.Empty, tf, fontSize, colorRgba, backgroundRgba, lineHeightMultiplier, decorations, decorationColorRgba, IsNewline: true));
                    continue;
                }

                var codePoint = (int)c;
                var codePointLength = char.IsHighSurrogate(c) && pos + 1 < span.Length && char.IsLowSurrogate(span[pos + 1]) ? 2 : 1;
                if (codePointLength == 2)
                {
                    codePoint = char.ConvertToUtf32(c, span[pos + 1]);
                }

                if (!keepAll && FontFallbackResolver.IsCjkOrWideCodePoint(codePoint))
                {
                    // CJK characters break individually so line-wrap matches CSS/Impeller ideographic wrapping.
                    var chLen = codePointLength;
                    var chStr = span.Slice(pos, chLen).ToString();
                    var glyphTf = EnsureGlyphTypeface(tf, seg.FontFamily, fontWeight, fontStyle, chStr);
                    destination.Add(new StyledToken(chStr, glyphTf, fontSize, colorRgba, backgroundRgba, lineHeightMultiplier, decorations, decorationColorRgba, IsNewline: false));
                    pos += chLen;
                    continue;
                }

                if (char.IsWhiteSpace(c))
                {
                    var start = pos;
                    while (pos < span.Length && span[pos] != '\r' && span[pos] != '\n' && char.IsWhiteSpace(span[pos]))
                    {
                        pos++;
                    }
                    destination.Add(new StyledToken(span[start..pos].ToString(), tf, fontSize, colorRgba, backgroundRgba, lineHeightMultiplier, decorations, decorationColorRgba, IsNewline: false));
                    continue;
                }

                var wordStart = pos;
                while (pos < span.Length
                    && span[pos] != '\r'
                    && span[pos] != '\n'
                    && !char.IsWhiteSpace(span[pos])
                    && (keepAll || !FontFallbackResolver.IsCjkOrWideCodePoint(
                        char.IsHighSurrogate(span[pos]) && pos + 1 < span.Length && char.IsLowSurrogate(span[pos + 1])
                            ? char.ConvertToUtf32(span[pos], span[pos + 1])
                            : span[pos])))
                {
                    pos++;
                }

                var word = span[wordStart..pos].ToString();
                var wordTf = EnsureGlyphTypeface(tf, seg.FontFamily, fontWeight, fontStyle, word);
                destination.Add(new StyledToken(word, wordTf, fontSize, colorRgba, backgroundRgba, lineHeightMultiplier, decorations, decorationColorRgba, IsNewline: false));
            }
        }
    }

    private SKTypeface EnsureGlyphTypeface(SKTypeface primary, string family, int weight, TextFontStyle style, string sample, bool isEmojiCluster = false)
    {
        if (string.IsNullOrEmpty(sample)) return primary;
        var cp = DecodeFirstCodePointSafe(sample);
        using var probeFont = new SKFont(primary);
        if (probeFont.GetGlyph(cp) != 0)
        {
            return primary;
        }
        if (isEmojiCluster && sample[^1] == '\u20E3' && probeFont.GetGlyph(0x20E3) != 0)
        {
            return primary;
        }
        return FontManager.MatchCharacterTypeface(family, weight, style, cp) ?? primary;
    }

    private static int DecodeFirstCodePointSafe(string sample)
    {
        var first = sample[0];
        if (char.IsHighSurrogate(first))
        {
            return sample.Length > 1 && char.IsLowSurrogate(sample[1])
                ? char.ConvertToUtf32(first, sample[1])
                : 0xFFFD;
        }
        return char.IsLowSurrogate(first) ? 0xFFFD : first;
    }

    private void ApplyEllipsis(
        LaidOutLine line,
        string ellipsis,
        float maxWidth,
        float fallbackFontSize,
        int fallbackWeight,
        TextFontStyle fallbackStyle,
        uint fallbackColor,
        string? fallbackFamily,
        float letterSpacing = 0f)
    {
        var lastRun = line.Runs.Count > 0 ? line.Runs[^1] : default;
        var tf = line.Runs.Count > 0 ? lastRun.Typeface : FontManager.ResolveTypeface(fallbackFamily, fallbackWeight, fallbackStyle);
        var size = line.Runs.Count > 0 ? lastRun.FontSize : fallbackFontSize;
        var color = line.Runs.Count > 0 ? lastRun.ColorRgba : fallbackColor;

        using var ellFont = CreateSkFont(tf, size);
        var ellWidth = MeasureStringWidth(ellFont, ellipsis, letterSpacing);
        var budget = float.IsFinite(maxWidth) ? MathF.Max(0f, maxWidth - ellWidth) : float.PositiveInfinity;

        while (line.Runs.Count > 0 && line.Width > budget)
        {
            var run = line.Runs[^1];
            var runEnd = run.XOffset + run.Width;
            if (run.XOffset >= budget)
            {
                line.Runs.RemoveAt(line.Runs.Count - 1);
                line.Width = line.Runs.Count > 0 ? line.Runs[^1].XOffset + line.Runs[^1].Width : 0f;
                continue;
            }

            var avail = MathF.Max(0f, budget - run.XOffset);
            using var runFont = CreateSkFont(run.Typeface, run.FontSize);
            var fit = FindFittingPrefixLength(runFont, run.Text.AsSpan(), avail, letterSpacing);
            if (fit <= 0)
            {
                line.Runs.RemoveAt(line.Runs.Count - 1);
                line.Width = line.Runs.Count > 0 ? line.Runs[^1].XOffset + line.Runs[^1].Width : 0f;
            }
            else
            {
                var trimmed = run.Text[..fit].TrimEnd();
                var newW = MeasureStringWidth(runFont, trimmed, letterSpacing);
                line.Runs[^1] = run with { Text = trimmed, Width = newW };
                line.Width = run.XOffset + newW;
            }
            break;
        }

        var ellToken = new StyledToken(ellipsis, tf, size, color, 0u, 0f, TextDecorations.None, 0u, false);
        AppendRunToLine(line, ellToken, ellipsis, line.Width, ellWidth, ellFont);
    }

    private static void AppendRunToLine(
        LaidOutLine line,
        in StyledToken tok,
        string text,
        float xOffset,
        float width,
        SKFont font)
    {
        ComputeLineMetricsFromFont(font, tok.FontSize, tok.LineHeightMultiplier, out var lineH, out var bl, out var ideo, out var asc, out var desc, out var fm);

        var underlinePos = fm.UnderlinePosition ?? MathF.Max(1.5f, desc * 0.45f);
        var underlineThick = fm.UnderlineThickness ?? MathF.Max(1f, tok.FontSize * 0.07f);
        var strikePos = fm.StrikeoutPosition ?? -(asc * 0.34f);
        var strikeThick = fm.StrikeoutThickness ?? MathF.Max(1f, tok.FontSize * 0.07f);

        line.Runs.Add(new LaidOutRun(
            Text: text,
            Typeface: tok.Typeface,
            FontSize: tok.FontSize,
            XOffset: xOffset,
            Width: width,
            Ascent: asc,
            Descent: desc,
            ColorRgba: tok.ColorRgba,
            BackgroundRgba: tok.BackgroundRgba,
            Decorations: tok.Decorations,
            DecorationColorRgba: tok.DecorationColorRgba,
            UnderlinePosition: underlinePos,
            UnderlineThickness: underlineThick,
            StrikeoutPosition: strikePos,
            StrikeoutThickness: strikeThick));

        line.Width = MathF.Max(line.Width, xOffset + width);
        if (lineH > line.Height) line.Height = lineH;
        if (asc > line.Ascent) line.Ascent = asc;
        if (desc > line.Descent) line.Descent = desc;
        if (bl > line.BaselineOffset) line.BaselineOffset = bl;
        if (ideo > line.IdeographicOffset) line.IdeographicOffset = ideo;
    }

    private static void CoalesceRuns(LaidOutLine line)
    {
        if (line.Runs.Count <= 1) return;

        var write = 0;
        for (var read = 1; read < line.Runs.Count; read++)
        {
            var prev = line.Runs[write];
            var cur = line.Runs[read];
            if (ReferenceEquals(prev.Typeface, cur.Typeface)
                && prev.FontSize == cur.FontSize
                && prev.ColorRgba == cur.ColorRgba
                && prev.BackgroundRgba == cur.BackgroundRgba
                && prev.Decorations == cur.Decorations
                && prev.DecorationColorRgba == cur.DecorationColorRgba
                && MathF.Abs((prev.XOffset + prev.Width) - cur.XOffset) < 0.05f)
            {
                line.Runs[write] = prev with
                {
                    Text = string.Concat(prev.Text, cur.Text),
                    Width = prev.Width + cur.Width
                };
            }
            else
            {
                write++;
                if (write != read)
                {
                    line.Runs[write] = cur;
                }
            }
        }

        var newCount = write + 1;
        if (newCount < line.Runs.Count)
        {
            line.Runs.RemoveRange(newCount, line.Runs.Count - newCount);
        }
    }

    private static void ComputeLineMetrics(
        SKTypeface typeface,
        float fontSize,
        float lineHeightMultiplier,
        out float lineHeightPx,
        out float alphabeticBaseline,
        out float ideographicBaseline,
        out float ascent,
        out float descent)
    {
        using var font = CreateSkFont(typeface, fontSize);
        ComputeLineMetricsFromFont(font, fontSize, lineHeightMultiplier, out lineHeightPx, out alphabeticBaseline, out ideographicBaseline, out ascent, out descent, out _);
    }

    private static void ComputeLineMetricsFromFont(
        SKFont font,
        float fontSize,
        float lineHeightMultiplier,
        out float lineHeightPx,
        out float alphabeticBaseline,
        out float ideographicBaseline,
        out float ascent,
        out float descent,
        out SKFontMetrics fm)
    {
        fm = font.Metrics;
        ascent = fm.Ascent < 0f ? -fm.Ascent : fontSize * 0.8f;
        descent = fm.Descent > 0f ? fm.Descent : fontSize * 0.2f;
        var leading = fm.Leading > 0f ? fm.Leading : 0f;
        var naturalHeight = ascent + descent + leading;
        if (naturalHeight <= 0.1f) naturalHeight = fontSize * 1.35f;

        lineHeightPx = lineHeightMultiplier > 0f
            ? fontSize * lineHeightMultiplier
            : MathF.Max(naturalHeight, fontSize * 1.35f);

        var halfLeading = MathF.Max(0f, (lineHeightPx - (ascent + descent)) * 0.5f);
        alphabeticBaseline = halfLeading + ascent;
        ideographicBaseline = MathF.Min(lineHeightPx, alphabeticBaseline + (descent * 0.7f));
    }

    private static SKFont CreateSkFont(SKTypeface typeface, float fontSize) => new(typeface, fontSize)
    {
        Edging = SKFontEdging.Antialias,
        Subpixel = true,
        Hinting = SKFontHinting.Slight
    };

    private static void DrawRunText(
        SKCanvas canvas,
        string text,
        float startX,
        float baselineY,
        SKFont font,
        SKPaint paint,
        float letterSpacing)
    {
        if (letterSpacing == 0f)
        {
            canvas.DrawText(text, startX, baselineY, SKTextAlign.Left, font, paint);
            return;
        }

        var span = text.AsSpan();
        var curX = startX;
        var pos = 0;
        while (pos < span.Length)
        {
            var step = NextClusterLength(span, pos);
            var clusterStr = text.Substring(pos, step);
            canvas.DrawText(clusterStr, curX, baselineY, SKTextAlign.Left, font, paint);
            var w = font.MeasureText(span.Slice(pos, step));
            if (!float.IsFinite(w) || w < 0f) w = 0f;
            curX += w + letterSpacing;
            pos += step;
        }
    }

    private static int NextClusterLength(ReadOnlySpan<char> span, int pos)
    {
        var emojiLen = FontFallbackResolver.TryReadEmojiClusterLength(span, pos);
        if (emojiLen > 0) return emojiLen;
        return pos + 1 < span.Length && char.IsHighSurrogate(span[pos]) && char.IsLowSurrogate(span[pos + 1]) ? 2 : 1;
    }

    private static float MeasureMaxClusterWidth(SKFont font, ReadOnlySpan<char> span)
    {
        var maxW = 0f;
        var pos = 0;
        while (pos < span.Length)
        {
            var step = NextClusterLength(span, pos);
            var w = font.MeasureText(span.Slice(pos, step));
            if (float.IsFinite(w) && w > maxW) maxW = w;
            pos += step;
        }
        return maxW;
    }

    private static float MeasureStringWidth(SKFont font, string text, float letterSpacing = 0f)
        => string.IsNullOrEmpty(text) ? 0f : MeasureStringWidth(font, text.AsSpan(), letterSpacing);

    private static float MeasureStringWidth(SKFont font, ReadOnlySpan<char> text, float letterSpacing = 0f)
    {
        if (text.IsEmpty) return 0f;
        if (letterSpacing == 0f)
        {
            var measured = font.MeasureText(text);
            return float.IsFinite(measured) && measured >= 0f ? measured : 0f;
        }

        var total = 0f;
        var count = 0;
        var pos = 0;
        while (pos < text.Length)
        {
            var step = NextClusterLength(text, pos);
            var w = font.MeasureText(text.Slice(pos, step));
            if (float.IsFinite(w) && w > 0f) total += w;
            count++;
            pos += step;
        }
        if (count > 1)
        {
            total += (count - 1) * letterSpacing;
        }
        return MathF.Max(0f, total);
    }

    private static int FindFittingPrefixLength(SKFont font, ReadOnlySpan<char> text, float maxWidth, float letterSpacing = 0f)
    {
        if (text.IsEmpty || maxWidth <= 0f) return 0;
        var lo = 0;
        var hi = text.Length;
        while (lo < hi)
        {
            var mid = (lo + hi + 1) / 2;
            var w = MeasureStringWidth(font, text[..mid], letterSpacing);
            if (w <= maxWidth + 0.01f)
            {
                lo = mid;
            }
            else
            {
                hi = mid - 1;
            }
        }
        // Avoid splitting UTF-16 surrogate pairs or emoji grapheme clusters
        if (lo > 0 && lo < text.Length)
        {
            if (char.IsHighSurrogate(text[lo - 1]) && char.IsLowSurrogate(text[lo]))
            {
                lo--;
            }

            if (lo > 0 && FontFallbackResolver.ContainsEmojiGlyph(text))
            {
                var boundary = 0;
                while (boundary < lo)
                {
                    var clusterLen = FontFallbackResolver.TryReadEmojiClusterLength(text, boundary);
                    var step = clusterLen > 0
                        ? clusterLen
                        : (char.IsHighSurrogate(text[boundary]) && boundary + 1 < text.Length && char.IsLowSurrogate(text[boundary + 1]) ? 2 : 1);
                    if (boundary + step > lo)
                    {
                        break;
                    }
                    boundary += step;
                }
                lo = boundary;
            }
        }
        return lo;
    }

    // ---- ITextCaretMeasurer (Skia font-accurate caret, selection, and hit-test) ----

    /// <inheritdoc />
    public TextCaretGeometry MeasureCaret(string text, int utf16CaretIndex, float fontSize, float maxWidth, TextParagraphStyle? style)
    {
        var safeText = text ?? string.Empty;
        var safeSize = fontSize > 0f && float.IsFinite(fontSize) ? fontSize : 14f;
        var clampedIdx = Math.Clamp(utf16CaretIndex, 0, safeText.Length);
        var layoutW = float.IsFinite(maxWidth) && maxWidth > 0f ? maxWidth : UnconstrainedParagraphWidth;
        var paragraph = GetOrBuildParagraph(safeText, safeSize, 0xFF000000u, layoutW, style);
        var lines = BuildCaretLines(safeText, safeSize, layoutW, paragraph);

        if (lines.Count == 0)
        {
            var emptyH = MathF.Max(safeSize, paragraph.TotalHeight);
            return new TextCaretGeometry(0f, 0f, emptyH, emptyH);
        }

        var lineIdx = FindCaretLineIndex(lines, clampedIdx);
        var line = lines[lineIdx];
        var prefixLen = Math.Clamp(clampedIdx - line.Start, 0, Math.Max(0, line.End - line.Start));
        var x = line.Left + MeasureSubstringWithSkia(safeText.AsSpan(line.Start, prefixLen), safeSize, style);
        return new TextCaretGeometry(x, line.Top, line.Height, paragraph.TotalHeight);
    }

    /// <inheritdoc />
    public int MeasureSelectionRects(string text, int utf16Start, int utf16End, float fontSize, float maxWidth, TextParagraphStyle? style, Span<LayoutRect> destination)
    {
        var safeText = text ?? string.Empty;
        if (destination.IsEmpty || safeText.Length == 0) return 0;

        var start = Math.Clamp(Math.Min(utf16Start, utf16End), 0, safeText.Length);
        var end = Math.Clamp(Math.Max(utf16Start, utf16End), 0, safeText.Length);
        if (start >= end) return 0;

        var safeSize = fontSize > 0f && float.IsFinite(fontSize) ? fontSize : 14f;
        var layoutW = float.IsFinite(maxWidth) && maxWidth > 0f ? maxWidth : UnconstrainedParagraphWidth;
        var paragraph = GetOrBuildParagraph(safeText, safeSize, 0xFF000000u, layoutW, style);
        var lines = BuildCaretLines(safeText, safeSize, layoutW, paragraph);

        var written = 0;
        for (var i = 0; i < lines.Count && written < destination.Length; i++)
        {
            var line = lines[i];
            if (end <= line.Start || start >= line.EndWithNewline) continue;

            var segStart = Math.Max(start, line.Start);
            var segEnd = Math.Min(end, line.End);
            var x0 = line.Left + MeasureSubstringWithSkia(safeText.AsSpan(line.Start, Math.Max(0, segStart - line.Start)), safeSize, style);
            var x1 = line.Left + MeasureSubstringWithSkia(safeText.AsSpan(line.Start, Math.Max(0, segEnd - line.Start)), safeSize, style);
            if (end > line.End && line.EndWithNewline > line.End)
            {
                x1 += safeSize * 0.35f;
            }
            var width = MathF.Max(1f, x1 - x0);
            destination[written++] = new LayoutRect(x0, line.Top, width, line.Height);
        }
        return written;
    }

    /// <inheritdoc />
    public int HitTestCaretIndex(string text, float x, float y, float fontSize, float maxWidth, TextParagraphStyle? style)
    {
        var safeText = text ?? string.Empty;
        if (safeText.Length == 0) return 0;

        var safeSize = fontSize > 0f && float.IsFinite(fontSize) ? fontSize : 14f;
        var layoutW = float.IsFinite(maxWidth) && maxWidth > 0f ? maxWidth : UnconstrainedParagraphWidth;
        var paragraph = GetOrBuildParagraph(safeText, safeSize, 0xFF000000u, layoutW, style);
        var lines = BuildCaretLines(safeText, safeSize, layoutW, paragraph);
        if (lines.Count == 0) return 0;

        var targetLine = lines[0];
        if (y >= lines[^1].Top + lines[^1].Height)
        {
            targetLine = lines[^1];
        }
        else if (y > 0f)
        {
            for (var i = 0; i < lines.Count; i++)
            {
                if (y < lines[i].Top + lines[i].Height)
                {
                    targetLine = lines[i];
                    break;
                }
            }
        }

        var relX = x - targetLine.Left;
        if (relX <= 0f) return targetLine.Start;

        var lineSpan = safeText.AsSpan(targetLine.Start, Math.Max(0, targetLine.End - targetLine.Start));
        var prevX = 0f;
        var iChar = 0;
        while (iChar < lineSpan.Length)
        {
            var emojiLen = FontFallbackResolver.TryReadEmojiClusterLength(lineSpan, iChar);
            var step = emojiLen > 0
                ? emojiLen
                : ((iChar + 1 < lineSpan.Length && char.IsHighSurrogate(lineSpan[iChar]) && char.IsLowSurrogate(lineSpan[iChar + 1])) ? 2 : 1);
            var nextEnd = iChar + step;
            var nextX = MeasureSubstringWithSkia(lineSpan[..nextEnd], safeSize, style);
            if (relX < (prevX + nextX) * 0.5f)
            {
                return targetLine.Start + iChar;
            }
            prevX = nextX;
            iChar = nextEnd;
        }
        return targetLine.End;
    }

    private readonly record struct SkiaCaretLine(int Start, int End, int EndWithNewline, float Top, float Height, float Left);

    private static List<SkiaCaretLine> BuildCaretLines(string text, float fontSize, float layoutWidth, LaidOutParagraph paragraph)
    {
        var result = new List<SkiaCaretLine>(Math.Max(1, paragraph.Lines.Count));
        var boxWidth = float.IsFinite(layoutWidth) && layoutWidth < UnconstrainedParagraphWidth * 0.5f
            ? layoutWidth
            : paragraph.MaxLineWidth;
        var y = 0f;
        var cursor = 0;

        for (var li = 0; li < paragraph.Lines.Count; li++)
        {
            var line = paragraph.Lines[li];
            // Advance past any wrap-trimmed leading spaces between previous line and this line's first run.
            if (li > 0 && cursor < text.Length && line.Runs.Count > 0)
            {
                while (cursor < text.Length && text[cursor] == ' ' && (line.Runs[0].Text.Length == 0 || line.Runs[0].Text[0] != ' '))
                {
                    cursor++;
                }
            }

            var lineStart = cursor;
            var lineChars = 0;
            for (var ri = 0; ri < line.Runs.Count; ri++)
            {
                lineChars += line.Runs[ri].Text.Length;
            }
            var lineEnd = Math.Min(text.Length, lineStart + lineChars);
            var endWithNewline = lineEnd;
            if (endWithNewline < text.Length)
            {
                if (text[endWithNewline] == '\r')
                {
                    endWithNewline++;
                    if (endWithNewline < text.Length && text[endWithNewline] == '\n') endWithNewline++;
                }
                else if (text[endWithNewline] == '\n')
                {
                    endWithNewline++;
                }
            }

            var left = paragraph.Alignment switch
            {
                TextAlignment.Center => MathF.Max(0f, (boxWidth - line.Width) * 0.5f),
                TextAlignment.Right => MathF.Max(0f, boxWidth - line.Width),
                _ => 0f
            };
            var h = line.Height > 0f ? line.Height : fontSize * 1.4f;
            result.Add(new SkiaCaretLine(lineStart, lineEnd, endWithNewline, y, h, left));
            y += h;
            cursor = endWithNewline;
        }

        return result;
    }

    private static int FindCaretLineIndex(List<SkiaCaretLine> lines, int caretIndex)
    {
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            if (caretIndex >= line.Start && caretIndex <= line.End)
            {
                return i;
            }
            if (caretIndex < line.Start)
            {
                return Math.Max(0, i - 1);
            }
        }
        return lines.Count - 1;
    }

    private float MeasureSubstringWithSkia(ReadOnlySpan<char> slice, float fontSize, TextParagraphStyle? style)
    {
        if (slice.IsEmpty) return 0f;
        var weight = style is { FontWeight: > 0 } ? style.FontWeight : 400;
        var fStyle = style?.FontStyle ?? TextFontStyle.Normal;
        var tf = FontManager.ResolveTypeface(style?.FontFamily, weight, fStyle);
        using var font = CreateSkFont(tf, fontSize);
        return MeasureStringWidth(font, slice, style?.LetterSpacing ?? 0f);
    }

    private static SKColor ToSkColor(uint argb) => new(
        red: (byte)((argb >> 16) & 0xFF),
        green: (byte)((argb >> 8) & 0xFF),
        blue: (byte)(argb & 0xFF),
        alpha: (byte)((argb >> 24) & 0xFF));

    private static SKRect ToSkRect(LayoutRect rect)
        => new(rect.X, rect.Y, rect.X + rect.Width, rect.Y + rect.Height);

    private static SKRoundRect ToSkRoundRect(LayoutRect rect, float radius)
    {
        var maxR = MathF.Min(rect.Width, rect.Height) * 0.5f;
        var r = Math.Clamp(radius, 0f, MathF.Max(0f, maxR));
        return new SKRoundRect(ToSkRect(rect), r, r);
    }

    private static SKClipOperation ToSkClipOp(ClipOperation op)
        => op == ClipOperation.Difference
            ? SKClipOperation.Difference
            : SKClipOperation.Intersect;

    private static SKShaderTileMode ToSkShaderTileMode(GradientTileMode tileMode) => tileMode switch
    {
        GradientTileMode.Repeat => SKShaderTileMode.Repeat,
        GradientTileMode.Mirror => SKShaderTileMode.Mirror,
        GradientTileMode.Decal => SKShaderTileMode.Decal,
        _ => SKShaderTileMode.Clamp
    };

    private static SKMatrix ToSkMatrix(Matrix3x2 m) => new(
        scaleX: m.M11,
        skewX: m.M21,
        transX: m.M31,
        skewY: m.M12,
        scaleY: m.M22,
        transY: m.M32,
        persp0: 0f,
        persp1: 0f,
        persp2: 1f);
}
