using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>
/// Ant Design keyboard-wedge &amp; <see cref="IBarcodeCameraProvider"/> barcode scanner input component
/// (<c>AntBarcodeScannerInput.wowui</c> + <c>AntBarcodeScannerInput.wowui.cs</c>).
/// </summary>
public partial class AntBarcodeScannerInput
{
    private Signal<string>? _draftSignal;
    private Signal<string>? _noticeSignal;
    private string _draftFallback = string.Empty;
    private string _noticeFallback = string.Empty;
    private string _preBurstValue = string.Empty;
    private BarcodeWedgeScannerController? _controller;
    private bool _draftSeeded;
    private bool _inCapturedTextInput;

    public NodeId InputNode { get; private set; } = NodeId.None;
    public NodeId CaptureNode { get; private set; } = NodeId.None;

    public BarcodeWedgeScannerController Scanner => EnsureController();
    public IReadOnlyList<BarcodeScanRecord> ScanHistory => Scanner.History;
    public bool IsCameraAvailable => CameraProvider is { IsAvailable: true };

    public string DraftValue
    {
        get => _draftSignal is not null ? _draftSignal.Value : _draftFallback;
        set
        {
            var next = value ?? string.Empty;
            var prev = _draftSignal is not null ? _draftSignal.Peek() : _draftFallback;
            _draftFallback = next;
            if (_draftSignal is not null) _draftSignal.Value = next;

            if (!_inCapturedTextInput)
            {
                _preBurstValue = next;
                if (MountedArena is { } a && !InputNode.IsNone && a.IsAlive(InputNode))
                {
                    a.SetText(InputNode, next);
                }
            }

            if (!string.Equals(prev, next, StringComparison.Ordinal))
            {
                OnValueChange?.Invoke(next);
            }
        }
    }

    internal string StatusNoticeText => _noticeSignal is not null ? _noticeSignal.Value : _noticeFallback;

    internal string StealthStatusText
        => Scanner.LastScan is { } last
            ? $"Scanner Active · Last: {last.Payload}"
            : (Enabled ? "Scanner Active" : "Scanner Paused");

    public async Task<BarcodeScanRecord?> TriggerCameraScanAsync(CancellationToken cancellationToken = default)
    {
        var scheduler = MountedArena is not null ? ReactiveScheduler.Current : null;
        var (ok, rec, err) = await EnsureController().ScanFromCameraAsync(CameraProvider, cancellationToken).ConfigureAwait(false);
        void Apply()
        {
            var msg = ok && rec is not null ? $"Camera scanned: {rec.Payload}" : (err ?? "Camera scanner unavailable.");
            _noticeFallback = msg;
            if (_noticeSignal is not null) _noticeSignal.Value = msg;
        }
        if (scheduler is not null) scheduler.PostToFrame(Apply);
        else Apply();
        return rec;
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        var scheduler = ReactiveScheduler.Current;
        if (!_draftSeeded)
        {
            _draftSeeded = true;
            _draftFallback = Value ?? string.Empty;
            _preBurstValue = _draftFallback;
        }
        _draftSignal = new Signal<string>(_draftFallback, scheduler);
        _noticeSignal = new Signal<string>(_noticeFallback, scheduler);
        disposables.Add(new ActionDisposable(() =>
        {
            _draftSignal = null;
            _noticeSignal = null;
        }));
        _ = EnsureController();
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        if (!HiddenCaptureOnly)
        {
            arena.AddEventListener(rootNode, EventKind.TextInput, HandleInputCaptureBeforeBind, useCapture: true);
            arena.AddEventListener(rootNode, EventKind.TextInput, HandleInputBubbleAfterBind, useCapture: false);
            disposables.Add(new ActionDisposable(() =>
            {
                if (arena.IsAlive(rootNode))
                {
                    arena.RemoveEventListener(rootNode, EventKind.TextInput, HandleInputCaptureBeforeBind, useCapture: true);
                    arena.RemoveEventListener(rootNode, EventKind.TextInput, HandleInputBubbleAfterBind, useCapture: false);
                }
            }));
        }

        disposables.Add(new ReactiveEffect(() =>
        {
            EnsureController().Options.Enabled = Enabled;
            SemanticsTree.SetSemantics(
                arena,
                rootNode,
                role: SemanticsRole.Group,
                name: string.IsNullOrEmpty(Placeholder) ? "Barcode Scanner Input" : Placeholder,
                value: Scanner.LastScan?.Payload ?? DraftValue,
                isEnabled: Enabled);
        }, scheduler));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    private NodeId _attachedHiddenScopeRoot = NodeId.None;

    protected override void OnMounted()
    {
        base.OnMounted();
        SyncHiddenCaptureListener();
        if (HiddenCaptureOnly)
        {
            // Re-verify top ancestor on the next frame in case this component was mounted inside an enclosing parent Build()
            // before the parent's RootNode was attached to the window root.
            ReactiveScheduler.Current.PostToFrame(SyncHiddenCaptureListener);
        }
    }

    private void SyncHiddenCaptureListener()
    {
        if (MountedArena is not { } arena) return;
        var desiredRoot = HiddenCaptureOnly && !RootNode.IsNone && arena.IsAlive(RootNode)
            ? FindTopAncestor(arena, RootNode)
            : NodeId.None;

        if (_attachedHiddenScopeRoot == desiredRoot) return;

        if (!_attachedHiddenScopeRoot.IsNone && arena.IsAlive(_attachedHiddenScopeRoot))
        {
            arena.RemoveEventListener(_attachedHiddenScopeRoot, EventKind.TextInput, HandleAmbientTextInput, useCapture: true);
            arena.RemoveEventListener(_attachedHiddenScopeRoot, EventKind.KeyDown, HandleKeyDown, useCapture: true);
        }

        _attachedHiddenScopeRoot = desiredRoot;
        if (!desiredRoot.IsNone && arena.IsAlive(desiredRoot))
        {
            arena.AddEventListener(desiredRoot, EventKind.TextInput, HandleAmbientTextInput, useCapture: true);
            arena.AddEventListener(desiredRoot, EventKind.KeyDown, HandleKeyDown, useCapture: true);
        }
    }

    protected override void OnUnmounting()
    {
        if (!_attachedHiddenScopeRoot.IsNone && MountedArena is { } arena && arena.IsAlive(_attachedHiddenScopeRoot))
        {
            arena.RemoveEventListener(_attachedHiddenScopeRoot, EventKind.TextInput, HandleAmbientTextInput, useCapture: true);
            arena.RemoveEventListener(_attachedHiddenScopeRoot, EventKind.KeyDown, HandleKeyDown, useCapture: true);
        }
        _attachedHiddenScopeRoot = NodeId.None;
        base.OnUnmounting();
    }

    protected override void RegisterOwnStyleSheet(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config)
    {
        var patch = config?.ComponentOverrides.Input ?? default;
        var token = InputToken.FromAlias(theme.Alias, in patch);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patch.GetHash());
    }

    private BarcodeWedgeScannerController EnsureController()
    {
        if (_controller is not null)
        {
            _controller.Options.Enabled = Enabled;
            return _controller;
        }

        var ctrl = new BarcodeWedgeScannerController(WedgeOptions ?? new BarcodeWedgeOptions(), TimeProvider);
        ctrl.Options.Enabled = Enabled;
        ctrl.ScanCompleted += rec =>
        {
            var msg = $"Scanned: {rec.Payload}";
            _noticeFallback = msg;
            if (_noticeSignal is not null) _noticeSignal.Value = msg;
            if (ClearInputOnWedgeScan && rec.Source == BarcodeScanSource.KeyboardWedge)
            {
                var prev = _draftSignal is not null ? _draftSignal.Peek() : _draftFallback;
                _draftFallback = _preBurstValue;
                if (_draftSignal is not null) _draftSignal.Value = _preBurstValue;
                if (MountedArena is { } a && !InputNode.IsNone && a.IsAlive(InputNode))
                {
                    a.SetText(InputNode, _preBurstValue);
                }
                if (!string.Equals(prev, _preBurstValue, StringComparison.Ordinal))
                {
                    OnValueChange?.Invoke(_preBurstValue);
                }
            }
            OnScanCompleted?.Invoke(rec);
        };
        ctrl.ScanRejected += reason =>
        {
            _noticeFallback = reason;
            if (_noticeSignal is not null) _noticeSignal.Value = reason;
            OnScanRejected?.Invoke(reason);
        };
        _controller = ctrl;
        return ctrl;
    }

    private void HandleDirectTextInput(RoutedEvent evt)
    {
        if (!Enabled || string.IsNullOrEmpty(evt.Text)) return;
        EnsureController().FeedText(evt.Text);
    }

    private void HandleInputCaptureBeforeBind(RoutedEvent evt)
    {
        if (!Enabled || string.IsNullOrEmpty(evt.Text)) return;
        _inCapturedTextInput = true;
        var ctrl = EnsureController();
        if (!ctrl.WillContinueBurstOnNextChar())
        {
            _preBurstValue = _draftFallback;
        }
        ctrl.FeedText(evt.Text);
    }

    private void HandleInputBubbleAfterBind(RoutedEvent evt)
    {
        _ = evt;
        _inCapturedTextInput = false;
    }

    private void HandleAmbientTextInput(RoutedEvent evt)
    {
        if (!Enabled || evt.Target == CaptureNode || string.IsNullOrEmpty(evt.Text)) return;
        EnsureController().FeedText(evt.Text);
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        if (!Enabled) return;
        if (EnsureController().ProcessKeyDown((VirtualKey)evt.KeyCode, out _))
        {
            evt.PreventDefault();
            evt.StopPropagation();
        }
    }

    private void HandleCameraClick(RoutedEvent evt)
    {
        _ = evt;
        _ = TriggerCameraScanAsync();
    }

    private static NodeId FindTopAncestor(NodeArena arena, NodeId node)
    {
        var cur = node;
        while (true)
        {
            var p = arena.GetTopology(cur).Parent;
            if (p.IsNone || !arena.IsAlive(p)) return cur;
            cur = p;
        }
    }
}
