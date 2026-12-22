#if ANDROID
#pragma warning disable CA1422 // Compatibility across Android API 24..37 SDKs
using Android.Content;
using Android.Graphics;
using Android.OS;
using Android.Runtime;
using Android.Text;
using Android.Views;
using Android.Views.Accessibility;
using Android.Views.InputMethods;
using Java.Lang;
using WowUI.Core;
using Action = System.Action;
using AndroidA11yAction = Android.Views.Accessibility.Action;

namespace WowUI.Platform.Mobile.Android;

/// <summary>
/// Android <see cref="SurfaceView"/> implementing <see cref="IAndroidImePlatformAdapter"/> and
/// <see cref="View.OnCreateInputConnection(EditorInfo?)"/> to connect native Android soft keyboards
/// (including CJK Pinyin composing IMEs and hardware keyboards) directly to <see cref="AndroidImeBridge"/>.
/// </summary>
public sealed class WowUiAndroidSurfaceView : SurfaceView, IAndroidImePlatformAdapter
{
    private readonly AndroidImeBridge _imeBridge;
    private readonly AndroidAccessibilityBridge? _accessibilityBridge;
    private readonly Action? _onInputDelivered;
    private readonly InputMethodManager? _imm;
    private WowUiAccessibilityNodeProvider? _accessibilityProvider;
    private LayoutRect _caretRect;
    private float _density = 1f;
    private bool _disposed;

    /// <summary>
    /// Creates an IME- and TalkBack-enabled WowUI Android <see cref="SurfaceView"/> attached to
    /// <paramref name="imeBridge"/> and optional <paramref name="accessibilityBridge"/>.
    /// </summary>
    public WowUiAndroidSurfaceView(
        Context context,
        AndroidImeBridge imeBridge,
        Action? onInputDelivered = null,
        float density = 1f,
        AndroidAccessibilityBridge? accessibilityBridge = null)
        : base(context)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(imeBridge);

        _imeBridge = imeBridge;
        _accessibilityBridge = accessibilityBridge;
        _onInputDelivered = onInputDelivered;
        _density = MathF.Max(1f, density);
        _imm = context.GetSystemService(Context.InputMethodService) as InputMethodManager;

        Focusable = true;
        FocusableInTouchMode = true;
        ImportantForAccessibility = ImportantForAccessibility.Yes;
        _imeBridge.AttachPlatformAdapter(this);
    }

    /// <inheritdoc />
    public override AccessibilityNodeProvider? AccessibilityNodeProvider
    {
        get
        {
            if (_disposed || _accessibilityBridge is null)
            {
                return base.AccessibilityNodeProvider;
            }

            // Lazy-create virtual TalkBack provider only when an Android accessibility service queries the view (0 cost when inactive).
            _accessibilityBridge.SetClientActive(true);
            return _accessibilityProvider ??= new WowUiAccessibilityNodeProvider(this, _accessibilityBridge, _onInputDelivered);
        }
    }

    /// <summary>Updates the display density factor used to project logical caret coordinates into physical pixels.</summary>
    public void UpdateDensity(float density) => _density = MathF.Max(1f, density);

    /// <inheritdoc />
    public override bool OnCheckIsTextEditor() => !_disposed && _imeBridge.IsTextInputActive;

    /// <inheritdoc />
    public override IInputConnection? OnCreateInputConnection(EditorInfo? outAttrs)
    {
        if (_disposed || !_imeBridge.IsTextInputActive)
        {
            return null;
        }

        if (outAttrs is not null)
        {
            outAttrs.InputType = InputTypes.ClassText | InputTypes.TextVariationNormal;
            outAttrs.ImeOptions = ImeFlags.NoExtractUi | ImeFlags.NoFullscreen | (ImeFlags)ImeAction.Done;
            outAttrs.InitialSelStart = _imeBridge.SelectionStart;
            outAttrs.InitialSelEnd = _imeBridge.SelectionEnd;
        }

        return new WowUiInputConnection(this, _imeBridge, _onInputDelivered);
    }

    /// <inheritdoc />
    public override bool OnKeyDown([GeneratedEnum] Keycode keyCode, KeyEvent? e)
    {
        if (!_disposed && _imeBridge.IsTextInputActive && TryHandleKeyEvent(keyCode, e))
        {
            return true;
        }

        return base.OnKeyDown(keyCode, e);
    }

    /// <inheritdoc />
    public override bool OnKeyMultiple([GeneratedEnum] Keycode keyCode, int repeatCount, KeyEvent? e)
    {
        if (!_disposed && _imeBridge.IsTextInputActive && e is not null && !string.IsNullOrEmpty(e.Characters))
        {
            _imeBridge.CommitText(e.Characters, newCursorPosition: 1);
            _onInputDelivered?.Invoke();
            return true;
        }

        return base.OnKeyMultiple(keyCode, repeatCount, e);
    }

    /// <inheritdoc />
    public void RequestShowSoftInput()
    {
        if (_disposed)
        {
            return;
        }

        Post(() =>
        {
            if (_disposed)
            {
                return;
            }

            _ = RequestFocus();
            _imm?.RestartInput(this);
            _ = _imm?.ShowSoftInput(this, ShowFlags.Implicit);
            if (OperatingSystem.IsAndroidVersionAtLeast(30))
            {
                WindowInsetsController?.Show(WindowInsets.Type.Ime());
            }
        });
    }

    /// <inheritdoc />
    public void RequestHideSoftInput()
    {
        if (_disposed)
        {
            return;
        }

        Post(() =>
        {
            if (_disposed)
            {
                return;
            }

            if (WindowToken is { } token)
            {
                _ = _imm?.HideSoftInputFromWindow(token, HideSoftInputFlags.None);
            }
            if (OperatingSystem.IsAndroidVersionAtLeast(30))
            {
                WindowInsetsController?.Hide(WindowInsets.Type.Ime());
            }
        });
    }

    /// <inheritdoc />
    public void UpdateCursorAnchor(LayoutRect caretRect)
    {
        if (_disposed)
        {
            return;
        }

        _caretRect = caretRect;
        if (_imm is not { IsActive: true } imm || WindowToken is null)
        {
            return;
        }

        Post(() =>
        {
            if (_disposed || !imm.IsActive)
            {
                return;
            }

            try
            {
                using var builder = new CursorAnchorInfo.Builder();
                using var matrix = new Matrix();
                var loc = new int[2];
                GetLocationOnScreen(loc);
                matrix.SetTranslate(loc[0], loc[1]);
                builder.SetMatrix(matrix);
                builder.SetInsertionMarkerLocation(
                    horizontalPosition: _caretRect.X * _density,
                    lineTop: _caretRect.Y * _density,
                    lineBaseline: (_caretRect.Y + _caretRect.Height) * _density,
                    lineBottom: (_caretRect.Y + _caretRect.Height) * _density,
                    flags: 0);
                using var info = builder.Build();
                if (info is not null)
                {
                    imm.UpdateCursorAnchorInfo(this, info);
                }
            }
            catch
            {
                // Ignore platform-specific CursorAnchorInfo failures when the window detaches mid-frame.
            }
        });
    }

    internal bool TryHandleKeyEvent(Keycode keyCode, KeyEvent? e)
    {
        if (keyCode == Keycode.Del)
        {
            _imeBridge.DispatchSpecialKey(VirtualKey.Backspace);
            _onInputDelivered?.Invoke();
            return true;
        }

        if (keyCode is Keycode.Enter or Keycode.NumpadEnter)
        {
            _imeBridge.DispatchSpecialKey(VirtualKey.Enter);
            _onInputDelivered?.Invoke();
            return true;
        }

        if (keyCode == Keycode.Escape)
        {
            _imeBridge.EndTextInput();
            _onInputDelivered?.Invoke();
            return true;
        }

        if (e is not null)
        {
            var unicode = e.UnicodeChar;
            if (unicode > 0 && unicode != '\r' && unicode != '\n' && unicode != '\b' && !char.IsControl((char)unicode))
            {
                _imeBridge.CommitText(char.ConvertFromUtf32(unicode), newCursorPosition: 1);
                _onInputDelivered?.Invoke();
                return true;
            }
        }

        return false;
    }

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        if (!_disposed)
        {
            _disposed = true;
            if (disposing)
            {
                _imeBridge.AttachPlatformAdapter(null);
                _accessibilityProvider?.Dispose();
                _accessibilityProvider = null;
            }
        }

        base.Dispose(disposing);
    }

    private sealed class WowUiInputConnection(
        WowUiAndroidSurfaceView targetView,
        AndroidImeBridge imeBridge,
        Action? onInputDelivered)
        : BaseInputConnection(targetView, fullEditor: false)
    {
        public override bool CommitText(ICharSequence? text, int newCursorPosition)
        {
            var value = text?.ToString() ?? string.Empty;
            imeBridge.CommitText(value, newCursorPosition);
            onInputDelivered?.Invoke();
            return true;
        }

        public override bool SetComposingText(ICharSequence? text, int newCursorPosition)
        {
            var value = text?.ToString() ?? string.Empty;
            imeBridge.SetComposingText(value, newCursorPosition);
            onInputDelivered?.Invoke();
            return true;
        }

        public override bool FinishComposingText()
        {
            imeBridge.FinishComposingText();
            onInputDelivered?.Invoke();
            return true;
        }

        public override bool DeleteSurroundingText(int beforeLength, int afterLength)
        {
            if (beforeLength > 0 || afterLength > 0)
            {
                imeBridge.DeleteSurroundingText(beforeLength, afterLength);
                onInputDelivered?.Invoke();
            }
            return true;
        }

        public override bool DeleteSurroundingTextInCodePoints(int beforeLength, int afterLength)
            => DeleteSurroundingText(beforeLength, afterLength);

        public override bool SetSelection(int start, int end)
        {
            imeBridge.SetSelection(start, end);
            return true;
        }

        public override bool SendKeyEvent(KeyEvent? e)
        {
            if (e is not null && e.Action == KeyEventActions.Down)
            {
                if (targetView.TryHandleKeyEvent(e.KeyCode, e))
                {
                    return true;
                }
            }
            else if (e is not null && e.Action == KeyEventActions.Multiple && !string.IsNullOrEmpty(e.Characters))
            {
                imeBridge.CommitText(e.Characters, newCursorPosition: 1);
                onInputDelivered?.Invoke();
                return true;
            }

            return base.SendKeyEvent(e);
        }

        public override bool PerformEditorAction([GeneratedEnum] ImeAction actionCode)
        {
            if (actionCode is ImeAction.Done or ImeAction.Go or ImeAction.Search or ImeAction.Send or ImeAction.Next)
            {
                imeBridge.FinishComposingText();
                imeBridge.DispatchSpecialKey(VirtualKey.Enter);
                if (actionCode == ImeAction.Done)
                {
                    imeBridge.EndTextInput();
                }
                onInputDelivered?.Invoke();
                return true;
            }

            return base.PerformEditorAction(actionCode);
        }
    }

    private sealed class WowUiAccessibilityNodeProvider(
        WowUiAndroidSurfaceView hostView,
        AndroidAccessibilityBridge bridge,
        Action? onActionPerformed) : AccessibilityNodeProvider
    {
        private readonly int[] _screenLocation = new int[2];

        public override AccessibilityNodeInfo? CreateAccessibilityNodeInfo(int virtualViewId)
        {
            if (hostView._disposed || !bridge.TryCreateAccessibilityNodeInfo(virtualViewId, out var projected))
            {
                return null;
            }

            var info = virtualViewId == AndroidAccessibilityBridge.HostVirtualViewId
                ? AccessibilityNodeInfo.Obtain(hostView)
                : AccessibilityNodeInfo.Obtain(hostView, virtualViewId);
            if (info is null)
            {
                return null;
            }

            info.PackageName = hostView.Context?.PackageName;
            info.ClassName = projected.ClassName;
            info.Enabled = projected.IsEnabled;
            info.Focusable = projected.IsFocusable;
            info.Focused = projected.IsFocused;
            info.Clickable = projected.IsClickable;
            info.Checkable = projected.IsCheckable;
            info.Checked = projected.IsChecked;
            info.VisibleToUser = true;
            info.AccessibilityFocused = bridge.AccessibilityFocusedVirtualViewId == projected.VirtualViewId;

            if (!string.IsNullOrEmpty(projected.Text))
            {
                info.Text = projected.Text;
            }

            if (!string.IsNullOrEmpty(projected.ContentDescription))
            {
                info.ContentDescription = projected.ContentDescription;
            }

            hostView.GetLocationOnScreen(_screenLocation);
            var left = _screenLocation[0] + (int)MathF.Round(projected.BoundsInScreenPx.X);
            var top = _screenLocation[1] + (int)MathF.Round(projected.BoundsInScreenPx.Y);
            var right = _screenLocation[0] + (int)MathF.Round(projected.BoundsInScreenPx.Right);
            var bottom = _screenLocation[1] + (int)MathF.Round(projected.BoundsInScreenPx.Bottom);
            using var rect = new Rect(left, top, System.Math.Max(left, right), System.Math.Max(top, bottom));
            info.SetBoundsInScreen(rect);

            if (virtualViewId != AndroidAccessibilityBridge.HostVirtualViewId)
            {
                if (projected.ParentVirtualViewId == AndroidAccessibilityBridge.HostVirtualViewId)
                {
                    info.SetParent(hostView);
                }
                else
                {
                    info.SetParent(hostView, projected.ParentVirtualViewId);
                }
            }

            var children = projected.ChildVirtualViewIds;
            for (var i = 0; i < children.Length; i++)
            {
                info.AddChild(hostView, children[i]);
            }

            if (projected.IsClickable)
            {
                info.AddAction(AccessibilityNodeInfo.AccessibilityAction.ActionClick);
            }

            if (projected.IsFocusable)
            {
                info.AddAction(projected.IsFocused
                    ? AccessibilityNodeInfo.AccessibilityAction.ActionClearFocus
                    : AccessibilityNodeInfo.AccessibilityAction.ActionFocus);
            }

            info.AddAction(info.AccessibilityFocused
                ? AccessibilityNodeInfo.AccessibilityAction.ActionClearAccessibilityFocus
                : AccessibilityNodeInfo.AccessibilityAction.ActionAccessibilityFocus);

            return info;
        }

        public override bool PerformAction(int virtualViewId, [GeneratedEnum] AndroidA11yAction action, Bundle? arguments)
        {
            _ = arguments;
            if (hostView._disposed)
            {
                return false;
            }

            AndroidAccessibilityAction? mapped = action switch
            {
                AndroidA11yAction.Click => AndroidAccessibilityAction.Click,
                AndroidA11yAction.Focus => AndroidAccessibilityAction.Focus,
                AndroidA11yAction.ClearFocus => AndroidAccessibilityAction.ClearFocus,
                AndroidA11yAction.AccessibilityFocus => AndroidAccessibilityAction.AccessibilityFocus,
                AndroidA11yAction.ClearAccessibilityFocus => AndroidAccessibilityAction.ClearAccessibilityFocus,
                _ => null
            };

            if (!mapped.HasValue)
            {
                return false;
            }

            var ok = bridge.PerformAction(virtualViewId, mapped.Value);
            if (ok)
            {
                onActionPerformed?.Invoke();
            }

            return ok;
        }
    }
}
#pragma warning restore CA1422
#endif
