using WowUI.Platform.Abstractions;

namespace WowUI.Platform.Mobile.Ios;

/// <summary>
/// Observes iOS hardware safe-area insets (notch, Dynamic Island, home indicator, landscape cutouts)
/// and UIKit virtual keyboard notifications (<c>UIKeyboardWillShowNotification</c>,
/// <c>UIKeyboardWillHideNotification</c>, <c>UIKeyboardWillChangeFrameNotification</c>),
/// projecting merged <see cref="SafeAreaInsets"/> into <see cref="WindowMetrics.SafeArea"/>.
/// </summary>
public sealed class IosSafeAreaObserver
{
    private SafeAreaInsets _hardwareSafeArea;
    private float _keyboardHeight;

    public IosSafeAreaObserver(SafeAreaInsets? initialSafeArea = null)
    {
        _hardwareSafeArea = initialSafeArea ?? DynamicIslandPortrait;
        _keyboardHeight = MathF.Max(0f, _hardwareSafeArea.KeyboardHeight);
        CurrentSafeArea = _hardwareSafeArea with { KeyboardHeight = _keyboardHeight };
    }

    /// <summary>Typical iPhone Dynamic Island portrait safe area (Top=59pt, Bottom=34pt home indicator).</summary>
    public static SafeAreaInsets DynamicIslandPortrait => new(Top: 59f, Right: 0f, Bottom: 34f, Left: 0f, KeyboardHeight: 0f);

    /// <summary>Typical iPhone notch portrait safe area (Top=47pt, Bottom=34pt home indicator).</summary>
    public static SafeAreaInsets NotchPortrait => new(Top: 47f, Right: 0f, Bottom: 34f, Left: 0f, KeyboardHeight: 0f);

    /// <summary>Typical iPhone Dynamic Island landscape safe area (Left=59pt, Right=59pt, Bottom=21pt).</summary>
    public static SafeAreaInsets DynamicIslandLandscape => new(Top: 0f, Right: 59f, Bottom: 21f, Left: 59f, KeyboardHeight: 0f);

    /// <summary>Latest merged safe-area insets including current <see cref="KeyboardHeight"/>.</summary>
    public SafeAreaInsets CurrentSafeArea { get; private set; }

    /// <summary>Latest hardware safe-area insets excluding virtual keyboard height.</summary>
    public SafeAreaInsets HardwareSafeArea => _hardwareSafeArea;

    /// <summary>Current logical virtual keyboard height in UIKit points.</summary>
    public float KeyboardHeight => _keyboardHeight;

    /// <summary>True while the virtual keyboard overlaps the window.</summary>
    public bool IsKeyboardVisible => _keyboardHeight > 0f;

    /// <summary>Animation duration (in milliseconds) reported by the most recent keyboard notification.</summary>
    public double LastKeyboardAnimationDurationMs { get; private set; }

    /// <summary>Raised whenever merged hardware + keyboard safe-area insets change.</summary>
    public event Action<SafeAreaInsets>? SafeAreaChanged;

    /// <summary>Raised whenever <see cref="KeyboardHeight"/> changes.</summary>
    public event Action<float>? KeyboardInsetChanged;

    /// <summary>Applies updated UIKit <c>UIView.safeAreaInsets</c> (in logical points).</summary>
    public void UpdateHardwareSafeArea(IosUiEdgeInsets edgeInsets)
        => UpdateHardwareSafeArea(new SafeAreaInsets(
            Top: MathF.Max(0f, (float)edgeInsets.Top),
            Right: MathF.Max(0f, (float)edgeInsets.Right),
            Bottom: MathF.Max(0f, (float)edgeInsets.Bottom),
            Left: MathF.Max(0f, (float)edgeInsets.Left),
            KeyboardHeight: _keyboardHeight));

    /// <summary>Applies updated hardware safe-area insets while preserving active keyboard height unless explicitly provided.</summary>
    public void UpdateHardwareSafeArea(SafeAreaInsets safeArea)
    {
        _hardwareSafeArea = new SafeAreaInsets(
            MathF.Max(0f, safeArea.Top),
            MathF.Max(0f, safeArea.Right),
            MathF.Max(0f, safeArea.Bottom),
            MathF.Max(0f, safeArea.Left),
            KeyboardHeight: 0f);

        if (safeArea.KeyboardHeight > 0f)
        {
            _keyboardHeight = safeArea.KeyboardHeight;
        }

        PublishMerged(keyboardChanged: false);
    }

    /// <summary>Handles <c>UIKeyboardWillShowNotification</c> with end frame height (in UIKit logical points).</summary>
    public void OnKeyboardWillShow(float keyboardHeightPoints, double animationDurationMs = 250.0)
    {
        LastKeyboardAnimationDurationMs = Math.Max(0.0, animationDurationMs);
        var next = MathF.Max(0f, keyboardHeightPoints);
        var changed = MathF.Abs(_keyboardHeight - next) > 0.001f;
        _keyboardHeight = next;
        PublishMerged(keyboardChanged: changed);
    }

    /// <summary>Handles <c>UIKeyboardWillChangeFrameNotification</c> using the intersection of <paramref name="keyboardEndFrame"/> and window height.</summary>
    public void OnKeyboardWillChangeFrame(IosCgRect keyboardEndFrame, double windowLogicalHeight, double animationDurationMs = 250.0)
    {
        LastKeyboardAnimationDurationMs = Math.Max(0.0, animationDurationMs);
        var overlap = Math.Max(0.0, windowLogicalHeight - keyboardEndFrame.Origin.Y);
        var clamped = (float)Math.Min(overlap, Math.Max(0.0, keyboardEndFrame.Size.Height));
        var changed = MathF.Abs(_keyboardHeight - clamped) > 0.001f;
        _keyboardHeight = clamped;
        PublishMerged(keyboardChanged: changed);
    }

    /// <summary>Handles <c>UIKeyboardWillHideNotification</c>.</summary>
    public void OnKeyboardWillHide(double animationDurationMs = 250.0)
    {
        LastKeyboardAnimationDurationMs = Math.Max(0.0, animationDurationMs);
        var changed = _keyboardHeight > 0.001f;
        _keyboardHeight = 0f;
        PublishMerged(keyboardChanged: changed);
    }

    private void PublishMerged(bool keyboardChanged)
    {
        var merged = _hardwareSafeArea with { KeyboardHeight = _keyboardHeight };
        var safeAreaChanged = merged != CurrentSafeArea;
        CurrentSafeArea = merged;

        if (safeAreaChanged)
        {
            SafeAreaChanged?.Invoke(merged);
        }

        if (keyboardChanged)
        {
            KeyboardInsetChanged?.Invoke(_keyboardHeight);
        }
    }
}
