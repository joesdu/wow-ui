using WowUI.ArcDesign;
using WowUI.Core;
using WowUI.Demo.ArcGallery;
using WowUI.Desktop;
using WowUI.Platform.Abstractions;
using WowUI.Rendering.Abstractions;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// Regression tests verifying <see cref="ArcAvatarUpload"/> and <see cref="ArcFileDropzone"/> open the ambient
/// <see cref="IFileDialogService"/> on click (including inside <see cref="ArcComponentCatalog"/>), bind picked
/// avatar images via <see cref="NodeImageBinding"/> (both file paths and in-memory <c>ContentBytes</c>),
/// clear images when <c>OnRemove</c> is attached, and normalize bare extension filters.
/// </summary>
public sealed class ArcFileUploadTests
{
    private static readonly byte[] TinyPngBytes = WowUI.Platform.Desktop.ClipboardPngCodec.EncodeRgbaToPng(
        [
            119, 71, 255, 255, 119, 71, 255, 255,
            119, 71, 255, 255, 119, 71, 255, 255
        ],
        2,
        2);

    [Fact]
    public void ArcGalleryCatalog_AvatarUploadAndFileDropzone_OpenSystemFileDialogOnClick_BindImageAndRemoveCleanly()
    {
        var dialogs = new InMemoryFileDialogService();
        var builder = WowUIDesktopApplication.CreateSlimBuilder(["--headless"]);
        builder.Window.Width = 960;
        builder.Window.Height = 640;
        builder.Window.FileDialogs = dialogs;
        builder.UseArcDesign(o => o.Theme = ArcThemeConfig.LightDefault);

        using var app = builder.Build();
        var exitCode = app.Run(session =>
        {
            var arena = session.Arena;
            var root = session.Context.Root;
            var window = Assert.IsType<HeadlessDesktopWindow>(session.Window);
            var config = app.Services.GetService(typeof(ArcConfigProvider)) as ArcConfigProvider
                ?? new ArcConfigProvider(ArcThemeConfig.LightDefault, session.Scheduler);

            var interactions = new List<string>();
            var galleryCtx = new ArcGalleryContext
            {
                Config = config,
                Overlays = session.Context.Overlays,
                Clipboard = session.Platform.Clipboard,
                LogInteraction = interactions.Add
            };

            var avatarEntry = ArcComponentCatalog.AllEntries.Single(e => e.ComponentName == "ArcAvatarUpload");
            var dropzoneEntry = ArcComponentCatalog.AllEntries.Single(e => e.ComponentName == "ArcFileDropzone");

            // 1. ArcAvatarUpload from ArcGallery catalog opens IFileDialogService on real pointer click,
            //    binds image pixels via NodeImageBinding, and clears ImageUrl even when OnRemove logs.
            const string pickedAvatarUri = "arc-avatar://picked-profile";
            session.Pipeline.Images.Register(
                ImageKey.FromUri(pickedAvatarUri),
                new DecodedImage(2, 2, [119, 71, 255, 255, 119, 71, 255, 255, 119, 71, 255, 255, 119, 71, 255, 255]));

            var avatar = Assert.IsType<ArcAvatarUpload>(avatarEntry.Factory(galleryCtx));
            avatar.Mount(arena, root);
            session.Context.InvalidateTheme();
            _ = session.RenderFrame(16.0);

            dialogs.EnqueueOpenFiles(new SelectedFileInfo(pickedAvatarUri, "avatar.png", 1024));
            var avatarBtn = FindFirstByTag(arena, avatar.RootNode, ElementTag.Button);
            var avatarBtnBox = WowUI.Controls.OverlayPositioner.ComputeNodeViewportRect(arena, avatarBtn);
            window.SimulateClick(avatarBtnBox.X + 12f, avatarBtnBox.Y + 12f);
            _ = session.RenderFrame(16.0);

            Assert.Single(dialogs.OpenFileRequests);
            Assert.False(dialogs.OpenFileRequests[0].AllowMultiple);
            Assert.True(avatar.HasImage);
            Assert.True(avatar.IsImageLoaded);
            Assert.False(avatar.ImageNode.IsNone);
            var boundImg = session.Pipeline.GetNodeImage(avatar.ImageNode);
            Assert.NotNull(boundImg);
            Assert.Equal(ImageFit.Cover, boundImg!.Value.Fit);
            Assert.Contains(interactions, s => s.Contains("avatar.png", StringComparison.Ordinal));

            avatar.Remove();
            _ = session.RenderFrame(16.0);
            Assert.False(avatar.HasImage);
            Assert.False(avatar.IsImageLoaded);
            Assert.Contains(interactions, s => s.Contains("removed", StringComparison.OrdinalIgnoreCase));
            avatar.Unmount(arena);
            _ = session.RenderFrame(16.0);

            // 2. ArcFileDropzone from ArcGallery catalog opens IFileDialogService on click and adds picked files.
            var dropzone = Assert.IsType<ArcFileDropzone>(dropzoneEntry.Factory(galleryCtx));
            dropzone.Mount(arena, root);
            session.Context.InvalidateTheme();
            _ = session.RenderFrame(16.0);
            Assert.Single(dropzone.CurrentFiles); // initial App.wowui

            dialogs.EnqueueOpenFiles(
                new SelectedFileInfo("/work/MainView.wowui", "MainView.wowui", 2048),
                new SelectedFileInfo("/work/theme.json", "theme.json", 512));

            var dzBtn = FindFirstByTag(arena, dropzone.RootNode, ElementTag.Button);
            var dzBox = WowUI.Controls.OverlayPositioner.ComputeNodeViewportRect(arena, dzBtn);
            window.SimulateClick(dzBox.X + 40f, dzBox.Y + 30f);
            _ = session.RenderFrame(16.0);

            Assert.Equal(2, dialogs.OpenFileRequests.Count);
            Assert.True(dialogs.OpenFileRequests[1].AllowMultiple);
            var passedExts = dialogs.OpenFileRequests[1].Filters.SelectMany(f => f.Extensions).ToArray();
            Assert.Contains("png", passedExts);
            Assert.Contains("wowui", passedExts);
            Assert.Equal(3, dropzone.CurrentFiles.Count);
            Assert.Contains(dropzone.CurrentFiles, f => f.Name == "MainView.wowui");
            Assert.Contains(interactions, s => s.Contains("added 2 file(s)", StringComparison.Ordinal));

            dropzone.Unmount(arena);
            _ = session.RenderFrame(16.0);
            return 0;
        });

        Assert.Equal(0, exitCode);
    }

    [Fact]
    public async Task ArcFileDropzone_BareExtensionsWithoutLeadingDot_PassFiltersToFileDialog()
    {
        var dialogs = new InMemoryFileDialogService();
        var builder = WowUIDesktopApplication.CreateSlimBuilder(["--headless"]);
        builder.Window.FileDialogs = dialogs;
        builder.UseArcDesign();

        using var app = builder.Build();
        using var session = app.CreateSession();

        var dropzone = new ArcFileDropzone
        {
            AcceptExtensions = ["png", "*.json", ".wowui"],
            Multiple = false
        };
        session.Mount(dropzone, ownsComponent: true);

        dialogs.EnqueueOpenFiles(new SelectedFileInfo("/tmp/config.json", "config.json", 128));
        var added = await dropzone.BrowseFilesAsync();
        _ = session.RenderFrame(16.0);

        Assert.Single(added);
        Assert.Single(dialogs.OpenFileRequests);
        var exts = dialogs.OpenFileRequests[0].Filters.Single().Extensions;
        Assert.Equal(["png", "json", "wowui"], exts);
    }

    [Fact]
    public async Task ArcAvatarUpload_PickFileAsync_DecodesInMemoryContentBytesAndRendersCoverImage()
    {
        var dialogs = new InMemoryFileDialogService();
        var builder = WowUIDesktopApplication.CreateSlimBuilder(["--headless"]);
        builder.Window.FileDialogs = dialogs;
        builder.UseArcDesign();

        using var app = builder.Build();
        using var session = app.CreateSession();

        var avatar = new ArcAvatarUpload { Initials = "WB" };
        session.Mount(avatar, ownsComponent: true);

        dialogs.EnqueueOpenFiles(new SelectedFileInfo("virtual/browser-avatar.png", "browser-avatar.png", TinyPngBytes.Length, TinyPngBytes));
        var picked = await avatar.PickFileAsync();
        _ = session.RenderFrame(16.0);

        Assert.NotNull(picked);
        Assert.True(avatar.HasImage);
        Assert.True(avatar.IsImageLoaded);
        Assert.False(avatar.ImageNode.IsNone);
        var bound = session.Pipeline.GetNodeImage(avatar.ImageNode);
        Assert.NotNull(bound);
        Assert.Equal(ImageFit.Cover, bound!.Value.Fit);
    }

    private static NodeId FindFirstByTag(NodeArena arena, NodeId node, ElementTag tag)
    {
        if (!arena.IsAlive(node)) return NodeId.None;
        if (arena.GetTag(node) == tag) return node;
        var child = arena.GetTopology(node).FirstChild;
        while (!child.IsNone)
        {
            var found = FindFirstByTag(arena, child, tag);
            if (!found.IsNone) return found;
            child = arena.GetTopology(child).NextSibling;
        }
        return NodeId.None;
    }
}
