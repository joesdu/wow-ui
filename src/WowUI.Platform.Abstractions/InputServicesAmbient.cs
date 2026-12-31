using System.Runtime.CompilerServices;
using WowUI.Core;
using WowUI.Layout;

namespace WowUI.Platform.Abstractions;

/// <summary>
/// Shared per-arena ambient platform services storage backing <see cref="FileDialogAmbient"/> and
/// <see cref="InputServicesAmbient"/> with a single <see cref="ConditionalWeakTable{TKey, TValue}"/>.
/// </summary>
internal sealed class ArenaPlatformAmbientSlot
{
    public IFileDialogService? FileDialogs;
    public AmbientInputServices? InputServices;
    public IMobileHapticsService? Haptics;
    public IMobileSystemBarsController? SystemBars;
    public IMobileSensorService? Sensors;
    public IMobileBiometricService? Biometrics;
    public IMobileLocationService? Location;
    public IMobileCameraPreviewService? CameraPreview;
    public IMobileLiveActivityService? LiveActivities;
}

internal static class ArenaPlatformAmbientTable
{
    private static readonly ConditionalWeakTable<NodeArena, ArenaPlatformAmbientSlot> Slots = [];

    public static ArenaPlatformAmbientSlot GetOrCreate(NodeArena arena)
        => Slots.GetOrCreateValue(arena);

    public static ArenaPlatformAmbientSlot? TryGet(NodeArena? arena)
        => arena is not null && Slots.TryGetValue(arena, out var slot) ? slot : null;
}

/// <summary>
/// Per-arena ambient text input services (<see cref="IClipboard"/>, <see cref="IImeBridge"/>, and <see cref="ITextMeasurer"/>)
/// published by application hosts so input controls (such as <c>AntInput</c>, <c>AntInputSearch</c>, <c>AntTextArea</c>,
/// <c>AntInputPassword</c>, and <c>ArcInput</c>) connect to the OS clipboard, native IME candidate window, and GPU typography
/// metrics automatically without per-control boilerplate.
/// </summary>
public sealed record AmbientInputServices(
    IClipboard? Clipboard = null,
    IImeBridge? ImeBridge = null,
    ITextMeasurer? TextMeasurer = null);

/// <summary>
/// Arena-scoped ambient input services registry mirroring <see cref="FileDialogAmbient"/>.
/// </summary>
public static class InputServicesAmbient
{
    /// <summary>Associates platform input services with <paramref name="arena"/> until the returned handle is disposed.</summary>
    public static IDisposable Register(
        NodeArena arena,
        IClipboard? clipboard = null,
        IImeBridge? imeBridge = null,
        ITextMeasurer? textMeasurer = null)
    {
        ArgumentNullException.ThrowIfNull(arena);
        var entry = new AmbientInputServices(clipboard, imeBridge, textMeasurer);
        var slot = ArenaPlatformAmbientTable.GetOrCreate(arena);
        slot.InputServices = entry;
        return new ActionDisposable(() =>
        {
            if (ReferenceEquals(slot.InputServices, entry))
            {
                slot.InputServices = null;
            }
        });
    }

    /// <summary>Returns the ambient <see cref="AmbientInputServices"/> registered for <paramref name="arena"/>, or <see langword="null"/>.</summary>
    public static AmbientInputServices? TryGet(NodeArena? arena)
        => ArenaPlatformAmbientTable.TryGet(arena)?.InputServices;

    /// <summary>Returns the ambient <see cref="IClipboard"/> registered for <paramref name="arena"/>, or <see langword="null"/>.</summary>
    public static IClipboard? TryGetClipboard(NodeArena? arena) => TryGet(arena)?.Clipboard;

    /// <summary>Returns the ambient <see cref="IImeBridge"/> registered for <paramref name="arena"/>, or <see langword="null"/>.</summary>
    public static IImeBridge? TryGetImeBridge(NodeArena? arena) => TryGet(arena)?.ImeBridge;

    /// <summary>Returns the ambient <see cref="ITextMeasurer"/> registered for <paramref name="arena"/>, or <see langword="null"/>.</summary>
    public static ITextMeasurer? TryGetTextMeasurer(NodeArena? arena) => TryGet(arena)?.TextMeasurer;
}
