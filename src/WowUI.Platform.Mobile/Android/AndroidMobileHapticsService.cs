#if ANDROID
#pragma warning disable CA1422 // Compatibility across Android API 24..37 SDKs
using Android.Content;
using Android.OS;
using Android.Util;
using WowUI.Platform.Abstractions;

namespace WowUI.Platform.Mobile.Android;

/// <summary>
/// Live Android <see cref="IMobileHapticsService"/> backed by <see cref="VibratorManager"/> (API 31+) /
/// <see cref="Vibrator"/> (API 24–30) and <see cref="VibrationEffect"/> predefined or one-shot primitives.
/// Requires <c>android.permission.VIBRATE</c> (normal install-time permission).
/// </summary>
public sealed class AndroidMobileHapticsService : IMobileHapticsService
{
    private const string LogTag = "WowUI.Haptics";

    private readonly Vibrator? _vibrator;
    private readonly bool _hasVibrator;

    /// <summary>Creates a live Android haptic feedback service using <paramref name="context"/>.</summary>
    public AndroidMobileHapticsService(Context context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var appContext = context.ApplicationContext ?? context;

        try
        {
            if (OperatingSystem.IsAndroidVersionAtLeast(31))
            {
                var manager = appContext.GetSystemService(Context.VibratorManagerService) as VibratorManager;
                _vibrator = manager?.DefaultVibrator;
            }
            else
            {
                _vibrator = appContext.GetSystemService(Context.VibratorService) as Vibrator;
            }

            _hasVibrator = _vibrator is not null && _vibrator.HasVibrator;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Log.Warn(LogTag, $"Vibrator probe failed: {ex.Message}");
            _vibrator = null;
            _hasVibrator = false;
        }
    }

    /// <inheritdoc />
    public bool IsSupported => _hasVibrator;

    /// <inheritdoc />
    public bool IsEnabled { get; set; } = true;

    /// <inheritdoc />
    public bool Trigger(MobileHapticFeedbackKind kind)
    {
        if (!IsEnabled || !_hasVibrator || _vibrator is null)
        {
            return false;
        }

        try
        {
            if (OperatingSystem.IsAndroidVersionAtLeast(29))
            {
                var effectId = kind switch
                {
                    MobileHapticFeedbackKind.Selection => VibrationEffect.EffectTick,
                    MobileHapticFeedbackKind.LightImpact => VibrationEffect.EffectTick,
                    MobileHapticFeedbackKind.MediumImpact => VibrationEffect.EffectClick,
                    MobileHapticFeedbackKind.HeavyImpact => VibrationEffect.EffectHeavyClick,
                    MobileHapticFeedbackKind.Success => VibrationEffect.EffectDoubleClick,
                    MobileHapticFeedbackKind.Warning => VibrationEffect.EffectClick,
                    MobileHapticFeedbackKind.Error => VibrationEffect.EffectHeavyClick,
                    _ => VibrationEffect.EffectClick
                };

                using var effect = VibrationEffect.CreatePredefined(effectId);
                if (effect is not null)
                {
                    _vibrator.Vibrate(effect);
                    return true;
                }
            }

            var (durationMs, amplitude) = kind switch
            {
                MobileHapticFeedbackKind.Selection => (8L, 60),
                MobileHapticFeedbackKind.LightImpact => (12L, 90),
                MobileHapticFeedbackKind.MediumImpact => (18L, 160),
                MobileHapticFeedbackKind.HeavyImpact => (28L, 230),
                MobileHapticFeedbackKind.Success => (22L, 180),
                MobileHapticFeedbackKind.Warning => (25L, 200),
                MobileHapticFeedbackKind.Error => (36L, 255),
                _ => (15L, 140)
            };

            if (OperatingSystem.IsAndroidVersionAtLeast(26))
            {
                using var effect = VibrationEffect.CreateOneShot(durationMs, amplitude);
                if (effect is not null)
                {
                    _vibrator.Vibrate(effect);
                    return true;
                }
            }

            _vibrator.Vibrate(durationMs);
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Log.Warn(LogTag, $"Trigger({kind}) failed: {ex.Message}");
            return false;
        }
    }
}
#pragma warning restore CA1422
#endif
