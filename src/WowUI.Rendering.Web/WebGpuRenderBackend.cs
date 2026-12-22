using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using WowUI.Core;
using WowUI.Rendering.Abstractions;
using WowUI.Style;

namespace WowUI.Rendering.Web;

/// <summary>Decoded frame payload reconstructed by <see cref="WebGpuRenderBackend.DecodeDisplayList"/> for round-trip verification and WASM tooling.</summary>
public readonly record struct DecodedWebGpuFrame(
    byte ProtocolVersion,
    float ViewportWidth,
    float ViewportHeight,
    float ScaleFactor,
    uint ClearColorRgba,
    DisplayListCommand[] Commands);

/// <summary>
/// Encodes and decodes WowUI's full platform-agnostic DisplayList IR (Protocol v2: 'WOW\x02') into a compact
/// little-endian binary stream inside WASM Linear Memory so browser WebGPU/WebGL2 consumes an entire frame
/// in 1 [JSImport] crossing (zero DOM bridge), staying synchronized with <c>ImpellerRenderBackend</c>.
/// </summary>
public sealed class WebGpuRenderBackend : IRenderBackend
{
    public const byte ProtocolVersion = 2;
    private const int HeaderSizeBytes = 24;
    private const int MaxLayerExpansionDepth = 32;

    private byte[] _commandBuffer = new byte[8192];
    private int _encodedLength;
    private int _submittedFrames;

    public string BackendName => "WebGPU/WebGL2 (DisplayList Binary Batch v2)";
    public RenderExecutionMode ExecutionMode => RenderExecutionMode.SingleThreaded;
    public ReadOnlySpan<byte> LastEncodedFrame => _commandBuffer.AsSpan(0, _encodedLength);

    public void SubmitFrame(DisplayList displayList, float viewportWidth, float viewportHeight, float scaleFactor)
    {
        _submittedFrames++;
        _encodedLength = EncodeDisplayList(displayList, viewportWidth, viewportHeight, scaleFactor);
        // Browser runtime invokes [JSImport] SubmitCommandBuffer(ptr, _encodedLength) onto WebGPU/WebGL2 canvas.
    }

    /// <summary>
    /// Encodes <paramref name="displayList"/> into the internal binary buffer using Protocol v2 ('WOW\x02')
    /// and returns the encoded byte length.
    /// </summary>
    public int EncodeDisplayList(
        DisplayList displayList,
        float viewportWidth,
        float viewportHeight,
        float scaleFactor,
        bool expandLayers = true)
    {
        ArgumentNullException.ThrowIfNull(displayList);

        var offset = 0;
        EnsureCapacity(HeaderSizeBytes);

        // Header (24 bytes): magic 'WOW\x02' + viewportW + viewportH + scale + clearColorRgba + commandCount
        _commandBuffer[offset++] = (byte)'W';
        _commandBuffer[offset++] = (byte)'O';
        _commandBuffer[offset++] = (byte)'W';
        _commandBuffer[offset++] = ProtocolVersion;
        WriteSingle(viewportWidth, ref offset);
        WriteSingle(viewportHeight, ref offset);
        WriteSingle(scaleFactor, ref offset);
        WriteUInt32(displayList.ClearColorRgba, ref offset);
        var totalCmds = CountCommands(displayList, displayList, expandLayers, depth: 0);
        WriteInt32(totalCmds, ref offset);

        EncodeCommandList(displayList, displayList, expandLayers, depth: 0, ref offset);
        _encodedLength = offset;
        return offset;
    }

    /// <summary>
    /// Decodes a binary frame stream produced by <see cref="EncodeDisplayList"/> back into a structured
    /// <see cref="DecodedWebGpuFrame"/>. Throws <see cref="InvalidDataException"/> on malformed or truncated payloads.
    /// </summary>
    public static DecodedWebGpuFrame DecodeDisplayList(ReadOnlySpan<byte> buffer)
    {
        if (buffer.Length < HeaderSizeBytes)
            throw new InvalidDataException($"WebGPU DisplayList buffer too short ({buffer.Length} bytes; expected at least {HeaderSizeBytes}).");

        if (buffer[0] != (byte)'W' || buffer[1] != (byte)'O' || buffer[2] != (byte)'W')
            throw new InvalidDataException("Invalid WebGPU DisplayList magic header (expected 'WOW').");

        var version = buffer[3];
        if (version != ProtocolVersion)
            throw new InvalidDataException($"Unsupported WebGPU DisplayList protocol version {version} (expected {ProtocolVersion}).");

        var offset = 4;
        var viewportWidth = ReadSingle(buffer, ref offset);
        var viewportHeight = ReadSingle(buffer, ref offset);
        var scaleFactor = ReadSingle(buffer, ref offset);
        var clearColorRgba = ReadUInt32(buffer, ref offset);
        var commandCount = ReadInt32(buffer, ref offset);

        if (commandCount < 0)
            throw new InvalidDataException($"Invalid negative command count ({commandCount}).");
        if (commandCount > buffer.Length - offset)
            throw new InvalidDataException($"Command count ({commandCount}) exceeds remaining buffer length ({buffer.Length - offset} bytes).");

        var commands = commandCount == 0 ? [] : new DisplayListCommand[commandCount];
        for (var i = 0; i < commandCount; i++)
        {
            commands[i] = ReadCommand(buffer, ref offset);
        }

        if (offset != buffer.Length)
            throw new InvalidDataException($"Unexpected trailing data in WebGPU DisplayList buffer ({buffer.Length - offset} extra bytes).");

        return new DecodedWebGpuFrame(version, viewportWidth, viewportHeight, scaleFactor, clearColorRgba, commands);
    }

    private static int CountCommands(DisplayList rootFrameList, DisplayList current, bool expandLayers, int depth)
    {
        var total = 0;
        var commands = current.Commands;
        for (var i = 0; i < commands.Count; i++)
        {
            var cmd = commands[i];
            if (expandLayers
                && depth < MaxLayerExpansionDepth
                && cmd.Kind == DisplayListCommandKind.DrawLayer
                && rootFrameList.TryGetLayer(cmd.LayerId, out var layer)
                && layer is not null)
            {
                var needsOpacityLayer = cmd.Opacity < 0.999f;
                total += (needsOpacityLayer ? 4 : 2) + CountCommands(rootFrameList, layer, expandLayers, depth + 1);
            }
            else
            {
                total++;
            }
        }
        return total;
    }

    private void EncodeCommandList(DisplayList rootFrameList, DisplayList current, bool expandLayers, int depth, ref int offset)
    {
        var commands = current.Commands;
        for (var i = 0; i < commands.Count; i++)
        {
            var cmd = commands[i];
            if (expandLayers
                && depth < MaxLayerExpansionDepth
                && cmd.Kind == DisplayListCommandKind.DrawLayer
                && rootFrameList.TryGetLayer(cmd.LayerId, out var layer)
                && layer is not null)
            {
                WriteCommand(new DisplayListCommand(
                    DisplayListCommandKind.PushTransform,
                    new LayoutRect(cmd.Rect.X, cmd.Rect.Y, 0, 0),
                    0u,
                    Transform: Matrix3x2.CreateTranslation(cmd.Rect.X, cmd.Rect.Y)), ref offset);

                var needsOpacityLayer = cmd.Opacity < 0.999f;
                if (needsOpacityLayer)
                {
                    WriteCommand(new DisplayListCommand(
                        DisplayListCommandKind.PushSaveLayer,
                        new LayoutRect(0f, 0f, cmd.Rect.Width, cmd.Rect.Height),
                        0u,
                        Opacity: Math.Clamp(cmd.Opacity, 0f, 1f)), ref offset);
                }

                EncodeCommandList(rootFrameList, layer, expandLayers, depth + 1, ref offset);

                if (needsOpacityLayer)
                {
                    WriteCommand(new DisplayListCommand(DisplayListCommandKind.PopSaveLayer, default, 0u), ref offset);
                }

                WriteCommand(new DisplayListCommand(DisplayListCommandKind.PopTransform, default, 0u), ref offset);
                continue;
            }

            WriteCommand(in cmd, ref offset);
        }
    }

    private void WriteCommand(in DisplayListCommand cmd, ref int offset)
    {
        WriteByte((byte)cmd.Kind, ref offset);

        switch (cmd.Kind)
        {
            case DisplayListCommandKind.DrawRect:
                WriteRect(cmd.Rect, ref offset);
                WriteUInt32(cmd.ColorRgba, ref offset);
                break;

            case DisplayListCommandKind.DrawRRect:
                WriteRect(cmd.Rect, ref offset);
                WriteUInt32(cmd.ColorRgba, ref offset);
                WriteSingle(cmd.Radius, ref offset);
                break;

            case DisplayListCommandKind.DrawBorderRRect:
                WriteRect(cmd.Rect, ref offset);
                WriteUInt32(cmd.ColorRgba, ref offset);
                WriteSingle(cmd.Radius, ref offset);
                WriteSingle(cmd.StrokeWidth, ref offset);
                break;

            case DisplayListCommandKind.DrawText:
                WriteRect(cmd.Rect, ref offset);
                WriteUInt32(cmd.ColorRgba, ref offset);
                WriteSingle(cmd.FontSize, ref offset);
                WriteNullableUtf8String(cmd.Text, ref offset);
                WriteTextParagraphStyle(cmd.TextStyle, ref offset);
                break;

            case DisplayListCommandKind.PushClipRect:
                WriteRect(cmd.Rect, ref offset);
                WriteByte((byte)cmd.ClipOp, ref offset);
                break;

            case DisplayListCommandKind.PushClipRRect:
                WriteRect(cmd.Rect, ref offset);
                WriteSingle(cmd.Radius, ref offset);
                WriteByte((byte)cmd.ClipOp, ref offset);
                break;

            case DisplayListCommandKind.PopClip:
            case DisplayListCommandKind.PopSaveLayer:
            case DisplayListCommandKind.PopTransform:
                break;

            case DisplayListCommandKind.PushSaveLayer:
                WriteRect(cmd.Rect, ref offset);
                WriteSingle(Math.Clamp(cmd.Opacity, 0f, 1f), ref offset);
                break;

            case DisplayListCommandKind.PushTransform:
                WriteSingle(cmd.Rect.X, ref offset);
                WriteSingle(cmd.Rect.Y, ref offset);
                break;

            case DisplayListCommandKind.PushTransformMatrix:
                WriteSingle(cmd.Transform.M11, ref offset);
                WriteSingle(cmd.Transform.M12, ref offset);
                WriteSingle(cmd.Transform.M21, ref offset);
                WriteSingle(cmd.Transform.M22, ref offset);
                WriteSingle(cmd.Transform.M31, ref offset);
                WriteSingle(cmd.Transform.M32, ref offset);
                break;

            case DisplayListCommandKind.DrawLayer:
                WriteRect(cmd.Rect, ref offset);
                WriteUInt32(cmd.LayerId, ref offset);
                WriteUInt32(cmd.LayerVersion, ref offset);
                WriteSingle(Math.Clamp(cmd.Opacity, 0f, 1f), ref offset);
                break;

            case DisplayListCommandKind.DrawBoxShadow:
                WriteRect(cmd.Rect, ref offset);
                WriteSingle(cmd.Radius, ref offset);
                WriteSingle(cmd.BoxShadow.OffsetX, ref offset);
                WriteSingle(cmd.BoxShadow.OffsetY, ref offset);
                WriteSingle(cmd.BoxShadow.BlurRadius, ref offset);
                WriteSingle(cmd.BoxShadow.SpreadRadius, ref offset);
                WriteUInt32(cmd.BoxShadow.ColorRgba, ref offset);
                WriteByte(cmd.BoxShadow.Inset ? (byte)1 : (byte)0, ref offset);
                break;

            case DisplayListCommandKind.DrawLinearGradientRRect:
                if (cmd.Gradient is not LinearGradientBrush linearGrad)
                    throw new InvalidDataException("DrawLinearGradientRRect command requires a LinearGradientBrush.");
                WriteRect(cmd.Rect, ref offset);
                WriteSingle(cmd.Radius, ref offset);
                WriteByte(linearGrad.UseAngle ? (byte)1 : (byte)0, ref offset);
                WriteSingle(linearGrad.AngleDegrees, ref offset);
                WriteSingle(linearGrad.StartX, ref offset);
                WriteSingle(linearGrad.StartY, ref offset);
                WriteSingle(linearGrad.EndX, ref offset);
                WriteSingle(linearGrad.EndY, ref offset);
                WriteByte((byte)linearGrad.TileMode, ref offset);
                WriteGradientStops(linearGrad.StopsSpan, ref offset);
                break;

            case DisplayListCommandKind.DrawRadialGradientRRect:
                if (cmd.Gradient is not RadialGradientBrush radialGrad)
                    throw new InvalidDataException("DrawRadialGradientRRect command requires a RadialGradientBrush.");
                WriteRect(cmd.Rect, ref offset);
                WriteSingle(cmd.Radius, ref offset);
                WriteSingle(radialGrad.CenterX, ref offset);
                WriteSingle(radialGrad.CenterY, ref offset);
                WriteSingle(radialGrad.RadiusRatio, ref offset);
                WriteByte((byte)radialGrad.TileMode, ref offset);
                WriteGradientStops(radialGrad.StopsSpan, ref offset);
                break;

            case DisplayListCommandKind.DrawImage:
                WriteRect(cmd.Rect, ref offset);
                WriteSingle(cmd.Radius, ref offset);
                WriteSingle(Math.Clamp(cmd.Opacity, 0f, 1f), ref offset);
                WriteUInt64(cmd.ImageKey.Value, ref offset);
                WriteUInt32(cmd.ImageVersion, ref offset);
                WriteByte((byte)cmd.ImageFit, ref offset);
                WriteByte((byte)cmd.ImageSampling, ref offset);
                break;

            case DisplayListCommandKind.DrawPath:
            {
                var layer = cmd.VectorPath;
                var path = layer.Path ?? VectorPath.Empty;
                WriteRect(cmd.Rect, ref offset);
                WriteSingle(layer.ViewBoxX, ref offset);
                WriteSingle(layer.ViewBoxY, ref offset);
                WriteSingle(layer.ViewBoxWidth, ref offset);
                WriteSingle(layer.ViewBoxHeight, ref offset);
                WriteUInt32(layer.FillRgba, ref offset);
                WriteUInt32(layer.StrokeRgba, ref offset);
                WriteSingle(layer.StrokeWidth, ref offset);
                WriteByte((byte)layer.FillRule, ref offset);
                WriteByte((byte)layer.StrokeCap, ref offset);
                WriteByte((byte)layer.StrokeJoin, ref offset);
                var effectiveOpacity = Math.Clamp(layer.Opacity * Math.Clamp(cmd.Opacity, 0f, 1f), 0f, 1f);
                WriteSingle(effectiveOpacity, ref offset);
                var verbs = path.Verbs;
                WriteInt32(verbs.Length, ref offset);
                for (var vi = 0; vi < verbs.Length; vi++)
                {
                    WriteByte((byte)verbs[vi], ref offset);
                }
                var pts = path.Points;
                WriteInt32(pts.Length, ref offset);
                for (var pi = 0; pi < pts.Length; pi++)
                {
                    WriteSingle(pts[pi], ref offset);
                }
                break;
            }

            case DisplayListCommandKind.DrawLine:
                WriteRect(cmd.Rect, ref offset);
                WriteUInt32(cmd.ColorRgba, ref offset);
                WriteSingle(cmd.StrokeWidth, ref offset);
                WriteByte((byte)cmd.BorderStyle, ref offset);
                break;

            default:
                throw new InvalidDataException($"Unsupported DisplayListCommandKind '{cmd.Kind}'.");
        }
    }

    private void WriteTextParagraphStyle(TextParagraphStyle? style, ref int offset)
    {
        if (style is null)
        {
            WriteByte(0, ref offset);
            return;
        }

        WriteByte(1, ref offset);
        WriteInt32(style.FontWeight, ref offset);
        WriteByte((byte)style.FontStyle, ref offset);
        WriteSingle(style.LineHeight, ref offset);
        WriteUInt32(style.MaxLines, ref offset);
        WriteNullableUtf8String(style.Ellipsis, ref offset);
        WriteNullableUtf8String(style.FontFamily, ref offset);
        WriteByte((byte)style.Alignment, ref offset);
        WriteByte((byte)style.BaselineAlignment, ref offset);
        WriteSingle(style.TargetBaselineOffset, ref offset);
        WriteByte((byte)style.Decorations, ref offset);
        WriteUInt32(style.DecorationColorRgba, ref offset);

        var fallbacks = style.FontFallbackChain;
        var fallbackCount = fallbacks?.Count ?? 0;
        WriteInt32(fallbackCount, ref offset);
        for (var i = 0; i < fallbackCount; i++)
        {
            WriteNullableUtf8String(fallbacks![i], ref offset);
        }

        var spans = style.Spans;
        var spanCount = spans?.Count ?? 0;
        WriteInt32(spanCount, ref offset);
        for (var i = 0; i < spanCount; i++)
        {
            var span = spans![i];
            WriteNullableUtf8String(span.Text, ref offset);
            WriteUInt32(span.ColorRgba, ref offset);
            WriteSingle(span.FontSize, ref offset);
            WriteInt32(span.FontWeight, ref offset);
            WriteByte((byte)span.FontStyle, ref offset);
            WriteNullableUtf8String(span.FontFamily, ref offset);
            WriteUInt32(span.BackgroundRgba, ref offset);
            WriteSingle(span.LineHeight, ref offset);
            WriteByte((byte)span.Decorations, ref offset);
            WriteUInt32(span.DecorationColorRgba, ref offset);
        }
    }

    private static DisplayListCommand ReadCommand(ReadOnlySpan<byte> buffer, ref int offset)
    {
        var rawKind = ReadByte(buffer, ref offset);
        var kind = (DisplayListCommandKind)rawKind;

        switch (kind)
        {
            case DisplayListCommandKind.DrawRect:
            {
                var rect = ReadRect(buffer, ref offset);
                var color = ReadUInt32(buffer, ref offset);
                return new DisplayListCommand(kind, rect, color);
            }
            case DisplayListCommandKind.DrawRRect:
            {
                var rect = ReadRect(buffer, ref offset);
                var color = ReadUInt32(buffer, ref offset);
                var radius = ReadSingle(buffer, ref offset);
                return new DisplayListCommand(kind, rect, color, Radius: radius);
            }
            case DisplayListCommandKind.DrawBorderRRect:
            {
                var rect = ReadRect(buffer, ref offset);
                var color = ReadUInt32(buffer, ref offset);
                var radius = ReadSingle(buffer, ref offset);
                var strokeWidth = ReadSingle(buffer, ref offset);
                return new DisplayListCommand(kind, rect, color, Radius: radius, StrokeWidth: strokeWidth);
            }
            case DisplayListCommandKind.DrawText:
            {
                var rect = ReadRect(buffer, ref offset);
                var color = ReadUInt32(buffer, ref offset);
                var fontSize = ReadSingle(buffer, ref offset);
                var text = ReadNullableUtf8String(buffer, ref offset);
                var style = ReadTextParagraphStyle(buffer, ref offset);
                return new DisplayListCommand(kind, rect, color, FontSize: fontSize, Text: text, TextStyle: style);
            }
            case DisplayListCommandKind.PushClipRect:
            {
                var rect = ReadRect(buffer, ref offset);
                var clipOp = ReadClipOp(buffer, ref offset);
                return new DisplayListCommand(kind, rect, 0u, ClipOp: clipOp);
            }
            case DisplayListCommandKind.PushClipRRect:
            {
                var rect = ReadRect(buffer, ref offset);
                var radius = ReadSingle(buffer, ref offset);
                var clipOp = ReadClipOp(buffer, ref offset);
                return new DisplayListCommand(kind, rect, 0u, Radius: radius, ClipOp: clipOp);
            }
            case DisplayListCommandKind.PopClip:
            case DisplayListCommandKind.PopSaveLayer:
            case DisplayListCommandKind.PopTransform:
                return new DisplayListCommand(kind, default, 0u);
            case DisplayListCommandKind.PushSaveLayer:
            {
                var rect = ReadRect(buffer, ref offset);
                var opacity = ReadSingle(buffer, ref offset);
                return new DisplayListCommand(kind, rect, 0u, Opacity: opacity);
            }
            case DisplayListCommandKind.PushTransform:
            {
                var tx = ReadSingle(buffer, ref offset);
                var ty = ReadSingle(buffer, ref offset);
                return new DisplayListCommand(kind, new LayoutRect(tx, ty, 0f, 0f), 0u, Transform: Matrix3x2.CreateTranslation(tx, ty));
            }
            case DisplayListCommandKind.PushTransformMatrix:
            {
                var m11 = ReadSingle(buffer, ref offset);
                var m12 = ReadSingle(buffer, ref offset);
                var m21 = ReadSingle(buffer, ref offset);
                var m22 = ReadSingle(buffer, ref offset);
                var m31 = ReadSingle(buffer, ref offset);
                var m32 = ReadSingle(buffer, ref offset);
                return new DisplayListCommand(kind, default, 0u, Transform: new Matrix3x2(m11, m12, m21, m22, m31, m32));
            }
            case DisplayListCommandKind.DrawLayer:
            {
                var rect = ReadRect(buffer, ref offset);
                var layerId = ReadUInt32(buffer, ref offset);
                var layerVersion = ReadUInt32(buffer, ref offset);
                var opacity = ReadSingle(buffer, ref offset);
                return new DisplayListCommand(kind, rect, 0u, LayerId: layerId, LayerVersion: layerVersion, Opacity: opacity);
            }
            case DisplayListCommandKind.DrawBoxShadow:
            {
                var rect = ReadRect(buffer, ref offset);
                var radius = ReadSingle(buffer, ref offset);
                var ox = ReadSingle(buffer, ref offset);
                var oy = ReadSingle(buffer, ref offset);
                var blur = ReadSingle(buffer, ref offset);
                var spread = ReadSingle(buffer, ref offset);
                var color = ReadUInt32(buffer, ref offset);
                var insetRaw = ReadByte(buffer, ref offset);
                if (insetRaw > 1)
                    throw new InvalidDataException($"Invalid BoxShadow inset flag ({insetRaw}).");
                var shadow = new BoxShadowEffect(ox, oy, blur, spread, color, insetRaw == 1);
                return new DisplayListCommand(kind, rect, color, Radius: radius, BoxShadow: shadow);
            }
            case DisplayListCommandKind.DrawLinearGradientRRect:
            {
                var rect = ReadRect(buffer, ref offset);
                var radius = ReadSingle(buffer, ref offset);
                var useAngleRaw = ReadByte(buffer, ref offset);
                if (useAngleRaw > 1)
                    throw new InvalidDataException($"Invalid LinearGradient UseAngle flag ({useAngleRaw}).");
                var angleDeg = ReadSingle(buffer, ref offset);
                var sx = ReadSingle(buffer, ref offset);
                var sy = ReadSingle(buffer, ref offset);
                var ex = ReadSingle(buffer, ref offset);
                var ey = ReadSingle(buffer, ref offset);
                var tileMode = ReadGradientTileMode(buffer, ref offset);
                var stops = ReadGradientStops(buffer, ref offset);
                var brush = useAngleRaw == 1
                    ? LinearGradientBrush.FromAngle(angleDeg, stops, tileMode)
                    : LinearGradientBrush.FromPoints(sx, sy, ex, ey, stops, tileMode);
                return new DisplayListCommand(kind, rect, 0u, Radius: radius, Gradient: brush);
            }
            case DisplayListCommandKind.DrawRadialGradientRRect:
            {
                var rect = ReadRect(buffer, ref offset);
                var radius = ReadSingle(buffer, ref offset);
                var cx = ReadSingle(buffer, ref offset);
                var cy = ReadSingle(buffer, ref offset);
                var radiusRatio = ReadSingle(buffer, ref offset);
                var tileMode = ReadGradientTileMode(buffer, ref offset);
                var stops = ReadGradientStops(buffer, ref offset);
                var brush = new RadialGradientBrush(cx, cy, radiusRatio, stops, tileMode);
                return new DisplayListCommand(kind, rect, 0u, Radius: radius, Gradient: brush);
            }
            case DisplayListCommandKind.DrawImage:
            {
                var rect = ReadRect(buffer, ref offset);
                var radius = ReadSingle(buffer, ref offset);
                var opacity = ReadSingle(buffer, ref offset);
                var keyVal = ReadUInt64(buffer, ref offset);
                var version = ReadUInt32(buffer, ref offset);
                var fitRaw = ReadByte(buffer, ref offset);
                if (fitRaw > (byte)ImageFit.None)
                    throw new InvalidDataException($"Invalid ImageFit value ({fitRaw}).");
                var samplingRaw = ReadByte(buffer, ref offset);
                if (samplingRaw > (byte)ImageSampling.Linear)
                    throw new InvalidDataException($"Invalid ImageSampling value ({samplingRaw}).");
                return new DisplayListCommand(
                    kind,
                    rect,
                    0u,
                    Radius: radius,
                    Opacity: opacity,
                    ImageKey: new ImageKey(keyVal),
                    ImageVersion: version,
                    ImageFit: (ImageFit)fitRaw,
                    ImageSampling: (ImageSampling)samplingRaw);
            }
            case DisplayListCommandKind.DrawPath:
            {
                var rect = ReadRect(buffer, ref offset);
                var vbX = ReadSingle(buffer, ref offset);
                var vbY = ReadSingle(buffer, ref offset);
                var vbW = ReadSingle(buffer, ref offset);
                var vbH = ReadSingle(buffer, ref offset);
                var fillRgba = ReadUInt32(buffer, ref offset);
                var strokeRgba = ReadUInt32(buffer, ref offset);
                var strokeWidth = ReadSingle(buffer, ref offset);
                var fillRuleRaw = ReadByte(buffer, ref offset);
                if (fillRuleRaw > (byte)VectorFillRule.EvenOdd)
                    throw new InvalidDataException($"Invalid VectorFillRule value ({fillRuleRaw}).");
                var capRaw = ReadByte(buffer, ref offset);
                if (capRaw > (byte)VectorStrokeCap.Square)
                    throw new InvalidDataException($"Invalid VectorStrokeCap value ({capRaw}).");
                var joinRaw = ReadByte(buffer, ref offset);
                if (joinRaw > (byte)VectorStrokeJoin.Bevel)
                    throw new InvalidDataException($"Invalid VectorStrokeJoin value ({joinRaw}).");
                var opacity = ReadSingle(buffer, ref offset);

                var verbCount = ReadInt32(buffer, ref offset);
                if (verbCount < 0 || verbCount > buffer.Length - offset)
                    throw new InvalidDataException($"Invalid DrawPath verb count ({verbCount}).");
                var verbs = new VectorPathVerb[verbCount];
                for (var vi = 0; vi < verbCount; vi++)
                {
                    var vRaw = ReadByte(buffer, ref offset);
                    if (vRaw > (byte)VectorPathVerb.Close)
                        throw new InvalidDataException($"Invalid VectorPathVerb value ({vRaw}).");
                    verbs[vi] = (VectorPathVerb)vRaw;
                }

                var pointCount = ReadInt32(buffer, ref offset);
                if (pointCount < 0 || pointCount > (buffer.Length - offset) / 4)
                    throw new InvalidDataException($"Invalid DrawPath point count ({pointCount}).");
                var points = new float[pointCount];
                for (var pi = 0; pi < pointCount; pi++)
                {
                    points[pi] = ReadSingle(buffer, ref offset);
                }

                VectorPath path;
                try
                {
                    path = VectorPath.FromRaw(verbs, points);
                }
                catch (ArgumentException ex)
                {
                    throw new InvalidDataException($"Invalid DrawPath geometry: {ex.Message}", ex);
                }
                var layer = new VectorPathLayer(
                    path,
                    ViewBoxWidth: vbW,
                    ViewBoxHeight: vbH,
                    FillRgba: fillRgba,
                    UseCurrentColorForFill: false,
                    StrokeRgba: strokeRgba,
                    UseCurrentColorForStroke: false,
                    StrokeWidth: strokeWidth,
                    FillRule: (VectorFillRule)fillRuleRaw,
                    StrokeCap: (VectorStrokeCap)capRaw,
                    StrokeJoin: (VectorStrokeJoin)joinRaw,
                    Opacity: opacity,
                    ViewBoxX: vbX,
                    ViewBoxY: vbY);
                return new DisplayListCommand(
                    kind,
                    rect,
                    fillRgba,
                    StrokeWidth: strokeWidth,
                    Opacity: 1f,
                    VectorPath: layer);
            }
            case DisplayListCommandKind.DrawLine:
            {
                var rect = ReadRect(buffer, ref offset);
                var color = ReadUInt32(buffer, ref offset);
                var strokeWidth = ReadSingle(buffer, ref offset);
                var style = (CssBorderStyle)ReadByte(buffer, ref offset);
                return new DisplayListCommand(kind, rect, color, StrokeWidth: strokeWidth, BorderStyle: style);
            }
            default:
                throw new InvalidDataException($"Unknown DisplayListCommandKind opcode {rawKind}.");
        }
    }

    private static TextParagraphStyle? ReadTextParagraphStyle(ReadOnlySpan<byte> buffer, ref int offset)
    {
        var hasStyle = ReadByte(buffer, ref offset);
        if (hasStyle == 0) return null;
        if (hasStyle != 1) throw new InvalidDataException($"Invalid TextParagraphStyle presence flag ({hasStyle}).");

        var fontWeight = ReadInt32(buffer, ref offset);
        var fontStyleRaw = ReadByte(buffer, ref offset);
        if (fontStyleRaw > (byte)TextFontStyle.Italic)
            throw new InvalidDataException($"Invalid TextFontStyle value ({fontStyleRaw}).");
        var fontStyle = (TextFontStyle)fontStyleRaw;

        var lineHeight = ReadSingle(buffer, ref offset);
        var maxLines = ReadUInt32(buffer, ref offset);
        var ellipsis = ReadNullableUtf8String(buffer, ref offset);
        var fontFamily = ReadNullableUtf8String(buffer, ref offset);

        var alignRaw = ReadByte(buffer, ref offset);
        if (alignRaw > (byte)TextAlignment.End)
            throw new InvalidDataException($"Invalid TextAlignment value ({alignRaw}).");
        var alignment = (TextAlignment)alignRaw;

        var baselineRaw = ReadByte(buffer, ref offset);
        if (baselineRaw > (byte)TextBaselineAlignment.Middle)
            throw new InvalidDataException($"Invalid TextBaselineAlignment value ({baselineRaw}).");
        var baseline = (TextBaselineAlignment)baselineRaw;

        var targetBaselineOffset = ReadSingle(buffer, ref offset);
        var decorations = (TextDecorations)ReadByte(buffer, ref offset);
        var decorationColor = ReadUInt32(buffer, ref offset);

        var fallbackCount = ReadInt32(buffer, ref offset);
        if (fallbackCount < 0 || fallbackCount > (buffer.Length - offset) / 4)
            throw new InvalidDataException($"Invalid font fallback chain length ({fallbackCount}).");

        string[]? fallbacks = null;
        if (fallbackCount > 0)
        {
            fallbacks = new string[fallbackCount];
            for (var i = 0; i < fallbackCount; i++)
            {
                fallbacks[i] = ReadNullableUtf8String(buffer, ref offset) ?? string.Empty;
            }
        }

        var spanCount = ReadInt32(buffer, ref offset);
        if (spanCount < 0 || spanCount > (buffer.Length - offset) / 4)
            throw new InvalidDataException($"Invalid text span count ({spanCount}).");

        TextSpanRun[]? spans = null;
        if (spanCount > 0)
        {
            spans = new TextSpanRun[spanCount];
            for (var i = 0; i < spanCount; i++)
            {
                var spanText = ReadNullableUtf8String(buffer, ref offset) ?? string.Empty;
                var spanColor = ReadUInt32(buffer, ref offset);
                var spanSize = ReadSingle(buffer, ref offset);
                var spanWeight = ReadInt32(buffer, ref offset);
                var spanFontStyleRaw = ReadByte(buffer, ref offset);
                if (spanFontStyleRaw > (byte)TextFontStyle.Italic)
                    throw new InvalidDataException($"Invalid span TextFontStyle value ({spanFontStyleRaw}).");
                var spanFamily = ReadNullableUtf8String(buffer, ref offset);
                var spanBg = ReadUInt32(buffer, ref offset);
                var spanLineH = ReadSingle(buffer, ref offset);
                var spanDeco = (TextDecorations)ReadByte(buffer, ref offset);
                var spanDecoColor = ReadUInt32(buffer, ref offset);

                spans[i] = new TextSpanRun(
                    spanText,
                    spanColor,
                    spanSize,
                    spanWeight,
                    (TextFontStyle)spanFontStyleRaw,
                    spanFamily,
                    spanBg,
                    spanLineH,
                    spanDeco,
                    spanDecoColor);
            }
        }

        return new TextParagraphStyle
        {
            FontWeight = fontWeight,
            FontStyle = fontStyle,
            LineHeight = lineHeight,
            MaxLines = maxLines,
            Ellipsis = ellipsis,
            FontFamily = fontFamily,
            FontFallbackChain = fallbacks,
            Alignment = alignment,
            BaselineAlignment = baseline,
            TargetBaselineOffset = targetBaselineOffset,
            Decorations = decorations,
            DecorationColorRgba = decorationColor,
            Spans = spans
        }.CreateImmutableSnapshot();
    }

    private void WriteByte(byte value, ref int offset)
    {
        EnsureCapacity(offset + 1);
        _commandBuffer[offset++] = value;
    }

    private void WriteInt32(int value, ref int offset)
    {
        EnsureCapacity(offset + 4);
        BinaryPrimitives.WriteInt32LittleEndian(_commandBuffer.AsSpan(offset), value);
        offset += 4;
    }

    private void WriteUInt32(uint value, ref int offset)
    {
        EnsureCapacity(offset + 4);
        BinaryPrimitives.WriteUInt32LittleEndian(_commandBuffer.AsSpan(offset), value);
        offset += 4;
    }

    private void WriteUInt64(ulong value, ref int offset)
    {
        EnsureCapacity(offset + 8);
        BinaryPrimitives.WriteUInt64LittleEndian(_commandBuffer.AsSpan(offset), value);
        offset += 8;
    }

    private void WriteSingle(float value, ref int offset)
    {
        EnsureCapacity(offset + 4);
        BinaryPrimitives.WriteSingleLittleEndian(_commandBuffer.AsSpan(offset), value);
        offset += 4;
    }

    private void WriteRect(LayoutRect rect, ref int offset)
    {
        EnsureCapacity(offset + 16);
        BinaryPrimitives.WriteSingleLittleEndian(_commandBuffer.AsSpan(offset), rect.X); offset += 4;
        BinaryPrimitives.WriteSingleLittleEndian(_commandBuffer.AsSpan(offset), rect.Y); offset += 4;
        BinaryPrimitives.WriteSingleLittleEndian(_commandBuffer.AsSpan(offset), rect.Width); offset += 4;
        BinaryPrimitives.WriteSingleLittleEndian(_commandBuffer.AsSpan(offset), rect.Height); offset += 4;
    }

    private void WriteNullableUtf8String(string? value, ref int offset)
    {
        if (value is null)
        {
            WriteInt32(-1, ref offset);
            return;
        }

        var byteLen = Encoding.UTF8.GetByteCount(value);
        EnsureCapacity(offset + 4 + byteLen);
        BinaryPrimitives.WriteInt32LittleEndian(_commandBuffer.AsSpan(offset), byteLen);
        offset += 4;
        if (byteLen > 0)
        {
            Encoding.UTF8.GetBytes(value, _commandBuffer.AsSpan(offset, byteLen));
            offset += byteLen;
        }
    }

    private static void RequireBytes(ReadOnlySpan<byte> buffer, int offset, int count)
    {
        if (count < 0 || offset > buffer.Length - count)
            throw new InvalidDataException($"Unexpected end of WebGPU DisplayList stream at offset {offset} (needed {count} bytes, length {buffer.Length}).");
    }

    private static byte ReadByte(ReadOnlySpan<byte> buffer, ref int offset)
    {
        RequireBytes(buffer, offset, 1);
        return buffer[offset++];
    }

    private static int ReadInt32(ReadOnlySpan<byte> buffer, ref int offset)
    {
        RequireBytes(buffer, offset, 4);
        var v = BinaryPrimitives.ReadInt32LittleEndian(buffer.Slice(offset, 4));
        offset += 4;
        return v;
    }

    private static uint ReadUInt32(ReadOnlySpan<byte> buffer, ref int offset)
    {
        RequireBytes(buffer, offset, 4);
        var v = BinaryPrimitives.ReadUInt32LittleEndian(buffer.Slice(offset, 4));
        offset += 4;
        return v;
    }

    private static ulong ReadUInt64(ReadOnlySpan<byte> buffer, ref int offset)
    {
        RequireBytes(buffer, offset, 8);
        var v = BinaryPrimitives.ReadUInt64LittleEndian(buffer.Slice(offset, 8));
        offset += 8;
        return v;
    }

    private static float ReadSingle(ReadOnlySpan<byte> buffer, ref int offset)
    {
        RequireBytes(buffer, offset, 4);
        var v = BinaryPrimitives.ReadSingleLittleEndian(buffer.Slice(offset, 4));
        offset += 4;
        return v;
    }

    private static LayoutRect ReadRect(ReadOnlySpan<byte> buffer, ref int offset)
    {
        var x = ReadSingle(buffer, ref offset);
        var y = ReadSingle(buffer, ref offset);
        var w = ReadSingle(buffer, ref offset);
        var h = ReadSingle(buffer, ref offset);
        return new LayoutRect(x, y, w, h);
    }

    private void WriteGradientStops(ReadOnlySpan<GradientStop> stops, ref int offset)
    {
        WriteInt32(stops.Length, ref offset);
        for (var i = 0; i < stops.Length; i++)
        {
            WriteSingle(stops[i].Offset, ref offset);
            WriteUInt32(stops[i].ColorRgba, ref offset);
        }
    }

    private static GradientTileMode ReadGradientTileMode(ReadOnlySpan<byte> buffer, ref int offset)
    {
        var raw = ReadByte(buffer, ref offset);
        if (raw > (byte)GradientTileMode.Decal)
            throw new InvalidDataException($"Invalid GradientTileMode value ({raw}).");
        return (GradientTileMode)raw;
    }

    private static GradientStop[] ReadGradientStops(ReadOnlySpan<byte> buffer, ref int offset)
    {
        var count = ReadInt32(buffer, ref offset);
        if (count < 2 || count > (buffer.Length - offset) / 8)
            throw new InvalidDataException($"Invalid gradient stop count ({count}).");

        var stops = new GradientStop[count];
        for (var i = 0; i < count; i++)
        {
            var stopOffset = ReadSingle(buffer, ref offset);
            var stopColor = ReadUInt32(buffer, ref offset);
            stops[i] = new GradientStop(stopOffset, stopColor);
        }
        return stops;
    }

    private static ClipOperation ReadClipOp(ReadOnlySpan<byte> buffer, ref int offset)
    {
        var raw = ReadByte(buffer, ref offset);
        if (raw > (byte)ClipOperation.Difference)
            throw new InvalidDataException($"Invalid ClipOperation value ({raw}).");
        return (ClipOperation)raw;
    }

    private static string? ReadNullableUtf8String(ReadOnlySpan<byte> buffer, ref int offset)
    {
        var byteLen = ReadInt32(buffer, ref offset);
        if (byteLen == -1) return null;
        if (byteLen < 0)
            throw new InvalidDataException($"Invalid negative string length ({byteLen}).");
        if (byteLen == 0) return string.Empty;
        RequireBytes(buffer, offset, byteLen);
        var text = Encoding.UTF8.GetString(buffer.Slice(offset, byteLen));
        offset += byteLen;
        return text;
    }

    public GpuCacheStats GetCacheStats() => new(
        BackendName: BackendName,
        CachedDisplayLists: _submittedFrames > 0 ? 1 : 0,
        CachedParagraphs: 0,
        CachedTextures: 0,
        EstimatedGpuMemoryBytes: _encodedLength);

    private void EnsureCapacity(int required)
    {
        if (required <= _commandBuffer.Length) return;
        var next = _commandBuffer.Length * 2;
        while (next < required) next *= 2;
        Array.Resize(ref _commandBuffer, next);
    }

    public void Dispose() { }
}
