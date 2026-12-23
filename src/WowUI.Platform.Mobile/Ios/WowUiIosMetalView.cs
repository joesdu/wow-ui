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
    private readonly IosAccessibilityBridge? _accessibilityBridge;
    private readonly UIScreenEdgePanGestureRecognizer _backSwipeRecognizer;
    private readonly Dictionary<nint, int> _pointerIds = new(capacity: 16);
    private TouchPoint[] _touchBuffer = new TouchPoint[16];
    private NSArray? _cachedVoiceOverElements;
    private IosTouchBatchHandler? _onTouches;
    private Action? _onInputDelivered;
    private Func<bool>? _onBackSwipe;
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
        IosAccessibilityBridge? accessibilityBridge = null)
    {
        ArgumentNullException.ThrowIfNull(imeBridge);

        _imeBridge = imeBridge;
        _accessibilityBridge = accessibilityBridge;
        _onTouches = onTouches;
        _onInputDelivered = onInputDelivered;
        _onBackSwipe = onBackSwipe;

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
    public override bool CanBecomeFirstResponder => !_disposed;

    /// <inheritdoc />
    public bool HasText => true;

    /// <summary>Sets or replaces the batched touch callback.</summary>
    public void SetTouchHandler(IosTouchBatchHandler? handler) => _onTouches = handler;

    /// <summary>Sets or replaces the post-input callback (typically scheduling a UI frame render).</summary>
    public void SetInputDeliveredHandler(Action? handler) => _onInputDelivered = handler;

    /// <summary>Sets or replaces the left-edge swipe-back callback.</summary>
    public void SetBackSwipeHandler(Func<bool>? handler) => _onBackSwipe = handler;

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
        }
        else
        {
            InvokeOnMainThread(() =>
            {
                if (!_disposed)
                {
                    _caretRect = next;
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

            if (handled)
            {
                return;
            }
        }

        base.PressesBegan(presses!, evt);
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
            if (!_disposed && !IsFirstResponder)
            {
                _ = BecomeFirstResponder();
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
            if (!_disposed && IsFirstResponder)
            {
                _ = ResignFirstResponder();
            }
        });
    }

    void IIosTextInputResponderAdapter.NotifyCaretRectChanged(IosCgRect caretRect)
        => UpdateCaretRect(caretRect);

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
        if (_disposed || _backSwipeRecognizer.State != UIGestureRecognizerState.Ended)
        {
            return;
        }

        var translation = _backSwipeRecognizer.TranslationInView(this);
        var velocity = _backSwipeRecognizer.VelocityInView(this);
        if (translation.X < 48 && velocity.X < 300)
        {
            return;
        }

        if (_onBackSwipe?.Invoke() == true)
        {
            _onInputDelivered?.Invoke();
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
                RemoveGestureRecognizer(_backSwipeRecognizer);
                _backSwipeRecognizer.Dispose();
                _pointerIds.Clear();
                _onTouches = null;
                _onInputDelivered = null;
                _onBackSwipe = null;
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
