#if ANDROID
#pragma warning disable CA1422 // Compatibility across Android API 24..37 SDKs
using System.Globalization;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Hardware.Biometrics;
using Android.OS;
using Java.Util.Concurrent;
using WowUI.Platform.Abstractions;

namespace WowUI.Platform.Mobile.Android;

/// <summary>
/// Live Android <see cref="IMobileBiometricService"/> backed by the OS <see cref="BiometricPrompt"/> (API 28+)
/// and <see cref="BiometricManager"/> (API 29+) with zero AndroidX NuGet dependencies.
/// </summary>
public sealed class AndroidMobileBiometricService : IMobileBiometricService
{
    private readonly Activity _activity;

    /// <summary>Creates a live Android biometric service bound to <paramref name="activity"/>.</summary>
    public AndroidMobileBiometricService(Activity activity)
    {
        ArgumentNullException.ThrowIfNull(activity);
        _activity = activity;
        PrimaryBiometricKind = DetectPrimaryModality(activity);
    }

    /// <inheritdoc />
    public bool IsNativeRuntime => true;

    /// <inheritdoc />
    public MobileBiometricKind PrimaryBiometricKind { get; }

    /// <inheritdoc />
    public MobileBiometricAvailability CheckAvailability()
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(28))
        {
            return MobileBiometricAvailability.Unsupported;
        }

        try
        {
            if (OperatingSystem.IsAndroidVersionAtLeast(30)
                && _activity.GetSystemService(Context.BiometricService) is BiometricManager bm30)
            {
                var status = bm30.CanAuthenticate(
                    (int)(BiometricManagerAuthenticators.BiometricStrong
                        | BiometricManagerAuthenticators.BiometricWeak));
                return MapBiometricCode((int)status);
            }

            if (OperatingSystem.IsAndroidVersionAtLeast(29)
                && _activity.GetSystemService(Context.BiometricService) is BiometricManager bm29)
            {
                return MapBiometricCode((int)bm29.CanAuthenticate());
            }

            var keyguard = _activity.GetSystemService(Context.KeyguardService) as KeyguardManager;
            if (keyguard is { IsDeviceSecure: false })
            {
                return MobileBiometricAvailability.NotEnrolled;
            }

            return PrimaryBiometricKind != MobileBiometricKind.None
                ? MobileBiometricAvailability.Available
                : MobileBiometricAvailability.NoHardware;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return MobileBiometricAvailability.Unsupported;
        }
    }

    /// <inheritdoc />
    public ValueTask<MobileBiometricResult> AuthenticateAsync(
        MobileBiometricPromptOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(new MobileBiometricResult(
                MobileBiometricStatus.Canceled,
                PrimaryBiometricKind,
                "Biometric prompt canceled."));
        }

        if (!OperatingSystem.IsAndroidVersionAtLeast(28))
        {
            return ValueTask.FromResult(new MobileBiometricResult(
                MobileBiometricStatus.NotAvailable,
                PrimaryBiometricKind,
                "Android BiometricPrompt requires API 28+."));
        }

        var opts = options ?? new MobileBiometricPromptOptions();
        var availability = CheckAvailability();
        if (availability != MobileBiometricAvailability.Available && !opts.AllowDeviceCredentialFallback)
        {
            return ValueTask.FromResult(new MobileBiometricResult(
                MobileBiometricStatus.NotAvailable,
                PrimaryBiometricKind,
                string.Create(CultureInfo.InvariantCulture, $"Biometrics unavailable ({availability})")));
        }

        var tcs = new TaskCompletionSource<MobileBiometricResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _activity.RunOnUiThread(() =>
        {
            if (OperatingSystem.IsAndroidVersionAtLeast(28))
            {
                PresentPromptOnUiThread(opts, tcs, cancellationToken);
            }
        });
        return new ValueTask<MobileBiometricResult>(tcs.Task);
    }

    [System.Runtime.Versioning.SupportedOSPlatform("android28.0")]
    private void PresentPromptOnUiThread(
        MobileBiometricPromptOptions opts,
        TaskCompletionSource<MobileBiometricResult> tcs,
        CancellationToken cancellationToken)
    {
        try
        {
            using var builder = new BiometricPrompt.Builder(_activity)
                .SetTitle(opts.Title);

            if (!string.IsNullOrWhiteSpace(opts.Subtitle))
            {
                _ = builder.SetSubtitle(opts.Subtitle);
            }

            if (!string.IsNullOrWhiteSpace(opts.Description))
            {
                _ = builder.SetDescription(opts.Description);
            }

            IExecutor executor = _activity.MainExecutor ?? new MainLooperExecutor();

            if (OperatingSystem.IsAndroidVersionAtLeast(30))
            {
                var authenticators = BiometricManagerAuthenticators.BiometricStrong
                    | BiometricManagerAuthenticators.BiometricWeak;
                if (opts.AllowDeviceCredentialFallback)
                {
                    authenticators |= BiometricManagerAuthenticators.DeviceCredential;
                }
                else
                {
                    _ = builder.SetNegativeButton(
                        opts.NegativeButtonText,
                        executor,
                        new NegativeButtonClickListener(PrimaryBiometricKind, tcs));
                }

                _ = builder.SetAllowedAuthenticators((int)authenticators);
            }
            else if (OperatingSystem.IsAndroidVersionAtLeast(29) && opts.AllowDeviceCredentialFallback)
            {
                _ = builder.SetDeviceCredentialAllowed(true);
            }
            else
            {
                _ = builder.SetNegativeButton(
                    opts.NegativeButtonText,
                    executor,
                    new NegativeButtonClickListener(PrimaryBiometricKind, tcs));
            }

            var prompt = builder.Build();
            var signal = new CancellationSignal();
            CancellationTokenRegistration ctr = default;
            if (cancellationToken.CanBeCanceled)
            {
                ctr = cancellationToken.Register(() =>
                {
                    try
                    {
                        signal.Cancel();
                    }
                    catch (Exception ex) when (ex is not OutOfMemoryException)
                    {
                    }
                });
            }

            var callback = new PromptCallback(PrimaryBiometricKind, tcs, ctr);
            prompt.Authenticate(signal, executor, callback);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            tcs.TrySetResult(new MobileBiometricResult(
                MobileBiometricStatus.Error,
                PrimaryBiometricKind,
                $"Biometric prompt error: {ex.Message}"));
        }
    }

    private static MobileBiometricKind DetectPrimaryModality(Context context)
    {
        var pm = context.PackageManager;
        if (pm is null)
        {
            return MobileBiometricKind.None;
        }

        var hasFingerprint = pm.HasSystemFeature(PackageManager.FeatureFingerprint);
        var hasFace = OperatingSystem.IsAndroidVersionAtLeast(29) && pm.HasSystemFeature(PackageManager.FeatureFace);
        var hasIris = OperatingSystem.IsAndroidVersionAtLeast(29) && pm.HasSystemFeature(PackageManager.FeatureIris);

        if ((hasFingerprint && hasFace) || hasIris)
        {
            return MobileBiometricKind.IrisOrMultiple;
        }
        if (hasFace)
        {
            return MobileBiometricKind.Face;
        }
        if (hasFingerprint)
        {
            return MobileBiometricKind.Fingerprint;
        }

        var keyguard = context.GetSystemService(Context.KeyguardService) as KeyguardManager;
        return keyguard is { IsDeviceSecure: true } ? MobileBiometricKind.DevicePasscode : MobileBiometricKind.None;
    }

    // Android BiometricManager.BIOMETRIC_* integer constants (API 29..36):
    // BIOMETRIC_SUCCESS=0, ERROR_HW_UNAVAILABLE=1, ERROR_NONE_ENROLLED=11, ERROR_NO_HARDWARE=12, ERROR_NOT_ENABLED_FOR_APPS=21
    private static MobileBiometricAvailability MapBiometricCode(int code) => code switch
    {
        0 => MobileBiometricAvailability.Available,
        11 => MobileBiometricAvailability.NotEnrolled,
        12 => MobileBiometricAvailability.NoHardware,
        1 => MobileBiometricAvailability.TemporarilyLockedOut,
        21 => MobileBiometricAvailability.PermissionDenied,
        _ => MobileBiometricAvailability.Unsupported
    };

    [System.Runtime.Versioning.SupportedOSPlatform("android28.0")]
    private sealed class PromptCallback(
        MobileBiometricKind defaultKind,
        TaskCompletionSource<MobileBiometricResult> tcs,
        CancellationTokenRegistration ctr) : BiometricPrompt.AuthenticationCallback
    {
        public override void OnAuthenticationSucceeded(BiometricPrompt.AuthenticationResult? result)
        {
            ctr.Dispose();
            var resolvedKind = defaultKind;
            if (OperatingSystem.IsAndroidVersionAtLeast(30)
                && result is not null
                && result.AuthenticationType == (int)AuthenticationResultType.DeviceCredential)
            {
                resolvedKind = MobileBiometricKind.DevicePasscode;
            }

            tcs.TrySetResult(new MobileBiometricResult(
                MobileBiometricStatus.Succeeded,
                resolvedKind,
                string.Create(CultureInfo.InvariantCulture, $"Authenticated ({resolvedKind})")));
        }

        public override void OnAuthenticationError(BiometricErrorCode errorCode, global::Java.Lang.ICharSequence? errString)
        {
            ctr.Dispose();
            var msg = errString?.ToString() ?? errorCode.ToString();
            // BIOMETRIC_ERROR_NEGATIVE_BUTTON = 13, BIOMETRIC_ERROR_NO_DEVICE_CREDENTIAL = 14
            var rawCode = (int)errorCode;
            var status = errorCode switch
            {
                BiometricErrorCode.Canceled
                or BiometricErrorCode.UserCanceled => MobileBiometricStatus.Canceled,
                BiometricErrorCode.Lockout
                or BiometricErrorCode.LockoutPermanent => MobileBiometricStatus.LockedOut,
                BiometricErrorCode.NoBiometrics
                or BiometricErrorCode.HwNotPresent => MobileBiometricStatus.NotAvailable,
                _ when rawCode == 13 => MobileBiometricStatus.Canceled,
                _ when rawCode == 14 => MobileBiometricStatus.NotAvailable,
                _ => MobileBiometricStatus.Error
            };

            tcs.TrySetResult(new MobileBiometricResult(status, defaultKind, msg));
        }
    }

    private sealed class NegativeButtonClickListener(
        MobileBiometricKind kind,
        TaskCompletionSource<MobileBiometricResult> tcs)
        : global::Java.Lang.Object, IDialogInterfaceOnClickListener
    {
        public void OnClick(IDialogInterface? dialog, int which)
        {
            tcs.TrySetResult(new MobileBiometricResult(MobileBiometricStatus.Canceled, kind, "Canceled by user."));
        }
    }

    private sealed class MainLooperExecutor : global::Java.Lang.Object, IExecutor
    {
        private readonly Handler _handler = new(Looper.MainLooper!);

        public void Execute(global::Java.Lang.IRunnable? command)
        {
            if (command is not null)
            {
                _ = _handler.Post(command);
            }
        }
    }
}
#pragma warning restore CA1422
#endif
