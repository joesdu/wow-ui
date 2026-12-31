using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Style;

namespace WowUI.AntDesign.Mobile;

/// <summary>
/// Ant Design Mobile v5 live in-app GPU camera viewfinder component (<c>&lt;AdmCameraView /&gt;</c>).
/// Composites a zero-allocation <see cref="VideoFrameBuffer"/> from <see cref="IMobileCameraPreviewService"/>
/// directly inside WowUI's retained GPU layer tree with rounded-corner clipping, pinch-to-zoom,
/// built-in HUD controls (lens switch, torch, zoom, snapshot), and custom overlay slot compositing.
/// </summary>
public sealed class AdmCameraView : AdmComponentBase
{
    /// <summary>Scoped style key for <see cref="AdmCameraView"/>.</summary>
    public static readonly ComponentStyleKey ComponentKey = ComponentStyleKey.Register("WowUI.AntDesign.Mobile.AdmCameraView");

    private IMobileCameraPreviewService? _explicitService;
    private IMobileCameraPreviewService? _boundService;
    private RenderFramePipeline? _boundPipeline;
    private NodeId _surfaceNode = NodeId.None;
    private NodeId _hudOverlayNode = NodeId.None;

    private Signal<bool>? _runningSig;
    private Signal<CameraLensFacing>? _facingSig;
    private Signal<CameraTorchMode>? _torchSig;
    private Signal<float>? _zoomSig;
    private Signal<string?>? _statusSig;

    private readonly Action _syncFrameOnUiAction;

    /// <summary>Creates a new <see cref="AdmCameraView"/> instance.</summary>
    public AdmCameraView()
    {
        _syncFrameOnUiAction = SyncLatestFrameOnUiThread;
    }

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ComponentKey;

    /// <summary>
    /// Optional explicit <see cref="IMobileCameraPreviewService"/>. When <see langword="null"/>,
    /// resolves automatically from <see cref="MobileCameraPreviewAmbient"/> on mount.
    /// </summary>
    public IMobileCameraPreviewService? Service
    {
        get => _explicitService;
        set
        {
            if (ReferenceEquals(_explicitService, value))
            {
                return;
            }

            DetachBoundService(stopIfOwned: false);
            _explicitService = value;
            if (MountedArena is { } arena)
            {
                AttachService(arena);
            }
        }
    }

    /// <summary>Automatically starts the camera preview stream when mounted (default <see langword="true"/>).</summary>
    public bool AutoStart { get; set; } = true;

    /// <summary>Automatically stops the camera preview stream when unmounted (default <see langword="true"/>).</summary>
    public bool StopOnUnmount { get; set; } = true;

    /// <summary>Initial camera lens direction requested when <see cref="AutoStart"/> runs.</summary>
    public CameraLensFacing InitialFacing { get; set; } = CameraLensFacing.Back;

    /// <summary>Preferred capture resolution width in pixels (default <c>640</c>).</summary>
    public int PreferredWidth { get; set; } = 640;

    /// <summary>Preferred capture resolution height in pixels (default <c>480</c>).</summary>
    public int PreferredHeight { get; set; } = 480;

    /// <summary>Aspect scaling mode applied to the camera texture (defaults to <see cref="ImageFit.Cover"/>).</summary>
    public ImageFit Fit { get; set; } = ImageFit.Cover;

    /// <summary>Optional explicit logical width in pixels (stretches to 100% of parent width when <see langword="null"/>).</summary>
    public float? Width { get; set; }

    /// <summary>Viewfinder logical height in pixels (default <c>220</c>).</summary>
    public float Height { get; set; } = 220f;

    /// <summary>Corner radius in logical pixels applied to clip the live GPU video stream (default <c>14</c>).</summary>
    public float BorderRadius { get; set; } = 14f;

    /// <summary>Controls whether the built-in status badge, focus reticle, and bottom control bar are rendered (default <see langword="true"/>).</summary>
    public bool ShowHud { get; set; } = true;

    /// <summary>Enables two-finger pinch-zoom gesture handling over the viewfinder (default <see langword="true"/>).</summary>
    public bool EnablePinchZoom { get; set; } = true;

    /// <summary>Optional custom overlay builder (e.g., QR scanner frame, AI bounding boxes, or watermark) layered above the live video feed.</summary>
    public Action<UiChildrenBuilder>? OverlaySlot { get; set; }

    /// <summary>Optional zero-copy frame inspection callback wired onto <see cref="IMobileCameraPreviewService.FrameTap"/> while mounted.</summary>
    public MobileCameraFrameCallback? OnFrame { get; set; }

    /// <summary>Invoked when the built-in shutter button or <see cref="CaptureSnapshot"/> captures an immutable <see cref="DecodedImage"/>.</summary>
    public Action<DecodedImage>? OnSnapshot { get; set; }

    /// <summary>Invoked when a preview or permission error occurs.</summary>
    public Action<string>? OnError { get; set; }

    /// <summary>Currently bound <see cref="IMobileCameraPreviewService"/>, if mounted.</summary>
    public IMobileCameraPreviewService? ActiveService => _boundService ?? _explicitService;

    /// <summary>Starts or restarts the live camera stream on <see cref="ActiveService"/>.</summary>
    public async ValueTask<bool> StartPreviewAsync(CancellationToken cancellationToken = default)
    {
        if (ActiveService is not { } svc)
        {
            return false;
        }

        var ok = await svc.StartAsync(
            new MobileCameraPreviewOptions
            {
                Facing = svc.IsRunning ? svc.ActiveFacing : InitialFacing,
                PreferredWidth = PreferredWidth,
                PreferredHeight = PreferredHeight,
                TorchMode = svc.TorchMode,
                ZoomRatio = svc.ZoomRatio
            },
            cancellationToken).ConfigureAwait(false);

        DispatchToUi(() =>
        {
            RefreshReactiveSignals();
            SyncLatestFrameOnUiThread();
        });
        return ok;
    }

    /// <summary>Stops the live camera stream on <see cref="ActiveService"/>.</summary>
    public void StopPreview()
    {
        ActiveService?.Stop();
        RefreshReactiveSignals();
    }

    /// <summary>Switches between front and rear lenses on <see cref="ActiveService"/>.</summary>
    public async ValueTask<bool> SwitchLensAsync(CancellationToken cancellationToken = default)
    {
        if (ActiveService is not { } svc)
        {
            return false;
        }

        var ok = await svc.SwitchLensAsync(cancellationToken).ConfigureAwait(false);
        DispatchToUi(() =>
        {
            RefreshReactiveSignals();
            SyncLatestFrameOnUiThread();
        });
        return ok;
    }

    /// <summary>Toggles LED torch illumination on <see cref="ActiveService"/>.</summary>
    public bool ToggleTorch()
    {
        if (ActiveService is not { } svc)
        {
            return false;
        }

        var next = svc.TorchMode == CameraTorchMode.On ? CameraTorchMode.Off : CameraTorchMode.On;
        var ok = svc.SetTorchMode(next);
        RefreshReactiveSignals();
        return ok;
    }

    /// <summary>Cycles or sets digital/optical zoom on <see cref="ActiveService"/>.</summary>
    public bool SetZoom(float zoomRatio)
    {
        if (ActiveService is not { } svc)
        {
            return false;
        }

        var ok = svc.SetZoomRatio(zoomRatio);
        RefreshReactiveSignals();
        return ok;
    }

    /// <summary>Captures the latest live frame as an immutable <see cref="DecodedImage"/> and invokes <see cref="OnSnapshot"/>.</summary>
    public DecodedImage? CaptureSnapshot()
    {
        var snap = ActiveService?.CaptureDecodedSnapshot();
        if (snap is not null)
        {
            if (_statusSig is not null)
            {
                _statusSig.Value = string.Create(CultureInfo.InvariantCulture, $"Snapped {snap.Width}x{snap.Height}");
            }
            OnSnapshot?.Invoke(snap);
        }
        return snap;
    }

    /// <inheritdoc />
    protected override void BuildAdmStyles(StyleSheetBuilder css, in AdmThemeToken token)
    {
        css.Rule(".adm-camera-view")
           .FlexColumn()
           .Width(CssLength.Percent(100f))
           .Background(new ColorRgba(11, 15, 25, 255));

        css.Rule(".adm-camera-surface")
           .Width(CssLength.Percent(100f))
           .Height(CssLength.Percent(100f));

        css.Rule(".adm-camera-overlay")
           .FlexColumn()
           .JustifyContent(3)
           .Width(CssLength.Percent(100f))
           .Height(CssLength.Percent(100f))
           .Padding(10f);

        css.Rule(".adm-camera-topbar")
           .FlexRow()
           .JustifyContent(3)
           .AlignCenter()
           .Width(CssLength.Percent(100f));

        css.Rule(".adm-camera-pill")
           .FlexRow()
           .AlignCenter()
           .Gap(6f)
           .Padding(5f, 10f)
           .BorderRadius(999f)
           .Background(new ColorRgba(15, 23, 42, 168))
           .Color(token.ColorWhite)
           .FontSize(token.FontSizeXS)
           .WhiteSpaceNoWrap();

        css.Rule(".adm-camera-dot-live")
           .Width(8f)
           .Height(8f)
           .BorderRadius(4f)
           .Background(new ColorRgba(34, 197, 94, 255));

        css.Rule(".adm-camera-dot-idle")
           .Width(8f)
           .Height(8f)
           .BorderRadius(4f)
           .Background(new ColorRgba(148, 163, 184, 255));

        css.Rule(".adm-camera-center")
           .FlexRow()
           .JustifyCenter()
           .AlignCenter()
           .FlexGrow(1f)
           .Width(CssLength.Percent(100f));

        css.Rule(".adm-camera-reticle")
           .Width(88f)
           .Height(88f)
           .BorderRadius(14f)
           .BorderWidth(1.5f)
           .BorderColor(new ColorRgba(255, 255, 255, 140));

        css.Rule(".adm-camera-controls")
           .FlexRow()
           .JustifyContent(3)
           .AlignCenter()
           .Width(CssLength.Percent(100f))
           .Gap(8f);

        css.Rule(".adm-camera-btn")
           .FlexRow()
           .JustifyCenter()
           .AlignCenter()
           .Height(34f)
           .Padding(0f, 14f)
           .BorderRadius(17f)
           .BorderWidth(1f)
           .BorderColor(new ColorRgba(255, 255, 255, 56))
           .Background(new ColorRgba(15, 23, 42, 186))
           .Color(token.ColorWhite)
           .FontSize(token.FontSizeXS)
           .FontWeight(600)
           .WhiteSpaceNoWrap();

        css.Rule(".adm-camera-btn:active")
           .Scale(0.96f)
           .Background(new ColorRgba(30, 41, 59, 224));

        css.Rule(".adm-camera-shutter")
           .FlexRow()
           .JustifyCenter()
           .AlignCenter()
           .Height(36f)
           .Padding(0f, 18f)
           .BorderRadius(18f)
           .BorderWidth(1f)
           .BorderColor(new ColorRgba(255, 255, 255, 64))
           .Background(token.ColorPrimary)
           .Color(token.ColorWhite)
           .FontSize(token.FontSizeXS)
           .FontWeight(700)
           .WhiteSpaceNoWrap();

        css.Rule(".adm-camera-shutter:active")
           .Scale(0.96f)
           .Opacity(0.88f);
    }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var scheduler = ReactiveScheduler.Current;
        var initialSvc = ActiveService;
        _runningSig = new Signal<bool>(initialSvc?.IsRunning ?? false, scheduler);
        _facingSig = new Signal<CameraLensFacing>(initialSvc?.ActiveFacing ?? InitialFacing, scheduler);
        _torchSig = new Signal<CameraTorchMode>(initialSvc?.TorchMode ?? CameraTorchMode.Off, scheduler);
        _zoomSig = new Signal<float>(initialSvc?.ZoomRatio ?? 1f, scheduler);
        _statusSig = new Signal<string?>(null, scheduler);

        var root = Ui.Div("adm-camera-view", b =>
        {
            b.Image("adm-camera-surface")
             .Ref(node =>
             {
                 _surfaceNode = node;
                 if (!node.IsNone && MountedArena is { } arena && arena.IsAlive(node))
                 {
                     ConfigureAbsoluteFill(arena, node);
                     BindSurfaceToPipeline(arena);
                 }
             });

            b.Div("adm-camera-overlay", overlay =>
            {
                if (ShowHud)
                {
                    overlay.Div("adm-camera-topbar", top =>
                    {
                        top.Div("adm-camera-pill", badge =>
                        {
                            badge.Div("adm-camera-dot")
                                 .ClassWhen("adm-camera-dot-live", () => _runningSig?.Value == true)
                                 .ClassWhen("adm-camera-dot-idle", () => _runningSig?.Value != true);

                            badge.Text(() =>
                            {
                                var running = _runningSig?.Value == true;
                                var facing = _facingSig?.Value ?? InitialFacing;
                                var lens = facing == CameraLensFacing.Front ? "Front" : "Rear";
                                return running ? $"LIVE · {lens}" : $"PAUSED · {lens}";
                            });
                        });

                        top.Div("adm-camera-pill", zoomPill =>
                        {
                            zoomPill.Text(() =>
                            {
                                var msg = _statusSig?.Value;
                                if (!string.IsNullOrEmpty(msg))
                                {
                                    return msg;
                                }
                                var z = _zoomSig?.Value ?? 1f;
                                return string.Create(CultureInfo.InvariantCulture, $"{z:F1}x");
                            });
                        });
                    });

                    overlay.Div("adm-camera-center", center =>
                    {
                        center.Div("adm-camera-reticle");
                        OverlaySlot?.Invoke(center);
                    });

                    overlay.Div("adm-camera-controls", controls =>
                    {
                        controls.Button()
                            .Class("adm-camera-btn")
                            .OnClick(() =>
                            {
                                MobileHapticsAmbient.Trigger(MountedArena, MobileHapticFeedbackKind.Selection);
                                _ = SwitchLensAsync().AsTask();
                            })
                            .Child(Ui.Text("Flip"));

                        controls.Button()
                            .Class("adm-camera-btn")
                            .OnClick(() =>
                            {
                                MobileHapticsAmbient.Trigger(MountedArena, MobileHapticFeedbackKind.LightImpact);
                                if (_runningSig?.Value == true)
                                {
                                    StopPreview();
                                }
                                else
                                {
                                    _ = StartPreviewAsync().AsTask();
                                }
                            })
                            .Child(Ui.Text(() => _runningSig?.Value == true ? "Pause" : "Start"));

                        controls.Button()
                            .Class("adm-camera-shutter")
                            .OnClick(() =>
                            {
                                MobileHapticsAmbient.Trigger(MountedArena, MobileHapticFeedbackKind.MediumImpact);
                                _ = CaptureSnapshot();
                            })
                            .Child(Ui.Text("Snap"));

                        controls.Button()
                            .Class("adm-camera-btn")
                            .OnClick(() =>
                            {
                                MobileHapticsAmbient.Trigger(MountedArena, MobileHapticFeedbackKind.Selection);
                                var cur = _zoomSig?.Value ?? 1f;
                                var next = cur < 1.9f ? 2f : 1f;
                                _ = SetZoom(next);
                            })
                            .Child(Ui.Text(() => (_zoomSig?.Value ?? 1f) >= 1.9f ? "1x" : "2x"));

                        controls.Button()
                            .Class("adm-camera-btn")
                            .OnClick(() =>
                            {
                                MobileHapticsAmbient.Trigger(MountedArena, MobileHapticFeedbackKind.Selection);
                                _ = ToggleTorch();
                            })
                            .Child(Ui.Text(() => (_torchSig?.Value ?? CameraTorchMode.Off) == CameraTorchMode.On ? "Torch On" : "Torch"));
                    });
                }
                else
                {
                    OverlaySlot?.Invoke(overlay);
                }
            })
            .Ref(node =>
            {
                _hudOverlayNode = node;
                if (!node.IsNone && MountedArena is { } arena && arena.IsAlive(node))
                {
                    ConfigureAbsoluteFill(arena, node);
                }
            });
        })
        .StyleWhen(s =>
        {
            if (Width is { } w) s.Width(w);
            s.Height(Height);
            s.BorderRadius(BorderRadius);
        });

        if (EnablePinchZoom)
        {
            root.On(EventKind.PinchZoom, evt =>
            {
                if (ActiveService is { } svc && evt.ScaleDelta > 0f && float.IsFinite(evt.ScaleDelta))
                {
                    _ = SetZoom(svc.ZoomRatio * evt.ScaleDelta);
                    evt.PreventDefault();
                }
            });
        }

        return ConfigureRoot(root, defaultRole: SemanticsRole.Group, defaultNameGetter: () => "Live Camera Viewfinder");
    }

    /// <inheritdoc />
    protected override void OnRootMounted(NodeArena arena, NodeId rootNode, ref DisposableBag disposables)
    {
        if (arena.IsAlive(rootNode))
        {
            ref var rootExt = ref LayoutStyleTable.Edit(arena, rootNode);
            rootExt.Position = PositionType.Relative;
            rootExt.SetOverflow(OverflowMode.Hidden);
        }

        if (!_surfaceNode.IsNone && arena.IsAlive(_surfaceNode))
        {
            ConfigureAbsoluteFill(arena, _surfaceNode);
        }
        if (!_hudOverlayNode.IsNone && arena.IsAlive(_hudOverlayNode))
        {
            ConfigureAbsoluteFill(arena, _hudOverlayNode);
        }

        AttachService(arena);
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        DetachBoundService(stopIfOwned: StopOnUnmount);
        _boundPipeline = null;
        _surfaceNode = NodeId.None;
        _hudOverlayNode = NodeId.None;
        base.OnUnmounting();
        _runningSig = null;
        _facingSig = null;
        _torchSig = null;
        _zoomSig = null;
        _statusSig = null;
    }

    private void AttachService(NodeArena arena)
    {
        var resolved = _explicitService ?? MobileCameraPreviewAmbient.TryGet(arena);
        if (resolved is null || ReferenceEquals(_boundService, resolved))
        {
            BindSurfaceToPipeline(arena);
            return;
        }

        DetachBoundService(stopIfOwned: false);
        _boundService = resolved;
        if (OnFrame is not null)
        {
            resolved.FrameTap = OnFrame;
        }

        resolved.FrameArrived += OnServiceFrameArrived;
        resolved.PreviewError += OnServicePreviewError;
        BindSurfaceToPipeline(arena);
        RefreshReactiveSignals();

        if (AutoStart && !resolved.IsRunning)
        {
            _ = StartPreviewAsync().AsTask();
        }
        else if (resolved.FrameBuffer.HasFrame)
        {
            SyncLatestFrameOnUiThread();
        }
    }

    private void DetachBoundService(bool stopIfOwned)
    {
        if (_boundService is not { } svc)
        {
            return;
        }

        svc.FrameArrived -= OnServiceFrameArrived;
        svc.PreviewError -= OnServicePreviewError;
        if (ReferenceEquals(svc.FrameTap, OnFrame))
        {
            svc.FrameTap = null;
        }

        if (_boundPipeline is { } pipeline)
        {
            if (!_surfaceNode.IsNone && MountedArena is { } arena && arena.IsAlive(_surfaceNode))
            {
                pipeline.ClearNodeImage(_surfaceNode);
            }
            svc.FrameBuffer.DetachFromRegistry(pipeline.Images);
        }

        if (stopIfOwned && svc.IsRunning)
        {
            svc.Stop();
        }

        _boundService = null;
    }

    private void BindSurfaceToPipeline(NodeArena arena)
    {
        var pipeline = NodeImageBinding.TryGetPipeline(arena);
        _boundPipeline = pipeline;
        if (pipeline is null || _boundService is not { } svc || _surfaceNode.IsNone || !arena.IsAlive(_surfaceNode))
        {
            return;
        }

        _ = svc.FrameBuffer.SyncToRegistry(pipeline.Images);
        pipeline.SetNodeImage(_surfaceNode, svc.FrameBuffer.Key, Fit);
    }

    private void OnServiceFrameArrived() => DispatchToUi(_syncFrameOnUiAction);

    private void OnServicePreviewError(string message)
    {
        DispatchToUi(() =>
        {
            if (_statusSig is not null)
            {
                _statusSig.Value = message;
            }
            RefreshReactiveSignals();
            OnError?.Invoke(message);
        });
    }

    private void SyncLatestFrameOnUiThread()
    {
        var arena = MountedArena;
        if (arena is null || _surfaceNode.IsNone || !arena.IsAlive(_surfaceNode) || _boundService is not { } svc)
        {
            return;
        }

        var pipeline = _boundPipeline ??= NodeImageBinding.TryGetPipeline(arena);
        if (pipeline is null)
        {
            return;
        }

        if (svc.FrameBuffer.SyncToRegistry(pipeline.Images))
        {
            pipeline.SetNodeImage(_surfaceNode, svc.FrameBuffer.Key, Fit);
            arena.MarkDirty(_surfaceNode, DirtyFlags.Paint);
            pipeline.RequestFrame();
        }
    }

    private void RefreshReactiveSignals()
    {
        if (ActiveService is not { } svc)
        {
            return;
        }

        if (_runningSig is not null) _runningSig.Value = svc.IsRunning;
        if (_facingSig is not null) _facingSig.Value = svc.ActiveFacing;
        if (_torchSig is not null) _torchSig.Value = svc.TorchMode;
        if (_zoomSig is not null) _zoomSig.Value = svc.ZoomRatio;
    }

    private void DispatchToUi(Action action)
    {
        if (_boundPipeline is { } pipeline)
        {
            pipeline.PostToUiThread(action);
        }
        else
        {
            action();
        }
    }

    private static void ConfigureAbsoluteFill(NodeArena arena, NodeId node)
    {
        ref var ext = ref LayoutStyleTable.Edit(arena, node);
        ext.Position = PositionType.Absolute;
        ext.SetInset(
            LayoutLength.Px(0f),
            LayoutLength.Px(0f),
            LayoutLength.Px(0f),
            LayoutLength.Px(0f));
    }
}
