using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using WowUI.AntDesign;
using WowUI.ArcDesign;
using WowUI.Core;
using WowUI.Desktop;
using WowUI.Platform.Abstractions;
using WowUI.Platform.Browser;
using WowUI.Platform.Desktop;
using WowUI.Platform.Desktop.Linux;
using WowUI.Reactive;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// Headless verification of M25-02: multi-window lifecycle, per-window runtime isolation, parent-child modal
/// input suppression, cancelable Closing + OwnerClosing cascading, cross-platform native file dialog adapters,
/// and AntUpload / AntUploadDragger / ArcAvatarUpload ambient file dialog integration.
/// </summary>
public sealed class MultiWindowAndFileDialogTests
{
    private static WowUIDesktopApplicationBuilder CreateHeadlessBuilder(IFileDialogService? fileDialogs = null)
    {
        var builder = WowUIDesktopApplication.CreateBuilder(["--headless"]);
        builder.Logging.ClearProviders();
        builder.Window.Width = 640;
        builder.Window.Height = 480;
        builder.Window.FileDialogs = fileDialogs;
        return builder;
    }

    [Fact]
    public void FileDialogFilter_AndPlatformFormatters_NormalizeExtensionsAndArguments()
    {
        var parsed = FileDialogFilter.FromAcceptString(".png, .jpg, image/*, application/pdf, .docx");
        Assert.NotEmpty(parsed);
        Assert.Contains(parsed, static f => f.Extensions.Contains("png", StringComparer.OrdinalIgnoreCase));
        Assert.Contains(parsed, static f => f.Extensions.Contains("pdf", StringComparer.OrdinalIgnoreCase));
        Assert.Contains(parsed, static f => f.Extensions.Contains("docx", StringComparer.OrdinalIgnoreCase));

        Assert.Equal("*.png;*.jpg;*.webp", Win32FileDialogService.BuildWin32FilterSpec(["png", "*.jpg", ".webp"]));
        Assert.Equal("*.*", Win32FileDialogService.BuildWin32FilterSpec([]));

        var filters = new[]
        {
            new FileDialogFilter("Images", ["png", "jpg"]),
            new FileDialogFilter("Documents", ["pdf"])
        };

        var zenityOpen = LinuxFileDialogService.BuildZenityOpenArgs("Choose Files", "/home/user", allowMultiple: true, pickFolders: false, filters);
        Assert.Contains("--file-selection", zenityOpen);
        Assert.Contains("--multiple", zenityOpen);
        Assert.Contains("--title", zenityOpen);
        Assert.Contains("Choose Files", zenityOpen);
        Assert.Contains("--filename", zenityOpen);
        Assert.Contains("/home/user/", zenityOpen);
        Assert.Contains("--file-filter=Images | *.png *.jpg", zenityOpen);
        Assert.Contains("--file-filter=Documents | *.pdf", zenityOpen);

        var zenityFolder = LinuxFileDialogService.BuildZenityOpenArgs("Pick Folder", null, allowMultiple: false, pickFolders: true, []);
        Assert.Contains("--directory", zenityFolder);
        Assert.DoesNotContain("--multiple", zenityFolder);

        var zenitySave = LinuxFileDialogService.BuildZenitySaveArgs(new SaveFileDialogOptions
        {
            Title = "Save Report",
            InitialDirectory = "/tmp",
            SuggestedFileName = "report.pdf",
            OverwritePrompt = true
        });
        Assert.Contains("--save", zenitySave);
        Assert.Contains("--confirm-overwrite", zenitySave);

        var kdialogOpen = LinuxFileDialogService.BuildKdialogOpenArgs("Open", "/tmp", allowMultiple: true, pickFolders: false, filters);
        Assert.Contains("--getopenfilename", kdialogOpen);
        Assert.Contains("--multiple", kdialogOpen);
        Assert.Contains("--separate-output", kdialogOpen);
        Assert.Contains("Images (*.png *.jpg);;Documents (*.pdf)", kdialogOpen);

        var kdialogSave = LinuxFileDialogService.BuildKdialogSaveArgs(new SaveFileDialogOptions
        {
            Title = "Save",
            SuggestedFileName = "out.txt"
        });
        Assert.Contains("--getsavefilename", kdialogSave);
        Assert.Contains("out.txt", kdialogSave);

        Assert.Equal("/home/user/my file.txt", LinuxFileDialogService.NormalizePortalOrLocalPath("file:///home/user/my%20file.txt"));
        Assert.Equal("/var/tmp/a.png", LinuxFileDialogService.NormalizePortalOrLocalPath("  /var/tmp/a.png  "));

        Assert.Equal(".png,.jpg,.pdf", BrowserFileDialogService.BuildAcceptAttribute(filters));
        Assert.Equal("notes.md", BrowserFileDialogService.ResolveSuggestedFileName("notes", ".md"));
        Assert.Equal("already.json", BrowserFileDialogService.ResolveSuggestedFileName("already.json", ".md"));
    }

    [Fact]
    public async Task InMemoryFileDialogService_AndAmbientRegistration_WorkDeterministically()
    {
        var ct = TestContext.Current.CancellationToken;
        Assert.False(UnsupportedFileDialogService.Instance.IsSupported);
        Assert.Empty(await UnsupportedFileDialogService.Instance.ShowOpenFileDialogAsync(cancellationToken: ct));
        Assert.Null(await UnsupportedFileDialogService.Instance.ShowSaveFileDialogAsync(cancellationToken: ct));
        Assert.Empty(await UnsupportedFileDialogService.Instance.ShowOpenFolderDialogAsync(cancellationToken: ct));

        var dialog = new InMemoryFileDialogService();
        Assert.True(dialog.IsSupported);
        dialog.EnqueueOpenFiles(new SelectedFileInfo("/data/a.txt", "a.txt", 128));
        dialog.EnqueueSaveFile(new SelectedFileInfo("/data/out.json", "out.json"));
        dialog.EnqueueFolders("/workspace/project");

        var opened = await dialog.ShowOpenFileDialogAsync(new OpenFileDialogOptions { Title = "Open", AllowMultiple = false }, ct);
        Assert.Single(opened);
        Assert.Equal("a.txt", opened[0].Name);
        Assert.Single(dialog.OpenFileRequests);

        var saved = await dialog.ShowSaveFileDialogAsync(new SaveFileDialogOptions { SuggestedFileName = "out.json" }, ct);
        Assert.NotNull(saved);
        Assert.Equal("/data/out.json", saved!.Path);
        Assert.Single(dialog.SaveFileRequests);

        var folders = await dialog.ShowOpenFolderDialogAsync(new OpenFolderDialogOptions { Title = "Select Dir" }, ct);
        Assert.Equal(["/workspace/project"], folders);
        Assert.Single(dialog.OpenFolderRequests);

        // Empty queues simulate user cancellation.
        Assert.Empty(await dialog.ShowOpenFileDialogAsync(cancellationToken: ct));
        Assert.Null(await dialog.ShowSaveFileDialogAsync(cancellationToken: ct));
        Assert.Empty(await dialog.ShowOpenFolderDialogAsync(cancellationToken: ct));

        var arena = new NodeArena();
        Assert.Null(FileDialogAmbient.TryGet(arena));
        using (FileDialogAmbient.Register(arena, dialog))
        {
            Assert.Same(dialog, FileDialogAmbient.TryGet(arena));
        }
        Assert.Null(FileDialogAmbient.TryGet(arena));
    }

    [Fact]
    public async Task BrowserPlatformHost_FileDialogs_BridgesOpenMultipleFolderAndSaveDownload()
    {
        var ct = TestContext.Current.CancellationToken;
        var jsHost = new InMemoryBrowserJsHost();
        using var host = new BrowserPlatformHost(jsHost: jsHost);
        IPlatformHost platformHost = host;

        Assert.Same(host.FileDialogs, platformHost.FileDialogs);
        Assert.True(host.FileDialogs.IsSupported);

        jsHost.EnqueueFilePickerResult(
            new SelectedFileInfo("a.png", "a.png", 1024),
            new SelectedFileInfo("b.jpg", "b.jpg", 2048));

        var files = await host.FileDialogs.ShowOpenFileDialogAsync(
            new OpenFileDialogOptions
            {
                AllowMultiple = true,
                Filters = [new FileDialogFilter("Images", ["png", "jpg"])]
            },
            ct);

        Assert.Equal(2, files.Count);
        Assert.Equal(".png,.jpg", jsHost.LastFilePickerAccept);
        Assert.True(jsHost.LastFilePickerAllowMultiple);
        Assert.False(jsHost.LastFilePickerSelectDirectory);

        jsHost.EnqueueFilePickerResult(
            new SelectedFileInfo("my-folder/file1.txt", "file1.txt", 10),
            new SelectedFileInfo("my-folder/sub/file2.txt", "file2.txt", 20));

        var folders = await host.FileDialogs.ShowOpenFolderDialogAsync(new OpenFolderDialogOptions(), ct);
        Assert.Equal(["my-folder"], folders);
        Assert.True(jsHost.LastFilePickerSelectDirectory);

        var saved = await host.FileDialogs.ShowSaveFileDialogAsync(
            new SaveFileDialogOptions { SuggestedFileName = "export", DefaultExtension = "json" },
            ct);
        Assert.NotNull(saved);
        Assert.Equal("export.json", saved!.Name);
        Assert.Single(jsHost.SaveDownloads);
        Assert.Equal("export.json", jsHost.SaveDownloads[0].FileName);
    }

    [Fact]
    public void MultiWindow_IndependentWindows_IsolateArenaSchedulerBackendAndInput()
    {
        var builder = CreateHeadlessBuilder();
        builder.UseAntDesign();
        using var app = builder.Build();

        var opened = new List<WowUIDesktopSession>();
        var closed = new List<WowUIDesktopSession>();
        app.Windows.WindowOpened += opened.Add;
        app.Windows.WindowClosed += closed.Add;

        using var main = app.CreateSession<InteractiveWindowRoot>();
        Assert.Same(main, app.Windows.MainWindow);
        Assert.Single(app.Windows.OpenWindows);

        var sec1 = app.Windows.OpenWindow<InteractiveWindowRoot>(new WowUIWindowOpenOptions
        {
            Title = "Inspector",
            Width = 420,
            Height = 320
        });
        var sec2 = app.Windows.OpenWindow(
            _ => new InteractiveWindowRoot(),
            new WowUIWindowOpenOptions { Title = "Console", Width = 500, Height = 260 });

        Assert.Equal(3, app.Windows.OpenWindows.Count);
        Assert.Equal(3, opened.Count);
        Assert.Equal("Inspector", ((HeadlessDesktopWindow)sec1.Window).Title);
        Assert.Equal("Console", ((HeadlessDesktopWindow)sec2.Window).Title);

        // Complete per-window isolation of Arena, Scheduler, Backend, Overlays, and Context.
        Assert.NotSame(main.Arena, sec1.Arena);
        Assert.NotSame(sec1.Arena, sec2.Arena);
        Assert.NotSame(main.Scheduler, sec1.Scheduler);
        Assert.NotSame(sec1.Scheduler, sec2.Scheduler);
        Assert.NotSame(main.Backend, sec1.Backend);
        Assert.NotSame(main.Context.Overlays, sec1.Context.Overlays);
        Assert.NotSame(main.Context, sec1.Context);

        var mainRoot = Assert.IsType<InteractiveWindowRoot>(main.RootComponent);
        var sec1Root = Assert.IsType<InteractiveWindowRoot>(sec1.RootComponent);
        var sec2Root = Assert.IsType<InteractiveWindowRoot>(sec2.RootComponent);

        // Component signals constructed inside OpenWindow bind to that window's dedicated ReactiveScheduler.
        Assert.Same(main.Scheduler, mainRoot.BoundScheduler);
        Assert.Same(sec1.Scheduler, sec1Root.BoundScheduler);
        Assert.Same(sec2.Scheduler, sec2Root.BoundScheduler);

        _ = main.RenderFrame(16.0);
        var secActivity = app.Windows.TickSecondaryWindows(16.0);
        Assert.Equal(2, secActivity);
        Assert.Equal(1, main.RenderedFrames);
        Assert.Equal(1, sec1.RenderedFrames);
        Assert.Equal(1, sec2.RenderedFrames);

        // Clicking sec1 routes exclusively into sec1 without touching main or sec2.
        ((HeadlessDesktopWindow)sec1.Window).SimulateClick(30f, 30f);
        Assert.Equal(0, mainRoot.Clicks);
        Assert.Equal(1, sec1Root.Clicks);
        Assert.Equal(0, sec2Root.Clicks);

        // Mutating sec1's reactive signal triggers only sec1's effect when sec1 flushes.
        var mainEffectsBefore = mainRoot.EffectRuns;
        var sec1EffectsBefore = sec1Root.EffectRuns;
        sec1Root.Count.Value = 42;
        main.Scheduler.FlushFrame();
        Assert.Equal(mainEffectsBefore, mainRoot.EffectRuns);
        Assert.Equal(sec1EffectsBefore, sec1Root.EffectRuns);
        sec1.Scheduler.FlushFrame();
        Assert.Equal(sec1EffectsBefore + 1, sec1Root.EffectRuns);

        // Runtime theme switch on the singleton ConfigProvider propagates cleanly to BOTH primary and secondary windows!
        var antConfig = app.Services.GetRequiredService<ConfigProvider>();
        var mainClearBefore = main.Context.ClearColorRgba;
        var sec1ClearBefore = sec1.Context.ClearColorRgba;
        antConfig.UpdateTheme(new ThemeConfig { Algorithms = [ThemeAlgorithm.Dark] });
        main.Scheduler.FlushFrame();
        Assert.True(main.Context.IsThemeInvalidated);
        Assert.True(sec1.Context.IsThemeInvalidated);
        _ = main.RenderFrame(16.0);
        _ = app.Windows.TickSecondaryWindows(16.0);
        Assert.NotEqual(mainClearBefore, main.Context.ClearColorRgba);
        Assert.NotEqual(sec1ClearBefore, sec1.Context.ClearColorRgba);
        Assert.Equal(main.Context.ClearColorRgba, sec1.Context.ClearColorRgba);

        // Closing sec1 disposes its root component and removes it from OpenWindows while leaving main and sec2 intact.
        Assert.True(app.Windows.TryCloseWindow(sec1));
        Assert.True(sec1.IsClosed);
        Assert.True(sec1Root.Disposed);
        Assert.Equal(2, app.Windows.OpenWindows.Count);
        Assert.Single(closed);
        Assert.Same(sec1, closed[0]);
        Assert.False(main.IsClosed);
        Assert.False(sec2.IsClosed);

        // Disposing sec2 explicitly also unregisters it cleanly.
        sec2.Dispose();
        Assert.Single(app.Windows.OpenWindows);
        Assert.Equal(2, closed.Count);
    }

    [Fact]
    public void MultiWindow_ModalChild_BlocksOwnerInputUntilModalCloses()
    {
        using var app = CreateHeadlessBuilder().Build();
        using var main = app.CreateSession<InteractiveWindowRoot>();
        var mainRoot = Assert.IsType<InteractiveWindowRoot>(main.RootComponent);
        var mainWin = Assert.IsType<HeadlessDesktopWindow>(main.Window);
        _ = main.RenderFrame(16.0);

        mainWin.SimulateClick(30f, 30f);
        Assert.Equal(1, mainRoot.Clicks);
        Assert.False(main.HasActiveModalChild);

        var modal = app.Windows.OpenModal<InteractiveWindowRoot>(main, new WowUIWindowOpenOptions
        {
            Title = "Confirm Dialog",
            Width = 360,
            Height = 220
        });
        var modalRoot = Assert.IsType<InteractiveWindowRoot>(modal.RootComponent);
        var modalWin = Assert.IsType<HeadlessDesktopWindow>(modal.Window);
        _ = app.Windows.TickSecondaryWindows(16.0);

        Assert.Same(main, modal.Owner);
        Assert.True(modal.IsModal);
        Assert.True(modalWin.IsModal);
        Assert.True(main.HasActiveModalChild);

        // All input directed at the owner window is suppressed while the modal child is open.
        mainWin.SimulateClick(30f, 30f);
        mainWin.SimulateKeyDown(VirtualKey.Enter);
        mainWin.SimulateTextInput("blocked");
        Assert.Equal(1, mainRoot.Clicks);
        Assert.Equal(0, mainRoot.KeyPresses);

        // Modal window itself remains fully interactive.
        modalWin.SimulateClick(30f, 30f);
        Assert.Equal(1, modalRoot.Clicks);

        // Simulating OS user close on the modal window immediately unblocks owner input, and Tick disposes it.
        Assert.True(modalWin.SimulateUserClose());
        Assert.False(main.HasActiveModalChild);

        mainWin.SimulateClick(30f, 30f);
        Assert.Equal(2, mainRoot.Clicks);

        var closedEvents = 0;
        app.Windows.WindowClosed += s => { if (ReferenceEquals(s, modal)) closedEvents++; };
        _ = app.Windows.TickSecondaryWindows(16.0);
        Assert.Equal(1, closedEvents);
        Assert.True(modalRoot.Disposed);
        Assert.Single(app.Windows.OpenWindows);
    }

    [Fact]
    public void WindowClosing_SupportsVetoAndAtomicOwnerClosingCascade()
    {
        using var app = CreateHeadlessBuilder().Build();
        using var main = app.CreateSession<InteractiveWindowRoot>();
        var mainWin = Assert.IsType<HeadlessDesktopWindow>(main.Window);

        var childA = app.Windows.OpenWindow<InteractiveWindowRoot>(new WowUIWindowOpenOptions { Title = "Child A", Owner = main });
        var childB = app.Windows.OpenModal<InteractiveWindowRoot>(main, new WowUIWindowOpenOptions { Title = "Child B" });
        var grandChild = app.Windows.OpenWindow<InteractiveWindowRoot>(new WowUIWindowOpenOptions { Title = "Grandchild", Owner = childB });

        var mainClosingReasons = new List<WindowCloseReason>();
        var childAClosingReasons = new List<WindowCloseReason>();
        var childBClosingReasons = new List<WindowCloseReason>();
        var grandChildClosingReasons = new List<WindowCloseReason>();
        var closedOrder = new List<string>();

        var vetoMain = true;
        var vetoGrandChild = true;

        main.Closing += e => { mainClosingReasons.Add(e.Reason); if (vetoMain) e.Cancel = true; };
        childA.Closing += e => childAClosingReasons.Add(e.Reason);
        childB.Closing += e => childBClosingReasons.Add(e.Reason);
        grandChild.Closing += e => { grandChildClosingReasons.Add(e.Reason); if (vetoGrandChild) e.Cancel = true; };
        app.Windows.WindowClosed += s => closedOrder.Add(((HeadlessDesktopWindow)s.Window).Title);

        // 1. Owner itself vetoes User close -> children are not even asked to close.
        Assert.False(mainWin.SimulateUserClose());
        Assert.Equal([WindowCloseReason.User], mainClosingReasons);
        Assert.Empty(childAClosingReasons);
        Assert.Empty(childBClosingReasons);
        Assert.Empty(grandChildClosingReasons);
        Assert.Equal(4, app.Windows.OpenWindows.Count);
        Assert.False(main.IsClosed);

        // 2. Owner allows, but deepest grandchild vetoes OwnerClosing -> atomic abort keeps ALL 4 windows open!
        vetoMain = false;
        Assert.False(main.TryClose(WindowCloseReason.User));
        Assert.Equal([WindowCloseReason.User, WindowCloseReason.User], mainClosingReasons);
        Assert.Equal([WindowCloseReason.OwnerClosing], grandChildClosingReasons);
        Assert.Equal(4, app.Windows.OpenWindows.Count);
        Assert.False(childA.IsClosed);
        Assert.False(childB.IsClosed);
        Assert.False(grandChild.IsClosed);
        Assert.False(main.IsClosed);

        // 3. Clear grandchild veto -> Owner close cascades OwnerClosing to all descendants, disposes children deepest-first, and closes main.
        vetoGrandChild = false;
        Assert.True(main.TryClose(WindowCloseReason.User));
        Assert.True(main.IsClosed);
        Assert.True(childA.IsClosed);
        Assert.True(childB.IsClosed);
        Assert.True(grandChild.IsClosed);
        Assert.Equal([WindowCloseReason.OwnerClosing], childAClosingReasons);
        Assert.Equal(2, childBClosingReasons.Count);
        Assert.All(childBClosingReasons, static r => Assert.Equal(WindowCloseReason.OwnerClosing, r));
        Assert.Equal(2, grandChildClosingReasons.Count);
        Assert.All(grandChildClosingReasons, static r => Assert.Equal(WindowCloseReason.OwnerClosing, r));

        // Grandchild must close before its parent Child B.
        var grandIdx = closedOrder.IndexOf("Grandchild");
        var childBIdx = closedOrder.IndexOf("Child B");
        Assert.True(grandIdx >= 0 && childBIdx > grandIdx, $"Expected Grandchild before Child B, got: [{string.Join(", ", closedOrder)}]");
    }

    [Fact]
    public async Task AntUpload_And_AntUploadDragger_IntegrateWithAmbientAndPerWindowFileDialogService()
    {
        var ct = TestContext.Current.CancellationToken;
        var primaryDialogs = new InMemoryFileDialogService();
        var builder = CreateHeadlessBuilder(primaryDialogs);
        builder.UseAntDesign();
        using var app = builder.Build();
        using var session = app.CreateSession();

        // DI exposes the active session's IFileDialogService directly.
        Assert.Same(primaryDialogs, app.Services.GetRequiredService<IFileDialogService>());
        Assert.Same(primaryDialogs, session.Context.FileDialogs);

        // 1. AntUpload file picker (Accept filter + Multiple + ambient FileDialogService)
        var upload = new AntUpload { Accept = ".png,.pdf", Multiple = true, DialogTitle = "Pick Attachments" };
        session.Mount(upload, ownsComponent: true);

        primaryDialogs.EnqueueOpenFiles(
            new SelectedFileInfo("/docs/spec.pdf", "spec.pdf", 4096),
            new SelectedFileInfo("/img/logo.png", "logo.png", 1024));

        upload.TriggerSelect();
        Assert.Single(primaryDialogs.OpenFileRequests);
        Assert.Equal("Pick Attachments", primaryDialogs.OpenFileRequests[0].Title);
        Assert.True(primaryDialogs.OpenFileRequests[0].AllowMultiple);
        Assert.Contains(primaryDialogs.OpenFileRequests[0].Filters, static f => f.Extensions.Contains("pdf", StringComparer.OrdinalIgnoreCase));
        Assert.Equal(2, upload.FileList.Count);
        Assert.Equal("spec.pdf", upload.FileList[0].Name);
        Assert.Equal("/docs/spec.pdf", upload.FileList[0].Url);
        Assert.Equal("logo.png", upload.FileList[1].Name);

        // 2. AntUpload directory picker mode
        upload.Directory = true;
        primaryDialogs.EnqueueFolders("/workspace/assets");
        var pickedFolders = await upload.PickFilesAsync(ct);
        Assert.Single(pickedFolders);
        Assert.Single(primaryDialogs.OpenFolderRequests);
        Assert.Equal("assets", pickedFolders[0].Name);
        Assert.Equal("/workspace/assets", pickedFolders[0].Url);

        // 3. Secondary window with its OWN isolated FileDialogs serves AntUploadDragger inside that window!
        var secondaryDialogs = new InMemoryFileDialogService();
        secondaryDialogs.EnqueueOpenFiles(new SelectedFileInfo("/sec/notes.txt", "notes.txt", 64));

        AntUploadDragger? dragger = null;
        var secondary = app.Windows.OpenWindow(
            _ => dragger = new AntUploadDragger { Accept = ".txt", Multiple = false },
            new WowUIWindowOpenOptions { Title = "Uploader", FileDialogs = secondaryDialogs });

        Assert.NotNull(dragger);
        Assert.NotNull(dragger!.UploadRef);
        dragger.UploadRef!.TriggerSelect();

        Assert.Single(secondaryDialogs.OpenFileRequests);
        Assert.Single(primaryDialogs.OpenFileRequests); // Primary dialog was NOT called!
        Assert.Single(dragger.UploadRef.FileList);
        Assert.Equal("notes.txt", dragger.UploadRef.FileList[0].Name);

        secondary.Dispose();
    }

    [Fact]
    public void ArcAvatarUpload_IntegratesWithAmbientFileDialogService_AndPreservesCustomOnPickFile()
    {
        var dialogs = new InMemoryFileDialogService();
        var builder = CreateHeadlessBuilder(dialogs);
        builder.UseArcDesign();
        using var app = builder.Build();
        using var session = app.CreateSession();

        SelectedFileInfo? selectedFile = null;
        var avatar = new ArcAvatarUpload
        {
            Initials = "JD",
            OnFileSelected = f => selectedFile = f
        };
        session.Mount(avatar, ownsComponent: true);

        dialogs.EnqueueOpenFiles(new SelectedFileInfo("/avatars/jane.png", "jane.png", 8192));
        avatar.PickFile();

        Assert.Single(dialogs.OpenFileRequests);
        Assert.False(dialogs.OpenFileRequests[0].AllowMultiple);
        Assert.NotEmpty(dialogs.OpenFileRequests[0].Filters);
        Assert.Equal("/avatars/jane.png", avatar.ImageUrl);
        Assert.True(avatar.HasImage);
        Assert.NotNull(selectedFile);
        Assert.Equal("jane.png", selectedFile!.Name);

        // Explicit OnPickFile overrides automatic system file dialog invocation.
        var customPickCalls = 0;
        avatar.OnPickFile = () => customPickCalls++;
        avatar.PickFile();
        Assert.Equal(1, customPickCalls);
        Assert.Single(dialogs.OpenFileRequests);
    }

    [Fact]
    public void Win32NativeWindow_DeferShow_RaisesPaintRequestedOnShow_AndDestroyingBeforeHwndZero()
    {
        if (!OperatingSystem.IsWindows()) return;

        var paintRequests = 0;
        var destroyingCalls = 0;
        var hwndAliveDuringDestroying = false;

        using var window = new Win32NativeWindow(
            "DeferShow Test",
            320,
            200,
            enableDirectComposition: false,
            new WindowCreateOptions
            {
                ChromeMode = WindowChromeMode.Borderless,
                DeferShow = true
            });

        window.PaintRequested += () => paintRequests++;
        window.Destroying += () =>
        {
            destroyingCalls++;
            hwndAliveDuringDestroying = window.Hwnd != 0;
        };

        var beforeShow = paintRequests;
        window.Show();
        Assert.True(paintRequests > beforeShow, "Show() must raise PaintRequested so deferred-show windows present after reveal.");

        Assert.True(window.TryRequestClose());
        window.PollEvents();

        Assert.Equal(1, destroyingCalls);
        Assert.True(hwndAliveDuringDestroying, "Destroying must fire while the native HWND is still alive so GPU swapchains can detach cleanly.");
    }

    [Fact]
    public void Win32NativeWindow_NormalCloseAndDispose_RevokesOleDropTargetBeforeHwndDestroyed_WithZeroLeak()
    {
        if (!OperatingSystem.IsWindows()) return;

        Exception? threadFailure = null;
        var staThread = new Thread(() =>
        {
            try
            {
                var cancelFirstClose = true;
                using var window = new Win32NativeWindow(
                    "DropTarget Teardown Test",
                    320,
                    200,
                    enableDirectComposition: false,
                    new WindowCreateOptions { DeferShow = true });

                var dropTarget = window.DropTarget;
                Assert.NotNull(dropTarget);
                Assert.False(dropTarget!.UsesWmDropFilesFallback);
                Assert.True(dropTarget.IsOleDropTargetActive);
                Assert.NotEqual(0, dropTarget.NativeComPointer);
                Assert.False(dropTarget.IsNativeObjectFreed);

                window.Closing += args =>
                {
                    if (cancelFirstClose)
                    {
                        args.Cancel = true;
                    }
                };

                // 1. Cancelled WM_CLOSE keeps window and OLE DropTarget alive
                Assert.False(window.TryRequestClose());
                window.PollEvents();
                Assert.NotEqual(0, window.Hwnd);
                Assert.Same(dropTarget, window.DropTarget);
                Assert.True(dropTarget.IsOleDropTargetActive);
                Assert.False(dropTarget.IsDisposed);

                // 2. Confirmed WM_CLOSE -> DestroyWindow -> WM_DESTROY revokes OLE DropTarget while HWND is still valid
                cancelFirstClose = false;
                Assert.True(window.TryRequestClose());
                window.PollEvents();

                Assert.Equal(0, window.Hwnd);
                Assert.Null(window.DropTarget);
                Assert.True(dropTarget.IsDisposed);
                Assert.Equal(0, dropTarget.LastRevokeHResult); // S_OK
                Assert.Equal(0, dropTarget.NativeComPointer);
                Assert.True(dropTarget.IsNativeObjectFreed);

                // 3. Subsequent window.Dispose() and dropTarget.Dispose() are idempotent no-ops
                dropTarget.Dispose();
                window.Dispose();
                Assert.Equal(0, dropTarget.LastRevokeHResult);
                Assert.True(dropTarget.IsNativeObjectFreed);
            }
            catch (Exception ex)
            {
                threadFailure = ex;
            }
        });
        staThread.IsBackground = true;
        staThread.SetApartmentState(ApartmentState.STA);
        staThread.Start();
        Assert.True(staThread.Join(TimeSpan.FromSeconds(15)), "STA Win32DropTarget test timed out.");
        if (threadFailure is not null)
        {
            throw new InvalidOperationException("STA Win32DropTarget verification failed.", threadFailure);
        }
    }

    [Fact]
    public void DesktopPlatformHost_WindowDestroying_DetachesRenderBackendCleanly()
    {
        var window = new HeadlessDesktopWindow(400, 300);
        using var host = DesktopPlatformHost.FromWindow(window);
        using var backend = host.CreateRenderBackend();

        // Triggering Destroying (via HeadlessDesktopWindow.Dispose) must cleanly invoke DetachSurfaceKeepContext without throwing.
        window.Dispose();
        Assert.True(window.IsDisposed);
    }

    [Fact]
    public void AndroidFileDialogMimeHelper_AndMobileBackgroundCompletion_HandleCustomExtensionsAndOffThreadContinuation()
    {
        // 1. Multiple image extensions (ArcAvatarUpload) resolve to ("image/*", concrete image MIMEs).
        var imageFilters = FileDialogFilter.FromAcceptString(".png,.jpg,.jpeg,.webp,.gif,.bmp");
        var (imgPrimary, imgExtras) = WowUI.Platform.Mobile.Android.AndroidFileDialogMimeHelper.ResolveOpenDocumentMimeTypes(imageFilters);
        Assert.Equal("image/*", imgPrimary);
        Assert.Equal(["image/png", "image/jpeg", "image/webp", "image/gif", "image/bmp"], imgExtras);

        // 2. Custom/unknown extension (.wowui in ArcFileDropzone) falls back cleanly to ("*/*", [])
        //    so Android SAF DocumentsUI never receives "*/*" inside Intent.ExtraMimeTypes or grays out .wowui files.
        var mixedCustomFilters = FileDialogFilter.FromAcceptString("png, *.json, .wowui");
        Assert.Equal(["png", "json", "wowui"], mixedCustomFilters.Single().Extensions);
        var (customPrimary, customExtras) = WowUI.Platform.Mobile.Android.AndroidFileDialogMimeHelper.ResolveOpenDocumentMimeTypes(mixedCustomFilters);
        Assert.Equal("*/*", customPrimary);
        Assert.Empty(customExtras);

        // 3. Cross-family known extensions resolve to ("*/*", concrete MIMEs).
        var crossFamily = FileDialogFilter.FromAcceptString(".png,.pdf");
        var (crossPrimary, crossExtras) = WowUI.Platform.Mobile.Android.AndroidFileDialogMimeHelper.ResolveOpenDocumentMimeTypes(crossFamily);
        Assert.Equal("*/*", crossPrimary);
        Assert.Equal(["image/png", "application/pdf"], crossExtras);

        // 4. MobileShowcaseApp.PickDocumentFile safely marshals off-UI-thread TaskCompletionSource continuations
        //    back onto its ReactiveScheduler without cross-thread Signal exceptions.
        using var continuationQueued = new ManualResetEventSlim(false);
        var tcs = new TaskCompletionSource<IReadOnlyList<SelectedFileInfo>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var asyncDialog = new BackgroundCompletingFileDialogService(tcs.Task);
        using var host = new WowUI.Demo.Mobile.MobileShowcaseHost(
            new WowUI.Platform.Mobile.MobilePlatformHost(TargetPlatformKind.Android),
            ownsPlatformHost: true);
        host.App.FileDialogs = asyncDialog;
        host.Session.Scheduler.FrameWorkEnqueued += continuationQueued.Set;

        host.App.PickDocumentFile();
        Assert.Equal("Opening native file picker...", host.App.ShareFileStatusText.Value);

        var bgThread = new Thread(() =>
        {
            tcs.SetResult([new SelectedFileInfo("/cache/wowui-file-picker/doc.pdf", "doc.pdf", 4096)]);
        })
        {
            IsBackground = true
        };
        bgThread.Start();
        bgThread.Join();

        Assert.True(continuationQueued.Wait(millisecondsTimeout: 5000));
        _ = host.Session.RenderFrame(forceRender: true);
        Assert.Equal("Picked: doc.pdf (4096 B)", host.App.ShareFileStatusText.Value);
    }

    private sealed class BackgroundCompletingFileDialogService(Task<IReadOnlyList<SelectedFileInfo>> openTask) : IFileDialogService
    {
        public bool IsSupported => true;

        public ValueTask<IReadOnlyList<SelectedFileInfo>> ShowOpenFileDialogAsync(
            OpenFileDialogOptions? options = null,
            CancellationToken cancellationToken = default)
            => new(openTask);

        public ValueTask<SelectedFileInfo?> ShowSaveFileDialogAsync(
            SaveFileDialogOptions? options = null,
            CancellationToken cancellationToken = default)
            => ValueTask.FromResult<SelectedFileInfo?>(null);

        public ValueTask<IReadOnlyList<string>> ShowOpenFolderDialogAsync(
            OpenFolderDialogOptions? options = null,
            CancellationToken cancellationToken = default)
            => ValueTask.FromResult<IReadOnlyList<string>>([]);
    }

    private sealed class InteractiveWindowRoot : WowComponent
    {
        private ReactiveEffect? _effect;

        public InteractiveWindowRoot()
        {
            BoundScheduler = ReactiveScheduler.Current;
            Count = new Signal<int>(0, BoundScheduler);
        }

        public ReactiveScheduler BoundScheduler { get; }
        public Signal<int> Count { get; }
        public int EffectRuns { get; private set; }
        public int Clicks { get; private set; }
        public int KeyPresses { get; private set; }
        public bool Disposed { get; private set; }

        protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
        {
            var root = ctx.CreateElement(ElementTag.Div, "WindowRoot");
            var button = ctx.CreateElement(ElementTag.Button, "WindowButton");
            ctx.Arena.SetTabIndex(button, 0);
            ctx.AttachChild(root, button);
            StyleResolver.SetInlineStyle(ctx.Arena, button, new StyleDeclaration { Width = 120f, Height = 60f });

            ctx.Arena.AddEventListener(button, EventKind.Click, _ => Clicks++);
            ctx.Arena.AddEventListener(button, EventKind.KeyDown, _ => KeyPresses++);

            _effect = new ReactiveEffect(() =>
            {
                _ = Count.Value;
                EffectRuns++;
            }, BoundScheduler);
            disposables.Add(_effect);

            return root;
        }

        protected override void Dispose(bool disposing)
        {
            Disposed = true;
            _effect?.Dispose();
            _effect = null;
            base.Dispose(disposing);
        }
    }
}
