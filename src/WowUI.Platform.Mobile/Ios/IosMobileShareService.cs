#if IOS
#pragma warning disable CA1422 // Compatibility across iOS 15..27 SDKs
using CoreGraphics;
using Foundation;
using UIKit;
using WowUI.Platform.Abstractions;

namespace WowUI.Platform.Mobile.Ios;

/// <summary>
/// Live iOS <see cref="IMobileShareService"/> presenting <see cref="UIActivityViewController"/>
/// with safe iPad popover source anchoring.
/// </summary>
public sealed class IosMobileShareService : IMobileShareService
{
    private readonly Lock _gate = new();
    private Func<UIViewController?>? _presenterProvider;

    /// <summary>Binds or detaches the <see cref="UIViewController"/> presenter callback used to present share sheets.</summary>
    public void AttachPresenter(Func<UIViewController?>? presenterProvider)
    {
        lock (_gate)
        {
            _presenterProvider = presenterProvider;
        }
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
        void Present()
        {
            try
            {
                Func<UIViewController?>? provider;
                lock (_gate)
                {
                    provider = _presenterProvider;
                }

                var presenter = provider?.Invoke();
                while (presenter?.PresentedViewController is { } presented)
                {
                    presenter = presented;
                }

                if (presenter is null)
                {
                    tcs.TrySetResult(false);
                    return;
                }

                var items = new List<NSObject>(3);
                if (!string.IsNullOrEmpty(request.Text))
                {
                    items.Add(new NSString(request.Text));
                }

                if (!string.IsNullOrEmpty(request.Url) && NSUrl.FromString(request.Url) is { } nsUrl)
                {
                    items.Add(nsUrl);
                }

                if (!string.IsNullOrEmpty(request.FilePath) && File.Exists(request.FilePath))
                {
                    items.Add(NSUrl.FromFilename(request.FilePath));
                }

                if (items.Count == 0 && !string.IsNullOrEmpty(request.Title))
                {
                    items.Add(new NSString(request.Title));
                }

                if (items.Count == 0)
                {
                    tcs.TrySetResult(false);
                    return;
                }

                var activityController = new UIActivityViewController([.. items], null);
                if (activityController.PopoverPresentationController is { } popover && presenter.View is { } view)
                {
                    popover.SourceView = view;
                    popover.SourceRect = new CGRect(view.Bounds.Width * 0.5, view.Bounds.Height * 0.5, 1, 1);
                    popover.PermittedArrowDirections = 0;
                }

                presenter.PresentViewController(activityController, animated: true, completionHandler: null);
                tcs.TrySetResult(true);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Console.WriteLine($"[WowUI.iOS] UIActivityViewController share failed: {ex.Message}");
                tcs.TrySetResult(false);
            }
        }

        if (NSThread.IsMain)
        {
            Present();
        }
        else
        {
            NSRunLoop.Main.BeginInvokeOnMainThread(Present);
        }

        return new ValueTask<bool>(tcs.Task);
    }
}
#pragma warning restore CA1422
#endif
