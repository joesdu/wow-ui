using System.Buffers;
using System.Numerics;
using System.Runtime.CompilerServices;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Rendering.Abstractions;
using WowUI.Style;

namespace WowUI.Rendering.Gpu;

/// <summary>
/// Compiles platform-agnostic <see cref="DisplayList"/> IR commands into compact 128-byte
/// <see cref="GpuPrimitiveInstance"/> arrays, state-coalesced <see cref="GpuDrawBatch"/> slices,
/// and on-demand <c>1x</c> RGBA8 <see cref="GpuOffscreenLayerPass"/> compositing passes.
/// Zero LINQ and zero closures on frame hot paths.
/// </summary>
internal sealed class GpuBatchCompiler
{
    private const int InitialInstanceCapacity = 256;
    private const int InitialBatchCapacity = 16;
    private const int MaxStackDepth = 32;
    private const int MaxLayerRecursionDepth = 16;
    private const ulong SyntheticVectorTextureTag = 0x8000_0000_0000_0000UL;

    private readonly record struct ClipState(
        Vector4 PrimaryAabbPhys,
        int ClipMode,
        Vector4 SecondaryRectPhys,
        Vector4 SecondaryRadiiPhys,
        Vector4 TertiaryDiffRectPhys);

    private readonly record struct BatchStateKey(
        GpuBatchTextureKind TextureKind,
        ulong TextureHandle,
        int OffscreenLayerIndex,
        bool UseNearestSampling,
        int ClipMode,
        Vector4 SecondaryRectPhys,
        Vector4 SecondaryRadiiPhys,
        Vector4 TertiaryDiffRectPhys);

    private sealed class PassAccumulationBuffer
    {
        public readonly List<GpuDrawBatch> Batches = new(8);
        public int PhysWidth;
        public int PhysHeight;
        public bool HasOpenBatch;
        public BatchStateKey OpenBatchKey;
        public int OpenBatchStart;
        public int OpenBatchCount;

        public void Reset(int physWidth, int physHeight)
        {
            Batches.Clear();
            PhysWidth = physWidth;
            PhysHeight = physHeight;
            HasOpenBatch = false;
            OpenBatchKey = default;
            OpenBatchStart = 0;
            OpenBatchCount = 0;
        }
    }

    private sealed class CachedGpuLayer
    {
        public uint Version;
        public DisplayList FrozenIr { get; } = new();
        public GpuPrimitiveInstance[]? CachedLocalInstances;
        public int CachedInstanceCount;
        public float BuiltScaleX;
        public float BuiltScaleY;
        public int BuiltR8Width;
        public int BuiltR8Height;
        public int BuiltRgbaWidth;
        public int BuiltRgbaHeight;
        public bool CanFastBlitInstances;
    }

    private readonly GpuShelfAtlas _atlas;
    private readonly GpuTextureCache _textureCache;
    private readonly Lock _typographyLock;
    private readonly Dictionary<uint, CachedGpuLayer> _layerCache = new();
    private readonly List<PositionedGlyphQuad> _glyphScratch = new(128);
    private readonly List<PositionedDecorationRect> _decoScratch = new(16);
    private readonly List<ulong> _transientTextures = new(4);
    private readonly Stack<PassAccumulationBuffer> _passPool = new(4);
    private readonly PassAccumulationBuffer _rootPassBuffer = new();
    private readonly List<GpuDrawBatch> _offscreenBatches = new(8);
    private readonly List<GpuOffscreenLayerPass> _offscreenPasses = new(4);

    private GpuPrimitiveInstance[] _rootInstances = new GpuPrimitiveInstance[InitialInstanceCapacity];
    private int _rootInstanceCount;

    private GpuPrimitiveInstance[] _offscreenInstances = [];
    private int _offscreenInstanceCount;

    private GpuDrawBatch[] _allBatches = new GpuDrawBatch[InitialBatchCapacity];
    private int _allBatchCount;
    private int _rootBatchStart;
    private int _rootBatchCount;

    private GpuOffscreenLayerPass[] _offscreenPassArray = [];
    private int _offscreenPassCount;

    private uint _clearColorRgba;
    private int _viewportPhysicalWidth;
    private int _viewportPhysicalHeight;
    private bool _hasCompiledFrame;

    private long _displayListCacheHits;
    private long _displayListCacheMisses;

    public GpuBatchCompiler(GpuShelfAtlas atlas, GpuTextureCache textureCache, Lock typographyLock)
    {
        _atlas = atlas;
        _textureCache = textureCache;
        _typographyLock = typographyLock;
    }

    public ReadOnlySpan<GpuPrimitiveInstance> RootInstances => _rootInstances.AsSpan(0, _rootInstanceCount);
    public ReadOnlySpan<GpuPrimitiveInstance> OffscreenInstances => _offscreenInstances.AsSpan(0, _offscreenInstanceCount);
    public ReadOnlySpan<GpuDrawBatch> AllBatches => _allBatches.AsSpan(0, _allBatchCount);
    public ReadOnlySpan<GpuOffscreenLayerPass> OffscreenPasses => _offscreenPassArray.AsSpan(0, _offscreenPassCount);
    public int RootBatchStart => _rootBatchStart;
    public int RootBatchCount => _rootBatchCount;
    public uint ClearColorRgba => _clearColorRgba;
    public int ViewportPhysicalWidth => _viewportPhysicalWidth;
    public int ViewportPhysicalHeight => _viewportPhysicalHeight;
    public bool HasCompiledFrame => _hasCompiledFrame;
    public bool HasTransientTextures => _transientTextures.Count > 0;
    public int CachedLayerCount => _layerCache.Count;
    public long DisplayListCacheHits => Volatile.Read(ref _displayListCacheHits);
    public long DisplayListCacheMisses => Volatile.Read(ref _displayListCacheMisses);

    /// <summary>Releases any transient oversized textures uploaded during the frame after GPU presentation finishes.</summary>
    public void ReleaseTransientTextures(IGpuDeviceBackend? device)
    {
        if (_transientTextures.Count == 0) return;
        for (var i = 0; i < _transientTextures.Count; i++)
        {
            var handle = _transientTextures[i];
            if (handle != 0UL)
            {
                device?.ReleaseTexture(handle);
            }
        }
        _transientTextures.Clear();
    }

    /// <summary>Invalidates fast-blit instance caches on cached layers while keeping frozen DisplayList IR snapshots intact.</summary>
    public void InvalidateLayerInstanceSnapshots()
    {
        foreach (var layer in _layerCache.Values)
        {
            layer.CanFastBlitInstances = false;
            layer.CachedInstanceCount = 0;
        }
    }

    /// <summary>Clears cached RepaintBoundary layers and shrinks oversized frame buffers on memory trim.</summary>
    public void ClearCaches(bool trimScratchArrays)
    {
        foreach (var layer in _layerCache.Values)
        {
            layer.FrozenIr.Clear();
            layer.FrozenIr.TrimExcess();
            layer.CachedLocalInstances = null;
        }
        _layerCache.Clear();
        _hasCompiledFrame = false;

        _rootInstanceCount = 0;
        _offscreenInstanceCount = 0;
        _allBatchCount = 0;
        _rootBatchStart = 0;
        _rootBatchCount = 0;
        _offscreenPassCount = 0;

        if (trimScratchArrays)
        {
            if (_rootInstances.Length > 1024)
            {
                _rootInstances = new GpuPrimitiveInstance[InitialInstanceCapacity];
            }
            if (_offscreenInstances.Length > 256)
            {
                _offscreenInstances = [];
            }
            if (_allBatches.Length > 64)
            {
                _allBatches = new GpuDrawBatch[InitialBatchCapacity];
            }
            _glyphScratch.Clear();
            _glyphScratch.TrimExcess();
            _decoScratch.Clear();
            _decoScratch.TrimExcess();
        }
    }

    /// <summary>Compiles <paramref name="frameDisplayList"/> into GPU instances, draw batches, and offscreen passes.</summary>
    public void Compile(
        DisplayList frameDisplayList,
        IGpuDeviceBackend? device,
        IGpuTextEngine textEngine,
        int viewportPhysicalWidth,
        int viewportPhysicalHeight,
        float scaleX,
        float scaleY,
        bool isOnRasterThread)
    {
        _atlas.BeginFrame();

        // If atlas dimensions grew or reset at BeginFrame, invalidate pre-baked UV instance slices on cached layers.
        CheckLayerAtlasCompatibility();

        RetireLayers(frameDisplayList.RetiredLayerIds);

        _rootInstanceCount = 0;
        _offscreenInstanceCount = 0;
        _allBatchCount = 0;
        _rootBatchStart = 0;
        _rootBatchCount = 0;
        _offscreenPassCount = 0;
        _offscreenBatches.Clear();
        _offscreenPasses.Clear();
        _transientTextures.Clear();

        _clearColorRgba = frameDisplayList.ClearColorRgba;
        _viewportPhysicalWidth = Math.Max(1, viewportPhysicalWidth);
        _viewportPhysicalHeight = Math.Max(1, viewportPhysicalHeight);

        _rootPassBuffer.Reset(
            physWidth: _viewportPhysicalWidth,
            physHeight: _viewportPhysicalHeight);

        var rootTransform = Matrix3x2.CreateScale(scaleX, scaleY);
        var rootClip = new ClipState(
            PrimaryAabbPhys: new Vector4(0f, 0f, _viewportPhysicalWidth, _viewportPhysicalHeight),
            ClipMode: 0,
            SecondaryRectPhys: Vector4.Zero,
            SecondaryRadiiPhys: Vector4.Zero,
            TertiaryDiffRectPhys: Vector4.Zero);

        var nextOffscreenLayerIndex = 0;
        CompileCommandList(
            rootFrameList: frameDisplayList,
            currentList: frameDisplayList,
            device: device,
            textEngine: textEngine,
            targetPass: _rootPassBuffer,
            isOffscreenTarget: false,
            baseTransform: rootTransform,
            baseClip: rootClip,
            inheritedGroupOpacity: 1f,
            scaleX: scaleX,
            scaleY: scaleY,
            isOnRasterThread: isOnRasterThread,
            layerRecursionDepth: 0,
            ref nextOffscreenLayerIndex);

        FlushOpenBatch(_rootPassBuffer);

        var offBatchCount = _offscreenBatches.Count;
        var rootBatchCount = _rootPassBuffer.Batches.Count;
        var totalBatches = offBatchCount + rootBatchCount;
        if (_allBatches.Length < totalBatches)
        {
            _allBatches = new GpuDrawBatch[Math.Max(totalBatches, _allBatches.Length * 2)];
        }

        for (var i = 0; i < offBatchCount; i++)
        {
            _allBatches[i] = _offscreenBatches[i];
        }
        for (var i = 0; i < rootBatchCount; i++)
        {
            _allBatches[offBatchCount + i] = _rootPassBuffer.Batches[i];
        }

        _allBatchCount = totalBatches;
        _rootBatchStart = offBatchCount;
        _rootBatchCount = rootBatchCount;

        var passCount = _offscreenPasses.Count;
        if (passCount > 0)
        {
            if (_offscreenPassArray.Length < passCount)
            {
                _offscreenPassArray = new GpuOffscreenLayerPass[Math.Max(passCount, 4)];
            }
            for (var i = 0; i < passCount; i++)
            {
                _offscreenPassArray[i] = _offscreenPasses[i];
            }
        }
        _offscreenPassCount = passCount;
        _hasCompiledFrame = true;
    }

    private void CompileCommandList(
        DisplayList rootFrameList,
        DisplayList currentList,
        IGpuDeviceBackend? device,
        IGpuTextEngine textEngine,
        PassAccumulationBuffer targetPass,
        bool isOffscreenTarget,
        Matrix3x2 baseTransform,
        in ClipState baseClip,
        float inheritedGroupOpacity,
        float scaleX,
        float scaleY,
        bool isOnRasterThread,
        int layerRecursionDepth,
        ref int nextOffscreenLayerIndex)
    {
        Span<Matrix3x2> transformStack = stackalloc Matrix3x2[MaxStackDepth];
        var transformDepth = 0;
        var curTransform = baseTransform;

        var clipStack = ArrayPool<ClipState>.Shared.Rent(MaxStackDepth);
        var clipDepth = 0;
        var curClip = baseClip;

        Span<float> inlineOpacityStack = stackalloc float[MaxStackDepth];
        var inlineOpacityDepth = 0;
        var curOpacity = inheritedGroupOpacity;

        try
        {
            var commands = currentList.Commands;
            var cmdCount = commands.Count;
            for (var i = 0; i < cmdCount; i++)
            {
                var cmd = commands[i];
                switch (cmd.Kind)
                {
                    case DisplayListCommandKind.PushTransform:
                    {
                        if (transformDepth < MaxStackDepth)
                        {
                            transformStack[transformDepth] = curTransform;
                        }
                        transformDepth++;
                        curTransform = Matrix3x2.CreateTranslation(cmd.Rect.X, cmd.Rect.Y) * curTransform;
                        break;
                    }

                    case DisplayListCommandKind.PushTransformMatrix:
                    {
                        if (transformDepth < MaxStackDepth)
                        {
                            transformStack[transformDepth] = curTransform;
                        }
                        transformDepth++;
                        curTransform = cmd.Transform * curTransform;
                        break;
                    }

                    case DisplayListCommandKind.PopTransform:
                    {
                        if (transformDepth > 0)
                        {
                            transformDepth--;
                            if (transformDepth < MaxStackDepth)
                            {
                                curTransform = transformStack[transformDepth];
                            }
                        }
                        break;
                    }

                    case DisplayListCommandKind.PushClipRect:
                    {
                        if (clipDepth < clipStack.Length)
                        {
                            clipStack[clipDepth] = curClip;
                        }
                        clipDepth++;
                        curClip = ApplyClip(in curClip, cmd.Rect, 0f, cmd.ClipOp, in curTransform);
                        break;
                    }

                    case DisplayListCommandKind.PushClipRRect:
                    {
                        if (clipDepth < clipStack.Length)
                        {
                            clipStack[clipDepth] = curClip;
                        }
                        clipDepth++;
                        curClip = ApplyClip(in curClip, cmd.Rect, MathF.Max(0f, cmd.Radius), cmd.ClipOp, in curTransform);
                        break;
                    }

                    case DisplayListCommandKind.PopClip:
                    {
                        if (clipDepth > 0)
                        {
                            clipDepth--;
                            if (clipDepth < clipStack.Length)
                            {
                                curClip = clipStack[clipDepth];
                            }
                        }
                        break;
                    }

                    case DisplayListCommandKind.PushSaveLayer:
                    {
                        var layerAlpha = Math.Clamp(cmd.Opacity, 0f, 1f);
                        var matchingPopIdx = FindMatchingPopSaveLayer(commands, i);

                        if (layerAlpha <= 0.001f)
                        {
                            // Completely transparent group: skip straight to matching PopSaveLayer!
                            i = matchingPopIdx;
                            break;
                        }

                        var visibleDrawsInGroup = CountVisibleDrawsInRange(rootFrameList, commands, i + 1, matchingPopIdx);
                        if (layerAlpha >= 0.999f || visibleDrawsInGroup <= 1)
                        {
                            // Zero-offscreen exact fast path: 0 or 1 draw call inside group cannot self-overlap!
                            if (inlineOpacityDepth < MaxStackDepth)
                            {
                                inlineOpacityStack[inlineOpacityDepth] = curOpacity;
                            }
                            inlineOpacityDepth++;
                            curOpacity *= layerAlpha;
                            break;
                        }

                        // True W3C group opacity across 2+ draws: render [i+1 .. matchingPopIdx-1] into a tight 1x offscreen pass.
                        CompileOffscreenSaveLayerRange(
                            rootFrameList,
                            commands,
                            startIndex: i + 1,
                            endIndexExclusive: matchingPopIdx,
                            saveBoundsLogical: cmd.Rect,
                            layerOpacity: layerAlpha * curOpacity,
                            device: device,
                            textEngine: textEngine,
                            parentPass: targetPass,
                            parentIsOffscreen: isOffscreenTarget,
                            curTransform: in curTransform,
                            curClip: in curClip,
                            scaleX: scaleX,
                            scaleY: scaleY,
                            isOnRasterThread: isOnRasterThread,
                            layerRecursionDepth: layerRecursionDepth,
                            ref nextOffscreenLayerIndex);

                        i = matchingPopIdx;
                        break;
                    }

                    case DisplayListCommandKind.PopSaveLayer:
                    {
                        if (inlineOpacityDepth > 0)
                        {
                            inlineOpacityDepth--;
                            if (inlineOpacityDepth < MaxStackDepth)
                            {
                                curOpacity = inlineOpacityStack[inlineOpacityDepth];
                            }
                        }
                        break;
                    }

                    case DisplayListCommandKind.DrawRect:
                        EmitSolidRRect(targetPass, isOffscreenTarget, cmd.Rect, radius: 0f, default, cmd.ColorRgba, curOpacity, in curTransform, in curClip);
                        break;

                    case DisplayListCommandKind.DrawRRect:
                        EmitSolidRRect(targetPass, isOffscreenTarget, cmd.Rect, cmd.Radius, cmd.CornerRadii, cmd.ColorRgba, curOpacity, in curTransform, in curClip);
                        break;

                    case DisplayListCommandKind.DrawBorderRRect:
                        EmitBorderRRect(targetPass, isOffscreenTarget, in cmd, curOpacity, in curTransform, in curClip);
                        break;

                    case DisplayListCommandKind.DrawLine:
                        EmitLineSegment(targetPass, isOffscreenTarget, in cmd, curOpacity, in curTransform, in curClip);
                        break;

                    case DisplayListCommandKind.DrawBoxShadow:
                        EmitBoxShadow(targetPass, isOffscreenTarget, in cmd, curOpacity, in curTransform, in curClip);
                        break;

                    case DisplayListCommandKind.DrawLinearGradientRRect:
                        if (cmd.Gradient is LinearGradientBrush lg)
                        {
                            EmitLinearGradient(targetPass, isOffscreenTarget, cmd.Rect, cmd.Radius, cmd.CornerRadii, lg, curOpacity, in curTransform, in curClip);
                        }
                        break;

                    case DisplayListCommandKind.DrawRadialGradientRRect:
                        if (cmd.Gradient is RadialGradientBrush rg)
                        {
                            EmitRadialGradient(targetPass, isOffscreenTarget, cmd.Rect, cmd.Radius, cmd.CornerRadii, rg, curOpacity, in curTransform, in curClip);
                        }
                        break;

                    case DisplayListCommandKind.DrawImage:
                        EmitImage(rootFrameList, targetPass, isOffscreenTarget, device, in cmd, curOpacity, in curTransform, in curClip, isOnRasterThread);
                        break;

                    case DisplayListCommandKind.DrawPath:
                        EmitVectorPath(targetPass, isOffscreenTarget, device, in cmd, curOpacity, in curTransform, in curClip);
                        break;

                    case DisplayListCommandKind.DrawText:
                        EmitText(targetPass, isOffscreenTarget, textEngine, in cmd, curOpacity, in curTransform, in curClip);
                        break;

                    case DisplayListCommandKind.DrawLayer:
                        if (layerRecursionDepth < MaxLayerRecursionDepth)
                        {
                            EmitRepaintBoundaryLayer(
                                rootFrameList,
                                targetPass,
                                isOffscreenTarget,
                                device,
                                textEngine,
                                in cmd,
                                curOpacity,
                                in curTransform,
                                in curClip,
                                scaleX,
                                scaleY,
                                isOnRasterThread,
                                layerRecursionDepth,
                                ref nextOffscreenLayerIndex);
                        }
                        break;
                }
            }
        }
        finally
        {
            ArrayPool<ClipState>.Shared.Return(clipStack);
        }
    }

    private void CompileOffscreenSaveLayerRange(
        DisplayList rootFrameList,
        IReadOnlyList<DisplayListCommand> commands,
        int startIndex,
        int endIndexExclusive,
        LayoutRect saveBoundsLogical,
        float layerOpacity,
        IGpuDeviceBackend? device,
        IGpuTextEngine textEngine,
        PassAccumulationBuffer parentPass,
        bool parentIsOffscreen,
        in Matrix3x2 curTransform,
        in ClipState curClip,
        float scaleX,
        float scaleY,
        bool isOnRasterThread,
        int layerRecursionDepth,
        ref int nextOffscreenLayerIndex)
    {
        if (startIndex >= endIndexExclusive || IsClipEmpty(in curClip))
        {
            return;
        }

        // Compute tight physical bounds intersected with active parent clip.
        float minX, minY, maxX, maxY;
        if (saveBoundsLogical.Width > 0f && saveBoundsLogical.Height > 0f)
        {
            TransformRectToPhysAabb(saveBoundsLogical, in curTransform, out minX, out minY, out maxX, out maxY);
            // Allow modest shadow bleed margin around explicit SaveLayer bounds while staying clipped to parent clip.
            var margin = 4f * MathF.Max(scaleX, scaleY);
            minX -= margin;
            minY -= margin;
            maxX += margin;
            maxY += margin;
        }
        else
        {
            minX = curClip.PrimaryAabbPhys.X;
            minY = curClip.PrimaryAabbPhys.Y;
            maxX = curClip.PrimaryAabbPhys.Z;
            maxY = curClip.PrimaryAabbPhys.W;
        }

        var leftPx = (int)MathF.Floor(MathF.Max(minX, curClip.PrimaryAabbPhys.X));
        var topPx = (int)MathF.Floor(MathF.Max(minY, curClip.PrimaryAabbPhys.Y));
        var rightPx = (int)MathF.Ceiling(MathF.Min(maxX, curClip.PrimaryAabbPhys.Z));
        var bottomPx = (int)MathF.Ceiling(MathF.Min(maxY, curClip.PrimaryAabbPhys.W));
        var passW = rightPx - leftPx;
        var passH = bottomPx - topPx;
        if (passW <= 0 || passH <= 0)
        {
            return;
        }

        var layerIndex = nextOffscreenLayerIndex++;
        var offPassBuf = _passPool.Count > 0 ? _passPool.Pop() : new PassAccumulationBuffer();
        offPassBuf.Reset(passW, passH);

        // Build a sub-DisplayList slice for [startIndex .. endIndexExclusive)
        var sliceList = new DisplayList();
        for (var k = startIndex; k < endIndexExclusive; k++)
        {
            CopySingleCommandTo(sliceList, commands[k]);
        }

        var offTransform = curTransform * Matrix3x2.CreateTranslation(-leftPx, -topPx);
        var offClip = new ClipState(
            PrimaryAabbPhys: new Vector4(0f, 0f, passW, passH),
            ClipMode: 0,
            SecondaryRectPhys: Vector4.Zero,
            SecondaryRadiiPhys: Vector4.Zero,
            TertiaryDiffRectPhys: Vector4.Zero);

        CompileCommandList(
            rootFrameList: rootFrameList,
            currentList: sliceList,
            device: device,
            textEngine: textEngine,
            targetPass: offPassBuf,
            isOffscreenTarget: true,
            baseTransform: offTransform,
            baseClip: in offClip,
            inheritedGroupOpacity: 1f,
            scaleX: scaleX,
            scaleY: scaleY,
            isOnRasterThread: isOnRasterThread,
            layerRecursionDepth: layerRecursionDepth,
            ref nextOffscreenLayerIndex);

        FlushOpenBatch(offPassBuf);
        var childBatchCount = offPassBuf.Batches.Count;
        if (childBatchCount > 0)
        {
            var batchStart = _offscreenBatches.Count;
            for (var b = 0; b < childBatchCount; b++)
            {
                _offscreenBatches.Add(offPassBuf.Batches[b]);
            }
            _offscreenPasses.Add(new GpuOffscreenLayerPass(layerIndex, passW, passH, batchStart, childBatchCount));

            // Composite the completed 1x offscreen layer into parentPass at physical coordinates (leftPx, topPx, passW, passH).
            var alpha = Math.Clamp(layerOpacity, 0f, 1f);
            var inst = new GpuPrimitiveInstance
            {
                V0 = new Vector4(leftPx, topPx, passW, passH),
                V1 = Vector4.Zero,
                V2 = new Vector4(alpha, alpha, alpha, alpha),
                V3 = Vector4.Zero,
                V4 = new Vector4(0f, 0f, 1f, 1f),
                V5 = new Vector4(1f, 0f, 0f, 1f),
                V6 = new Vector4(0f, 0f, (float)GpuPrimitiveKind.RgbaTextureQuad, 0f),
                V7 = curClip.PrimaryAabbPhys
            };

            var batchKey = CreateBatchKey(
                GpuBatchTextureKind.OffscreenLayer,
                textureHandle: 0UL,
                offscreenLayerIndex: layerIndex,
                useNearestSampling: false,
                in curClip);
            AppendInstance(parentPass, parentIsOffscreen, in batchKey, in inst);
        }

        offPassBuf.Batches.Clear();
        _passPool.Push(offPassBuf);
    }

    private void EmitRepaintBoundaryLayer(
        DisplayList rootFrameList,
        PassAccumulationBuffer targetPass,
        bool isOffscreenTarget,
        IGpuDeviceBackend? device,
        IGpuTextEngine textEngine,
        in DisplayListCommand cmd,
        float inheritedOpacity,
        in Matrix3x2 curTransform,
        in ClipState curClip,
        float scaleX,
        float scaleY,
        bool isOnRasterThread,
        int layerRecursionDepth,
        ref int nextOffscreenLayerIndex)
    {
        if (IsClipEmpty(in curClip)) return;

        var layerOpacity = Math.Clamp(cmd.Opacity * inheritedOpacity, 0f, 1f);
        if (layerOpacity <= 0.001f) return;

        var hasCached = _layerCache.TryGetValue(cmd.LayerId, out var cached);
        if (hasCached && cached is not null && cached.Version == cmd.LayerVersion)
        {
            _displayListCacheHits++;
        }
        else if (rootFrameList.TryGetLayer(cmd.LayerId, out var liveIr) && liveIr is not null)
        {
            _displayListCacheMisses++;
            if (cached is null)
            {
                cached = new CachedGpuLayer();
                _layerCache[cmd.LayerId] = cached;
            }
            cached.Version = cmd.LayerVersion;
            cached.FrozenIr.CopyFrom(liveIr);
            cached.CanFastBlitInstances = false;
            cached.CachedInstanceCount = 0;
        }
        else if (!hasCached || cached is null)
        {
            return;
        }

        var isPureScaleTranslate = curTransform.M12 == 0f
            && curTransform.M21 == 0f
            && MathF.Abs(curTransform.M11 - scaleX) <= 1e-4f
            && MathF.Abs(curTransform.M22 - scaleY) <= 1e-4f;

        float layerTxPhys;
        float layerTyPhys;
        Matrix3x2 childTransform;
        if (isPureScaleTranslate)
        {
            layerTxPhys = MathF.Round(cmd.Rect.X * curTransform.M11 + curTransform.M31);
            layerTyPhys = MathF.Round(cmd.Rect.Y * curTransform.M22 + curTransform.M32);
            childTransform = new Matrix3x2(scaleX, 0f, 0f, scaleY, layerTxPhys, layerTyPhys);
        }
        else
        {
            layerTxPhys = 0f;
            layerTyPhys = 0f;
            childTransform = Matrix3x2.CreateTranslation(cmd.Rect.X, cmd.Rect.Y) * curTransform;
        }

        // Fast-blit cached local instances when the RepaintBoundary is axis-aligned, opaque, and pure AtlasOnly!
        if (isPureScaleTranslate
            && layerOpacity >= 0.999f
            && cached.CanFastBlitInstances
            && cached.CachedLocalInstances is not null
            && MathF.Abs(cached.BuiltScaleX - scaleX) <= 1e-4f
            && MathF.Abs(cached.BuiltScaleY - scaleY) <= 1e-4f)
        {
            var batchKey = CreateBatchKey(GpuBatchTextureKind.AtlasOnly, 0UL, -1, useNearestSampling: false, in curClip);
            var src = cached.CachedLocalInstances.AsSpan(0, cached.CachedInstanceCount);
            var parentClip = curClip.PrimaryAabbPhys;
            for (var k = 0; k < src.Length; k++)
            {
                var inst = src[k];
                inst.V6.X += layerTxPhys;
                inst.V6.Y += layerTyPhys;

                var cL = MathF.Max(parentClip.X, inst.V7.X + layerTxPhys);
                var cT = MathF.Max(parentClip.Y, inst.V7.Y + layerTyPhys);
                var cR = MathF.Min(parentClip.Z, inst.V7.Z + layerTxPhys);
                var cB = MathF.Min(parentClip.W, inst.V7.W + layerTyPhys);
                if (cR <= cL || cB <= cT) continue;

                inst.V7 = new Vector4(cL, cT, cR, cB);
                AppendInstance(targetPass, isOffscreenTarget, in batchKey, in inst);
            }
            return;
        }

        // Record layer commands; if eligible (pure AtlasOnly at opacity=1, no secondary clip changes inside layer),
        // capture the emitted local instances so subsequent scroll/drag frames fast-blit in O(N) struct copies!
        var canRecordFastSnapshot = !isOffscreenTarget
            && isPureScaleTranslate
            && layerOpacity >= 0.999f
            && !cached.CanFastBlitInstances
            && LayerIsEligibleForFastBlit(cached.FrozenIr);

        if (canRecordFastSnapshot)
        {
            var startRootIdx = _rootInstanceCount;
            var startOffCount = _offscreenPasses.Count;
            var originTransform = Matrix3x2.CreateScale(scaleX, scaleY);
            var unboundedLocalClip = new ClipState(
                PrimaryAabbPhys: new Vector4(-1_000_000f, -1_000_000f, 1_000_000f, 1_000_000f),
                ClipMode: curClip.ClipMode,
                SecondaryRectPhys: curClip.SecondaryRectPhys,
                SecondaryRadiiPhys: curClip.SecondaryRadiiPhys,
                TertiaryDiffRectPhys: curClip.TertiaryDiffRectPhys);

            CompileCommandList(
                rootFrameList: rootFrameList,
                currentList: cached.FrozenIr,
                device: device,
                textEngine: textEngine,
                targetPass: targetPass,
                isOffscreenTarget: false,
                baseTransform: originTransform,
                baseClip: in unboundedLocalClip,
                inheritedGroupOpacity: 1f,
                scaleX: scaleX,
                scaleY: scaleY,
                isOnRasterThread: isOnRasterThread,
                layerRecursionDepth: layerRecursionDepth + 1,
                ref nextOffscreenLayerIndex);

            var emitted = _rootInstanceCount - startRootIdx;
            if (_offscreenPasses.Count == startOffCount && emitted >= 0)
            {
                if (emitted > 0)
                {
                    if (cached.CachedLocalInstances is null || cached.CachedLocalInstances.Length < emitted)
                    {
                        cached.CachedLocalInstances = new GpuPrimitiveInstance[emitted];
                    }
                    _rootInstances.AsSpan(startRootIdx, emitted).CopyTo(cached.CachedLocalInstances);

                    // Fix up the in-place instances just emitted into _rootInstances by adding (layerTxPhys, layerTyPhys) and parent clip!
                    var parentClip = curClip.PrimaryAabbPhys;
                    for (var k = startRootIdx; k < _rootInstanceCount; k++)
                    {
                        ref var inst = ref _rootInstances[k];
                        inst.V6.X += layerTxPhys;
                        inst.V6.Y += layerTyPhys;
                        inst.V7 = new Vector4(
                            MathF.Max(parentClip.X, inst.V7.X + layerTxPhys),
                            MathF.Max(parentClip.Y, inst.V7.Y + layerTyPhys),
                            MathF.Min(parentClip.Z, inst.V7.Z + layerTxPhys),
                            MathF.Min(parentClip.W, inst.V7.W + layerTyPhys));
                    }
                }
                cached.CachedInstanceCount = emitted;
                cached.BuiltScaleX = scaleX;
                cached.BuiltScaleY = scaleY;
                cached.BuiltR8Width = _atlas.R8Width;
                cached.BuiltR8Height = _atlas.R8Height;
                cached.BuiltRgbaWidth = _atlas.RgbaWidth;
                cached.BuiltRgbaHeight = _atlas.RgbaHeight;
                cached.CanFastBlitInstances = true;
            }
            return;
        }

        // General replay path (handles group opacity < 1 via SaveLayer if multi-draw, rotation, images, nested rounded clips).
        var subCommands = cached.FrozenIr.Commands;
        if (layerOpacity < 0.999f && CountVisibleDrawsInRange(rootFrameList, subCommands, 0, subCommands.Count) > 1)
        {
            var layerLogicalRect = new LayoutRect(0f, 0f, cmd.Rect.Width, cmd.Rect.Height);
            CompileOffscreenSaveLayerRange(
                rootFrameList,
                subCommands,
                startIndex: 0,
                endIndexExclusive: subCommands.Count,
                saveBoundsLogical: layerLogicalRect,
                layerOpacity: layerOpacity,
                device: device,
                textEngine: textEngine,
                parentPass: targetPass,
                parentIsOffscreen: isOffscreenTarget,
                curTransform: in childTransform,
                curClip: in curClip,
                scaleX: scaleX,
                scaleY: scaleY,
                isOnRasterThread: isOnRasterThread,
                layerRecursionDepth: layerRecursionDepth + 1,
                ref nextOffscreenLayerIndex);
            return;
        }

        CompileCommandList(
            rootFrameList: rootFrameList,
            currentList: cached.FrozenIr,
            device: device,
            textEngine: textEngine,
            targetPass: targetPass,
            isOffscreenTarget: isOffscreenTarget,
            baseTransform: childTransform,
            baseClip: in curClip,
            inheritedGroupOpacity: layerOpacity,
            scaleX: scaleX,
            scaleY: scaleY,
            isOnRasterThread: isOnRasterThread,
            layerRecursionDepth: layerRecursionDepth + 1,
            ref nextOffscreenLayerIndex);
    }

    private static bool LayerIsEligibleForFastBlit(DisplayList layerIr)
    {
        var cmds = layerIr.Commands;
        for (var i = 0; i < cmds.Count; i++)
        {
            var c = cmds[i];
            switch (c.Kind)
            {
                case DisplayListCommandKind.DrawImage:
                case DisplayListCommandKind.DrawLayer:
                case DisplayListCommandKind.PushSaveLayer:
                case DisplayListCommandKind.PushClipRRect:
                    return false;
                case DisplayListCommandKind.PushClipRect:
                    if (c.ClipOp == ClipOperation.Difference) return false;
                    break;
                case DisplayListCommandKind.DrawPath:
                    if (c.Rect.Width > 128f || c.Rect.Height > 128f) return false;
                    break;
            }
        }
        return true;
    }

    private void CheckLayerAtlasCompatibility()
    {
        if (_layerCache.Count == 0) return;
        var r8W = _atlas.R8Width;
        var r8H = _atlas.R8Height;
        var rgbaW = _atlas.RgbaWidth;
        var rgbaH = _atlas.RgbaHeight;
        foreach (var layer in _layerCache.Values)
        {
            if (layer.CanFastBlitInstances
                && ((layer.BuiltR8Width != 0 && (layer.BuiltR8Width != r8W || layer.BuiltR8Height != r8H))
                    || (layer.BuiltRgbaWidth != 0 && (layer.BuiltRgbaWidth != rgbaW || layer.BuiltRgbaHeight != rgbaH))))
            {
                layer.CanFastBlitInstances = false;
                layer.CachedInstanceCount = 0;
            }
        }
    }

    private void RetireLayers(IReadOnlyList<uint> retiredIds)
    {
        for (var i = 0; i < retiredIds.Count; i++)
        {
            if (_layerCache.Remove(retiredIds[i], out var removed))
            {
                removed.FrozenIr.Clear();
                removed.CachedLocalInstances = null;
            }
        }
    }

    private void EmitSolidRRect(
        PassAccumulationBuffer targetPass,
        bool isOffscreenTarget,
        LayoutRect rect,
        float radius,
        CornerRadii cornerRadii,
        uint colorRgba,
        float opacity,
        in Matrix3x2 transform,
        in ClipState clip)
    {
        if (rect.Width <= 0f || rect.Height <= 0f || IsClipEmpty(in clip)) return;
        var premul = ToPremulVector4(colorRgba, opacity);
        if (premul.W <= 0.0005f) return;
        if (!IntersectsPrimaryClip(rect, padLocal: 2f, in transform, in clip)) return;

        var inst = new GpuPrimitiveInstance
        {
            V0 = new Vector4(rect.X, rect.Y, rect.Width, rect.Height),
            V1 = ResolveCornerRadii(radius, cornerRadii, rect.Width, rect.Height),
            V2 = premul,
            V3 = Vector4.Zero,
            V4 = Vector4.Zero,
            V5 = new Vector4(transform.M11, transform.M12, transform.M21, transform.M22),
            V6 = new Vector4(transform.M31, transform.M32, (float)GpuPrimitiveKind.SolidRRect, 0f),
            V7 = clip.PrimaryAabbPhys
        };

        var batchKey = CreateBatchKey(GpuBatchTextureKind.AtlasOnly, 0UL, -1, useNearestSampling: false, in clip);
        AppendInstance(targetPass, isOffscreenTarget, in batchKey, in inst);
    }

    private void EmitBorderRRect(
        PassAccumulationBuffer targetPass,
        bool isOffscreenTarget,
        in DisplayListCommand cmd,
        float opacity,
        in Matrix3x2 transform,
        in ClipState clip)
    {
        if (cmd.BorderStyle == CssBorderStyle.None
            || cmd.Rect.Width <= 0f
            || cmd.Rect.Height <= 0f
            || IsClipEmpty(in clip))
        {
            return;
        }

        var premul = ToPremulVector4(cmd.ColorRgba, opacity);
        if (premul.W <= 0.0005f) return;

        var strokeW = MathF.Max(1f, cmd.StrokeWidth);
        if (!IntersectsPrimaryClip(cmd.Rect, padLocal: strokeW + 2f, in transform, in clip)) return;

        var dashPeriod = cmd.BorderStyle == CssBorderStyle.Dotted
            ? MathF.Max(2.2f, strokeW * 2.2f)
            : MathF.Max(5f, strokeW * 5f);

        var inst = new GpuPrimitiveInstance
        {
            V0 = new Vector4(cmd.Rect.X, cmd.Rect.Y, cmd.Rect.Width, cmd.Rect.Height),
            V1 = ResolveCornerRadii(cmd.Radius, cmd.CornerRadii, cmd.Rect.Width, cmd.Rect.Height),
            V2 = premul,
            V3 = Vector4.Zero,
            V4 = new Vector4(strokeW, (float)cmd.BorderStyle, dashPeriod, 0f),
            V5 = new Vector4(transform.M11, transform.M12, transform.M21, transform.M22),
            V6 = new Vector4(transform.M31, transform.M32, (float)GpuPrimitiveKind.BorderRRect, 0f),
            V7 = clip.PrimaryAabbPhys
        };

        var batchKey = CreateBatchKey(GpuBatchTextureKind.AtlasOnly, 0UL, -1, useNearestSampling: false, in clip);
        AppendInstance(targetPass, isOffscreenTarget, in batchKey, in inst);
    }

    private void EmitLineSegment(
        PassAccumulationBuffer targetPass,
        bool isOffscreenTarget,
        in DisplayListCommand cmd,
        float opacity,
        in Matrix3x2 transform,
        in ClipState clip)
    {
        if (cmd.BorderStyle == CssBorderStyle.None || IsClipEmpty(in clip)) return;

        var premul = ToPremulVector4(cmd.ColorRgba, opacity);
        if (premul.W <= 0.0005f) return;

        var x1 = cmd.Rect.X;
        var y1 = cmd.Rect.Y;
        var x2 = x1 + cmd.Rect.Width;
        var y2 = y1 + cmd.Rect.Height;

        float xA, yA, xB, yB;
        if (x1 <= x2)
        {
            xA = x1; yA = y1;
            xB = x2; yB = y2;
        }
        else
        {
            xA = x2; yA = y2;
            xB = x1; yB = y1;
        }

        var bbox = new LayoutRect(xA, MathF.Min(yA, yB), xB - xA, MathF.Abs(yB - yA));
        var strokeW = MathF.Max(1f, cmd.StrokeWidth);
        if (!IntersectsPrimaryClip(bbox, padLocal: strokeW + 2f, in transform, in clip)) return;

        var dashPeriod = cmd.BorderStyle == CssBorderStyle.Dotted
            ? MathF.Max(2.2f, strokeW * 2.2f)
            : MathF.Max(5f, strokeW * 5f);

        var inst = new GpuPrimitiveInstance
        {
            V0 = new Vector4(bbox.X, bbox.Y, bbox.Width, bbox.Height),
            V1 = Vector4.Zero,
            V2 = premul,
            V3 = Vector4.Zero,
            V4 = new Vector4(strokeW, (float)cmd.BorderStyle, dashPeriod, yB - yA),
            V5 = new Vector4(transform.M11, transform.M12, transform.M21, transform.M22),
            V6 = new Vector4(transform.M31, transform.M32, (float)GpuPrimitiveKind.LineSegment, 0f),
            V7 = clip.PrimaryAabbPhys
        };

        var batchKey = CreateBatchKey(GpuBatchTextureKind.AtlasOnly, 0UL, -1, useNearestSampling: false, in clip);
        AppendInstance(targetPass, isOffscreenTarget, in batchKey, in inst);
    }

    private void EmitBoxShadow(
        PassAccumulationBuffer targetPass,
        bool isOffscreenTarget,
        in DisplayListCommand cmd,
        float opacity,
        in Matrix3x2 transform,
        in ClipState clip)
    {
        var shadow = cmd.BoxShadow;
        if (!shadow.IsVisible || cmd.Rect.Width <= 0f || cmd.Rect.Height <= 0f || IsClipEmpty(in clip))
        {
            return;
        }

        if (!shadow.Inset)
        {
            if (cmd.Rect.Width + shadow.SpreadRadius * 2f <= 0f
                || cmd.Rect.Height + shadow.SpreadRadius * 2f <= 0f)
            {
                return;
            }
        }

        var premul = ToPremulVector4(shadow.ColorRgba, opacity);
        if (premul.W <= 0.0005f) return;

        var elemRadius = MathF.Max(0f, cmd.Radius);
        var sigma = MathF.Max(0f, shadow.BlurRadius) * 0.5f;
        var cullPad = shadow.Inset
            ? 2f
            : (sigma * 3.5f + MathF.Max(0f, shadow.SpreadRadius) + MathF.Abs(shadow.OffsetX) + MathF.Abs(shadow.OffsetY) + 4f);
        if (!IntersectsPrimaryClip(cmd.Rect, cullPad, in transform, in clip)) return;

        var adjustedRadius = !shadow.Inset
            ? BoxShadowEffect.ComputeSpreadCornerRadius(elemRadius, shadow.SpreadRadius)
            : (shadow.SpreadRadius >= 0f
                ? (elemRadius > 0f ? MathF.Max(0f, elemRadius - shadow.SpreadRadius) : 0f)
                : BoxShadowEffect.ComputeSpreadCornerRadius(elemRadius, -shadow.SpreadRadius));

        var inst = new GpuPrimitiveInstance
        {
            V0 = new Vector4(cmd.Rect.X, cmd.Rect.Y, cmd.Rect.Width, cmd.Rect.Height),
            V1 = ResolveCornerRadii(cmd.Radius, cmd.CornerRadii, cmd.Rect.Width, cmd.Rect.Height),
            V2 = premul,
            V3 = new Vector4(shadow.OffsetX, shadow.OffsetY, adjustedRadius, 0f),
            V4 = new Vector4(sigma, shadow.SpreadRadius, shadow.Inset ? 1f : 0f, elemRadius),
            V5 = new Vector4(transform.M11, transform.M12, transform.M21, transform.M22),
            V6 = new Vector4(transform.M31, transform.M32, (float)GpuPrimitiveKind.BoxShadowRRect, 0f),
            V7 = clip.PrimaryAabbPhys
        };

        var batchKey = CreateBatchKey(GpuBatchTextureKind.AtlasOnly, 0UL, -1, useNearestSampling: false, in clip);
        AppendInstance(targetPass, isOffscreenTarget, in batchKey, in inst);
    }

    private void EmitLinearGradient(
        PassAccumulationBuffer targetPass,
        bool isOffscreenTarget,
        LayoutRect rect,
        float radius,
        CornerRadii cornerRadii,
        LinearGradientBrush gradient,
        float opacity,
        in Matrix3x2 transform,
        in ClipState clip)
    {
        var stops = gradient.StopsSpan;
        if (stops.Length < 2 || rect.Width <= 0f || rect.Height <= 0f || opacity <= 0.001f || IsClipEmpty(in clip))
        {
            return;
        }
        if (!IntersectsPrimaryClip(rect, padLocal: 2f, in transform, in clip)) return;

        gradient.ResolvePoints(rect, out var sx, out var sy, out var ex, out var ey);
        if (MathF.Abs(ex - sx) < 1e-4f && MathF.Abs(ey - sy) < 1e-4f)
        {
            ey = sy + 0.002f;
        }

        Vector4 v2;
        Vector4 v3;
        float rampParam;
        if (stops.Length == 2
            && stops[0].Offset <= 0.0001f
            && stops[1].Offset >= 0.9999f
            && gradient.TileMode == GradientTileMode.Clamp)
        {
            v2 = ToPremulVector4(stops[0].ColorRgba, opacity);
            v3 = ToPremulVector4(stops[1].ColorRgba, opacity);
            rampParam = -1f;
        }
        else if (_atlas.TryGetOrInsertGradientRamp(gradient, out var ramp))
        {
            var a = Math.Clamp(opacity, 0f, 1f);
            v2 = new Vector4(a, a, a, a);
            v3 = new Vector4(ramp.U0, ramp.U1, (float)gradient.TileMode, 0f);
            rampParam = ramp.V;
        }
        else
        {
            v2 = ToPremulVector4(stops[0].ColorRgba, opacity);
            v3 = ToPremulVector4(stops[^1].ColorRgba, opacity);
            rampParam = -1f;
        }

        var inst = new GpuPrimitiveInstance
        {
            V0 = new Vector4(rect.X, rect.Y, rect.Width, rect.Height),
            V1 = ResolveCornerRadii(radius, cornerRadii, rect.Width, rect.Height),
            V2 = v2,
            V3 = v3,
            V4 = new Vector4(sx, sy, ex, ey),
            V5 = new Vector4(transform.M11, transform.M12, transform.M21, transform.M22),
            V6 = new Vector4(transform.M31, transform.M32, (float)GpuPrimitiveKind.LinearGradientRRect, rampParam),
            V7 = clip.PrimaryAabbPhys
        };

        var batchKey = CreateBatchKey(GpuBatchTextureKind.AtlasOnly, 0UL, -1, useNearestSampling: false, in clip);
        AppendInstance(targetPass, isOffscreenTarget, in batchKey, in inst);
    }

    private void EmitRadialGradient(
        PassAccumulationBuffer targetPass,
        bool isOffscreenTarget,
        LayoutRect rect,
        float radius,
        CornerRadii cornerRadii,
        RadialGradientBrush gradient,
        float opacity,
        in Matrix3x2 transform,
        in ClipState clip)
    {
        var stops = gradient.StopsSpan;
        if (stops.Length < 2 || rect.Width <= 0f || rect.Height <= 0f || opacity <= 0.001f || IsClipEmpty(in clip))
        {
            return;
        }
        if (!IntersectsPrimaryClip(rect, padLocal: 2f, in transform, in clip)) return;

        gradient.ResolveGeometry(rect, out var cx, out var cy, out var gradRadius);

        Vector4 v2;
        Vector4 v3;
        float rampParam;
        if (stops.Length == 2
            && stops[0].Offset <= 0.0001f
            && stops[1].Offset >= 0.9999f
            && gradient.TileMode == GradientTileMode.Clamp)
        {
            v2 = ToPremulVector4(stops[0].ColorRgba, opacity);
            v3 = ToPremulVector4(stops[1].ColorRgba, opacity);
            rampParam = -1f;
        }
        else if (_atlas.TryGetOrInsertGradientRamp(gradient, out var ramp))
        {
            var a = Math.Clamp(opacity, 0f, 1f);
            v2 = new Vector4(a, a, a, a);
            v3 = new Vector4(ramp.U0, ramp.U1, (float)gradient.TileMode, 0f);
            rampParam = ramp.V;
        }
        else
        {
            v2 = ToPremulVector4(stops[0].ColorRgba, opacity);
            v3 = ToPremulVector4(stops[^1].ColorRgba, opacity);
            rampParam = -1f;
        }

        var inst = new GpuPrimitiveInstance
        {
            V0 = new Vector4(rect.X, rect.Y, rect.Width, rect.Height),
            V1 = ResolveCornerRadii(radius, cornerRadii, rect.Width, rect.Height),
            V2 = v2,
            V3 = v3,
            V4 = new Vector4(cx, cy, gradRadius, gradRadius),
            V5 = new Vector4(transform.M11, transform.M12, transform.M21, transform.M22),
            V6 = new Vector4(transform.M31, transform.M32, (float)GpuPrimitiveKind.RadialGradientRRect, rampParam),
            V7 = clip.PrimaryAabbPhys
        };

        var batchKey = CreateBatchKey(GpuBatchTextureKind.AtlasOnly, 0UL, -1, useNearestSampling: false, in clip);
        AppendInstance(targetPass, isOffscreenTarget, in batchKey, in inst);
    }

    private void EmitImage(
        DisplayList rootFrameList,
        PassAccumulationBuffer targetPass,
        bool isOffscreenTarget,
        IGpuDeviceBackend? device,
        in DisplayListCommand cmd,
        float opacity,
        in Matrix3x2 transform,
        in ClipState clip,
        bool isOnRasterThread)
    {
        if (cmd.Rect.Width <= 0f || cmd.Rect.Height <= 0f || IsClipEmpty(in clip)) return;

        var effOpacity = Math.Clamp(cmd.Opacity * opacity, 0f, 1f);
        if (effOpacity <= 0.001f) return;

        var image = ResolveCommandImage(rootFrameList, in cmd, isOnRasterThread, out var version);
        var requiresLiveHandle = device is { IsLiveHardware: true };

        ulong handle;
        int imgW;
        int imgH;

        if (image is not null && image.Width > 0 && image.Height > 0)
        {
            imgW = image.Width;
            imgH = image.Height;
            handle = _textureCache.GetOrUpload(device, cmd.ImageKey, version, image, out var isTransient);
            if (isTransient && handle != 0UL)
            {
                _transientTextures.Add(handle);
            }
        }
        else if (!cmd.ImageKey.IsNone && _textureCache.TryGetResident(cmd.ImageKey, requiresLiveHandle, out handle, out imgW, out imgH))
        {
            // Resident on GPU after CPU ImageSourceRegistry LRU eviction.
        }
        else
        {
            return;
        }

        if ((requiresLiveHandle && handle == 0UL) || imgW <= 0 || imgH <= 0)
        {
            return;
        }

        ImageFitCalculator.ComputeSourceAndDestRects(imgW, imgH, cmd.Rect, cmd.ImageFit, out var srcRect, out var dstRect);
        if (srcRect.Width <= 0f || srcRect.Height <= 0f || dstRect.Width <= 0f || dstRect.Height <= 0f)
        {
            return;
        }
        if (!IntersectsPrimaryClip(dstRect, padLocal: 1f, in transform, in clip))
        {
            return;
        }

        var invW = 1f / imgW;
        var invH = 1f / imgH;
        var u0 = srcRect.X * invW;
        var v0 = srcRect.Y * invH;
        var u1 = (srcRect.X + srcRect.Width) * invW;
        var v1 = (srcRect.Y + srcRect.Height) * invH;

        var radius = MathF.Max(0f, cmd.Radius);
        var effectiveClip = clip;
        var inlineRadius = 0f;
        if (radius > 0f)
        {
            if (MathF.Abs(dstRect.X - cmd.Rect.X) <= 0.01f
                && MathF.Abs(dstRect.Y - cmd.Rect.Y) <= 0.01f
                && MathF.Abs(dstRect.Width - cmd.Rect.Width) <= 0.01f
                && MathF.Abs(dstRect.Height - cmd.Rect.Height) <= 0.01f)
            {
                inlineRadius = radius;
            }
            else
            {
                effectiveClip = ApplyClip(in clip, cmd.Rect, radius, ClipOperation.Intersect, in transform);
            }
        }

        var inst = new GpuPrimitiveInstance
        {
            V0 = new Vector4(dstRect.X, dstRect.Y, dstRect.Width, dstRect.Height),
            V1 = inlineRadius > 0f ? ResolveCornerRadii(inlineRadius, cmd.CornerRadii, dstRect.Width, dstRect.Height) : Vector4.Zero,
            V2 = new Vector4(effOpacity, effOpacity, effOpacity, effOpacity),
            V3 = Vector4.Zero,
            V4 = new Vector4(u0, v0, u1, v1),
            V5 = new Vector4(transform.M11, transform.M12, transform.M21, transform.M22),
            V6 = new Vector4(transform.M31, transform.M32, (float)GpuPrimitiveKind.RgbaTextureQuad, inlineRadius),
            V7 = effectiveClip.PrimaryAabbPhys
        };

        var batchKey = CreateBatchKey(
            GpuBatchTextureKind.ExternalImage,
            textureHandle: handle,
            offscreenLayerIndex: -1,
            useNearestSampling: cmd.ImageSampling == ImageSampling.Nearest,
            in effectiveClip);
        AppendInstance(targetPass, isOffscreenTarget, in batchKey, in inst);
    }

    private void EmitVectorPath(
        PassAccumulationBuffer targetPass,
        bool isOffscreenTarget,
        IGpuDeviceBackend? device,
        in DisplayListCommand cmd,
        float opacity,
        in Matrix3x2 transform,
        in ClipState clip)
    {
        var layer = cmd.VectorPath;
        var path = layer.Path;
        if (path is null || path.VerbCount == 0 || cmd.Rect.Width <= 0f || cmd.Rect.Height <= 0f || IsClipEmpty(in clip))
        {
            return;
        }

        var vw = layer.ViewBoxWidth > 0f ? layer.ViewBoxWidth : cmd.Rect.Width;
        var vh = layer.ViewBoxHeight > 0f ? layer.ViewBoxHeight : cmd.Rect.Height;
        if (vw <= 0f || vh <= 0f) return;

        var effOpacity = Math.Clamp(layer.Opacity * Math.Clamp(cmd.Opacity, 0f, 1f) * opacity, 0f, 1f);
        if (effOpacity <= 0.001f) return;

        var fillPremul = ToPremulVector4(layer.FillRgba, effOpacity);
        var strokePremul = ToPremulVector4(layer.StrokeRgba, effOpacity);
        var hasFill = fillPremul.W > 0.0005f;
        var hasStroke = strokePremul.W > 0.0005f && layer.StrokeWidth > 0f;
        if (!hasFill && !hasStroke) return;

        var physScaleX = MathF.Sqrt(transform.M11 * transform.M11 + transform.M12 * transform.M12);
        var physScaleY = MathF.Sqrt(transform.M21 * transform.M21 + transform.M22 * transform.M22);
        if (physScaleX <= 1e-4f || physScaleY <= 1e-4f) return;

        var boxPhysW = Math.Clamp((int)MathF.Round(cmd.Rect.Width * physScaleX), 1, 2048);
        var boxPhysH = Math.Clamp((int)MathF.Round(cmd.Rect.Height * physScaleY), 1, 2048);

        var viewBoxHash = HashCode.Combine(
            (int)MathF.Round(layer.ViewBoxX * 4f),
            (int)MathF.Round(layer.ViewBoxY * 4f),
            (int)MathF.Round(vw * 4f),
            (int)MathF.Round(vh * 4f));

        if (hasFill)
        {
            EmitSingleVectorMaskPass(
                targetPass,
                isOffscreenTarget,
                device,
                path,
                cmd.Rect,
                vw,
                vh,
                layer.ViewBoxX,
                layer.ViewBoxY,
                boxPhysW,
                boxPhysH,
                isStroke: false,
                strokeWidthViewBox: 0f,
                layer.FillRule,
                layer.StrokeCap,
                layer.StrokeJoin,
                viewBoxHash,
                fillPremul,
                in transform,
                in clip);
        }

        if (hasStroke)
        {
            EmitSingleVectorMaskPass(
                targetPass,
                isOffscreenTarget,
                device,
                path,
                cmd.Rect,
                vw,
                vh,
                layer.ViewBoxX,
                layer.ViewBoxY,
                boxPhysW,
                boxPhysH,
                isStroke: true,
                strokeWidthViewBox: layer.StrokeWidth,
                layer.FillRule,
                layer.StrokeCap,
                layer.StrokeJoin,
                viewBoxHash,
                strokePremul,
                in transform,
                in clip);
        }
    }

    private void EmitSingleVectorMaskPass(
        PassAccumulationBuffer targetPass,
        bool isOffscreenTarget,
        IGpuDeviceBackend? device,
        VectorPath path,
        LayoutRect targetRect,
        float viewBoxW,
        float viewBoxH,
        float viewBoxX,
        float viewBoxY,
        int boxPhysW,
        int boxPhysH,
        bool isStroke,
        float strokeWidthViewBox,
        VectorFillRule fillRule,
        VectorStrokeCap strokeCap,
        VectorStrokeJoin strokeJoin,
        int viewBoxHash,
        Vector4 premulColor,
        in Matrix3x2 transform,
        in ClipState clip)
    {
        var scaleVbToPhysX = boxPhysW / viewBoxW;
        var scaleVbToPhysY = boxPhysH / viewBoxH;
        var strokePhys = isStroke ? strokeWidthViewBox * MathF.Max(scaleVbToPhysX, scaleVbToPhysY) : 0f;
        var marginPx = isStroke ? Math.Clamp((int)MathF.Ceiling(strokePhys * 0.5f + 2f), 1, 64) : 1;

        var maskW = boxPhysW + marginPx * 2;
        var maskH = boxPhysH + marginPx * 2;
        var marginLocalX = marginPx * (targetRect.Width / boxPhysW);
        var marginLocalY = marginPx * (targetRect.Height / boxPhysH);
        var drawRect = new LayoutRect(
            targetRect.X - marginLocalX,
            targetRect.Y - marginLocalY,
            targetRect.Width + marginLocalX * 2f,
            targetRect.Height + marginLocalY * 2f);

        if (!IntersectsPrimaryClip(drawRect, padLocal: 1f, in transform, in clip))
        {
            return;
        }

        var strokeQuarterPx = isStroke ? Math.Max(1, (int)MathF.Round(strokePhys * 4f)) : 0;
        var maskKey = new GpuVectorMaskKey(
            PathId: path.PathId,
            PhysWidth: boxPhysW,
            PhysHeight: boxPhysH,
            MarginPx: marginPx,
            StrokeQuarterPx: strokeQuarterPx,
            FillRule: isStroke ? (byte)0 : (byte)fillRule,
            StrokeCap: isStroke ? (byte)strokeCap : (byte)0,
            StrokeJoin: isStroke ? (byte)strokeJoin : (byte)0,
            IsStroke: isStroke ? (byte)1 : (byte)0,
            ViewBoxHash: viewBoxHash);

        var offsetMaskX = marginPx - viewBoxX * scaleVbToPhysX;
        var offsetMaskY = marginPx - viewBoxY * scaleVbToPhysY;

        if (maskW <= GpuShelfAtlas.MaxVectorMaskDimension && maskH <= GpuShelfAtlas.MaxVectorMaskDimension)
        {
            if (!_atlas.TryGetVectorMask(in maskKey, out var region))
            {
                var pixelCount = maskW * maskH;
                var alphaBuf = ArrayPool<byte>.Shared.Rent(pixelCount);
                try
                {
                    var hasCoverage = isStroke
                        ? GpuAnalyticPathRasterizer.RasterizeStroke(
                            path, maskW, maskH, scaleVbToPhysX, scaleVbToPhysY, offsetMaskX, offsetMaskY,
                            strokeWidthViewBox, strokeCap, strokeJoin, alphaBuf.AsSpan(0, pixelCount))
                        : GpuAnalyticPathRasterizer.RasterizeFill(
                            path, maskW, maskH, scaleVbToPhysX, scaleVbToPhysY, offsetMaskX, offsetMaskY,
                            fillRule, alphaBuf.AsSpan(0, pixelCount));

                    if (!hasCoverage) return;
                    if (!_atlas.TryInsertVectorMask(in maskKey, maskW, maskH, alphaBuf.AsSpan(0, pixelCount), out region))
                    {
                        // Fallback to LRU external texture if R8 shelf filled mid-frame.
                        EmitOversizedVectorTexture(
                            targetPass, isOffscreenTarget, device, in maskKey, maskW, maskH,
                            alphaBuf.AsSpan(0, pixelCount), drawRect, premulColor, in transform, in clip);
                        return;
                    }
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(alphaBuf);
                }
            }

            var inst = new GpuPrimitiveInstance
            {
                V0 = new Vector4(drawRect.X, drawRect.Y, drawRect.Width, drawRect.Height),
                V1 = Vector4.Zero,
                V2 = premulColor,
                V3 = Vector4.Zero,
                V4 = new Vector4(region.U0, region.V0, region.U1, region.V1),
                V5 = new Vector4(transform.M11, transform.M12, transform.M21, transform.M22),
                V6 = new Vector4(transform.M31, transform.M32, (float)GpuPrimitiveKind.AlphaMaskQuad, 0f),
                V7 = clip.PrimaryAabbPhys
            };

            var batchKey = CreateBatchKey(GpuBatchTextureKind.AtlasOnly, 0UL, -1, useNearestSampling: false, in clip);
            AppendInstance(targetPass, isOffscreenTarget, in batchKey, in inst);
            return;
        }

        // Oversized vector path (e.g. 600x360 chart): cache in GpuTextureCache so the 1024x1024 R8 glyph atlas stays compact.
        var syntheticKey = ComputeSyntheticVectorImageKey(in maskKey);
        var requiresLive = device is { IsLiveHardware: true };
        if (!_textureCache.TryGetResident(new ImageKey(syntheticKey), requiresLive, out var texHandle, out _, out _))
        {
            var pixelCount = maskW * maskH;
            var alphaBuf = ArrayPool<byte>.Shared.Rent(pixelCount);
            try
            {
                var hasCoverage = isStroke
                    ? GpuAnalyticPathRasterizer.RasterizeStroke(
                        path, maskW, maskH, scaleVbToPhysX, scaleVbToPhysY, offsetMaskX, offsetMaskY,
                        strokeWidthViewBox, strokeCap, strokeJoin, alphaBuf.AsSpan(0, pixelCount))
                    : GpuAnalyticPathRasterizer.RasterizeFill(
                        path, maskW, maskH, scaleVbToPhysX, scaleVbToPhysY, offsetMaskX, offsetMaskY,
                        fillRule, alphaBuf.AsSpan(0, pixelCount));

                if (!hasCoverage) return;

                EmitOversizedVectorTexture(
                    targetPass, isOffscreenTarget, device, in maskKey, maskW, maskH,
                    alphaBuf.AsSpan(0, pixelCount), drawRect, premulColor, in transform, in clip);
                return;
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(alphaBuf);
            }
        }

        if (requiresLive && texHandle == 0UL) return;

        var extInst = new GpuPrimitiveInstance
        {
            V0 = new Vector4(drawRect.X, drawRect.Y, drawRect.Width, drawRect.Height),
            V1 = Vector4.Zero,
            V2 = premulColor,
            V3 = Vector4.Zero,
            V4 = new Vector4(0f, 0f, 1f, 1f),
            V5 = new Vector4(transform.M11, transform.M12, transform.M21, transform.M22),
            V6 = new Vector4(transform.M31, transform.M32, (float)GpuPrimitiveKind.RgbaTextureQuad, 0f),
            V7 = clip.PrimaryAabbPhys
        };

        var extBatchKey = CreateBatchKey(GpuBatchTextureKind.ExternalImage, texHandle, -1, useNearestSampling: false, in clip);
        AppendInstance(targetPass, isOffscreenTarget, in extBatchKey, in extInst);
    }

    private void EmitOversizedVectorTexture(
        PassAccumulationBuffer targetPass,
        bool isOffscreenTarget,
        IGpuDeviceBackend? device,
        in GpuVectorMaskKey maskKey,
        int maskW,
        int maskH,
        ReadOnlySpan<byte> alphaSpan,
        LayoutRect drawRect,
        Vector4 premulColor,
        in Matrix3x2 transform,
        in ClipState clip)
    {
        var rgbaByteLen = maskW * maskH * 4;
        var rgbaBuf = ArrayPool<byte>.Shared.Rent(rgbaByteLen);
        try
        {
            var dst = rgbaBuf.AsSpan(0, rgbaByteLen);
            for (var p = 0; p < alphaSpan.Length; p++)
            {
                var a = alphaSpan[p];
                var di = p * 4;
                dst[di] = a;
                dst[di + 1] = a;
                dst[di + 2] = a;
                dst[di + 3] = a;
            }

            var syntheticKey = ComputeSyntheticVectorImageKey(in maskKey);
            var handle = _textureCache.UploadRawPremultiplied(device, new ImageKey(syntheticKey), maskW, maskH, dst, out var isTransient);
            if (isTransient && handle != 0UL)
            {
                _transientTextures.Add(handle);
            }
            if (device is { IsLiveHardware: true } && handle == 0UL)
            {
                return;
            }

            var inst = new GpuPrimitiveInstance
            {
                V0 = new Vector4(drawRect.X, drawRect.Y, drawRect.Width, drawRect.Height),
                V1 = Vector4.Zero,
                V2 = premulColor,
                V3 = Vector4.Zero,
                V4 = new Vector4(0f, 0f, 1f, 1f),
                V5 = new Vector4(transform.M11, transform.M12, transform.M21, transform.M22),
                V6 = new Vector4(transform.M31, transform.M32, (float)GpuPrimitiveKind.RgbaTextureQuad, 0f),
                V7 = clip.PrimaryAabbPhys
            };

            var batchKey = CreateBatchKey(GpuBatchTextureKind.ExternalImage, handle, -1, useNearestSampling: false, in clip);
            AppendInstance(targetPass, isOffscreenTarget, in batchKey, in inst);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rgbaBuf);
        }
    }

    private void EmitText(
        PassAccumulationBuffer targetPass,
        bool isOffscreenTarget,
        IGpuTextEngine textEngine,
        in DisplayListCommand cmd,
        float opacity,
        in Matrix3x2 transform,
        in ClipState clip)
    {
        var hasSpans = cmd.TextStyle?.Spans is { Count: > 0 };
        if ((!hasSpans && string.IsNullOrEmpty(cmd.Text)) || opacity <= 0.001f || IsClipEmpty(in clip))
        {
            return;
        }

        var isAxisAligned = transform.M12 == 0f && transform.M21 == 0f && transform.M11 > 0f && transform.M22 > 0f;
        var effScale = isAxisAligned
            ? transform.M11
            : MathF.Max(0.5f, MathF.Sqrt(transform.M11 * transform.M11 + transform.M12 * transform.M12));

        LayoutRect drawBoxPhys;
        if (isAxisAligned)
        {
            var snappedPhysX = MathF.Round(cmd.Rect.X * transform.M11 + transform.M31);
            var snappedPhysY = MathF.Round(cmd.Rect.Y * transform.M22 + transform.M32);
            var boxPhysW = cmd.Rect.Width > 0f ? MathF.Ceiling(cmd.Rect.Width * transform.M11) : 0f;
            var boxPhysH = cmd.Rect.Height > 0f ? MathF.Ceiling(cmd.Rect.Height * transform.M22) : 0f;

            // Fast vertical AABB reject when an explicit clip is small and the text box is far off-screen.
            if (boxPhysH > 0f && (snappedPhysY + boxPhysH + cmd.FontSize * effScale < clip.PrimaryAabbPhys.Y
                                  || snappedPhysY - cmd.FontSize * effScale > clip.PrimaryAabbPhys.W))
            {
                return;
            }

            drawBoxPhys = new LayoutRect(snappedPhysX, snappedPhysY, boxPhysW, boxPhysH);
        }
        else
        {
            drawBoxPhys = new LayoutRect(
                0f,
                0f,
                cmd.Rect.Width > 0f ? MathF.Ceiling(cmd.Rect.Width * effScale) : 0f,
                cmd.Rect.Height > 0f ? MathF.Ceiling(cmd.Rect.Height * effScale) : 0f);
        }

        _glyphScratch.Clear();
        _decoScratch.Clear();

        lock (_typographyLock)
        {
            textEngine.LayoutAndRasterizeParagraph(
                cmd.Text ?? string.Empty,
                drawBoxPhys,
                cmd.FontSize > 0f ? cmd.FontSize : 14f,
                cmd.ColorRgba,
                effScale,
                cmd.TextStyle,
                _atlas,
                _glyphScratch,
                _decoScratch);
        }

        if (_glyphScratch.Count == 0 && _decoScratch.Count == 0)
        {
            return;
        }

        var batchKey = CreateBatchKey(GpuBatchTextureKind.AtlasOnly, 0UL, -1, useNearestSampling: false, in clip);
        var bgHeightThreshold = MathF.Max(4f, (cmd.FontSize > 0f ? cmd.FontSize : 14f) * effScale * 0.45f);
        var invScale = 1f / effScale;

        Vector4 matV5;
        float transX;
        float transY;
        if (isAxisAligned)
        {
            matV5 = new Vector4(1f, 0f, 0f, 1f);
            transX = 0f;
            transY = 0f;
        }
        else
        {
            matV5 = new Vector4(transform.M11, transform.M12, transform.M21, transform.M22);
            transX = transform.M31;
            transY = transform.M32;
        }

        // 1. Span background highlight boxes (behind glyphs)
        for (var d = 0; d < _decoScratch.Count; d++)
        {
            var deco = _decoScratch[d];
            if (deco.PhysWidth <= 0f || deco.PhysHeight <= bgHeightThreshold) continue;
            EmitTextDecorationQuad(targetPass, isOffscreenTarget, in batchKey, in deco, opacity, isAxisAligned, cmd.Rect.X, cmd.Rect.Y, invScale, matV5, transX, transY, clip.PrimaryAabbPhys);
        }

        // 2. Optional CSS text-shadow behind glyphs
        var textShadow = cmd.TextStyle?.TextShadow ?? TextShadowToken.None;
        if (textShadow.HasShadow && textShadow.Color.A > 0)
        {
            var shadowRgba = textShadow.Color.Packed;
            var offPhysX = textShadow.OffsetX * effScale;
            var offPhysY = textShadow.OffsetY * effScale;
            var blurPhys = MathF.Max(0f, textShadow.BlurRadius) * effScale;

            if (blurPhys > 0.75f)
            {
                var r = blurPhys * 0.38f;
                EmitShadowGlyphPass(targetPass, isOffscreenTarget, in batchKey, shadowRgba, opacity * 0.36f, offPhysX, offPhysY, isAxisAligned, cmd.Rect.X, cmd.Rect.Y, invScale, matV5, transX, transY, clip.PrimaryAabbPhys);
                EmitShadowGlyphPass(targetPass, isOffscreenTarget, in batchKey, shadowRgba, opacity * 0.16f, offPhysX - r, offPhysY - r, isAxisAligned, cmd.Rect.X, cmd.Rect.Y, invScale, matV5, transX, transY, clip.PrimaryAabbPhys);
                EmitShadowGlyphPass(targetPass, isOffscreenTarget, in batchKey, shadowRgba, opacity * 0.16f, offPhysX + r, offPhysY - r, isAxisAligned, cmd.Rect.X, cmd.Rect.Y, invScale, matV5, transX, transY, clip.PrimaryAabbPhys);
                EmitShadowGlyphPass(targetPass, isOffscreenTarget, in batchKey, shadowRgba, opacity * 0.16f, offPhysX - r, offPhysY + r, isAxisAligned, cmd.Rect.X, cmd.Rect.Y, invScale, matV5, transX, transY, clip.PrimaryAabbPhys);
                EmitShadowGlyphPass(targetPass, isOffscreenTarget, in batchKey, shadowRgba, opacity * 0.16f, offPhysX + r, offPhysY + r, isAxisAligned, cmd.Rect.X, cmd.Rect.Y, invScale, matV5, transX, transY, clip.PrimaryAabbPhys);
            }
            else
            {
                EmitShadowGlyphPass(targetPass, isOffscreenTarget, in batchKey, shadowRgba, opacity, offPhysX, offPhysY, isAxisAligned, cmd.Rect.X, cmd.Rect.Y, invScale, matV5, transX, transY, clip.PrimaryAabbPhys);
            }
        }

        // 3. Glyph quads (R8 alpha glyphs + RGBA8 color emoji)
        for (var g = 0; g < _glyphScratch.Count; g++)
        {
            var glyph = _glyphScratch[g];
            if (glyph.PhysWidth <= 0f || glyph.PhysHeight <= 0f) continue;

            float qx, qy, qw, qh;
            if (isAxisAligned)
            {
                if (glyph.PhysX + glyph.PhysWidth <= clip.PrimaryAabbPhys.X
                    || glyph.PhysX >= clip.PrimaryAabbPhys.Z
                    || glyph.PhysY + glyph.PhysHeight <= clip.PrimaryAabbPhys.Y
                    || glyph.PhysY >= clip.PrimaryAabbPhys.W)
                {
                    continue;
                }
                qx = glyph.PhysX;
                qy = glyph.PhysY;
                qw = glyph.PhysWidth;
                qh = glyph.PhysHeight;
            }
            else
            {
                qx = cmd.Rect.X + glyph.PhysX * invScale;
                qy = cmd.Rect.Y + glyph.PhysY * invScale;
                qw = glyph.PhysWidth * invScale;
                qh = glyph.PhysHeight * invScale;
            }

            Vector4 tint;
            GpuPrimitiveKind primKind;
            if (glyph.IsColorGlyph)
            {
                var glyphAlpha = (((glyph.ColorRgba >> 24) & 0xFFu) / 255f) * opacity;
                if (glyphAlpha <= 0.001f) continue;
                tint = new Vector4(glyphAlpha, glyphAlpha, glyphAlpha, glyphAlpha);
                primKind = GpuPrimitiveKind.RgbaTextureQuad;
            }
            else
            {
                tint = ToPremulVector4(glyph.ColorRgba, opacity);
                if (tint.W <= 0.0005f) continue;
                primKind = GpuPrimitiveKind.AlphaMaskQuad;
            }

            var inst = new GpuPrimitiveInstance
            {
                V0 = new Vector4(qx, qy, qw, qh),
                V1 = Vector4.Zero,
                V2 = tint,
                V3 = Vector4.Zero,
                V4 = new Vector4(glyph.U0, glyph.V0, glyph.U1, glyph.V1),
                V5 = matV5,
                V6 = new Vector4(transX, transY, (float)primKind, -1f),
                V7 = clip.PrimaryAabbPhys
            };

            AppendInstance(targetPass, isOffscreenTarget, in batchKey, in inst);
        }

        // 4. Foreground line decorations (underline, overline, line-through)
        for (var d = 0; d < _decoScratch.Count; d++)
        {
            var deco = _decoScratch[d];
            if (deco.PhysWidth <= 0f || deco.PhysHeight <= 0f || deco.PhysHeight > bgHeightThreshold) continue;
            EmitTextDecorationQuad(targetPass, isOffscreenTarget, in batchKey, in deco, opacity, isAxisAligned, cmd.Rect.X, cmd.Rect.Y, invScale, matV5, transX, transY, clip.PrimaryAabbPhys);
        }
    }

    private void EmitShadowGlyphPass(
        PassAccumulationBuffer targetPass,
        bool isOffscreenTarget,
        in BatchStateKey batchKey,
        uint shadowColorRgba,
        float passOpacity,
        float offPhysX,
        float offPhysY,
        bool isAxisAligned,
        float baseLocalX,
        float baseLocalY,
        float invScale,
        Vector4 matV5,
        float transX,
        float transY,
        Vector4 primaryClip)
    {
        var shadowPremul = ToPremulVector4(shadowColorRgba, passOpacity);
        if (shadowPremul.W <= 0.0005f) return;

        for (var g = 0; g < _glyphScratch.Count; g++)
        {
            var glyph = _glyphScratch[g];
            if (glyph.PhysWidth <= 0f || glyph.PhysHeight <= 0f || glyph.IsColorGlyph) continue;

            var px = glyph.PhysX + offPhysX;
            var py = glyph.PhysY + offPhysY;

            float qx, qy, qw, qh;
            if (isAxisAligned)
            {
                if (px + glyph.PhysWidth <= primaryClip.X
                    || px >= primaryClip.Z
                    || py + glyph.PhysHeight <= primaryClip.Y
                    || py >= primaryClip.W)
                {
                    continue;
                }
                qx = px;
                qy = py;
                qw = glyph.PhysWidth;
                qh = glyph.PhysHeight;
            }
            else
            {
                qx = baseLocalX + px * invScale;
                qy = baseLocalY + py * invScale;
                qw = glyph.PhysWidth * invScale;
                qh = glyph.PhysHeight * invScale;
            }

            var inst = new GpuPrimitiveInstance
            {
                V0 = new Vector4(qx, qy, qw, qh),
                V1 = Vector4.Zero,
                V2 = shadowPremul,
                V3 = Vector4.Zero,
                V4 = new Vector4(glyph.U0, glyph.V0, glyph.U1, glyph.V1),
                V5 = matV5,
                V6 = new Vector4(transX, transY, (float)GpuPrimitiveKind.AlphaMaskQuad, 0f),
                V7 = primaryClip
            };
            AppendInstance(targetPass, isOffscreenTarget, in batchKey, in inst);
        }
    }

    private void EmitTextDecorationQuad(
        PassAccumulationBuffer targetPass,
        bool isOffscreenTarget,
        in BatchStateKey batchKey,
        in PositionedDecorationRect deco,
        float opacity,
        bool isAxisAligned,
        float baseLocalX,
        float baseLocalY,
        float invScale,
        Vector4 matV5,
        float transX,
        float transY,
        Vector4 primaryClip)
    {
        var premul = ToPremulVector4(deco.ColorRgba, opacity);
        if (premul.W <= 0.0005f) return;

        float qx, qy, qw, qh;
        if (isAxisAligned)
        {
            qx = deco.PhysX;
            qy = deco.PhysY;
            qw = deco.PhysWidth;
            qh = deco.PhysHeight;
        }
        else
        {
            qx = baseLocalX + deco.PhysX * invScale;
            qy = baseLocalY + deco.PhysY * invScale;
            qw = deco.PhysWidth * invScale;
            qh = deco.PhysHeight * invScale;
        }

        var inst = new GpuPrimitiveInstance
        {
            V0 = new Vector4(qx, qy, qw, qh),
            V1 = Vector4.Zero,
            V2 = premul,
            V3 = Vector4.Zero,
            V4 = Vector4.Zero,
            V5 = matV5,
            V6 = new Vector4(transX, transY, (float)GpuPrimitiveKind.SolidRRect, 0f),
            V7 = primaryClip
        };
        AppendInstance(targetPass, isOffscreenTarget, in batchKey, in inst);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void AppendInstance(
        PassAccumulationBuffer pass,
        bool isOffscreenTarget,
        in BatchStateKey key,
        in GpuPrimitiveInstance instance)
    {
        int idx;
        if (isOffscreenTarget)
        {
            if (_offscreenInstanceCount == _offscreenInstances.Length)
            {
                var nextCap = _offscreenInstances.Length == 0 ? 64 : _offscreenInstances.Length * 2;
                Array.Resize(ref _offscreenInstances, nextCap);
            }
            idx = _offscreenInstanceCount++;
            _offscreenInstances[idx] = instance;
        }
        else
        {
            if (_rootInstanceCount == _rootInstances.Length)
            {
                Array.Resize(ref _rootInstances, _rootInstances.Length * 2);
            }
            idx = _rootInstanceCount++;
            _rootInstances[idx] = instance;
        }

        if (pass.HasOpenBatch
            && pass.OpenBatchKey == key
            && pass.OpenBatchStart + pass.OpenBatchCount == idx)
        {
            pass.OpenBatchCount++;
            return;
        }

        FlushOpenBatch(pass);
        pass.HasOpenBatch = true;
        pass.OpenBatchKey = key;
        pass.OpenBatchStart = idx;
        pass.OpenBatchCount = 1;
    }

    private static void FlushOpenBatch(PassAccumulationBuffer pass)
    {
        if (!pass.HasOpenBatch || pass.OpenBatchCount <= 0)
        {
            pass.HasOpenBatch = false;
            return;
        }

        var vw = MathF.Max(1f, pass.PhysWidth);
        var vh = MathF.Max(1f, pass.PhysHeight);
        var k = pass.OpenBatchKey;
        var uniforms = new GpuBatchUniforms
        {
            Viewport = new Vector4(vw, vh, 2f / vw, -2f / vh),
            SecondaryClipRect = k.SecondaryRectPhys,
            SecondaryClipRadii = k.SecondaryRadiiPhys,
            Options = new Vector4(
                k.ClipMode,
                k.UseNearestSampling ? 0f : 1f,
                pass.OpenBatchStart,
                k.TextureKind == GpuBatchTextureKind.OffscreenLayer ? 1f : 0f),
            TertiaryDiffRect = k.TertiaryDiffRectPhys
        };

        pass.Batches.Add(new GpuDrawBatch(
            InstanceStart: pass.OpenBatchStart,
            InstanceCount: pass.OpenBatchCount,
            TextureKind: k.TextureKind,
            TextureHandle: k.TextureHandle,
            OffscreenLayerIndex: k.OffscreenLayerIndex,
            UseNearestSampling: k.UseNearestSampling,
            Uniforms: uniforms));
        pass.HasOpenBatch = false;
        pass.OpenBatchCount = 0;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static BatchStateKey CreateBatchKey(
        GpuBatchTextureKind textureKind,
        ulong textureHandle,
        int offscreenLayerIndex,
        bool useNearestSampling,
        in ClipState clip)
        => new(
            TextureKind: textureKind,
            TextureHandle: textureHandle,
            OffscreenLayerIndex: offscreenLayerIndex,
            UseNearestSampling: useNearestSampling,
            ClipMode: clip.ClipMode,
            SecondaryRectPhys: clip.SecondaryRectPhys,
            SecondaryRadiiPhys: clip.SecondaryRadiiPhys,
            TertiaryDiffRectPhys: clip.TertiaryDiffRectPhys);

    private static ClipState ApplyClip(
        in ClipState current,
        LayoutRect localRect,
        float localRadius,
        ClipOperation op,
        in Matrix3x2 transform)
    {
        TransformRectToPhysAabb(localRect, in transform, out var minX, out var minY, out var maxX, out var maxY);
        var w = MathF.Max(0f, maxX - minX);
        var h = MathF.Max(0f, maxY - minY);
        var physScale = 0.5f * (MathF.Sqrt(transform.M11 * transform.M11 + transform.M12 * transform.M12)
                              + MathF.Sqrt(transform.M21 * transform.M21 + transform.M22 * transform.M22));
        var physR = MathF.Min(localRadius * physScale, MathF.Min(w, h) * 0.5f);

        if (op == ClipOperation.Intersect)
        {
            var nextPrimary = new Vector4(
                MathF.Max(current.PrimaryAabbPhys.X, minX),
                MathF.Max(current.PrimaryAabbPhys.Y, minY),
                MathF.Min(current.PrimaryAabbPhys.Z, maxX),
                MathF.Min(current.PrimaryAabbPhys.W, maxY));

            if (physR <= 0.05f)
            {
                return current with { PrimaryAabbPhys = nextPrimary };
            }

            var physRect = new Vector4(minX, minY, w, h);
            var physRadii = new Vector4(physR, physR, physR, physR);

            if (current.ClipMode == 0)
            {
                return new ClipState(nextPrimary, 1, physRect, physRadii, Vector4.Zero);
            }

            if (current.ClipMode == 2)
            {
                return new ClipState(nextPrimary, 1, physRect, physRadii, current.SecondaryRectPhys);
            }

            // Both outer and inner rounded intersect active: tighten secondary rect to the intersection box.
            var ix0 = MathF.Max(current.SecondaryRectPhys.X, minX);
            var iy0 = MathF.Max(current.SecondaryRectPhys.Y, minY);
            var ix1 = MathF.Min(current.SecondaryRectPhys.X + current.SecondaryRectPhys.Z, maxX);
            var iy1 = MathF.Min(current.SecondaryRectPhys.Y + current.SecondaryRectPhys.W, maxY);
            var mergedRect = new Vector4(ix0, iy0, MathF.Max(0f, ix1 - ix0), MathF.Max(0f, iy1 - iy0));
            var mergedR = MathF.Max(physR, current.SecondaryRadiiPhys.X);
            return new ClipState(nextPrimary, 1, mergedRect, new Vector4(mergedR, mergedR, mergedR, mergedR), current.TertiaryDiffRectPhys);
        }
        else
        {
            var diffRect = new Vector4(minX, minY, w, h);
            var diffRadii = new Vector4(physR, physR, physR, physR);

            if (current.ClipMode == 0)
            {
                return current with
                {
                    ClipMode = 2,
                    SecondaryRectPhys = diffRect,
                    SecondaryRadiiPhys = diffRadii
                };
            }

            return current with { TertiaryDiffRectPhys = diffRect };
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsClipEmpty(in ClipState clip)
        => clip.PrimaryAabbPhys.Z <= clip.PrimaryAabbPhys.X || clip.PrimaryAabbPhys.W <= clip.PrimaryAabbPhys.Y;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IntersectsPrimaryClip(LayoutRect localRect, float padLocal, in Matrix3x2 transform, in ClipState clip)
    {
        var padded = new LayoutRect(
            localRect.X - padLocal,
            localRect.Y - padLocal,
            localRect.Width + padLocal * 2f,
            localRect.Height + padLocal * 2f);
        TransformRectToPhysAabb(padded, in transform, out var minX, out var minY, out var maxX, out var maxY);
        return maxX > clip.PrimaryAabbPhys.X
            && minX < clip.PrimaryAabbPhys.Z
            && maxY > clip.PrimaryAabbPhys.Y
            && minY < clip.PrimaryAabbPhys.W;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void TransformRectToPhysAabb(
        LayoutRect r,
        in Matrix3x2 m,
        out float minX,
        out float minY,
        out float maxX,
        out float maxY)
    {
        if (m.M12 == 0f && m.M21 == 0f)
        {
            var x0 = r.X * m.M11 + m.M31;
            var x1 = (r.X + r.Width) * m.M11 + m.M31;
            var y0 = r.Y * m.M22 + m.M32;
            var y1 = (r.Y + r.Height) * m.M22 + m.M32;
            minX = MathF.Min(x0, x1);
            maxX = MathF.Max(x0, x1);
            minY = MathF.Min(y0, y1);
            maxY = MathF.Max(y0, y1);
            return;
        }

        var p0 = Vector2.Transform(new Vector2(r.X, r.Y), m);
        var p1 = Vector2.Transform(new Vector2(r.X + r.Width, r.Y), m);
        var p2 = Vector2.Transform(new Vector2(r.X + r.Width, r.Y + r.Height), m);
        var p3 = Vector2.Transform(new Vector2(r.X, r.Y + r.Height), m);
        minX = MathF.Min(MathF.Min(p0.X, p1.X), MathF.Min(p2.X, p3.X));
        maxX = MathF.Max(MathF.Max(p0.X, p1.X), MathF.Max(p2.X, p3.X));
        minY = MathF.Min(MathF.Min(p0.Y, p1.Y), MathF.Min(p2.Y, p3.Y));
        maxY = MathF.Max(MathF.Max(p0.Y, p1.Y), MathF.Max(p2.Y, p3.Y));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector4 ResolveCornerRadii(float fallbackRadius, CornerRadii corners, float width, float height)
    {
        var baseR = MathF.Max(0f, fallbackRadius);
        float tl, tr, br, bl;
        if (!corners.HasAnyOverride)
        {
            var clamped = MathF.Min(baseR, MathF.Min(width, height) * 0.5f);
            return new Vector4(clamped, clamped, clamped, clamped);
        }

        tl = MathF.Max(0f, corners.ResolveTopLeft(baseR));
        tr = MathF.Max(0f, corners.ResolveTopRight(baseR));
        br = MathF.Max(0f, corners.ResolveBottomRight(baseR));
        bl = MathF.Max(0f, corners.ResolveBottomLeft(baseR));

        // W3C CSS Backgrounds & Borders L3 §5.5 proportional overlap reduction
        var factor = 1f;
        if (tl + tr > width && tl + tr > 1e-4f) factor = MathF.Min(factor, width / (tl + tr));
        if (bl + br > width && bl + br > 1e-4f) factor = MathF.Min(factor, width / (bl + br));
        if (tl + bl > height && tl + bl > 1e-4f) factor = MathF.Min(factor, height / (tl + bl));
        if (tr + br > height && tr + br > 1e-4f) factor = MathF.Min(factor, height / (tr + br));

        if (factor < 1f)
        {
            tl *= factor;
            tr *= factor;
            br *= factor;
            bl *= factor;
        }

        return new Vector4(tl, tr, br, bl);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector4 ToPremulVector4(uint argb, float opacity)
    {
        const float inv255 = 1f / 255f;
        var a = (((argb >> 24) & 0xFFu) * inv255) * Math.Clamp(opacity, 0f, 1f);
        if (a <= 0f) return Vector4.Zero;
        return new Vector4(
            ((argb >> 16) & 0xFFu) * inv255 * a,
            ((argb >> 8) & 0xFFu) * inv255 * a,
            (argb & 0xFFu) * inv255 * a,
            a);
    }

    private static DecodedImage? ResolveCommandImage(
        DisplayList rootFrameList,
        in DisplayListCommand cmd,
        bool isOnRasterThread,
        out uint version)
    {
        if (cmd.Image is not null)
        {
            version = cmd.ImageVersion == 0u ? 1u : cmd.ImageVersion;
            return cmd.Image;
        }

        if (!isOnRasterThread
            && rootFrameList.ImageRegistry is not null
            && rootFrameList.ImageRegistry.TryGet(cmd.ImageKey, out var registered, out var regVer)
            && registered is not null)
        {
            version = cmd.ImageVersion != 0u ? cmd.ImageVersion : regVer;
            return registered;
        }

        version = cmd.ImageVersion;
        return null;
    }

    private static int FindMatchingPopSaveLayer(IReadOnlyList<DisplayListCommand> commands, int pushIndex)
    {
        var depth = 1;
        for (var j = pushIndex + 1; j < commands.Count; j++)
        {
            var kind = commands[j].Kind;
            if (kind == DisplayListCommandKind.PushSaveLayer)
            {
                depth++;
            }
            else if (kind == DisplayListCommandKind.PopSaveLayer)
            {
                depth--;
                if (depth <= 0) return j;
            }
        }
        return commands.Count - 1;
    }

    private int CountVisibleDrawsInRange(
        DisplayList rootFrameList,
        IReadOnlyList<DisplayListCommand> commands,
        int start,
        int endExclusive,
        int depth = 0)
    {
        var draws = 0;
        for (var i = start; i < endExclusive && i < commands.Count; i++)
        {
            var c = commands[i];
            switch (c.Kind)
            {
                case DisplayListCommandKind.DrawRect:
                case DisplayListCommandKind.DrawRRect:
                case DisplayListCommandKind.DrawBorderRRect:
                case DisplayListCommandKind.DrawLine:
                    if ((c.ColorRgba >> 24) != 0) draws++;
                    break;
                case DisplayListCommandKind.DrawBoxShadow:
                    if (c.BoxShadow.IsVisible) draws++;
                    break;
                case DisplayListCommandKind.DrawLinearGradientRRect:
                case DisplayListCommandKind.DrawRadialGradientRRect:
                case DisplayListCommandKind.DrawImage:
                    draws++;
                    break;
                case DisplayListCommandKind.DrawPath:
                    draws += ((c.VectorPath.FillRgba >> 24) != 0 ? 1 : 0)
                           + (((c.VectorPath.StrokeRgba >> 24) != 0 && c.VectorPath.StrokeWidth > 0f) ? 1 : 0);
                    break;
                case DisplayListCommandKind.DrawText:
                    if ((c.TextStyle?.Spans is { Count: > 0 }) || !string.IsNullOrEmpty(c.Text))
                    {
                        draws += (c.TextStyle?.Spans is { Count: > 1 } || c.TextStyle?.Decorations is not (null or TextDecorations.None) || c.TextStyle?.TextShadow.HasShadow == true)
                            ? 2
                            : 1;
                    }
                    break;
                case DisplayListCommandKind.DrawLayer:
                    if (depth >= 4)
                    {
                        draws += 2;
                    }
                    else if (_layerCache.TryGetValue(c.LayerId, out var cached) && cached.Version == c.LayerVersion)
                    {
                        draws += CountVisibleDrawsInRange(rootFrameList, cached.FrozenIr.Commands, 0, cached.FrozenIr.CommandCount, depth + 1);
                    }
                    else if (rootFrameList.TryGetLayer(c.LayerId, out var sub) && sub is not null)
                    {
                        draws += CountVisibleDrawsInRange(rootFrameList, sub.Commands, 0, sub.CommandCount, depth + 1);
                    }
                    else
                    {
                        draws += 2;
                    }
                    break;
            }

            if (draws > 1) return draws;
        }
        return draws;
    }

    private static ulong ComputeSyntheticVectorImageKey(in GpuVectorMaskKey key)
    {
        const ulong fnvOffset = 14695981039346656037UL;
        const ulong fnvPrime = 1099511628211UL;
        var h = fnvOffset ^ key.PathId;
        h *= fnvPrime;
        h ^= (uint)key.PhysWidth; h *= fnvPrime;
        h ^= (uint)key.PhysHeight; h *= fnvPrime;
        h ^= (uint)key.MarginPx; h *= fnvPrime;
        h ^= (uint)key.StrokeQuarterPx; h *= fnvPrime;
        h ^= key.FillRule; h *= fnvPrime;
        h ^= key.StrokeCap; h *= fnvPrime;
        h ^= key.StrokeJoin; h *= fnvPrime;
        h ^= key.IsStroke; h *= fnvPrime;
        h ^= (uint)key.ViewBoxHash; h *= fnvPrime;
        var low = h & ~SyntheticVectorTextureTag;
        return SyntheticVectorTextureTag | (low == 0UL ? 1UL : low);
    }

    private static void CopySingleCommandTo(DisplayList dst, in DisplayListCommand cmd)
    {
        switch (cmd.Kind)
        {
            case DisplayListCommandKind.DrawRect:
                dst.DrawRect(cmd.Rect, cmd.ColorRgba);
                break;
            case DisplayListCommandKind.DrawRRect:
                dst.DrawRRect(cmd.Rect, cmd.Radius, cmd.ColorRgba, cmd.CornerRadii);
                break;
            case DisplayListCommandKind.DrawBorderRRect:
                dst.DrawBorderRRect(cmd.Rect, cmd.Radius, cmd.StrokeWidth, cmd.ColorRgba, cmd.BorderStyle, cmd.CornerRadii);
                break;
            case DisplayListCommandKind.DrawLine:
                dst.DrawLine(cmd.Rect.X, cmd.Rect.Y, cmd.Rect.X + cmd.Rect.Width, cmd.Rect.Y + cmd.Rect.Height, cmd.StrokeWidth, cmd.ColorRgba, cmd.BorderStyle);
                break;
            case DisplayListCommandKind.DrawText:
                dst.DrawText(cmd.Rect, cmd.Text ?? string.Empty, cmd.FontSize, cmd.ColorRgba, cmd.TextStyle);
                break;
            case DisplayListCommandKind.PushClipRect:
                dst.PushClipRect(cmd.Rect, cmd.ClipOp);
                break;
            case DisplayListCommandKind.PushClipRRect:
                dst.PushClipRRect(cmd.Rect, cmd.Radius, cmd.ClipOp);
                break;
            case DisplayListCommandKind.PopClip:
                dst.PopClip();
                break;
            case DisplayListCommandKind.PushTransform:
                dst.PushTransform(cmd.Rect.X, cmd.Rect.Y);
                break;
            case DisplayListCommandKind.PushTransformMatrix:
                dst.PushTransform(cmd.Transform);
                break;
            case DisplayListCommandKind.PopTransform:
                dst.PopTransform();
                break;
            case DisplayListCommandKind.DrawLayer:
                dst.DrawLayer(cmd.Rect, cmd.LayerId, cmd.LayerVersion, cmd.Opacity);
                break;
            case DisplayListCommandKind.PushSaveLayer:
                dst.PushSaveLayer(cmd.Rect, cmd.Opacity);
                break;
            case DisplayListCommandKind.PopSaveLayer:
                dst.PopSaveLayer();
                break;
            case DisplayListCommandKind.DrawBoxShadow:
                dst.DrawBoxShadow(cmd.Rect, cmd.Radius, cmd.BoxShadow);
                break;
            case DisplayListCommandKind.DrawLinearGradientRRect:
                if (cmd.Gradient is LinearGradientBrush lg) dst.DrawLinearGradientRRect(cmd.Rect, cmd.Radius, lg);
                break;
            case DisplayListCommandKind.DrawRadialGradientRRect:
                if (cmd.Gradient is RadialGradientBrush rg) dst.DrawRadialGradientRRect(cmd.Rect, cmd.Radius, rg);
                break;
            case DisplayListCommandKind.DrawImage:
                if (cmd.Image is not null)
                {
                    dst.DrawImage(cmd.Rect, cmd.ImageKey, cmd.Image, cmd.ImageFit, cmd.ImageSampling, cmd.Radius, cmd.Opacity, cmd.ImageVersion == 0u ? 1u : cmd.ImageVersion);
                }
                else
                {
                    dst.DrawImage(cmd.Rect, cmd.ImageKey, cmd.ImageFit, cmd.ImageSampling, cmd.Radius, cmd.Opacity, cmd.ImageVersion);
                }
                break;
            case DisplayListCommandKind.DrawPath:
                dst.DrawPath(cmd.Rect, cmd.VectorPath);
                break;
        }
    }
}
