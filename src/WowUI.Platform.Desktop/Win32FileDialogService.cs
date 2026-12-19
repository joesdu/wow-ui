using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using WowUI.Platform.Abstractions;

namespace WowUI.Platform.Desktop;

/// <summary>
/// Pure Native AOT Windows file and folder dialog service invoking COM <c>IFileOpenDialog</c> and
/// <c>IFileSaveDialog</c> directly through <c>[LibraryImport]</c> and raw unmanaged COM vtable function pointers
/// (zero reflection, zero <c>[ComImport]</c>, zero IL2xxx/IL3xxx warnings). Runs dialogs on a dedicated STA thread
/// so the UI render loop is never blocked on COM apartment constraints.
/// </summary>
public sealed unsafe partial class Win32FileDialogService : IFileDialogService
{
    private const uint CoInitApartmentThreaded = 0x2;
    private const uint CoInitDisableOle1Dde = 0x4;
    private const uint ClsctxInprocServer = 0x1;

    private const int HResultOk = 0;
    private const int HResultFalse = 1;
    private const int HResultCancelled = unchecked((int)0x800704C7); // HRESULT_FROM_WIN32(ERROR_CANCELLED)
    private const uint SigdnFileSysPath = 0x80058000u;

    private const uint FosOverwritePrompt = 0x00000002u;
    private const uint FosNoChangeDir = 0x00000008u;
    private const uint FosPickFolders = 0x00000020u;
    private const uint FosForceFileSystem = 0x00000040u;
    private const uint FosAllowMultiSelect = 0x00000200u;
    private const uint FosPathMustExist = 0x00000800u;
    private const uint FosFileMustExist = 0x00001000u;

    private static readonly Guid ClsidFileOpenDialog = new("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7");
    private static readonly Guid ClsidFileSaveDialog = new("C0B4E2F3-BA21-4773-8DBA-335EC946EB8B");
    private static readonly Guid IidIFileOpenDialog = new("D57C7288-D4AD-4768-BE02-9D969532D960");
    private static readonly Guid IidIFileSaveDialog = new("84BCCD23-5FDE-4CDB-AEA4-AF64B83D78AB");
    private static readonly Guid IidIShellItem = new("43826D1E-E718-42EE-BC55-A1E261C37BFE");

    private readonly nint _defaultOwnerHwnd;

    /// <summary>Creates a new Win32 file dialog service optionally owned by <paramref name="defaultOwnerHwnd"/>.</summary>
    public Win32FileDialogService(nint defaultOwnerHwnd = 0)
    {
        _defaultOwnerHwnd = defaultOwnerHwnd;
    }

    /// <inheritdoc />
    public bool IsSupported => OperatingSystem.IsWindows();

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<SelectedFileInfo>> ShowOpenFileDialogAsync(
        OpenFileDialogOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsWindows())
        {
            return ValueTask.FromResult<IReadOnlyList<SelectedFileInfo>>(Array.Empty<SelectedFileInfo>());
        }

        var opts = options ?? new OpenFileDialogOptions();
        var owner = opts.OwnerWindowHandle != 0 ? opts.OwnerWindowHandle : _defaultOwnerHwnd;
        return new ValueTask<IReadOnlyList<SelectedFileInfo>>(RunOpenOnStaAsync(
            opts.Title, opts.InitialDirectory, opts.AllowMultiple, pickFolders: false, opts.Filters, owner, cancellationToken));
    }

    /// <inheritdoc />
    public ValueTask<SelectedFileInfo?> ShowSaveFileDialogAsync(
        SaveFileDialogOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsWindows())
        {
            return ValueTask.FromResult<SelectedFileInfo?>(null);
        }

        var opts = options ?? new SaveFileDialogOptions();
        var owner = opts.OwnerWindowHandle != 0 ? opts.OwnerWindowHandle : _defaultOwnerHwnd;
        return new ValueTask<SelectedFileInfo?>(RunSaveOnStaAsync(opts, owner, cancellationToken));
    }

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<string>> ShowOpenFolderDialogAsync(
        OpenFolderDialogOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsWindows())
        {
            return ValueTask.FromResult<IReadOnlyList<string>>(Array.Empty<string>());
        }

        var opts = options ?? new OpenFolderDialogOptions();
        var owner = opts.OwnerWindowHandle != 0 ? opts.OwnerWindowHandle : _defaultOwnerHwnd;
        return new ValueTask<IReadOnlyList<string>>(RunOpenFolderOnStaAsync(opts, owner, cancellationToken));
    }

    [SupportedOSPlatform("windows")]
    private static Task<IReadOnlyList<SelectedFileInfo>> RunOpenOnStaAsync(
        string? title,
        string? initialDir,
        bool allowMultiple,
        bool pickFolders,
        IReadOnlyList<FileDialogFilter> filters,
        nint ownerHwnd,
        CancellationToken cancellationToken)
        => RunOnStaThreadAsync(
            () => ShowOpenDialogCore(title, initialDir, allowMultiple, pickFolders, filters, ownerHwnd),
            cancellationToken);

    [SupportedOSPlatform("windows")]
    private static Task<SelectedFileInfo?> RunSaveOnStaAsync(
        SaveFileDialogOptions opts,
        nint ownerHwnd,
        CancellationToken cancellationToken)
        => RunOnStaThreadAsync(() => ShowSaveDialogCore(opts, ownerHwnd), cancellationToken);

    [SupportedOSPlatform("windows")]
    private static Task<IReadOnlyList<string>> RunOpenFolderOnStaAsync(
        OpenFolderDialogOptions opts,
        nint ownerHwnd,
        CancellationToken cancellationToken)
        => RunOnStaThreadAsync<IReadOnlyList<string>>(
            () =>
            {
                var files = ShowOpenDialogCore(opts.Title, opts.InitialDirectory, opts.AllowMultiple, pickFolders: true, Array.Empty<FileDialogFilter>(), ownerHwnd);
                if (files.Count == 0) return Array.Empty<string>();
                var paths = new string[files.Count];
                for (var i = 0; i < files.Count; i++) paths[i] = files[i].Path;
                return paths;
            },
            cancellationToken);

    /// <summary>Formats a <see cref="FileDialogFilter"/> extension list into a Win32 <c>COMDLG_FILTERSPEC</c> semicolon spec (e.g. <c>"*.png;*.jpg"</c>).</summary>
    public static string BuildWin32FilterSpec(IReadOnlyList<string> extensions)
    {
        if (extensions is null || extensions.Count == 0)
        {
            return "*.*";
        }

        var parts = new List<string>(extensions.Count);
        for (var i = 0; i < extensions.Count; i++)
        {
            var clean = extensions[i]?.Trim().TrimStart('*', '.');
            if (!string.IsNullOrEmpty(clean))
            {
                parts.Add("*." + clean);
            }
        }
        return parts.Count > 0 ? string.Join(';', parts) : "*.*";
    }

    [SupportedOSPlatform("windows")]
    private static Task<T> RunOnStaThreadAsync<T>(Func<T> action, CancellationToken ct)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            if (ct.IsCancellationRequested)
            {
                tcs.TrySetCanceled(ct);
                return;
            }
            try
            {
                tcs.TrySetResult(action());
            }
            catch (OperationCanceledException oce)
            {
                tcs.TrySetCanceled(oce.CancellationToken);
            }
            catch (Exception ex)
            {
                tcs.TrySetException(ex);
            }
        })
        {
            IsBackground = true,
            Name = "WowUI-Win32FileDialog"
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return tcs.Task;
    }

    [SupportedOSPlatform("windows")]
    private static IReadOnlyList<SelectedFileInfo> ShowOpenDialogCore(
        string? title,
        string? initialDir,
        bool allowMultiple,
        bool pickFolders,
        IReadOnlyList<FileDialogFilter> filters,
        nint ownerHwnd)
    {
        var initHr = CoInitializeEx(0, CoInitApartmentThreaded | CoInitDisableOle1Dde);
        var shouldUninit = initHr is HResultOk or HResultFalse;
        nint dialog = 0;
        nint resultsArray = 0;

        try
        {
            var clsid = ClsidFileOpenDialog;
            var iid = IidIFileOpenDialog;
            var hr = CoCreateInstance(&clsid, 0, ClsctxInprocServer, &iid, &dialog);
            if (hr < 0 || dialog == 0)
            {
                return Array.Empty<SelectedFileInfo>();
            }

            var vtable = *(nint**)dialog;
            var getOptions = (delegate* unmanaged[Stdcall]<nint, uint*, int>)vtable[10];
            var setOptions = (delegate* unmanaged[Stdcall]<nint, uint, int>)vtable[9];
            uint fos = 0;
            _ = getOptions(dialog, &fos);
            fos |= FosForceFileSystem | FosPathMustExist | FosNoChangeDir;
            if (pickFolders) fos |= FosPickFolders;
            else fos |= FosFileMustExist;
            if (allowMultiple) fos |= FosAllowMultiSelect;
            _ = setOptions(dialog, fos);

            ConfigureCommonDialog(dialog, vtable, title, initialDir, filters);

            var show = (delegate* unmanaged[Stdcall]<nint, nint, int>)vtable[3];
            var showHr = show(dialog, ownerHwnd);
            if (showHr == HResultCancelled || showHr < 0)
            {
                return Array.Empty<SelectedFileInfo>();
            }

            var getResults = (delegate* unmanaged[Stdcall]<nint, nint*, int>)vtable[27];
            if (getResults(dialog, &resultsArray) < 0 || resultsArray == 0)
            {
                return Array.Empty<SelectedFileInfo>();
            }

            var arrVtable = *(nint**)resultsArray;
            var getCount = (delegate* unmanaged[Stdcall]<nint, uint*, int>)arrVtable[7];
            var getItemAt = (delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)arrVtable[8];

            uint count = 0;
            if (getCount(resultsArray, &count) < 0 || count == 0)
            {
                return Array.Empty<SelectedFileInfo>();
            }

            var list = new List<SelectedFileInfo>((int)count);
            for (uint i = 0; i < count; i++)
            {
                nint item = 0;
                if (getItemAt(resultsArray, i, &item) >= 0 && item != 0)
                {
                    try
                    {
                        var path = ReadShellItemPath(item);
                        if (!string.IsNullOrEmpty(path))
                        {
                            list.Add(SelectedFileInfo.FromLocalPath(path));
                        }
                    }
                    finally
                    {
                        ReleaseCom(item);
                    }
                }
            }

            return list;
        }
        finally
        {
            ReleaseCom(resultsArray);
            ReleaseCom(dialog);
            if (shouldUninit) CoUninitialize();
        }
    }

    [SupportedOSPlatform("windows")]
    private static SelectedFileInfo? ShowSaveDialogCore(SaveFileDialogOptions opts, nint ownerHwnd)
    {
        var initHr = CoInitializeEx(0, CoInitApartmentThreaded | CoInitDisableOle1Dde);
        var shouldUninit = initHr is HResultOk or HResultFalse;
        nint dialog = 0;
        nint resultItem = 0;

        try
        {
            var clsid = ClsidFileSaveDialog;
            var iid = IidIFileSaveDialog;
            var hr = CoCreateInstance(&clsid, 0, ClsctxInprocServer, &iid, &dialog);
            if (hr < 0 || dialog == 0)
            {
                return null;
            }

            var vtable = *(nint**)dialog;
            var getOptions = (delegate* unmanaged[Stdcall]<nint, uint*, int>)vtable[10];
            var setOptions = (delegate* unmanaged[Stdcall]<nint, uint, int>)vtable[9];
            uint fos = 0;
            _ = getOptions(dialog, &fos);
            fos |= FosForceFileSystem | FosPathMustExist | FosNoChangeDir;
            if (opts.OverwritePrompt) fos |= FosOverwritePrompt;
            else fos &= ~FosOverwritePrompt;
            _ = setOptions(dialog, fos);

            ConfigureCommonDialog(dialog, vtable, opts.Title, opts.InitialDirectory, opts.Filters);

            if (!string.IsNullOrWhiteSpace(opts.SuggestedFileName))
            {
                var setFileName = (delegate* unmanaged[Stdcall]<nint, char*, int>)vtable[15];
                fixed (char* pName = opts.SuggestedFileName)
                {
                    _ = setFileName(dialog, pName);
                }
            }

            if (!string.IsNullOrWhiteSpace(opts.DefaultExtension))
            {
                var ext = opts.DefaultExtension.Trim().TrimStart('.');
                if (ext.Length > 0)
                {
                    var setDefaultExt = (delegate* unmanaged[Stdcall]<nint, char*, int>)vtable[22];
                    fixed (char* pExt = ext)
                    {
                        _ = setDefaultExt(dialog, pExt);
                    }
                }
            }

            var show = (delegate* unmanaged[Stdcall]<nint, nint, int>)vtable[3];
            var showHr = show(dialog, ownerHwnd);
            if (showHr == HResultCancelled || showHr < 0)
            {
                return null;
            }

            var getResult = (delegate* unmanaged[Stdcall]<nint, nint*, int>)vtable[20];
            if (getResult(dialog, &resultItem) < 0 || resultItem == 0)
            {
                return null;
            }

            var path = ReadShellItemPath(resultItem);
            return string.IsNullOrEmpty(path) ? null : SelectedFileInfo.FromLocalPath(path);
        }
        finally
        {
            ReleaseCom(resultItem);
            ReleaseCom(dialog);
            if (shouldUninit) CoUninitialize();
        }
    }

    [SupportedOSPlatform("windows")]
    private static void ConfigureCommonDialog(
        nint dialog,
        nint* vtable,
        string? title,
        string? initialDir,
        IReadOnlyList<FileDialogFilter> filters)
    {
        if (!string.IsNullOrWhiteSpace(title))
        {
            var setTitle = (delegate* unmanaged[Stdcall]<nint, char*, int>)vtable[17];
            fixed (char* pTitle = title)
            {
                _ = setTitle(dialog, pTitle);
            }
        }

        if (!string.IsNullOrWhiteSpace(initialDir) && Directory.Exists(initialDir))
        {
            nint folderItem = 0;
            var iidShellItem = IidIShellItem;
            fixed (char* pDir = initialDir)
            {
                if (SHCreateItemFromParsingName(pDir, 0, &iidShellItem, &folderItem) >= 0 && folderItem != 0)
                {
                    try
                    {
                        var setFolder = (delegate* unmanaged[Stdcall]<nint, nint, int>)vtable[12];
                        _ = setFolder(dialog, folderItem);
                    }
                    finally
                    {
                        ReleaseCom(folderItem);
                    }
                }
            }
        }

        if (filters is { Count: > 0 })
        {
            var specs = new ComDlgFilterSpec[filters.Count];
            var allocated = new List<nint>(filters.Count * 2);
            try
            {
                for (var i = 0; i < filters.Count; i++)
                {
                    var namePtr = Marshal.StringToHGlobalUni(string.IsNullOrWhiteSpace(filters[i].Name) ? "Files" : filters[i].Name);
                    var specPtr = Marshal.StringToHGlobalUni(BuildWin32FilterSpec(filters[i].Extensions));
                    allocated.Add(namePtr);
                    allocated.Add(specPtr);
                    specs[i] = new ComDlgFilterSpec { Name = namePtr, Spec = specPtr };
                }

                var setFileTypes = (delegate* unmanaged[Stdcall]<nint, uint, ComDlgFilterSpec*, int>)vtable[4];
                fixed (ComDlgFilterSpec* pSpecs = specs)
                {
                    _ = setFileTypes(dialog, (uint)specs.Length, pSpecs);
                }
                var setFileTypeIndex = (delegate* unmanaged[Stdcall]<nint, uint, int>)vtable[5];
                _ = setFileTypeIndex(dialog, 1u);
            }
            finally
            {
                for (var i = 0; i < allocated.Count; i++)
                {
                    Marshal.FreeHGlobal(allocated[i]);
                }
            }
        }
    }

    [SupportedOSPlatform("windows")]
    private static string? ReadShellItemPath(nint shellItem)
    {
        var vtable = *(nint**)shellItem;
        var getDisplayName = (delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)vtable[5];
        nint pszName = 0;
        if (getDisplayName(shellItem, SigdnFileSysPath, &pszName) < 0 || pszName == 0)
        {
            return null;
        }
        try
        {
            return Marshal.PtrToStringUni(pszName);
        }
        finally
        {
            CoTaskMemFree(pszName);
        }
    }

    private static void ReleaseCom(nint ptr)
    {
        if (ptr == 0) return;
        var vtable = *(nint**)ptr;
        var release = (delegate* unmanaged[Stdcall]<nint, uint>)vtable[2];
        _ = release(ptr);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ComDlgFilterSpec
    {
        public nint Name;
        public nint Spec;
    }

    [LibraryImport("ole32.dll")]
    private static partial int CoInitializeEx(nint pvReserved, uint dwCoInit);

    [LibraryImport("ole32.dll")]
    private static partial void CoUninitialize();

    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(Guid* rclsid, nint pUnkOuter, uint dwClsContext, Guid* riid, nint* ppv);

    [LibraryImport("ole32.dll")]
    private static partial void CoTaskMemFree(nint pv);

    [LibraryImport("shell32.dll")]
    private static partial int SHCreateItemFromParsingName(char* pszPath, nint pbc, Guid* riid, nint* ppv);
}
