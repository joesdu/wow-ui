#if IOS
#pragma warning disable CA1422 // Compatibility across iOS 15..27 SDKs
using Foundation;
using UIKit;
using UniformTypeIdentifiers;
using WowUI.Platform.Abstractions;
using IosIoPath = System.IO.Path;

namespace WowUI.Platform.Mobile.Ios;

/// <summary>
/// Live iOS <see cref="IFileDialogService"/> backed by <see cref="UIDocumentPickerViewController"/>
/// and <see cref="UTTypes"/> for opening files, selecting folders, and exporting documents.
/// </summary>
public sealed class IosFileDialogService : IFileDialogService
{
    private readonly Lock _gate = new();
    private Func<UIViewController?>? _presenterProvider;
    private DocumentPickerDelegate? _activeDelegate;

    /// <summary>Binds or detaches the <see cref="UIViewController"/> presenter callback used to display document pickers.</summary>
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
    public ValueTask<IReadOnlyList<SelectedFileInfo>> ShowOpenFileDialogAsync(
        OpenFileDialogOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled<IReadOnlyList<SelectedFileInfo>>(cancellationToken);
        }

        var tcs = new TaskCompletionSource<IReadOnlyList<SelectedFileInfo>>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (cancellationToken.CanBeCanceled)
        {
            _ = cancellationToken.Register(() => tcs.TrySetCanceled(cancellationToken));
        }

        DispatchToMain(() =>
        {
            try
            {
                var presenter = ResolvePresenterOnMainThread();
                if (presenter is null)
                {
                    tcs.TrySetResult(Array.Empty<SelectedFileInfo>());
                    return;
                }

                var types = ResolveContentTypes(options?.Filters);
                var picker = new UIDocumentPickerViewController(types, asCopy: true)
                {
                    AllowsMultipleSelection = options?.AllowMultiple == true
                };

                var del = new DocumentPickerDelegate(urls =>
                {
                    _activeDelegate = null;
                    if (urls is null || urls.Length == 0)
                    {
                        tcs.TrySetResult(Array.Empty<SelectedFileInfo>());
                        return;
                    }

                    var list = new List<SelectedFileInfo>(urls.Length);
                    for (var i = 0; i < urls.Length; i++)
                    {
                        var path = urls[i].Path ?? urls[i].AbsoluteString ?? string.Empty;
                        if (!string.IsNullOrEmpty(path))
                        {
                            list.Add(SelectedFileInfo.FromLocalPath(path));
                        }
                    }

                    tcs.TrySetResult(list);
                });

                _activeDelegate = del;
                picker.WeakDelegate = del;
                presenter.PresentViewController(picker, animated: true, completionHandler: null);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Console.WriteLine($"[WowUI.iOS] Open file picker failed: {ex.Message}");
                _activeDelegate = null;
                tcs.TrySetResult(Array.Empty<SelectedFileInfo>());
            }
        });

        return new ValueTask<IReadOnlyList<SelectedFileInfo>>(tcs.Task);
    }

    /// <inheritdoc />
    public ValueTask<SelectedFileInfo?> ShowSaveFileDialogAsync(
        SaveFileDialogOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled<SelectedFileInfo?>(cancellationToken);
        }

        var tcs = new TaskCompletionSource<SelectedFileInfo?>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (cancellationToken.CanBeCanceled)
        {
            _ = cancellationToken.Register(() => tcs.TrySetCanceled(cancellationToken));
        }

        DispatchToMain(() =>
        {
            try
            {
                var presenter = ResolvePresenterOnMainThread();
                if (presenter is null)
                {
                    tcs.TrySetResult(null);
                    return;
                }

                var fileName = string.IsNullOrWhiteSpace(options?.SuggestedFileName) ? "document.dat" : options.SuggestedFileName;
                var stagingPath = IosIoPath.Combine(IosIoPath.GetTempPath(), fileName);
                File.WriteAllBytes(stagingPath, options?.BrowserDownloadContent ?? []);
                using var url = NSUrl.FromFilename(stagingPath);

                var picker = new UIDocumentPickerViewController([url], asCopy: true);
                var del = new DocumentPickerDelegate(urls =>
                {
                    _activeDelegate = null;
                    if (urls is { Length: > 0 })
                    {
                        var dest = urls[0].Path ?? urls[0].AbsoluteString ?? stagingPath;
                        tcs.TrySetResult(SelectedFileInfo.FromLocalPath(dest));
                    }
                    else
                    {
                        tcs.TrySetResult(null);
                    }
                });

                _activeDelegate = del;
                picker.WeakDelegate = del;
                presenter.PresentViewController(picker, animated: true, completionHandler: null);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Console.WriteLine($"[WowUI.iOS] Save file picker failed: {ex.Message}");
                _activeDelegate = null;
                tcs.TrySetResult(null);
            }
        });

        return new ValueTask<SelectedFileInfo?>(tcs.Task);
    }

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<string>> ShowOpenFolderDialogAsync(
        OpenFolderDialogOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled<IReadOnlyList<string>>(cancellationToken);
        }

        var tcs = new TaskCompletionSource<IReadOnlyList<string>>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (cancellationToken.CanBeCanceled)
        {
            _ = cancellationToken.Register(() => tcs.TrySetCanceled(cancellationToken));
        }

        DispatchToMain(() =>
        {
            try
            {
                var presenter = ResolvePresenterOnMainThread();
                if (presenter is null)
                {
                    tcs.TrySetResult(Array.Empty<string>());
                    return;
                }

                var picker = new UIDocumentPickerViewController([UTTypes.Folder], asCopy: false)
                {
                    AllowsMultipleSelection = options?.AllowMultiple == true
                };

                var del = new DocumentPickerDelegate(urls =>
                {
                    _activeDelegate = null;
                    if (urls is null || urls.Length == 0)
                    {
                        tcs.TrySetResult(Array.Empty<string>());
                        return;
                    }

                    var dirs = new List<string>(urls.Length);
                    for (var i = 0; i < urls.Length; i++)
                    {
                        var path = urls[i].Path ?? urls[i].AbsoluteString;
                        if (!string.IsNullOrEmpty(path))
                        {
                            dirs.Add(path);
                        }
                    }

                    tcs.TrySetResult(dirs);
                });

                _activeDelegate = del;
                picker.WeakDelegate = del;
                presenter.PresentViewController(picker, animated: true, completionHandler: null);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Console.WriteLine($"[WowUI.iOS] Folder picker failed: {ex.Message}");
                _activeDelegate = null;
                tcs.TrySetResult(Array.Empty<string>());
            }
        });

        return new ValueTask<IReadOnlyList<string>>(tcs.Task);
    }

    private UIViewController? ResolvePresenterOnMainThread()
    {
        Func<UIViewController?>? provider;
        lock (_gate)
        {
            provider = _presenterProvider;
        }

        var controller = provider?.Invoke();
        while (controller?.PresentedViewController is { } presented)
        {
            controller = presented;
        }

        return controller;
    }

    private static UTType[] ResolveContentTypes(IReadOnlyList<FileDialogFilter>? filters)
    {
        if (filters is null || filters.Count == 0)
        {
            return [UTTypes.Item];
        }

        var types = new List<UTType>(4);
        for (var i = 0; i < filters.Count; i++)
        {
            var exts = filters[i].Extensions;
            for (var j = 0; j < exts.Count; j++)
            {
                var ext = exts[j].Trim().TrimStart('.');
                if (ext.Length > 0 && UTType.CreateFromExtension(ext) is { } ut)
                {
                    types.Add(ut);
                }
            }
        }

        return types.Count == 0 ? [UTTypes.Item] : [.. types];
    }

    private static void DispatchToMain(Action action)
    {
        if (NSThread.IsMain)
        {
            action();
        }
        else
        {
            NSRunLoop.Main.BeginInvokeOnMainThread(action);
        }
    }

    private sealed class DocumentPickerDelegate(Action<NSUrl[]?> onCompleted) : UIDocumentPickerDelegate
    {
        public override void DidPickDocument(UIDocumentPickerViewController controller, NSUrl[] urls)
        {
            controller.WeakDelegate = null;
            onCompleted(urls);
        }

        public override void WasCancelled(UIDocumentPickerViewController controller)
        {
            controller.WeakDelegate = null;
            onCompleted(null);
        }
    }
}
#pragma warning restore CA1422
#endif
