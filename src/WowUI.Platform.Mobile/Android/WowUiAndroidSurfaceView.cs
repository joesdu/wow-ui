#if ANDROID
#pragma warning disable CA1422 // Compatibility across Android API 24..37 SDKs
using Android.Content;
using Android.Graphics;
using Android.OS;
using Android.Runtime;
using Android.Text;
using Android.Views;
using Android.Views.InputMethods;
using Java.Lang;
using WowUI.Core;

namespace WowUI.Platform.Mobile.Android;

/// <summary>
/// Android <see cref="SurfaceView"/> implementing <see cref="IAndroidImePlatformAdapter"/> and
/// <see cref="View.OnCreateInputConnection(EditorInfo?)"/> to connect native Android soft keyboards
/// (including CJK Pinyin composing IMEs and hardware keyboards) directly to <see cref="AndroidImeBridge"/>.
/// </summary>
public sealed class WowUiAndroidSurfaceView : SurfaceView, IAndroidImePlatformAdapter
{
    private readonly AndroidImeBridge _imeBridge;
    private readonly Action? _onInputDelivered;
    private readonly InputMethodManager? _imm;
    private LayoutRect _caretRect;
    private float _density = 1f;
    private bool _disposed;

    /// <summary>
    /// Creates an IME-enabled WowUI Android <see cref="SurfaceView"/> and attaches it to <paramref name="imeBridge"/>.
    /// </summary>
    public WowUiAndroidSurfaceView(
        Context context,
        AndroidImeBridge imeBridge,
        Action? onInputDelivered = null,
        float density = 1f)
        : base(context)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(imeBridge);

        _imeBridge = imeBridge;
        _onInputDelivered = onInputDelivered;
        _density = MathF.Max(1f, density);
        _imm = context.GetSystemService(Context.InputMethodService) as InputMethodManager;

        Focusable = true;
        FocusableInTouchMode = true;
        _imeBridge.AttachPlatformAdapter(this);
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
}
#pragma warning restore CA1422
#endif
