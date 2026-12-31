#if IOS
#pragma warning disable CA1422 // Compatibility across iOS 15..27 SDKs (TraitCollectionDidChange)
using System.Diagnostics.CodeAnalysis;
using CoreGraphics;
using Foundation;
using UIKit;
using WowUI.Platform.Abstractions;
using WowUI.Platform.Mobile;
using WowUI.Platform.Mobile.Ios;
using WowUI.Rendering.Abstractions;

namespace WowUI.Mobile.Ios;

/// <summary>
/// Framework <see cref="UIViewController"/> hosting <see cref="WowUiIosMetalView"/>, <see cref="IosSurfaceHost"/>,
/// and <see cref="WowUIMobileSession"/>. Manages 0x0-guarded <c>CAMetalLayer</c> attachment on first valid layout,
/// safe-area and net virtual-keyboard inset tracking, orientation and Retina scale updates, status bar contrast,
/// memory-warning cache trimming, batched multi-touch routing, left-edge back swipe, and coalesced main-thread rendering.
/// </summary>
[SuppressMessage("Design", "CA1010:Generic interface should also be implemented", Justification = "UIViewController inherits non-generic IEnumerable in .NET iOS SDK.")]
public sealed class WowUiIosViewController : UIViewController
{
    private readonly MobilePlatformHost _platformHost;
    private readonly IosSurfaceHost _iosHost;
    private readonly WowUIMobileSession _session;
    private readonly float _initialScale;
    private readonly Action<string, FrameMetrics>? _onFrameRendered;
    private readonly Action? _onViewDidAppear;
    private readonly Action<double> _displayLinkCallback;
    private readonly Action _caretBlinkUiAction;
    private readonly global::System.Threading.Timer _caretBlinkTimer;

    private WowUiIosMetalView? _metalView;
    private NSObject? _keyboardChangeObserver;
    private NSObject? _keyboardHideObserver;
    private bool _surfaceAttached;
    private readonly MobileRenderRequestGate _renderGate = new();
    private bool _suppressRenderRequests;
    private int _renderPending;
    private int _vsyncFrameScheduled;
    private int _touchMoveVsyncPending;
    private double _lastDisplayLinkSeconds;
    private bool _disposed;

    /// <summary>
    /// Creates a new WowUI iOS view controller bound to <paramref name="platformHost"/>,
    /// <paramref name="iosHost"/>, and <paramref name="session"/>.
    /// </summary>
    public WowUiIosViewController(
        MobilePlatformHost platformHost,
        IosSurfaceHost iosHost,
        WowUIMobileSession session,
        float initialScale,
        Action<string, FrameMetrics>? onFrameRendered = null,
        Action? onViewDidAppear = null)
    {
        ArgumentNullException.ThrowIfNull(platformHost);
        ArgumentNullException.ThrowIfNull(iosHost);
        ArgumentNullException.ThrowIfNull(session);

        _platformHost = platformHost;
        _iosHost = iosHost;
        _session = session;
        _initialScale = float.IsFinite(initialScale) && initialScale > 0f ? initialScale : 3f;
        _onFrameRendered = onFrameRendered;
        _onViewDidAppear = onViewDidAppear;
        _displayLinkCallback = OnDisplayLinkVsync;
        _caretBlinkUiAction = ExecuteCaretBlinkOnMainThread;
        _caretBlinkTimer = new global::System.Threading.Timer(
            static state =>
            {
                var self = (WowUiIosViewController)state!;
                if (!self._disposed)
                {
                    NSRunLoop.Main.BeginInvokeOnMainThread(self._caretBlinkUiAction);
                }
            },
            state: this,
            dueTime: global::System.Threading.Timeout.Infinite,
            period: global::System.Threading.Timeout.Infinite);

        _session.DarkThemeChanged += OnSessionDarkThemeChanged;
        _session.SystemBarsAppearanceChanged += OnSessionSystemBarsAppearanceChanged;
        _session.BackStateChanged += OnSessionBackStateChanged;
        _session.RenderRequested += OnSessionRenderRequested;
    }

    /// <summary>Underlying <see cref="WowUiIosMetalView"/> once <see cref="LoadView"/> has executed.</summary>
    public WowUiIosMetalView? MetalView => _metalView;

    /// <summary>True once <see cref="IosSurfaceHost.AttachMetalView"/> succeeded with non-zero view bounds.</summary>
    public bool IsSurfaceAttached => _surfaceAttached;

    private bool IsForegroundActive =>
        !_disposed
        && _surfaceAttached
        && _platformHost.SurfaceState == SurfaceState.Active
        && _platformHost.AppLifecycleState is not (MobileAppLifecycleState.Paused
            or MobileAppLifecycleState.Stopped
            or MobileAppLifecycleState.Destroyed);

    /// <inheritdoc />
    public override void LoadView()
    {
        _metalView = new WowUiIosMetalView(
            _iosHost.ImeBridge,
            onTouches: OnTouchesReceived,
            onInputDelivered: OnInputDelivered,
            onBackSwipe: OnBackSwipe,
            accessibilityBridge: _iosHost.AccessibilityBridge,
            onBackSwipeProgress: (phase, progress) => _ = HandleInteractiveBackProgress(phase, progress))
        {
            ContentScaleFactor = _initialScale,
            IsBackSwipeEnabled = _session.CanHandleBack
        };
        View = _metalView;
    }

    /// <inheritdoc />
    public override void ViewDidLoad()
    {
        base.ViewDidLoad();
        _keyboardChangeObserver = UIKeyboard.Notifications.ObserveWillChangeFrame(OnKeyboardWillChangeFrame);
        _keyboardHideObserver = UIKeyboard.Notifications.ObserveWillHide(OnKeyboardWillHide);
        SyncDynamicTypeFontScale();
    }

    /// <inheritdoc />
    public override void ViewDidLayoutSubviews()
    {
        base.ViewDidLayoutSubviews();
        if (_disposed || _metalView is null)
        {
            return;
        }

        var bounds = _metalView.Bounds;
        if (bounds.Width <= 0 || bounds.Height <= 0)
        {
            return;
        }

        var scale = ResolveEffectiveScale(_metalView);
        if (!_surfaceAttached)
        {
            AttachSurfaceIfValid(_metalView, bounds, scale);
            return;
        }

        var physW = (int)MathF.Round((float)bounds.Width * scale);
        var physH = (int)MathF.Round((float)bounds.Height * scale);
        if (physW <= 0 || physH <= 0)
        {
            return;
        }

        _platformHost.OnSurfaceChanged(physW, physH, scale);
        UpdateSafeAreaFromView();
        if (IsForegroundActive)
        {
            _ = RenderAndFlush("Layout", forceRender: true);
        }
    }

    /// <inheritdoc />
    public override void ViewDidAppear(bool animated)
    {
        base.ViewDidAppear(animated);
        if (_disposed || _metalView is null)
        {
            return;
        }

        SyncThemeAppearance(_session.IsDarkTheme);
        SyncOrientationFromScene();
        SyncDynamicTypeFontScale();

        var bounds = _metalView.Bounds;
        if (!_surfaceAttached && bounds.Width > 0 && bounds.Height > 0)
        {
            AttachSurfaceIfValid(_metalView, bounds, ResolveEffectiveScale(_metalView));
        }
        else
        {
            UpdateSafeAreaFromView();
            if (IsForegroundActive)
            {
                _ = RenderAndFlush("ViewDidAppear", forceRender: true);
            }
        }

        _onViewDidAppear?.Invoke();
    }

    /// <inheritdoc />
    public override void ViewWillDisappear(bool animated)
    {
        CancelCaretBlink();
        base.ViewWillDisappear(animated);
    }

    /// <inheritdoc />
    public override void ViewSafeAreaInsetsDidChange()
    {
        base.ViewSafeAreaInsetsDidChange();
        if (_disposed || _metalView is null)
        {
            return;
        }

        UpdateSafeAreaFromView();
        if (IsForegroundActive)
        {
            _ = RenderAndFlush("SafeAreaChanged", forceRender: true);
        }
    }

    /// <inheritdoc />
    public override void ViewWillTransitionToSize(CGSize toSize, IUIViewControllerTransitionCoordinator coordinator)
    {
        base.ViewWillTransitionToSize(toSize, coordinator);
        if (_disposed)
        {
            return;
        }

        UpdateOrientationForTargetSize(toSize);
        _ = coordinator?.AnimateAlongsideTransition(
            static _ => { },
            transitionContext =>
            {
                _ = transitionContext;
                if (_disposed)
                {
                    return;
                }

                SyncOrientationFromScene();
                UpdateSafeAreaFromView();
                if (IsForegroundActive)
                {
                    _ = RenderAndFlush("OrientationChanged", forceRender: true);
                }
            });
    }

    /// <inheritdoc />
    public override void TraitCollectionDidChange(UITraitCollection? previousTraitCollection)
    {
        base.TraitCollectionDidChange(previousTraitCollection);
        if (_disposed)
        {
            return;
        }

        SyncDynamicTypeFontScale();

        var currentScale = (float)TraitCollection.DisplayScale;
        var previousScale = previousTraitCollection is not null ? (float)previousTraitCollection.DisplayScale : 0f;
        if (currentScale > 0f && MathF.Abs(currentScale - previousScale) > 0.01f)
        {
            if (_metalView is not null)
            {
                _metalView.ContentScaleFactor = currentScale;
            }

            if (_surfaceAttached)
            {
                _iosHost.OnRetinaScaleChanged(currentScale);
                if (IsForegroundActive)
                {
                    _ = RenderAndFlush("DisplayScaleChanged", forceRender: true);
                }
            }
        }
    }

    /// <inheritdoc />
    public override UIStatusBarStyle PreferredStatusBarStyle()
        => _session.ResolvedSystemBars.UseLightStatusBarIcons
            ? UIStatusBarStyle.LightContent
            : UIStatusBarStyle.DarkContent;

    /// <inheritdoc />
    public override bool PrefersHomeIndicatorAutoHidden
        => !_disposed && _session.ResolvedSystemBars.AutoHideHomeIndicator;

    /// <inheritdoc />
    public override UIRectEdge PreferredScreenEdgesDeferringSystemGestures
        => !_disposed && _session.ResolvedSystemBars.DeferSystemEdgeGestures
            ? UIRectEdge.All
            : UIRectEdge.None;

    /// <inheritdoc />
    public override void DidReceiveMemoryWarning()
    {
        base.DidReceiveMemoryWarning();
        if (_disposed)
        {
            return;
        }

        _session.Backend.TrimMemory(clearDisplayListCaches: true, clearTextures: false);
    }

    /// <summary>Synchronizes the iOS status bar style and window <see cref="UIUserInterfaceStyle"/> with <paramref name="isDark"/>.</summary>
    public void SyncThemeAppearance(bool isDark)
    {
        if (_disposed)
        {
            return;
        }

        void Apply()
        {
            if (_disposed)
            {
                return;
            }

            SetNeedsStatusBarAppearanceUpdate();
            SetNeedsUpdateOfHomeIndicatorAutoHidden();
            SetNeedsUpdateOfScreenEdgesDeferringSystemGestures();
            if (View?.Window is { } window)
            {
                window.OverrideUserInterfaceStyle = isDark
                    ? UIUserInterfaceStyle.Dark
                    : UIUserInterfaceStyle.Light;
            }
        }

        if (NSThread.IsMain)
        {
            Apply();
        }
        else
        {
            NSRunLoop.Main.BeginInvokeOnMainThread(Apply);
        }
    }

    /// <summary>Schedules at most one coalesced main-thread render pass via <see cref="NSRunLoop.Main"/>.</summary>
    public void ScheduleCoalescedRender(string reason = "Scheduled")
    {
        if (_disposed || !IsForegroundActive)
        {
            return;
        }

        if (Interlocked.Exchange(ref _renderPending, 1) != 0)
        {
            return;
        }

        NSRunLoop.Main.BeginInvokeOnMainThread(() =>
        {
            Volatile.Write(ref _renderPending, 0);
            if (IsForegroundActive && !ScheduleDisplayLinkFrameIfAvailable())
            {
                _ = RenderAndFlush(reason, forceRender: false);
            }
        });
    }

    /// <summary>
    /// Renders one WowUI frame and flushes the Impeller Metal backend if the surface is attached and the app is foregrounded.
    /// </summary>
    public FrameMetrics RenderAndFlush(string reason, bool forceRender = false)
        => RenderAndFlushWithDelta(reason, forceRender, deltaMs: 16.0, waitForGpuFlush: true);

    private FrameMetrics RenderAndFlushWithDelta(string reason, bool forceRender, double deltaMs, bool waitForGpuFlush = true)
    {
        if (_disposed || !IsForegroundActive || !_renderGate.TryEnter())
        {
            return default;
        }

        try
        {
            var frame = deltaMs < 0.0
                ? _session.RenderCaretBlinkFrame()
                : _session.RenderFrame(forceRender, deltaMs);
            if (!frame.Skipped)
            {
                if (waitForGpuFlush)
                {
                    _session.Backend.Flush();
                }

                _metalView?.SyncAccessibilityElementsIfActive();
                _onFrameRendered?.Invoke(reason, frame);
            }
            return frame;
        }
        finally
        {
            var deferredRequest = _renderGate.ExitAndConsumeDeferred();
            if (IsForegroundActive)
            {
                if (deferredRequest)
                {
                    // RequestRender() raised during this pass (e.g. from the frame-rendered callback) would otherwise be lost until the next input.
                    ScheduleDeferredRender();
                }
                else if (_session.Scheduler.HasPendingFrameActions)
                {
                    ScheduleCoalescedRender("PendingFrameActions");
                }
            }
            EnsureContinuousVsyncIfNeeded();
            ScheduleCaretBlinkIfNeeded();
        }
    }

    private void ScheduleDeferredRender()
    {
        if (!ScheduleDisplayLinkFrameIfAvailable())
        {
            ScheduleCoalescedRender("DeferredRenderRequested");
        }
    }

    private void EnsureContinuousVsyncIfNeeded()
    {
        if (_session.NeedsContinuousFrames
            || Volatile.Read(ref _touchMoveVsyncPending) != 0)
        {
            _ = ScheduleDisplayLinkFrameIfAvailable();
        }
    }

    private void ScheduleCaretBlinkIfNeeded()
    {
        if (_disposed
            || !IsForegroundActive
            || _session.NeedsContinuousFrames
            || Volatile.Read(ref _touchMoveVsyncPending) != 0)
        {
            CancelCaretBlink();
            return;
        }

        var delayMs = _session.NextCaretBlinkDelayMs;
        if (delayMs is null)
        {
            CancelCaretBlink();
            return;
        }

        var clampedMs = Math.Clamp((int)Math.Ceiling(delayMs.Value), 16, 2000);
        try
        {
            _caretBlinkTimer.Change(clampedMs, global::System.Threading.Timeout.Infinite);
        }
        catch (ObjectDisposedException)
        {
            // Ignore benign race during view controller teardown.
        }
    }

    private void CancelCaretBlink()
    {
        try
        {
            _caretBlinkTimer.Change(global::System.Threading.Timeout.Infinite, global::System.Threading.Timeout.Infinite);
        }
        catch (ObjectDisposedException)
        {
            // Ignore benign race during view controller teardown.
        }
    }

    private void ExecuteCaretBlinkOnMainThread()
    {
        if (_disposed || _renderGate.IsRendering || !IsForegroundActive)
        {
            CancelCaretBlink();
            return;
        }

        _ = RenderAndFlushWithDelta("CaretBlink", forceRender: false, deltaMs: -1.0, waitForGpuFlush: true);
    }

    private bool ScheduleDisplayLinkFrameIfAvailable()
    {
        if (!IsForegroundActive || _iosHost.DisplayLink.IsPaused)
        {
            return false;
        }

        if (Interlocked.CompareExchange(ref _vsyncFrameScheduled, 1, 0) != 0)
        {
            return true;
        }

        try
        {
            _iosHost.DisplayLink.RequestNextFrame(_displayLinkCallback);
            return true;
        }
        catch
        {
            Volatile.Write(ref _vsyncFrameScheduled, 0);
            throw;
        }
    }

    private void OnDisplayLinkVsync(double timestampSeconds)
    {
        Volatile.Write(ref _vsyncFrameScheduled, 0);
        if (!IsForegroundActive)
        {
            _lastDisplayLinkSeconds = 0.0;
            Volatile.Write(ref _touchMoveVsyncPending, 0);
            return;
        }

        var hadTouchMove = Interlocked.Exchange(ref _touchMoveVsyncPending, 0) != 0;
        var rawDeltaMs = _lastDisplayLinkSeconds > 0.0 && timestampSeconds > _lastDisplayLinkSeconds
            ? (timestampSeconds - _lastDisplayLinkSeconds) * 1000.0
            : 0.0;
        var deltaMs = rawDeltaMs is > 0.0 and <= 250.0
            ? Math.Clamp(rawDeltaMs, 4.0, 50.0)
            : _iosHost.DisplayLink.TargetFrameIntervalMs;
        _lastDisplayLinkSeconds = timestampSeconds;

        _ = RenderAndFlushWithDelta(
            hadTouchMove ? "TouchMoveDisplayLink" : "DisplayLink",
            forceRender: false,
            deltaMs,
            waitForGpuFlush: false);

        if (IsForegroundActive
            && (_session.NeedsContinuousFrames
                || Volatile.Read(ref _touchMoveVsyncPending) != 0
                || Volatile.Read(ref _vsyncFrameScheduled) != 0))
        {
            EnsureContinuousVsyncIfNeeded();
        }
        else
        {
            _lastDisplayLinkSeconds = 0.0;
        }
    }

    private void AttachSurfaceIfValid(WowUiIosMetalView metalView, CGRect bounds, float scale)
    {
        if (_surfaceAttached || bounds.Width <= 0 || bounds.Height <= 0)
        {
            return;
        }

        metalView.ContentScaleFactor = scale;
        _iosHost.AttachMetalView(
            metalView.Handle.Handle,
            metalView.MetalLayer.Handle.Handle,
            (float)bounds.Width,
            (float)bounds.Height,
            scale);

        if (_iosHost.SurfaceState != SurfaceState.Active)
        {
            return;
        }

        _surfaceAttached = true;
        UpdateSafeAreaFromView();
        SyncOrientationFromScene();
        SyncThemeAppearance(_session.IsDarkTheme);

        if (IsForegroundActive)
        {
            _ = RenderAndFlush("AttachMetalView", forceRender: true);
        }
    }

    private void UpdateSafeAreaFromView()
    {
        if (_disposed || _metalView is null)
        {
            return;
        }

        var insets = _metalView.SafeAreaInsets;
        _iosHost.SafeAreaObserver.UpdateHardwareSafeArea(
            new IosUiEdgeInsets(insets.Top, insets.Left, insets.Bottom, insets.Right));
    }

    private void SyncOrientationFromScene()
    {
        if (_disposed)
        {
            return;
        }

        if (View?.Window?.WindowScene is { } windowScene)
        {
            var mapped = MapInterfaceOrientation(windowScene.InterfaceOrientation);
            if (mapped.HasValue)
            {
                _iosHost.SetOrientation(mapped.Value);
                return;
            }
        }

        if (_metalView is { Bounds: var bounds } && bounds.Width > 0 && bounds.Height > 0)
        {
            _iosHost.SetOrientation(bounds.Width > bounds.Height ? MobileOrientation.LandscapeLeft : MobileOrientation.Portrait);
        }
    }

    private void UpdateOrientationForTargetSize(CGSize toSize)
    {
        if (toSize.Width <= 0 || toSize.Height <= 0)
        {
            return;
        }

        var isLandscape = toSize.Width > toSize.Height;
        if (View?.Window?.WindowScene is { } windowScene)
        {
            var sceneOrientation = MapInterfaceOrientation(windowScene.InterfaceOrientation);
            if (sceneOrientation.HasValue)
            {
                var sceneIsLandscape = sceneOrientation.Value is MobileOrientation.LandscapeLeft or MobileOrientation.LandscapeRight;
                if (sceneIsLandscape == isLandscape)
                {
                    _iosHost.SetOrientation(sceneOrientation.Value);
                    return;
                }
            }
        }

        _iosHost.SetOrientation(isLandscape ? MobileOrientation.LandscapeLeft : MobileOrientation.Portrait);
    }

    private void OnKeyboardWillChangeFrame(object? sender, UIKeyboardEventArgs args)
    {
        if (_disposed || View is null)
        {
            return;
        }

        var bounds = View.Bounds;
        if (bounds.Height <= 0)
        {
            return;
        }

        var localEnd = View.ConvertRectFromView(args.FrameEnd, null);
        var rect = new IosCgRect(localEnd.X, localEnd.Y, localEnd.Width, localEnd.Height);
        _iosHost.SafeAreaObserver.OnKeyboardWillChangeFrame(
            rect,
            bounds.Height,
            args.AnimationDuration * 1000.0,
            subtractBottomSafeArea: true);

        if (IsForegroundActive)
        {
            _ = RenderAndFlush("KeyboardWillChangeFrame", forceRender: true);
        }
    }

    private void OnKeyboardWillHide(object? sender, UIKeyboardEventArgs args)
    {
        if (_disposed)
        {
            return;
        }

        _iosHost.SafeAreaObserver.OnKeyboardWillHide(args.AnimationDuration * 1000.0);
        if (IsForegroundActive)
        {
            _ = RenderAndFlush("KeyboardWillHide", forceRender: true);
        }
    }

    private void OnTouchesReceived(ReadOnlySpan<TouchPoint> touches, double timestampMs)
    {
        if (_disposed || touches.IsEmpty)
        {
            return;
        }

        var isMoveOnly = true;
        for (var i = 0; i < touches.Length; i++)
        {
            if (touches[i].Phase != TouchPhase.Moved)
            {
                isMoveOnly = false;
                break;
            }
        }

        _suppressRenderRequests = true;
        try
        {
            _session.DispatchTouches(touches, timestampMs);
        }
        finally
        {
            _suppressRenderRequests = false;
        }

        if (IsForegroundActive)
        {
            if (isMoveOnly)
            {
                Interlocked.Exchange(ref _touchMoveVsyncPending, 1);
                if (!ScheduleDisplayLinkFrameIfAvailable())
                {
                    Interlocked.Exchange(ref _touchMoveVsyncPending, 0);
                    ScheduleCoalescedRender("TouchMove");
                }
            }
            else if (_session.IsFlingActive && ScheduleDisplayLinkFrameIfAvailable())
            {
                Interlocked.Exchange(ref _touchMoveVsyncPending, 0);
            }
            else
            {
                Interlocked.Exchange(ref _touchMoveVsyncPending, 0);
                _ = RenderAndFlush("Touch", forceRender: true);
            }

            EnsureContinuousVsyncIfNeeded();
        }
    }

    private void OnInputDelivered()
    {
        if (!_disposed)
        {
            ScheduleCoalescedRender("InputDelivered");
        }
    }

    private bool OnBackSwipe()
    {
        if (_disposed)
        {
            return false;
        }

        var handled = _session.HandleBackNavigation();
        if (handled && IsForegroundActive)
        {
            _ = RenderAndFlush("BackSwipe", forceRender: true);
        }

        return handled;
    }

    /// <summary>
    /// Drives interactive edge-swipe back preview progress (<paramref name="phase"/> = Began / Moved / Ended / Cancelled)
    /// on the hosted <see cref="WowUIMobileSession"/> at 60/120Hz ProMotion <c>CADisplayLink</c> cadence.
    /// </summary>
    public bool HandleInteractiveBackProgress(
        TouchPhase phase,
        float progress01,
        bool commitOnEnd = true,
        bool fromRightEdge = false)
    {
        if (_disposed)
        {
            return false;
        }

        switch (phase)
        {
            case TouchPhase.Began:
            {
                bool started;
                _suppressRenderRequests = true;
                try
                {
                    started = _session.BeginInteractiveBack(fromRightEdge);
                    if (started && progress01 > 0f)
                    {
                        _session.UpdateInteractiveBack(progress01);
                    }
                }
                finally
                {
                    _suppressRenderRequests = false;
                }

                if (started && IsForegroundActive)
                {
                    Interlocked.Exchange(ref _touchMoveVsyncPending, 1);
                    if (!ScheduleDisplayLinkFrameIfAvailable())
                    {
                        Interlocked.Exchange(ref _touchMoveVsyncPending, 0);
                        ScheduleCoalescedRender("InteractiveBackBegan");
                    }
                }

                return started;
            }

            case TouchPhase.Moved:
            case TouchPhase.Stationary:
            {
                _suppressRenderRequests = true;
                try
                {
                    if (!_session.IsInteractiveBackActive && !_session.BeginInteractiveBack(fromRightEdge))
                    {
                        return false;
                    }

                    _session.UpdateInteractiveBack(progress01);
                }
                finally
                {
                    _suppressRenderRequests = false;
                }

                if (IsForegroundActive)
                {
                    Interlocked.Exchange(ref _touchMoveVsyncPending, 1);
                    if (!ScheduleDisplayLinkFrameIfAvailable())
                    {
                        Interlocked.Exchange(ref _touchMoveVsyncPending, 0);
                        ScheduleCoalescedRender("InteractiveBackMoved");
                    }
                }

                return true;
            }

            case TouchPhase.Ended:
            {
                Interlocked.Exchange(ref _touchMoveVsyncPending, 0);
                if (commitOnEnd)
                {
                    var committed = _session.CommitInteractiveBack();
                    if (IsForegroundActive)
                    {
                        _ = RenderAndFlush("InteractiveBackCommit", forceRender: true);
                    }
                    return committed;
                }

                _session.CancelInteractiveBack();
                if (IsForegroundActive)
                {
                    _ = RenderAndFlush("InteractiveBackCancel", forceRender: true);
                }
                EnsureContinuousVsyncIfNeeded();
                return false;
            }

            default:
            {
                Interlocked.Exchange(ref _touchMoveVsyncPending, 0);
                _session.CancelInteractiveBack();
                if (IsForegroundActive)
                {
                    _ = RenderAndFlush("InteractiveBackCancel", forceRender: true);
                }
                EnsureContinuousVsyncIfNeeded();
                return false;
            }
        }
    }

    private void SyncDynamicTypeFontScale()
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            var metrics = UIFontMetrics.DefaultMetrics;
            var scaled16 = TraitCollection is { } traits
                ? (float)metrics.GetScaledValue(16f, traits)
                : (float)metrics.GetScaledValue(16f);
            var fontScale = float.IsFinite(scaled16) && scaled16 > 0f ? (scaled16 / 16f) : 1f;
            _platformHost.SetFontScale(fontScale);
        }
        catch
        {
            // Keep default 1.0x font scale if UIFontMetrics is unavailable in an atypical host environment.
        }
    }

    private void OnSessionDarkThemeChanged(bool isDark)
        => SyncThemeAppearance(isDark);

    private void OnSessionSystemBarsAppearanceChanged(ResolvedMobileSystemBars _)
    {
        if (_disposed)
        {
            return;
        }

        void ApplyAppearanceUpdate()
        {
            if (_disposed)
            {
                return;
            }

            SetNeedsStatusBarAppearanceUpdate();
            SetNeedsUpdateOfHomeIndicatorAutoHidden();
            SetNeedsUpdateOfScreenEdgesDeferringSystemGestures();
        }

        if (NSThread.IsMain)
        {
            ApplyAppearanceUpdate();
        }
        else
        {
            NSRunLoop.Main.BeginInvokeOnMainThread(ApplyAppearanceUpdate);
        }
    }

    private void OnSessionBackStateChanged(bool canHandleBack)
    {
        if (_disposed || _metalView is null)
        {
            return;
        }

        if (NSThread.IsMain)
        {
            _metalView.IsBackSwipeEnabled = canHandleBack;
        }
        else
        {
            NSRunLoop.Main.BeginInvokeOnMainThread(() =>
            {
                if (!_disposed && _metalView is not null)
                {
                    _metalView.IsBackSwipeEnabled = canHandleBack;
                }
            });
        }
    }

    private void OnSessionRenderRequested()
    {
        if (_disposed || _suppressRenderRequests || !IsForegroundActive || !_renderGate.OnRenderRequested())
        {
            return;
        }

        if (NSThread.IsMain && ScheduleDisplayLinkFrameIfAvailable())
        {
            return;
        }

        ScheduleCoalescedRender("RenderRequested");
    }

    private float ResolveEffectiveScale(UIView view)
    {
        var scale = (float)TraitCollection.DisplayScale;
        if (scale <= 0f)
        {
            scale = (float)view.ContentScaleFactor;
        }
        if (scale <= 0f)
        {
            scale = _initialScale;
        }
        return MathF.Max(1f, scale);
    }

    private static MobileOrientation? MapInterfaceOrientation(UIInterfaceOrientation orientation) => orientation switch
    {
        UIInterfaceOrientation.Portrait => MobileOrientation.Portrait,
        UIInterfaceOrientation.PortraitUpsideDown => MobileOrientation.PortraitUpsideDown,
        UIInterfaceOrientation.LandscapeLeft => MobileOrientation.LandscapeLeft,
        UIInterfaceOrientation.LandscapeRight => MobileOrientation.LandscapeRight,
        _ => null
    };

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        if (!_disposed)
        {
            _disposed = true;
            CancelCaretBlink();
            _lastDisplayLinkSeconds = 0.0;
            Volatile.Write(ref _vsyncFrameScheduled, 0);
            Volatile.Write(ref _touchMoveVsyncPending, 0);
            if (disposing)
            {
                _caretBlinkTimer.Dispose();
                _session.DarkThemeChanged -= OnSessionDarkThemeChanged;
                _session.SystemBarsAppearanceChanged -= OnSessionSystemBarsAppearanceChanged;
                _session.BackStateChanged -= OnSessionBackStateChanged;
                _session.RenderRequested -= OnSessionRenderRequested;

                _keyboardChangeObserver?.Dispose();
                _keyboardChangeObserver = null;
                _keyboardHideObserver?.Dispose();
                _keyboardHideObserver = null;

                if (_metalView is not null)
                {
                    _iosHost.ImeBridge.AttachResponderAdapter(null);
                    _metalView.SetTouchHandler(null);
                    _metalView.SetInputDeliveredHandler(null);
                    _metalView.SetBackSwipeHandler(null);
                }
            }
        }

        base.Dispose(disposing);
    }
}
#pragma warning restore CA1422
#endif
