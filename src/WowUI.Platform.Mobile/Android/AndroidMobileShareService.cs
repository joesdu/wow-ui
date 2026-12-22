#if ANDROID
using Android.App;
using Android.Content;
using Android.Util;
using WowUI.Platform.Abstractions;

namespace WowUI.Platform.Mobile.Android;

/// <summary>
/// Live Android <see cref="IMobileShareService"/> presenting the system share chooser via <see cref="Intent.ActionSend"/>.
/// </summary>
public sealed class AndroidMobileShareService : IMobileShareService
{
    private const string LogTag = "WowUI.Share";
    private readonly Activity _activity;

    public AndroidMobileShareService(Activity activity)
    {
        ArgumentNullException.ThrowIfNull(activity);
        _activity = activity;
    }

    /// <inheritdoc />
    public bool IsSupported => true;

    /// <inheritdoc />
    public ValueTask<bool> ShareAsync(MobileShareRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled<bool>(cancellationToken);
        }

        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _activity.RunOnUiThread(() =>
        {
            try
            {
                var body = !string.IsNullOrEmpty(request.Text) && !string.IsNullOrEmpty(request.Url)
                    ? $"{request.Text}\n{request.Url}"
                    : request.Text ?? request.Url ?? request.Title ?? string.Empty;

                using var sendIntent = new Intent(Intent.ActionSend);
                sendIntent.SetType(string.IsNullOrWhiteSpace(request.MimeType) ? "text/plain" : request.MimeType);
                sendIntent.PutExtra(Intent.ExtraText, body);
                if (!string.IsNullOrWhiteSpace(request.Title))
                {
                    sendIntent.PutExtra(Intent.ExtraSubject, request.Title);
                }

                using var chooser = Intent.CreateChooser(sendIntent, request.Title ?? "Share");
                if (chooser is null)
                {
                    tcs.TrySetResult(false);
                    return;
                }

                _activity.StartActivity(chooser);
                tcs.TrySetResult(true);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Log.Warn(LogTag, $"Share chooser launch failed: {ex.Message}");
                tcs.TrySetResult(false);
            }
        });

        return new ValueTask<bool>(tcs.Task);
    }
}
#endif
