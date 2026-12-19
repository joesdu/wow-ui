using System.Runtime.Versioning;
using WowUI.Platform.Abstractions;

namespace WowUI.Platform.Desktop.MacOs;

/// <summary>
/// Pure Native AOT macOS file and folder dialog service invoking AppKit <c>NSOpenPanel</c> and <c>NSSavePanel</c>
/// directly via <see cref="ObjCRuntime"/> without third-party bindings or reflection.
/// </summary>
public sealed class MacOsFileDialogService : IFileDialogService
{
    private const long NsModalResponseOk = 1;

    /// <inheritdoc />
    public bool IsSupported => OperatingSystem.IsMacOS();

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<SelectedFileInfo>> ShowOpenFileDialogAsync(
        OpenFileDialogOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsMacOS())
        {
            return ValueTask.FromResult<IReadOnlyList<SelectedFileInfo>>(Array.Empty<SelectedFileInfo>());
        }

        var opts = options ?? new OpenFileDialogOptions();
        return ValueTask.FromResult(ShowOpenPanel(opts.Title, opts.InitialDirectory, opts.AllowMultiple, pickFolders: false, opts.Filters));
    }

    /// <inheritdoc />
    public ValueTask<SelectedFileInfo?> ShowSaveFileDialogAsync(
        SaveFileDialogOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsMacOS())
        {
            return ValueTask.FromResult<SelectedFileInfo?>(null);
        }

        var opts = options ?? new SaveFileDialogOptions();
        return ValueTask.FromResult(ShowSavePanel(opts));
    }

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<string>> ShowOpenFolderDialogAsync(
        OpenFolderDialogOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsMacOS())
        {
            return ValueTask.FromResult<IReadOnlyList<string>>(Array.Empty<string>());
        }

        var opts = options ?? new OpenFolderDialogOptions();
        var selected = ShowOpenPanel(opts.Title, opts.InitialDirectory, opts.AllowMultiple, pickFolders: true, Array.Empty<FileDialogFilter>());
        if (selected.Count == 0)
        {
            return ValueTask.FromResult<IReadOnlyList<string>>(Array.Empty<string>());
        }

        var paths = new string[selected.Count];
        for (var i = 0; i < selected.Count; i++) paths[i] = selected[i].Path;
        return ValueTask.FromResult<IReadOnlyList<string>>(paths);
    }

    [SupportedOSPlatform("macos")]
    private static IReadOnlyList<SelectedFileInfo> ShowOpenPanel(
        string? title,
        string? initialDir,
        bool allowMultiple,
        bool pickFolders,
        IReadOnlyList<FileDialogFilter> filters)
    {
        var pool = ObjCRuntime.PushAutoreleasePool();
        try
        {
            var clsOpenPanel = ObjCRuntime.GetClass("NSOpenPanel");
            if (clsOpenPanel == 0) return Array.Empty<SelectedFileInfo>();

            var panel = ObjCRuntime.SendIntPtr(clsOpenPanel, ObjCRuntime.Sel("openPanel"));
            if (panel == 0) return Array.Empty<SelectedFileInfo>();

            ObjCRuntime.SendVoid(panel, ObjCRuntime.Sel("setCanChooseFiles:"), (byte)(pickFolders ? 0 : 1));
            ObjCRuntime.SendVoid(panel, ObjCRuntime.Sel("setCanChooseDirectories:"), (byte)(pickFolders ? 1 : 0));
            ObjCRuntime.SendVoid(panel, ObjCRuntime.Sel("setAllowsMultipleSelection:"), (byte)(allowMultiple ? 1 : 0));

            ConfigureCommonPanel(panel, title, initialDir, filters);

            var response = (long)ObjCRuntime.SendNInt(panel, ObjCRuntime.Sel("runModal"));
            if (response != NsModalResponseOk)
            {
                return Array.Empty<SelectedFileInfo>();
            }

            var urls = ObjCRuntime.SendIntPtr(panel, ObjCRuntime.Sel("URLs"));
            if (urls == 0) return Array.Empty<SelectedFileInfo>();

            var count = (int)ObjCRuntime.SendNUInt(urls, ObjCRuntime.Sel("count"));
            if (count <= 0) return Array.Empty<SelectedFileInfo>();

            var list = new List<SelectedFileInfo>(count);
            var selObjectAtIndex = ObjCRuntime.Sel("objectAtIndex:");
            var selPath = ObjCRuntime.Sel("path");
            for (var i = 0; i < count; i++)
            {
                var url = ObjCRuntime.SendIntPtr(urls, selObjectAtIndex, (nuint)i);
                if (url == 0) continue;
                var nsPath = ObjCRuntime.SendIntPtr(url, selPath);
                var managed = ObjCRuntime.ReadNSString(nsPath);
                if (!string.IsNullOrEmpty(managed))
                {
                    list.Add(SelectedFileInfo.FromLocalPath(managed));
                }
            }
            return list;
        }
        finally
        {
            ObjCRuntime.PopAutoreleasePool(pool);
        }
    }

    [SupportedOSPlatform("macos")]
    private static SelectedFileInfo? ShowSavePanel(SaveFileDialogOptions opts)
    {
        var pool = ObjCRuntime.PushAutoreleasePool();
        try
        {
            var clsSavePanel = ObjCRuntime.GetClass("NSSavePanel");
            if (clsSavePanel == 0) return null;

            var panel = ObjCRuntime.SendIntPtr(clsSavePanel, ObjCRuntime.Sel("savePanel"));
            if (panel == 0) return null;

            ConfigureCommonPanel(panel, opts.Title, opts.InitialDirectory, opts.Filters);

            if (!string.IsNullOrWhiteSpace(opts.SuggestedFileName))
            {
                var nsName = ObjCRuntime.CreateNSString(opts.SuggestedFileName);
                ObjCRuntime.SendVoid(panel, ObjCRuntime.Sel("setNameFieldStringValue:"), nsName);
            }

            var response = (long)ObjCRuntime.SendNInt(panel, ObjCRuntime.Sel("runModal"));
            if (response != NsModalResponseOk)
            {
                return null;
            }

            var url = ObjCRuntime.SendIntPtr(panel, ObjCRuntime.Sel("URL"));
            if (url == 0) return null;
            var nsPath = ObjCRuntime.SendIntPtr(url, ObjCRuntime.Sel("path"));
            var managed = ObjCRuntime.ReadNSString(nsPath);
            return string.IsNullOrEmpty(managed) ? null : SelectedFileInfo.FromLocalPath(managed);
        }
        finally
        {
            ObjCRuntime.PopAutoreleasePool(pool);
        }
    }

    [SupportedOSPlatform("macos")]
    private static void ConfigureCommonPanel(nint panel, string? title, string? initialDir, IReadOnlyList<FileDialogFilter> filters)
    {
        if (!string.IsNullOrWhiteSpace(title))
        {
            var nsTitle = ObjCRuntime.CreateNSString(title);
            ObjCRuntime.SendVoid(panel, ObjCRuntime.Sel("setTitle:"), nsTitle);
        }

        if (!string.IsNullOrWhiteSpace(initialDir) && Directory.Exists(initialDir))
        {
            var clsUrl = ObjCRuntime.GetClass("NSURL");
            if (clsUrl != 0)
            {
                var nsDir = ObjCRuntime.CreateNSString(initialDir);
                var fileUrl = ObjCRuntime.SendIntPtr(clsUrl, ObjCRuntime.Sel("fileURLWithPath:isDirectory:"), nsDir, (byte)1);
                if (fileUrl != 0)
                {
                    ObjCRuntime.SendVoid(panel, ObjCRuntime.Sel("setDirectoryURL:"), fileUrl);
                }
            }
        }

        if (filters is { Count: > 0 })
        {
            var clsMutArray = ObjCRuntime.GetClass("NSMutableArray");
            if (clsMutArray != 0)
            {
                var array = ObjCRuntime.SendIntPtr(clsMutArray, ObjCRuntime.Sel("array"));
                var selAdd = ObjCRuntime.Sel("addObject:");
                var added = 0;
                for (var i = 0; i < filters.Count; i++)
                {
                    var exts = filters[i].Extensions;
                    for (var k = 0; k < exts.Count; k++)
                    {
                        var clean = exts[k]?.Trim().TrimStart('*', '.');
                        if (!string.IsNullOrEmpty(clean))
                        {
                            ObjCRuntime.SendVoid(array, selAdd, ObjCRuntime.CreateNSString(clean));
                            added++;
                        }
                    }
                }
                if (added > 0)
                {
                    ObjCRuntime.SendVoid(panel, ObjCRuntime.Sel("setAllowedFileTypes:"), array);
                }
            }
        }
    }
}
