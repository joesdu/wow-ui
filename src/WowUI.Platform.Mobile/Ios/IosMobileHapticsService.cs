#if IOS
#pragma warning disable CA1422 // UIImpactFeedbackGenerator(style) remains supported on iOS 15.0+ when no UIView handle is held.
using Foundation;
using UIKit;
using WowUI.Platform.Abstractions;

namespace WowUI.Platform.Mobile.Ios;

/// <summary>
/// Live iOS <see cref="IMobileHapticsService"/> backed by native UIKit Taptic Engine generators
/// (<see cref="UISelectionFeedbackGenerator"/>, <see cref="UIImpactFeedbackGenerator"/>, and
/// <see cref="UINotificationFeedbackGenerator"/>), always dispatching safely on the main thread.
/// </summary>
public sealed class IosMobileHapticsService : IMobileHapticsService
{
    /// <inheritdoc />
    public bool IsSupported => true;

    /// <inheritdoc />
    public bool IsEnabled { get; set; } = true;

    /// <inheritdoc />
    public bool Trigger(MobileHapticFeedbackKind kind)
    {
        if (!IsEnabled)
        {
            return false;
        }

        if (NSThread.IsMain)
        {
            TriggerOnMainThread(kind);
        }
        else
        {
            NSRunLoop.Main.BeginInvokeOnMainThread(() => TriggerOnMainThread(kind));
        }

        return true;
    }

    private static void TriggerOnMainThread(MobileHapticFeedbackKind kind)
    {
        try
        {
            switch (kind)
            {
                case MobileHapticFeedbackKind.Selection:
                    using (var gen = new UISelectionFeedbackGenerator())
                    {
                        gen.Prepare();
                        gen.SelectionChanged();
                    }
                    break;

                case MobileHapticFeedbackKind.LightImpact:
                    using (var gen = new UIImpactFeedbackGenerator(UIImpactFeedbackStyle.Light))
                    {
                        gen.Prepare();
                        gen.ImpactOccurred();
                    }
                    break;

                case MobileHapticFeedbackKind.MediumImpact:
                    using (var gen = new UIImpactFeedbackGenerator(UIImpactFeedbackStyle.Medium))
                    {
                        gen.Prepare();
                        gen.ImpactOccurred();
                    }
                    break;

                case MobileHapticFeedbackKind.HeavyImpact:
                    using (var gen = new UIImpactFeedbackGenerator(UIImpactFeedbackStyle.Heavy))
                    {
                        gen.Prepare();
                        gen.ImpactOccurred();
                    }
                    break;

                case MobileHapticFeedbackKind.Success:
                    using (var gen = new UINotificationFeedbackGenerator())
                    {
                        gen.Prepare();
                        gen.NotificationOccurred(UINotificationFeedbackType.Success);
                    }
                    break;

                case MobileHapticFeedbackKind.Warning:
                    using (var gen = new UINotificationFeedbackGenerator())
                    {
                        gen.Prepare();
                        gen.NotificationOccurred(UINotificationFeedbackType.Warning);
                    }
                    break;

                case MobileHapticFeedbackKind.Error:
                    using (var gen = new UINotificationFeedbackGenerator())
                    {
                        gen.Prepare();
                        gen.NotificationOccurred(UINotificationFeedbackType.Error);
                    }
                    break;
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Console.WriteLine($"[WowUI.iOS] Haptics Trigger({kind}) failed: {ex.Message}");
        }
    }
}
#pragma warning restore CA1422
#endif
