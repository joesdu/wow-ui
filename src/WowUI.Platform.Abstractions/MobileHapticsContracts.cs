using WowUI.Core;

namespace WowUI.Platform.Abstractions;

/// <summary>Semantic tactile haptic feedback patterns supported across Android and iOS.</summary>
public enum MobileHapticFeedbackKind : byte
{
    /// <summary>Subtle detent click for discrete selection changes (switches, steppers, slider ticks).</summary>
    Selection = 0,

    /// <summary>Light physical impact feedback.</summary>
    LightImpact = 1,

    /// <summary>Medium physical impact feedback (e.g. pull-to-refresh threshold reached).</summary>
    MediumImpact = 2,

    /// <summary>Heavy physical impact feedback.</summary>
    HeavyImpact = 3,

    /// <summary>Positive completion notification pulse.</summary>
    Success = 4,

    /// <summary>Warning alert pulse.</summary>
    Warning = 5,

    /// <summary>Error / rejection alert pulse.</summary>
    Error = 6
}

/// <summary>
/// Cross-platform mobile tactile feedback service backed by Android <c>Vibrator</c>/<c>VibrationEffect</c>
/// and iOS <c>UIImpactFeedbackGenerator</c>/<c>UISelectionFeedbackGenerator</c>/<c>UINotificationFeedbackGenerator</c>.
/// </summary>
public interface IMobileHapticsService
{
    /// <summary>True when native OS haptic hardware is available on the active platform.</summary>
    bool IsSupported { get; }

    /// <summary>Global runtime switch allowing applications or users to mute haptic feedback (default <see langword="true"/>).</summary>
    bool IsEnabled { get; set; }

    /// <summary>Triggers the requested <paramref name="kind"/> haptic feedback pattern.</summary>
    /// <returns><see langword="true"/> when feedback was dispatched; <see langword="false"/> when disabled or unsupported.</returns>
    bool Trigger(MobileHapticFeedbackKind kind);
}

/// <summary>
/// Deterministic in-memory <see cref="IMobileHapticsService"/> used in headless tests and desktop simulations.
/// </summary>
public sealed class HeadlessMobileHapticsService : IMobileHapticsService
{
    private readonly List<MobileHapticFeedbackKind> _history = [];

    /// <inheritdoc />
    public bool IsSupported => true;

    /// <inheritdoc />
    public bool IsEnabled { get; set; } = true;

    /// <summary>Total number of haptic triggers recorded while enabled.</summary>
    public int TriggerCount => _history.Count;

    /// <summary>Most recently triggered haptic pattern, or <see langword="null"/> if none.</summary>
    public MobileHapticFeedbackKind? LastKind => _history.Count > 0 ? _history[^1] : null;

    /// <summary>Ordered history of recorded haptic triggers.</summary>
    public IReadOnlyList<MobileHapticFeedbackKind> History => _history;

    /// <inheritdoc />
    public bool Trigger(MobileHapticFeedbackKind kind)
    {
        if (!IsEnabled)
        {
            return false;
        }

        _history.Add(kind);
        return true;
    }

    /// <summary>Clears recorded haptic trigger history.</summary>
    public void Reset() => _history.Clear();
}

/// <summary>
/// Arena-scoped ambient haptics registry so mobile controls (<c>AdmSwitch</c>, <c>AdmSlider</c>,
/// <c>AdmStepper</c>, <c>AdmPullToRefresh</c>) automatically deliver native tactile feedback with zero user wiring.
/// </summary>
public static class MobileHapticsAmbient
{
    /// <summary>Associates <paramref name="service"/> with <paramref name="arena"/> until the returned handle is disposed.</summary>
    public static IDisposable Register(NodeArena arena, IMobileHapticsService service)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(service);

        var slot = ArenaPlatformAmbientTable.GetOrCreate(arena);
        slot.Haptics = service;
        return new ActionDisposable(() =>
        {
            if (ReferenceEquals(slot.Haptics, service))
            {
                slot.Haptics = null;
            }
        });
    }

    /// <summary>Returns the ambient <see cref="IMobileHapticsService"/> registered for <paramref name="arena"/>, or <see langword="null"/>.</summary>
    public static IMobileHapticsService? TryGet(NodeArena? arena)
        => ArenaPlatformAmbientTable.TryGet(arena)?.Haptics;

    /// <summary>Triggers <paramref name="kind"/> on the ambient haptics service for <paramref name="arena"/>, if registered and enabled.</summary>
    public static bool Trigger(NodeArena? arena, MobileHapticFeedbackKind kind)
        => TryGet(arena)?.Trigger(kind) ?? false;
}
