#if IOS
#pragma warning disable CA1422 // Compatibility across iOS 15..27 SDKs
using System.Diagnostics.CodeAnalysis;
using CoreAnimation;
using CoreGraphics;
using Foundation;
using ObjCRuntime;
using UIKit;
using WowUI.Core;
using WowUI.Platform.Abstractions;

namespace WowUI.Platform.Mobile.Ios;

/// <summary>Zero-allocation callback receiving a batched multi-touch frame from <see cref="WowUiIosMetalView"/>.</summary>
/// <param name="touches">Batch of normalized logical touch samples sharing the UIKit event timestamp.</param>
/// <param name="timestampMs">Event timestamp in milliseconds.</param>
public delegate void IosTouchBatchHandler(ReadOnlySpan<TouchPoint> touches, double timestampMs);

/// <summary>
/// iOS <see cref="CAMetalLayer"/>-backed <see cref="UIView"/> implementing <see cref="IUIKeyInput"/>,
/// <see cref="IIosTextInputResponderAdapter"/>, batched multi-touch routing with a stable pointer-ID table,
/// hardware keyboard <see cref="UIPress"/> dispatch, and left-edge swipe-back gesture recognition.
/// </summary>
[SuppressMessage("Design", "CA1010:Generic interface should also be implemented", Justification = "UIView inherits non-generic IEnumerable in .NET iOS SDK.")]
public sealed class WowUiIosMetalView : UIView, IUIKeyInput, IIosTextInputResponderAdapter
{
    private readonly IosImeBridge _imeBridge;
    private readonly CompositionView _compositionView;
    private readonly IosAccessibilityBridge? _accessibilityBridge;
    private readonly UIScreenEdgePanGestureRecognizer _backSwipeRecognizer;
    private readonly Dictionary<nint, int> _pointerIds = new(capacity: 16);
    private TouchPoint[] _touchBuffer = new TouchPoint[16];
    private NSArray? _cachedVoiceOverElements;
    private IosTouchBatchHandler? _onTouches;
    private Action? _onInputDelivered;
    private Func<bool>? _onBackSwipe;
    private Action<TouchPhase, float>? _onBackSwipeProgress;
    private CGRect _caretRect;
    private int _nextPointerId = 1;
    private bool _disposed;

    /// <summary>
    /// Creates a <see cref="CAMetalLayer"/>-backed iOS view connected to <paramref name="imeBridge"/>
    /// and optional <paramref name="accessibilityBridge"/> for VoiceOver support.
    /// </summary>
    public WowUiIosMetalView(
        IosImeBridge imeBridge,
        IosTouchBatchHandler? onTouches = null,
        Action? onInputDelivered = null,
        Func<bool>? onBackSwipe = null,
        IosAccessibilityBridge? accessibilityBridge = null,
        Action<TouchPhase, float>? onBackSwipeProgress = null)
    {
        ArgumentNullException.ThrowIfNull(imeBridge);

        _imeBridge = imeBridge;
        _accessibilityBridge = accessibilityBridge;
        _onTouches = onTouches;
        _onInputDelivered = onInputDelivered;
        _onBackSwipe = onBackSwipe;
        _onBackSwipeProgress = onBackSwipeProgress;

        MultipleTouchEnabled = true;
        UserInteractionEnabled = true;
        ExclusiveTouch = false;
        IsAccessibilityElement = false;

        _backSwipeRecognizer = new UIScreenEdgePanGestureRecognizer(OnBackSwipeGesture)
        {
            Edges = UIRectEdge.Left,
            CancelsTouchesInView = false,
            DelaysTouchesBegan = false,
            DelaysTouchesEnded = false
        };
        AddGestureRecognizer(_backSwipeRecognizer);

        _compositionView = new CompositionView(this);
        AddSubview(_compositionView);
        _imeBridge.AttachResponderAdapter(this);
    }

    /// <summary>Instructs UIKit to back this <see cref="UIView"/> with a <see cref="CAMetalLayer"/>.</summary>
    [Export("layerClass")]
    public static Class LayerClass() => new(typeof(CAMetalLayer));

    /// <summary>Strongly-typed backing <see cref="CAMetalLayer"/>.</summary>
    public CAMetalLayer MetalLayer => (CAMetalLayer)Layer;

    /// <summary>Most recently reported logical caret rectangle in view coordinates.</summary>
    public CGRect CurrentCaretRect => _caretRect;

    /// <summary>Enables or disables the left-edge swipe-back gesture recognizer.</summary>
    public bool IsBackSwipeEnabled
    {
        get => !_disposed && _backSwipeRecognizer.Enabled;
        set
        {
            if (!_disposed)
            {
                _backSwipeRecognizer.Enabled = value;
            }
        }
    }

    /// <inheritdoc />
    public override bool CanBecomeFirstResponder => !_disposed && !_imeBridge.ActiveOptions.IsReadOnly;

    /// <inheritdoc />
    public bool HasText => true;

    /// <summary>UIKit <c>UITextInputTraits.keyboardType</c> dynamically mapped from <see cref="IosImeBridge.ActiveOptions"/>.</summary>
    [Export("keyboardType")]
    public UIKeyboardType KeyboardType
    {
        get => (UIKeyboardType)IosImeBridge.ResolveTextInputTraits(_imeBridge.ActiveOptions).KeyboardType;
        set { }
    }

    /// <summary>UIKit <c>UITextInputTraits.returnKeyType</c> dynamically mapped from <see cref="IosImeBridge.ActiveOptions"/>.</summary>
    [Export("returnKeyType")]
    public UIReturnKeyType ReturnKeyType
    {
        get => (UIReturnKeyType)IosImeBridge.ResolveTextInputTraits(_imeBridge.ActiveOptions).ReturnKeyType;
        set { }
    }

    /// <summary>UIKit <c>UITextInputTraits.secureTextEntry</c> enabled when <see cref="TextInputKeyboardType.Password"/> is active.</summary>
    public bool SecureTextEntry
    {
        [Export("isSecureTextEntry")]
        get => IosImeBridge.ResolveTextInputTraits(_imeBridge.ActiveOptions).SecureTextEntry;
        [Export("setSecureTextEntry:")]
        set { }
    }

    /// <summary>UIKit <c>UITextInputTraits.autocapitalizationType</c> dynamically mapped from <see cref="IosImeBridge.ActiveOptions"/>.</summary>
    [Export("autocapitalizationType")]
    public UITextAutocapitalizationType AutocapitalizationType
    {
        get => (UITextAutocapitalizationType)IosImeBridge.ResolveTextInputTraits(_imeBridge.ActiveOptions).AutocapitalizationType;
        set { }
    }

    /// <summary>UIKit <c>UITextInputTraits.autocorrectionType</c> dynamically mapped from <see cref="IosImeBridge.ActiveOptions"/>.</summary>
    [Export("autocorrectionType")]
    public UITextAutocorrectionType AutocorrectionType
    {
        get => (UITextAutocorrectionType)IosImeBridge.ResolveTextInputTraits(_imeBridge.ActiveOptions).AutocorrectionType;
        set { }
    }

    /// <summary>Sets or replaces the batched touch callback.</summary>
    public void SetTouchHandler(IosTouchBatchHandler? handler) => _onTouches = handler;

    /// <summary>Sets or replaces the post-input callback (typically scheduling a UI frame render).</summary>
    public void SetInputDeliveredHandler(Action? handler) => _onInputDelivered = handler;

    /// <summary>Sets or replaces the left-edge swipe-back callback.</summary>
    public void SetBackSwipeHandler(Func<bool>? handler) => _onBackSwipe = handler;

    /// <summary>Sets or replaces the interactive left-edge swipe-back progress callback (<c>0..1</c>).</summary>
    public void SetBackSwipeProgressHandler(Action<TouchPhase, float>? handler) => _onBackSwipeProgress = handler;

    /// <summary>Clears all active <c>UITouch</c>-to-pointer-ID mappings.</summary>
    public void ResetPointerTracking() => _pointerIds.Clear();

    /// <summary>Updates the cached caret rectangle on the main thread.</summary>
    public void UpdateCaretRect(IosCgRect caretRect)
    {
        if (_disposed)
        {
            return;
        }

        var next = new CGRect(caretRect.Origin.X, caretRect.Origin.Y, caretRect.Size.Width, caretRect.Size.Height);
        if (NSThread.IsMain)
        {
            _caretRect = next;
            _compositionView.Frame = next;
        }
        else
        {
            InvokeOnMainThread(() =>
            {
                if (!_disposed)
                {
                    _caretRect = next;
                    _compositionView.Frame = next;
                }
            });
        }
    }

    /// <inheritdoc />
    public void InsertText(string text)
    {
        if (_disposed || text is null)
        {
            return;
        }

        _imeBridge.InsertText(text);
        _onInputDelivered?.Invoke();
    }

    /// <inheritdoc />
    public void DeleteBackward()
    {
        if (_disposed)
        {
            return;
        }

        _imeBridge.DeleteBackward();
        _onInputDelivered?.Invoke();
    }

    /// <inheritdoc />
    public override void PressesBegan(NSSet<UIPress> presses, UIPressesEvent evt)
    {
        if (!HandleEditingKeys(presses)) base.PressesBegan(presses, evt);
    }

    private bool HandleEditingKeys(NSSet<UIPress> presses)
    {
        if (!_disposed && _imeBridge.IsTextInputActive && presses is not null)
        {
            var handled = false;
            foreach (var press in presses)
            {
                var key = press.Key;
                if (key is null)
                {
                    continue;
                }

                var modifiers = TranslateModifiers(key.ModifierFlags);
                switch (key.KeyCode)
                {
                    case UIKeyboardHidUsage.KeyboardReturnOrEnter:
                    case UIKeyboardHidUsage.KeypadEnter:
                        _imeBridge.UnmarkText();
                        _imeBridge.DispatchSpecialKey(VirtualKey.Enter, modifiers);
                        _onInputDelivered?.Invoke();
                        handled = true;
                        break;

                    case UIKeyboardHidUsage.KeyboardDeleteOrBackspace:
                        if (modifiers == KeyModifiers.None)
                        {
                            _imeBridge.DeleteBackward();
                        }
                        else
                        {
                            _imeBridge.DispatchSpecialKey(VirtualKey.Backspace, modifiers);
                        }
                        _onInputDelivered?.Invoke();
                        handled = true;
                        break;

                    case UIKeyboardHidUsage.KeyboardEscape:
                        _imeBridge.DispatchSpecialKey(VirtualKey.Escape, modifiers);
                        _imeBridge.EndTextInput();
                        _onInputDelivered?.Invoke();
                        handled = true;
                        break;

                    case UIKeyboardHidUsage.KeyboardTab:
                        _imeBridge.DispatchSpecialKey(VirtualKey.Tab, modifiers);
                        _onInputDelivered?.Invoke();
                        handled = true;
                        break;

                    case UIKeyboardHidUsage.KeyboardLeftArrow:
                        _imeBridge.DispatchSpecialKey(VirtualKey.Left, modifiers);
                        _onInputDelivered?.Invoke();
                        handled = true;
                        break;

                    case UIKeyboardHidUsage.KeyboardRightArrow:
                        _imeBridge.DispatchSpecialKey(VirtualKey.Right, modifiers);
                        _onInputDelivered?.Invoke();
                        handled = true;
                        break;

                    case UIKeyboardHidUsage.KeyboardUpArrow:
                        _imeBridge.DispatchSpecialKey(VirtualKey.Up, modifiers);
                        _onInputDelivered?.Invoke();
                        handled = true;
                        break;

                    case UIKeyboardHidUsage.KeyboardDownArrow:
                        _imeBridge.DispatchSpecialKey(VirtualKey.Down, modifiers);
                        _onInputDelivered?.Invoke();
                        handled = true;
                        break;
                }
            }

            return handled;
        }
        return false;
    }

    /// <inheritdoc />
    public override void TouchesBegan(NSSet touches, UIEvent? evt)
        => ForwardTouches(touches, TouchPhase.Began);

    /// <inheritdoc />
    public override void TouchesMoved(NSSet touches, UIEvent? evt)
        => ForwardTouches(touches, TouchPhase.Moved);

    /// <inheritdoc />
    public override void TouchesEnded(NSSet touches, UIEvent? evt)
        => ForwardTouches(touches, TouchPhase.Ended);

    /// <inheritdoc />
    public override void TouchesCancelled(NSSet touches, UIEvent? evt)
        => ForwardTouches(touches, TouchPhase.Cancelled);

    void IIosTextInputResponderAdapter.BecomeFirstResponder()
    {
        if (_disposed)
        {
            return;
        }

        InvokeOnMainThread(() =>
        {
            if (!_disposed && _imeBridge.IsTextInputActive)
            {
                _compositionView.ApplyTraits();
                if (!_compositionView.IsFirstResponder) _ = _compositionView.BecomeFirstResponder();
            }
        });
    }

    void IIosTextInputResponderAdapter.ResignFirstResponder()
    {
        if (_disposed)
        {
            return;
        }

        InvokeOnMainThread(() =>
        {
            if (!_disposed)
            {
                _compositionView.ResetBuffer();
                if (_compositionView.IsFirstResponder) _ = _compositionView.ResignFirstResponder();
                if (IsFirstResponder) _ = ResignFirstResponder();
            }
        });
    }

    void IIosTextInputResponderAdapter.NotifyCaretRectChanged(IosCgRect caretRect)
        => UpdateCaretRect(caretRect);

    void IIosTextInputResponderAdapter.ReloadInputViews()
    {
        if (_disposed)
        {
            return;
        }

        InvokeOnMainThread(() =>
        {
            if (!_disposed && _compositionView.IsFirstResponder)
            {
                _compositionView.ApplyTraits();
                _compositionView.ReloadInputViews();
            }
        });
    }

    // UIKeyInput alone cannot host multistage keyboards. Let UIKit own the temporary
    // marked range and candidate placement while WowUI keeps the document and undo history.
    private sealed class CompositionView : UITextView
    {
        private readonly WowUiIosMetalView _owner;
        private bool _updating;

        internal CompositionView(WowUiIosMetalView owner)
        {
            _owner = owner;
            BackgroundColor = TextColor = TintColor = UIColor.Clear;
            Opaque = false;
            ScrollEnabled = false;
            AccessibilityElementsHidden = true;
            IsAccessibilityElement = false;
            Changed += TextChanged;
        }

        internal void ApplyTraits()
        {
            KeyboardType = _owner.KeyboardType;
            ReturnKeyType = _owner.ReturnKeyType;
            SecureTextEntry = _owner.SecureTextEntry;
            AutocapitalizationType = _owner.AutocapitalizationType;
            AutocorrectionType = _owner.AutocorrectionType;
        }

        public override bool HasText => true;
        public override bool PointInside(CGPoint point, UIEvent? evt) => false;
        public override CGRect GetCaretRectForPosition(UITextPosition? position) => Bounds;

        public override void SetMarkedText(string? markedText, NSRange selectedRange)
        {
            if (_updating || !_owner._imeBridge.IsTextInputActive) return;
            _updating = true;
            try { base.SetMarkedText(markedText ?? string.Empty, selectedRange); }
            finally { _updating = false; }
            _owner._imeBridge.SetMarkedText(markedText ?? string.Empty, (int)selectedRange.Location, (int)selectedRange.Length);
            _owner._onInputDelivered?.Invoke();
        }

        internal void ResetBuffer()
        {
            _updating = true;
            try
            {
                if (MarkedTextRange is not null) base.UnmarkText();
                Text = string.Empty;
            }
            finally { _updating = false; }
        }

        public override void InsertText(string text)
        {
            if (_updating || !_owner._imeBridge.IsTextInputActive) return;
            ResetBuffer();
            _owner.InsertText(text);
        }

        public override void UnmarkText()
        {
            if (_updating) return;
            ResetBuffer();
            _owner._imeBridge.UnmarkText();
            _owner._onInputDelivered?.Invoke();
        }

        public override void DeleteBackward()
        {
            if (_updating || !_owner._imeBridge.IsTextInputActive) return;
            if (MarkedTextRange is null)
            {
                _owner.DeleteBackward();
                return;
            }
            _updating = true;
            try { base.DeleteBackward(); }
            finally { _updating = false; }
            TextChanged(this, EventArgs.Empty);
        }

        private void TextChanged(object? sender, EventArgs args)
        {
            if (_updating || !_owner._imeBridge.IsTextInputActive) return;
            var value = Text ?? string.Empty;
            if (MarkedTextRange is not null || value.Length == 0)
            {
                _owner._imeBridge.SetMarkedText(value, (int)SelectedRange.Location, (int)SelectedRange.Length);
                _owner._onInputDelivered?.Invoke();
            }
            else
            {
                InsertText(value);
            }
        }

        public override void PressesBegan(NSSet<UIPress> presses, UIPressesEvent evt)
        {
            if (MarkedTextRange is not null || !_owner.HandleEditingKeys(presses))
                base.PressesBegan(presses, evt);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) Changed -= TextChanged;
            base.Dispose(disposing);
        }
    }

    private void ForwardTouches(NSSet touches, TouchPhase phase)
    {
        if (_disposed || touches is null || touches.Count == 0)
        {
            return;
        }

        var handler = _onTouches;
        var count = (int)touches.Count;
        if (_touchBuffer.Length < count)
        {
            _touchBuffer = new TouchPoint[count];
        }

        var written = 0;
        var timestampMs = 0.0;
        foreach (var obj in touches)
        {
            if (obj is not UITouch touch)
            {
                continue;
            }

            // Map full 64-bit UITouch pointer identity to a stable 32-bit PointerId without truncation collisions.
            var key = touch.Handle.Handle;
            var pointerId = GetOrAssignPointerId(key);
            var pt = touch.LocationInView(this);

            var pressure = touch.MaximumPossibleForce > 0
                ? (float)(touch.Force / touch.MaximumPossibleForce)
                : 1f;
            if (!float.IsFinite(pressure) || pressure <= 0f)
            {
                pressure = 1f;
            }

            var radius = (float)touch.MajorRadius;
            if (!float.IsFinite(radius) || radius < 0f)
            {
                radius = 0f;
            }

            _touchBuffer[written++] = new TouchPoint(
                PointerId: pointerId,
                LogicalX: (float)pt.X,
                LogicalY: (float)pt.Y,
                Pressure: pressure,
                Phase: phase,
                RadiusX: radius,
                RadiusY: radius);

            if (written == 1)
            {
                timestampMs = touch.Timestamp * 1000.0;
            }

            if (phase is TouchPhase.Ended or TouchPhase.Cancelled)
            {
                _ = _pointerIds.Remove(key);
            }
        }

        if (written > 0 && handler is not null)
        {
            handler(_touchBuffer.AsSpan(0, written), timestampMs);
        }
    }

    private int GetOrAssignPointerId(nint touchKey)
    {
        if (_pointerIds.TryGetValue(touchKey, out var existing))
        {
            return existing;
        }

        var assigned = _nextPointerId++;
        if (_nextPointerId <= 0)
        {
            _nextPointerId = 1;
        }

        _pointerIds[touchKey] = assigned;
        return assigned;
    }

    private void OnBackSwipeGesture()
    {
        if (_disposed)
        {
            return;
        }

        var translation = _backSwipeRecognizer.TranslationInView(this);
        var velocity = _backSwipeRecognizer.VelocityInView(this);
        var width = MathF.Max(1f, (float)Bounds.Width);
        var progress = Math.Clamp((float)translation.X / width, 0f, 1f);

        switch (_backSwipeRecognizer.State)
        {
            case UIGestureRecognizerState.Began:
                if (_onBackSwipeProgress is not null)
                {
                    _onBackSwipeProgress(TouchPhase.Began, progress);
                    _onInputDelivered?.Invoke();
                }
                return;

            case UIGestureRecognizerState.Changed:
                if (_onBackSwipeProgress is not null)
                {
                    _onBackSwipeProgress(TouchPhase.Moved, progress);
                    _onInputDelivered?.Invoke();
                }
                return;

            case UIGestureRecognizerState.Cancelled:
            case UIGestureRecognizerState.Failed:
                if (_onBackSwipeProgress is not null)
                {
                    _onBackSwipeProgress(TouchPhase.Cancelled, 0f);
                    _onInputDelivered?.Invoke();
                }
                return;

            case UIGestureRecognizerState.Ended:
                if (translation.X < 48 && velocity.X < 300)
                {
                    if (_onBackSwipeProgress is not null)
                    {
                        _onBackSwipeProgress(TouchPhase.Cancelled, progress);
                        _onInputDelivered?.Invoke();
                    }
                    return;
                }

                if (_onBackSwipeProgress is not null)
                {
                    _onBackSwipeProgress(TouchPhase.Ended, progress);
                    _onInputDelivered?.Invoke();
                    return;
                }

                if (_onBackSwipe?.Invoke() == true)
                {
                    _onInputDelivered?.Invoke();
                }
                return;
        }
    }

    private static KeyModifiers TranslateModifiers(UIKeyModifierFlags flags)
    {
        var result = KeyModifiers.None;
        if ((flags & UIKeyModifierFlags.Shift) != 0)
        {
            result |= KeyModifiers.Shift;
        }
        if ((flags & UIKeyModifierFlags.Control) != 0)
        {
            result |= KeyModifiers.Control;
        }
        if ((flags & UIKeyModifierFlags.Alternate) != 0)
        {
            result |= KeyModifiers.Alt;
        }
        if ((flags & UIKeyModifierFlags.Command) != 0)
        {
            result |= KeyModifiers.Meta;
        }
        return result;
    }

    /// <summary>Objective-C <c>UIAccessibilityContainer.accessibilityElements</c> projection for VoiceOver.</summary>
    [Export("accessibilityElements")]
    public NSArray? GetNativeAccessibilityElements() => _cachedVoiceOverElements;

    /// <summary>
    /// Synchronizes UIKit VoiceOver <see cref="UIAccessibilityElement"/> projections from
    /// <see cref="IosAccessibilityBridge"/> ONLY when VoiceOver is running (zero hot-path cost when inactive).
    /// </summary>
    public void SyncAccessibilityElementsIfActive()
    {
        if (_disposed || _accessibilityBridge is null)
        {
            return;
        }

        var voiceOverRunning = UIAccessibility.IsVoiceOverRunning;
        if (!voiceOverRunning && !_accessibilityBridge.IsClientActive)
        {
            return;
        }

        _accessibilityBridge.SetClientActive(voiceOverRunning);
        if (!voiceOverRunning)
        {
            ClearCachedVoiceOverElements();
            return;
        }

        _accessibilityBridge.NotifyTreeChanged();
        var projected = _accessibilityBridge.BuildAccessibilityElements();
        if (projected.Count == 0)
        {
            ClearCachedVoiceOverElements();
            return;
        }

        var nativeElements = new List<NSObject>(projected.Count);
        for (var i = 0; i < projected.Count; i++)
        {
            var item = projected[i];
            if (!item.IsAccessibilityElement)
            {
                continue;
            }

            var localFrame = new CGRect(
                item.AccessibilityFramePoints.X,
                item.AccessibilityFramePoints.Y,
                item.AccessibilityFramePoints.Width,
                item.AccessibilityFramePoints.Height);
            var screenFrame = UIAccessibility.ConvertFrameToScreenCoordinates(localFrame, this);

            var element = new WowUiVoiceOverElement(this, _accessibilityBridge, item.NodeId, _onInputDelivered)
            {
                IsAccessibilityElement = true,
                AccessibilityIdentifier = item.AccessibilityIdentifier,
                AccessibilityLabel = item.AccessibilityLabel,
                AccessibilityValue = item.AccessibilityValue,
                AccessibilityHint = item.AccessibilityHint,
                AccessibilityTraits = MapNativeTraits(item.Traits),
                AccessibilityFrame = screenFrame
            };
            nativeElements.Add(element);
        }

        ClearCachedVoiceOverElements();
        if (nativeElements.Count > 0)
        {
            _cachedVoiceOverElements = NSArray.FromNSObjects([.. nativeElements]);
        }
    }

    private void ClearCachedVoiceOverElements()
    {
        _cachedVoiceOverElements?.Dispose();
        _cachedVoiceOverElements = null;
    }

    private static ulong MapNativeTraits(IosAccessibilityTraits traits)
    {
        var result = (ulong)UIAccessibilityTrait.None;
        if ((traits & IosAccessibilityTraits.Button) != 0) result |= (ulong)UIAccessibilityTrait.Button;
        if ((traits & IosAccessibilityTraits.StaticText) != 0) result |= (ulong)UIAccessibilityTrait.StaticText;
        if ((traits & IosAccessibilityTraits.Selected) != 0) result |= (ulong)UIAccessibilityTrait.Selected;
        if ((traits & IosAccessibilityTraits.NotEnabled) != 0) result |= (ulong)UIAccessibilityTrait.NotEnabled;
        if ((traits & IosAccessibilityTraits.Header) != 0) result |= (ulong)UIAccessibilityTrait.Header;
        if ((traits & IosAccessibilityTraits.TabBar) != 0) result |= (ulong)IosAccessibilityTraits.TabBar;
        if ((traits & IosAccessibilityTraits.AllowsDirectInteraction) != 0) result |= (ulong)UIAccessibilityTrait.AllowsDirectInteraction;
        return result;
    }

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        if (!_disposed)
        {
            _disposed = true;
            if (disposing)
            {
                ClearCachedVoiceOverElements();
                _imeBridge.AttachResponderAdapter(null);
                _compositionView.RemoveFromSuperview();
                _compositionView.Dispose();
                RemoveGestureRecognizer(_backSwipeRecognizer);
                _backSwipeRecognizer.Dispose();
                _pointerIds.Clear();
                _onTouches = null;
                _onInputDelivered = null;
                _onBackSwipe = null;
                _onBackSwipeProgress = null;
            }
        }

        base.Dispose(disposing);
    }

    private sealed class WowUiVoiceOverElement(
        UIView container,
        IosAccessibilityBridge bridge,
        NodeId nodeId,
        Action? onActivated) : UIAccessibilityElement(container)
    {
        [Export("accessibilityActivate")]
        public bool OnAccessibilityActivate()
        {
            var ok = bridge.AccessibilityActivate(nodeId);
            if (ok)
            {
                onActivated?.Invoke();
            }

            return ok;
        }
    }
}
#pragma warning restore CA1422
#endif
