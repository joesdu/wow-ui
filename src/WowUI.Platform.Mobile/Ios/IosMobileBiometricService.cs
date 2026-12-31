#if IOS
#pragma warning disable CA1422 // Compatibility across iOS 15..27 SDKs
using System.Globalization;
using Foundation;
using LocalAuthentication;
using WowUI.Platform.Abstractions;

namespace WowUI.Platform.Mobile.Ios;

/// <summary>
/// Live iOS <see cref="IMobileBiometricService"/> backed by <c>LocalAuthentication</c> (<see cref="LAContext"/>)
/// supporting Face ID, Touch ID, Optic ID, and device passcode fallback.
/// </summary>
public sealed class IosMobileBiometricService : IMobileBiometricService
{
    /// <inheritdoc />
    public bool IsNativeRuntime => true;

    /// <inheritdoc />
    public MobileBiometricKind PrimaryBiometricKind
    {
        get
        {
            using var context = new LAContext();
            _ = context.CanEvaluatePolicy(LAPolicy.DeviceOwnerAuthenticationWithBiometrics, out _);
            return MapBiometryType(context.BiometryType);
        }
    }

    /// <inheritdoc />
    public MobileBiometricAvailability CheckAvailability()
    {
        using var context = new LAContext();
        if (context.CanEvaluatePolicy(LAPolicy.DeviceOwnerAuthenticationWithBiometrics, out var error))
        {
            return MobileBiometricAvailability.Available;
        }

        if (error is null)
        {
            return MobileBiometricAvailability.Unsupported;
        }

        return (LAStatus)(long)error.Code switch
        {
            LAStatus.BiometryNotEnrolled or LAStatus.PasscodeNotSet => MobileBiometricAvailability.NotEnrolled,
            LAStatus.BiometryLockout => MobileBiometricAvailability.TemporarilyLockedOut,
            LAStatus.BiometryNotAvailable => context.BiometryType == LABiometryType.None
                ? MobileBiometricAvailability.NoHardware
                : MobileBiometricAvailability.PermissionDenied,
            _ => MobileBiometricAvailability.Unsupported
        };
    }

    /// <inheritdoc />
    public ValueTask<MobileBiometricResult> AuthenticateAsync(
        MobileBiometricPromptOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var opts = options ?? new MobileBiometricPromptOptions();
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(new MobileBiometricResult(
                MobileBiometricStatus.Canceled,
                PrimaryBiometricKind,
                "Biometric prompt canceled."));
        }

        var context = new LAContext();
        if (!opts.AllowDeviceCredentialFallback)
        {
            context.LocalizedFallbackTitle = string.Empty;
        }
        context.LocalizedCancelTitle = opts.NegativeButtonText;

        var policy = opts.AllowDeviceCredentialFallback
            ? LAPolicy.DeviceOwnerAuthentication
            : LAPolicy.DeviceOwnerAuthenticationWithBiometrics;

        if (!context.CanEvaluatePolicy(policy, out var preflightError))
        {
            var kind = MapBiometryType(context.BiometryType);
            context.Dispose();
            var reason = preflightError?.LocalizedDescription ?? "Biometric authentication unavailable.";
            return ValueTask.FromResult(new MobileBiometricResult(MobileBiometricStatus.NotAvailable, kind, reason));
        }

        var detectedKind = MapBiometryType(context.BiometryType);
        if (detectedKind == MobileBiometricKind.None && opts.AllowDeviceCredentialFallback)
        {
            detectedKind = MobileBiometricKind.DevicePasscode;
        }

        var tcs = new TaskCompletionSource<MobileBiometricResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationTokenRegistration ctr = default;
        if (cancellationToken.CanBeCanceled)
        {
            ctr = cancellationToken.Register(() =>
            {
                try
                {
                    context.Invalidate();
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                }
            });
        }

        var localizedReason = !string.IsNullOrWhiteSpace(opts.Description) ? opts.Description : opts.Title;
        context.EvaluatePolicy(policy, localizedReason, (success, evalError) =>
        {
            ctr.Dispose();
            context.Dispose();

            if (success)
            {
                tcs.TrySetResult(new MobileBiometricResult(
                    MobileBiometricStatus.Succeeded,
                    detectedKind,
                    string.Create(CultureInfo.InvariantCulture, $"Authenticated ({detectedKind})")));
                return;
            }

            var status = evalError is not null
                ? MapErrorStatus((LAStatus)(long)evalError.Code)
                : MobileBiometricStatus.Failed;
            var msg = evalError?.LocalizedDescription ?? "Authentication failed.";
            tcs.TrySetResult(new MobileBiometricResult(status, detectedKind, msg));
        });

        return new ValueTask<MobileBiometricResult>(tcs.Task);
    }

    private static MobileBiometricKind MapBiometryType(LABiometryType type)
    {
        if (type == LABiometryType.FaceId)
        {
            return MobileBiometricKind.Face;
        }
        if (type == LABiometryType.TouchId)
        {
            return MobileBiometricKind.Fingerprint;
        }
        // LABiometryTypeOpticID == 4 in Apple LocalAuthentication headers
        if ((long)type == 4L)
        {
            return MobileBiometricKind.IrisOrMultiple;
        }
        return MobileBiometricKind.None;
    }

    private static MobileBiometricStatus MapErrorStatus(LAStatus code) => code switch
    {
        LAStatus.UserCancel
        or LAStatus.SystemCancel
        or LAStatus.AppCancel
        or LAStatus.UserFallback => MobileBiometricStatus.Canceled,
        LAStatus.AuthenticationFailed => MobileBiometricStatus.Failed,
        LAStatus.BiometryLockout => MobileBiometricStatus.LockedOut,
        LAStatus.BiometryNotAvailable
        or LAStatus.BiometryNotEnrolled
        or LAStatus.PasscodeNotSet => MobileBiometricStatus.NotAvailable,
        _ => MobileBiometricStatus.Error
    };
}
#pragma warning restore CA1422
#endif
