using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.Extensions.Logging;
using WowUI.AntDesign;
using WowUI.Compiler.Core;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Desktop;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// Regression tests for Issue #2: AntImage async Src/Fallback loading, placeholder hiding,
/// OnError callback, preview lightbox decoded texture, and declarative &lt;img src=... fit=... /&gt; binding.
/// </summary>
public sealed class Issue2ImageBindingTests
{
    // Valid 1x1 red opaque PNG (68 bytes)
    private static readonly byte[] TinyRedPngBytes = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");

    // Valid 1x1 blue opaque PNG (68 bytes)
    private static readonly byte[] TinyBluePngBytes = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPj/HwADBwIAMCbHYQAAAABJRU5ErkJggg==");

    private static readonly string TinyRedDataUri =
        "data:image/png;base64," + Convert.ToBase64String(TinyRedPngBytes);

    private static readonly string TinyBlueDataUri =
        "data:image/png;base64," + Convert.ToBase64String(TinyBluePngBytes);

    private static void WaitUntil(Func<bool> predicate, Action pump, int timeoutMs = 3000)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (!predicate() && Environment.TickCount64 < deadline)
        {
            pump();
            Thread.Sleep(10);
        }
        pump();
    }

    private static bool HasDescendantWithClass(NodeArena arena, NodeId root, string className)
    {
        var atom = CssAtomRegistry.Intern(className);
        var stack = new Stack<NodeId>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var cur = stack.Pop();
            if (!arena.IsAlive(cur)) continue;
            if (arena.GetClassAtoms(cur).Contains(atom)) return true;
            var child = arena.GetTopology(cur).FirstChild;
            while (!child.IsNone)
            {
                stack.Push(child);
                child = arena.GetTopology(child).NextSibling;
            }
        }
        return false;
    }

    private static int CountDrawImageCommands(DisplayList root, ImageKey key)
        => CountDrawImageCommandsCore(root, root, key);

    private static int CountDrawImageCommandsCore(DisplayList root, DisplayList current, ImageKey key)
    {
        var count = 0;
        for (var i = 0; i < current.Commands.Count; i++)
        {
            var cmd = current.Commands[i];
            if (cmd.Kind == DisplayListCommandKind.DrawImage && cmd.ImageKey == key)
            {
                count++;
            }
            else if (cmd.Kind == DisplayListCommandKind.DrawLayer && root.TryGetLayer(cmd.LayerId, out var layer) && layer is not null)
            {
                count += CountDrawImageCommandsCore(root, layer, key);
            }
        }
        return count;
    }

    private sealed class CaptureBackend : IRenderBackend
    {
        public DisplayList LastList { get; } = new();
        public string BackendName => nameof(CaptureBackend);
        public RenderExecutionMode ExecutionMode => RenderExecutionMode.SingleThreaded;
        public void SubmitFrame(DisplayList displayList, float viewportWidth, float viewportHeight, float scaleFactor)
            => LastList.CopyFrom(displayList);
        public GpuCacheStats GetCacheStats() => new(BackendName, 0, 0, 0, 0);
        public void Dispose() { }
    }

    [Fact]
    public void AntImage_LoadsLocalFile_HidesPlaceholder_AndDrawsTextureInMainAndPreviewLightbox()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"wowui-issue2-{Guid.NewGuid():N}.png");
        File.WriteAllBytes(tempFile, TinyRedPngBytes);
        try
        {
            var scheduler = new ReactiveScheduler();
            using var scope = scheduler.EnterScope();
            var arena = new NodeArena();
            var root = arena.CreateNode(ElementTag.Root, "Root");
            var backend = new CaptureBackend();
            var layout = new FlexLayoutEngine();
            var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);
            var overlays = PortalOverlayManager.Create(arena, root, new FocusManager(arena));
            var theme = ThemeEngine.Resolve();
            var cache = new StyleSheetCache();

            using var img = new AntImage
            {
                Src = tempFile,
                Alt = "Album Cover",
                Width = 160f,
                Height = 160f,
                Fit = ImageFit.Cover,
                OverlayManager = overlays
            };
            img.Mount(arena, root);
            img.ApplyTheme(arena, in theme, cache);

            WaitUntil(
                () => img.IsLoaded,
                () =>
                {
                    StyleResolver.ResolveDirtyTree(arena, root);
                    pipeline.TickFrame(root, 800f, 600f);
                });

            Assert.True(img.IsLoaded);
            Assert.False(img.LoadedImageKey.IsNone);

            // Placeholder must be unmounted once loaded so it does NOT occlude <img>!
            Assert.False(HasDescendantWithClass(arena, img.RootNode, "ant-image-placeholder"));

            var spec = pipeline.GetNodeImage(img.ImageNode);
            Assert.NotNull(spec);
            Assert.Equal(img.LoadedImageKey, spec!.Value.Key);
            Assert.Equal(ImageFit.Cover, spec.Value.Fit);

            // Render frame and verify DrawImage command is emitted for the loaded cover
            StyleResolver.ResolveDirtyTree(arena, root);
            pipeline.RequestFrame();
            pipeline.TickFrame(root, 800f, 600f);
            Assert.Contains(backend.LastList.Commands, cmd => cmd.Kind == DisplayListCommandKind.DrawImage && cmd.ImageKey == img.LoadedImageKey);

            // Open preview lightbox -> must bind the same decoded texture onto the preview <img> node!
            img.OpenPreview();
            Assert.True(img.IsPreviewOpen);
            StyleResolver.ResolveTree(arena, overlays.OverlayLayerRoot);
            pipeline.RequestFrame();
            pipeline.TickFrame(root, 800f, 600f);

            var drawImageCount = CountDrawImageCommands(backend.LastList, img.LoadedImageKey);
            Assert.True(drawImageCount >= 2, $"Expected DrawImage for both main AntImage and preview lightbox, got {drawImageCount}.");

            img.ClosePreview();
            img.Unmount(arena);
            overlays.Dispose();
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }

    [Fact]
    public void AntImage_LoadsHttpUrl_ViaCustomHttpFetcher_AndFallsBackWithOnErrorOnFailure()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var backend = new CaptureBackend();
        var pipeline = new RenderFramePipeline(arena, scheduler, new FlexLayoutEngine(), backend);

        var requestedUris = new List<string>();
        var customLoader = new AsyncImageLoader(
            pipeline.Images,
            decoder: null,
            dispatcher: null,
            onImageReady: pipeline.RequestFrame,
            httpFetcher: (uri, _) =>
            {
                requestedUris.Add(uri.AbsoluteUri);
                if (uri.AbsolutePath.EndsWith("/ok.png", StringComparison.Ordinal))
                {
                    return ValueTask.FromResult(TinyRedPngBytes);
                }
                return ValueTask.FromException<byte[]>(new HttpRequestException("404 Not Found"));
            },
            diskCache: null)
        {
            DecodeSynchronously = true
        };
        pipeline.SetImageLoader(customLoader);

        var theme = ThemeEngine.Resolve();
        var cache = new StyleSheetCache();

        // 1. Successful HTTP URL load
        using var okImg = new AntImage { Src = "https://cdn.example.test/ok.png", Width = 120f, Height = 120f };
        okImg.Mount(arena, root);
        okImg.ApplyTheme(arena, in theme, cache);

        WaitUntil(
            () => okImg.IsLoaded,
            () =>
            {
                StyleResolver.ResolveDirtyTree(arena, root);
                pipeline.TickFrame(root, 640f, 480f);
            });

        Assert.True(okImg.IsLoaded);
        Assert.Contains("https://cdn.example.test/ok.png", requestedUris);
        Assert.False(HasDescendantWithClass(arena, okImg.RootNode, "ant-image-placeholder"));

        // 2. Failed HTTP URL triggers OnError and cascades to Fallback data URI
        var errorCount = 0;
        using var fallbackImg = new AntImage
        {
            Src = "https://cdn.example.test/missing.png",
            Fallback = TinyBlueDataUri,
            OnError = () => errorCount++,
            Width = 120f,
            Height = 120f
        };
        fallbackImg.Mount(arena, root);
        fallbackImg.ApplyTheme(arena, in theme, cache);

        WaitUntil(
            () => errorCount > 0 && fallbackImg.IsLoaded,
            () =>
            {
                StyleResolver.ResolveDirtyTree(arena, root);
                pipeline.TickFrame(root, 640f, 480f);
            });

        Assert.Equal(1, errorCount);
        Assert.True(fallbackImg.IsLoaded);
        Assert.Equal(ImageKey.FromUri(TinyBlueDataUri), fallbackImg.LoadedImageKey);
        Assert.False(HasDescendantWithClass(arena, fallbackImg.RootNode, "ant-image-placeholder"));

        // 3. Failed Src without Fallback invokes OnError and keeps placeholder visible
        var noFallbackErrors = 0;
        using var brokenImg = new AntImage
        {
            Src = "https://cdn.example.test/broken.png",
            Alt = "Broken",
            OnError = () => noFallbackErrors++,
            Width = 120f,
            Height = 120f
        };
        brokenImg.Mount(arena, root);
        brokenImg.ApplyTheme(arena, in theme, cache);

        WaitUntil(
            () => noFallbackErrors > 0,
            () =>
            {
                StyleResolver.ResolveDirtyTree(arena, root);
                pipeline.TickFrame(root, 640f, 480f);
            });

        Assert.Equal(1, noFallbackErrors);
        Assert.False(brokenImg.IsLoaded);
        Assert.True(HasDescendantWithClass(arena, brokenImg.RootNode, "ant-image-placeholder"));

        okImg.Unmount(arena);
        fallbackImg.Unmount(arena);
        brokenImg.Unmount(arena);
    }

    [Fact]
    public void DeclarativeImgTag_SrcAndFitAttributes_EmitCompileAndBindReactively()
    {
        const string source = """
            @namespace Probe.Img;
            @using WowUI.Reactive;
            @using WowUI.Rendering.Abstractions;

            @component ImgProbe {
              public Signal<string?> CoverUrl { get; } = new(null);
              public Signal<ImageFit> FitMode { get; } = new(ImageFit.Cover);
              public NodeId StaticImgRef { get; private set; }
              public NodeId ReactiveImgRef { get; private set; }

              return (
                <div class="box">
                  <img ref={StaticImgRef} src="data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==" fit="fill" />
                  <img ref={ReactiveImgRef} src={CoverUrl.Value} fit={FitMode.Value} />
                </div>
              );
            }
            """;

        var doc = WowUiParser.Parse("ImgProbe.wowui", source);
        Assert.Empty(doc.Diagnostics);

        var emitted = WowUiCodeEmitter.EmitComponentCode(doc);
        Assert.Contains("NodeImageBinding.BindSource", emitted, StringComparison.Ordinal);
        Assert.Contains("ImageFit.Fill", emitted, StringComparison.Ordinal);
        Assert.Contains("NodeImageBinding.ParseFit", emitted, StringComparison.Ordinal);
        Assert.Contains("NodeImageBinding.Unbind", emitted, StringComparison.Ordinal);

        // Compile emitted C# with Roslyn to prove zero syntax/semantic errors!
        var refs = new[]
        {
            typeof(object).Assembly.Location,
            typeof(Console).Assembly.Location,
            typeof(System.Runtime.GCSettings).Assembly.Location,
            typeof(WowComponent).Assembly.Location,
            typeof(Signal<>).Assembly.Location,
            typeof(StyleResolver).Assembly.Location,
            typeof(RenderFramePipeline).Assembly.Location,
            Path.Combine(Path.GetDirectoryName(typeof(object).Assembly.Location)!, "System.Runtime.dll")
        }.Distinct().Select(p => MetadataReference.CreateFromFile(p)).ToArray();

        var compilation = CSharpCompilation.Create(
            "ImgProbeDynamicTest",
            [CSharpSyntaxTree.ParseText(emitted)],
            refs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

        var errors = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
        Assert.Empty(errors);

        // Also test NodeImageBinding runtime reactive update & unmount cleanup end-to-end
        var builder = WowUIDesktopApplication.CreateBuilder(["--headless"]);
        builder.Logging.ClearProviders();
        using var app = builder.Build();
        using var session = app.CreateSession();

        // Deterministic inline image decode avoids ThreadPool starvation and static disk-cache interference under full-suite concurrency.
        session.Pipeline.SetImageLoader(new AsyncImageLoader(
            session.Pipeline.Images,
            decoder: null,
            dispatcher: null,
            onImageReady: session.Pipeline.RequestFrame,
            httpFetcher: null,
            diskCache: null)
        {
            DecodeSynchronously = true
        });

        var imgNode = session.Arena.CreateNode(ElementTag.Image, "img");
        session.Arena.AppendChild(session.Context.Root, imgNode);

        NodeImageBinding.BindSource(session.Arena, imgNode, TinyRedDataUri, "cover");
        WaitUntil(
            () => session.Pipeline.GetNodeImage(imgNode) is not null,
            () => session.RenderFrame(16.0));

        var spec1 = session.Pipeline.GetNodeImage(imgNode);
        Assert.NotNull(spec1);
        Assert.Equal(ImageFit.Cover, spec1!.Value.Fit);
        Assert.Equal(ImageKey.FromUri(TinyRedDataUri), spec1.Value.Key);

        // Changing fit updates immediately without re-decoding
        NodeImageBinding.SetFit(session.Arena, imgNode, "fill");
        Assert.Equal(ImageFit.Fill, session.Pipeline.GetNodeImage(imgNode)!.Value.Fit);

        // Switching to a second data URI replaces the bound key cleanly
        NodeImageBinding.BindSource(session.Arena, imgNode, TinyBlueDataUri, ImageFit.Contain);
        WaitUntil(
            () => session.Pipeline.GetNodeImage(imgNode)?.Key == ImageKey.FromUri(TinyBlueDataUri),
            () => session.RenderFrame(16.0));
        Assert.Equal(ImageFit.Contain, session.Pipeline.GetNodeImage(imgNode)!.Value.Fit);

        // Unbinding clears node image cleanly
        NodeImageBinding.Unbind(session.Arena, imgNode);
        Assert.Null(session.Pipeline.GetNodeImage(imgNode));
    }
}
