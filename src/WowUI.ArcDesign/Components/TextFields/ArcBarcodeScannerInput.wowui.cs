using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Keyboard-wedge (HID barcode scanner) and pluggable <see cref="IBarcodeCameraProvider"/> input component
/// (<c>ArcBarcodeScannerInput.wowui</c> + <c>ArcBarcodeScannerInput.wowui.cs</c>).
/// Operates either as a visible collaborative input box (preserving normal human typing) or as a hidden
/// container-wide wedge capture listener.
/// </summary>
public partial class ArcBarcodeScannerInput
{
    private readonly ArcScopedState<string> _draft = new(string.Empty);
    private readonly ArcScopedState<string> _statusNotice = new(string.Empty);
    private BarcodeWedgeScannerController? _controller;
    private string _preBurstValue = string.Empty;
    private bool _draftSeeded;
    private bool _inCapturedTextInput;

    public NodeId InputNode { get; private set; } = NodeId.None;
    public NodeId CaptureNode { get; private set; } = NodeId.None;

    /// <summary>Underlying <see cref="BarcodeWedgeScannerController"/> managing burst timing, validation, and scan history.</summary>
    public BarcodeWedgeScannerController Scanner => EnsureController();

    /// <summary>Chronological history of accepted barcode scans.</summary>
    public IReadOnlyList<BarcodeScanRecord> ScanHistory => Scanner.History;

    /// <summary>True when a usable <see cref="IBarcodeCameraProvider"/> is injected.</summary>
    public bool IsCameraAvailable => CameraProvider is { IsAvailable: true };

    public string DraftValue
    {
        get => _draft.Value;
        set
        {
            var next = value ?? string.Empty;
            var prev = _draft.Peek();
            _draft.Value = next;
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

    internal bool ShowPlaceholderText => string.IsNullOrEmpty(DraftValue) && !string.IsNullOrEmpty(Placeholder);
    internal string StatusNoticeText => _statusNotice.Value;

    internal string StealthStatusText
        => Scanner.LastScan is { } last
            ? $"Scanner Active · Last: {last.Payload}"
            : (Enabled ? "Scanner Active" : "Scanner Paused");

    /// <summary>Triggers a single scan from <see cref="CameraProvider"/> (reporting a clear diagnostic notice if unconfigured).</summary>
    public async Task<BarcodeScanRecord?> TriggerCameraScanAsync(CancellationToken cancellationToken = default)
    {
        var scheduler = MountedArena is not null ? ReactiveScheduler.Current : null;
        var (ok, rec, err) = await EnsureController().ScanFromCameraAsync(CameraProvider, cancellationToken).ConfigureAwait(false);
        void Apply()
        {
            _statusNotice.Value = ok && rec is not null
                ? $"Camera scanned: {rec.Payload}"
                : (err ?? "Camera scanner unavailable.");
        }
        if (scheduler is not null) scheduler.PostToFrame(Apply);
        else Apply();
        return rec;
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        var scheduler = ReactiveScheduler.Current;
        _draft.Attach(ref disposables, scheduler);
        _statusNotice.Attach(ref disposables, scheduler);
        if (!_draftSeeded)
        {
            _draftSeeded = true;
            _draft.Value = Value ?? string.Empty;
            _preBurstValue = _draft.Peek();
        }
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
            SyncSemantics(arena, rootNode);
        }, scheduler));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void OnMounted()
    {
        base.OnMounted();
        if (HiddenCaptureOnly && MountedArena is { } arena && !RootNode.IsNone && arena.IsAlive(RootNode))
        {
            var scopeRoot = FindTopAncestor(arena, RootNode);
            arena.AddEventListener(scopeRoot, EventKind.TextInput, HandleAmbientTextInput, useCapture: true);
            arena.AddEventListener(scopeRoot, EventKind.KeyDown, HandleKeyDown, useCapture: true);
            AddDisposable(new ActionDisposable(() =>
            {
                if (arena.IsAlive(scopeRoot))
                {
                    arena.RemoveEventListener(scopeRoot, EventKind.TextInput, HandleAmbientTextInput, useCapture: true);
                    arena.RemoveEventListener(scopeRoot, EventKind.KeyDown, HandleKeyDown, useCapture: true);
                }
            }));
        }
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var global = ResolveArcToken(in theme, config, out var patchHash);
        var fieldToken = ArcFieldToken.FromGlobal(in global);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in fieldToken, cache, patchHash);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        if (rootNode.IsNone || !arena.IsAlive(rootNode)) return;
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: string.IsNullOrWhiteSpace(AriaLabel) ? "Barcode Scanner Input" : AriaLabel!,
            value: Scanner.LastScan?.Payload ?? DraftValue,
            isEnabled: Enabled);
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
            _statusNotice.Value = $"Scanned: {rec.Payload}";
            if (ClearInputOnWedgeScan && rec.Source == BarcodeScanSource.KeyboardWedge)
            {
                _draft.Value = _preBurstValue;
                if (MountedArena is { } a && !InputNode.IsNone && a.IsAlive(InputNode))
                {
                    a.SetText(InputNode, _preBurstValue);
                }
            }
            OnScanCompleted?.Invoke(rec);
        };
        ctrl.ScanRejected += reason =>
        {
            _statusNotice.Value = reason;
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
            _preBurstValue = _draft.Peek();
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
        var key = (VirtualKey)evt.KeyCode;
        if (EnsureController().ProcessKeyDown(key, out _))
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
