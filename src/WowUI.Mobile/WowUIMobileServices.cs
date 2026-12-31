using WowUI.Core;
using WowUI.Hosting;
using WowUI.Platform.Abstractions;
using WowUI.Platform.Mobile;

namespace WowUI.Mobile;

/// <summary>
/// Platform services of the active mobile UI session, resolvable from dependency injection.
/// </summary>
public interface IWowUIMobileServices
{
    /// <summary>True while a mobile UI session is active.</summary>
    bool IsRunning { get; }

    WowUIMobileSession Session { get; }
    WowUIContext Context { get; }
    MobilePlatformHost Platform { get; }
    TouchInputRouter TouchRouter { get; }
    IClipboard Clipboard { get; }
    IAccessibilityBridge Accessibility { get; }
    INotificationCenter Notifications { get; }
    IMobilePermissionService Permissions { get; }
    IMobileDeviceFeatureService DeviceFeatures { get; }
    IMobileHapticsService Haptics { get; }
    IFileDialogService FileDialogs { get; }
    IMobileShareService Share { get; }
    IMobileSensorService Sensors { get; }
    IMobileBiometricService Biometrics { get; }
    IMobileLocationService Location { get; }
    IMobileCameraPreviewService CameraPreview { get; }
    IMobileLiveActivityService LiveActivities { get; }
    IUiDispatcher Dispatcher { get; }
}

internal sealed class WowUIMobileServices : IWowUIMobileServices
{
    private WowUIMobileSession? _session;

    public bool IsRunning => _session is not null;

    public WowUIMobileSession Session => _session
        ?? throw new InvalidOperationException("The WowUI mobile session is not running yet. Resolve mobile services after CreateSession() or Run() starts.");

    public WowUIContext Context => Session.Context;
    public MobilePlatformHost Platform => Session.Platform;
    public TouchInputRouter TouchRouter => Session.TouchRouter;
    public IClipboard Clipboard => Session.Platform.Clipboard;
    public IAccessibilityBridge Accessibility => Session.Platform.AccessibilityBridge;
    public INotificationCenter Notifications => Session.Platform.Notifications;
    public IMobilePermissionService Permissions => Session.Platform.Permissions;
    public IMobileDeviceFeatureService DeviceFeatures => Session.Platform.DeviceFeatures;
    public IMobileHapticsService Haptics => Session.Platform.Haptics;
    public IFileDialogService FileDialogs => Session.Platform.FileDialogs;
    public IMobileShareService Share => Session.Platform.Share;
    public IMobileSensorService Sensors => Session.Platform.Sensors;
    public IMobileBiometricService Biometrics => Session.Platform.Biometrics;
    public IMobileLocationService Location => Session.Platform.Location;
    public IMobileCameraPreviewService CameraPreview => Session.Platform.CameraPreview;
    public IMobileLiveActivityService LiveActivities => Session.Platform.LiveActivities;
    public IUiDispatcher Dispatcher => Session.Dispatcher;

    internal void Attach(WowUIMobileSession session) => _session = session;

    internal void Detach(WowUIMobileSession session)
    {
        if (ReferenceEquals(_session, session)) _session = null;
    }
}

/// <summary>
/// Lightweight <see cref="INotificationCenter"/> proxy breaking the construction order cycle between
/// <see cref="IMobileDeviceFeatureService"/> and native surface hosts so device features share the
/// exact host <see cref="INotificationCenter"/> instance.
/// </summary>
internal sealed class DeferredNotificationCenter : INotificationCenter
{
    private INotificationCenter? _target;
    private Action<NotificationActivatedEvent>? _activated;
    private Action<NotificationDismissedEvent>? _dismissed;
    private bool _disposed;

    public bool IsSupported => _target?.IsSupported ?? false;

    public NotificationPermissionStatus PermissionStatus
        => _target?.PermissionStatus ?? NotificationPermissionStatus.Unknown;

    public event Action<NotificationActivatedEvent>? Activated
    {
        add
        {
            if (_target is { } target)
            {
                target.Activated += value;
            }
            else if (!_disposed)
            {
                _activated += value;
            }
        }
        remove
        {
            if (_target is { } target)
            {
                target.Activated -= value;
            }
            else
            {
                _activated -= value;
            }
        }
    }

    public event Action<NotificationDismissedEvent>? Dismissed
    {
        add
        {
            if (_target is { } target)
            {
                target.Dismissed += value;
            }
            else if (!_disposed)
            {
                _dismissed += value;
            }
        }
        remove
        {
            if (_target is { } target)
            {
                target.Dismissed -= value;
            }
            else
            {
                _dismissed -= value;
            }
        }
    }

    public void Attach(INotificationCenter target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (_disposed || ReferenceEquals(_target, target))
        {
            return;
        }

        _target = target;
        if (_activated is { } activated)
        {
            target.Activated += activated;
            _activated = null;
        }

        if (_dismissed is { } dismissed)
        {
            target.Dismissed += dismissed;
            _dismissed = null;
        }
    }

    public ValueTask<NotificationPermissionStatus> RequestPermissionAsync(CancellationToken cancellationToken = default)
        => _target is { } target
            ? target.RequestPermissionAsync(cancellationToken)
            : ValueTask.FromResult(NotificationPermissionStatus.Unsupported);

    public ValueTask<NotificationResult> ShowAsync(NotificationRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return _target is { } target
            ? target.ShowAsync(request, cancellationToken)
            : ValueTask.FromResult(new NotificationResult(false, request.ResolveId(), "Notification center is not attached yet."));
    }

    public bool Dismiss(string notificationId)
        => _target is { } target && target.Dismiss(notificationId);

    public void ClearAll()
        => _target?.ClearAll();

    public bool SetBadgeCount(int count)
        => _target is { } target && target.SetBadgeCount(count);

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _activated = null;
        _dismissed = null;
        _target = null;
    }
}
