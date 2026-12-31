using WowUI.ArcDesign;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Desktop;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Platform.Desktop;
using WowUI.Reactive;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// Headless and platform-capability verification suite for <see cref="ArcWebView"/>,
/// <see cref="IWebViewService"/>, <see cref="WebViewOriginGuard"/>, <see cref="InMemoryWebViewService"/>,
/// and <see cref="Win32WebView2Service"/> (Issue #51 / FEAT-51).
/// </summary>
public sealed class ArcWebViewTests
{
    [Fact]
    public void Navigation_History_CustomAppProtocol_AndDpiResizePhysicalBounds_WorkEndToEnd()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "WebViewRoot");
        var layout = new FlexLayoutEngine();
        var config = new ArcConfigProvider(ArcThemeConfig.LightDefault, scheduler);
        var service = new InMemoryWebViewService();
        using var ambient = WebViewAmbient.Register(arena, service);

        var completedEvents = new List<WebViewNavigationCompletedArgs>();
        var webView = new ArcWebView
        {
            Config = config,
            HeightPx = 240f,
            Source = "app://erp/orders/1001",
            ResourceRequestHandler = req =>
            {
                if (req.Uri == "app://erp/orders/1001")
                {
                    return WebViewResourceResponse.FromUtf8("<html><head><title>Order #1001</title></head><body>Ready</body></html>");
                }
                if (req.Uri == "app://erp/missing")
                {
                    return WebViewResourceResponse.FromUtf8("Not Found", statusCode: 404, contentType: "text/plain");
                }
                return null;
            },
            OnNavigationCompleted = completedEvents.Add
        };

        webView.Mount(arena, root);
        ArcFullThemeRegistry.ApplyFullTheme(arena, root, config);
        StyleResolver.SetInlineStyle(arena, root, new StyleDeclaration { Width = 960f, Height = 640f });
        StyleResolver.SetInlineStyle(arena, webView.RootNode, new StyleDeclaration { Width = 800f });
        StyleResolver.ResolveTree(arena, root);
        layout.ComputeLayout(arena, root, 960f, 640f);

        Assert.Equal("app://erp/orders/1001", webView.CurrentSource);
        Assert.Equal("Order #1001", webView.DocumentTitle);
        Assert.Single(completedEvents);
        Assert.True(completedEvents[0].IsSuccess);

        // 1.0x DPI bounds sync (800 outer width minus 1px left/right border = 798px inner viewport)
        WebViewAmbient.NotifyFrameLayout(arena, dpiScale: 1.0f, hasOpenOverlays: false);
        var b1 = webView.Controller!.PhysicalBounds;
        Assert.Equal(798, b1.Width);
        Assert.Equal(240, b1.Height);

        // 1.5x DPI + resize to 640 logical outer width (638 inner * 1.5 = 957x360 physical pixels)
        StyleResolver.SetInlineStyle(arena, webView.RootNode, new StyleDeclaration { Width = 640f });
        StyleResolver.ResolveTree(arena, root);
        layout.ComputeLayout(arena, root, 1280f, 800f);
        WebViewAmbient.NotifyFrameLayout(arena, dpiScale: 1.5f, hasOpenOverlays: false);
        var b15 = webView.Controller.PhysicalBounds;
        Assert.Equal(957, b15.Width);
        Assert.Equal(360, b15.Height);

        // Inline HTML navigation & Back/Forward history
        webView.NavigateToString("<html><head><title>Signature Pad</title></head><body>Sign here</body></html>");
        Assert.Equal("about:blank", webView.CurrentSource);
        Assert.Equal("Signature Pad", webView.DocumentTitle);
        Assert.True(webView.CanGoBack);
        Assert.False(webView.CanGoForward);

        Assert.True(webView.GoBack());
        Assert.Equal("app://erp/orders/1001", webView.CurrentSource);
        Assert.Equal("Order #1001", webView.DocumentTitle);
        Assert.True(webView.CanGoForward);

        Assert.True(webView.GoForward());
        Assert.Equal("Signature Pad", webView.DocumentTitle);

        // Error response surfaces diagnostic error state
        webView.Navigate("app://erp/missing");
        Assert.True(webView.HasNavigationError);

        webView.Unmount(arena);
        Assert.Equal(1, arena.ActiveCount);
    }

    [Fact]
    public async Task ScriptBridge_InitScripts_BidirectionalMessaging_AndOriginAllowlistSecurity_EnforceZeroTrust()
    {
        var scheduler = new ReactiveScheduler();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "ScriptRoot");
        var service = new InMemoryWebViewService
        {
            ScriptEvaluator = (_, js) => js.Contains("21 * 2", StringComparison.Ordinal) ? "42" : "\"evaluated\""
        };

        var received = new List<WebViewMessageReceivedArgs>();
        var rejected = new List<WebViewMessageRejectedArgs>();

        var webView = new ArcWebView
        {
            WebViewService = service,
            Source = "https://portal.corp.local/form",
            AllowedMessageOrigins = ["https://*.corp.local", "app://erp"],
            OnWebMessageReceived = received.Add,
            OnWebMessageRejected = rejected.Add
        };

        using (scheduler.EnterScope())
        {
            webView.Mount(arena, root);
        }
        var ctrl = Assert.IsType<InMemoryWebViewController>(webView.Controller);

        // Init script registration & removal
        var scriptId = await webView.AddInitScriptAsync("window.__wowuiBridge = true;").ConfigureAwait(true);
        Assert.False(string.IsNullOrEmpty(scriptId));
        Assert.True(ctrl.ActiveInitScripts.ContainsKey(scriptId));

        // Script evaluation
        var evalResult = await webView.EvaluateScriptAsync("return 21 * 2;").ConfigureAwait(true);
        Assert.Equal("42", evalResult);

        // C# -> JS outbound messaging
        Assert.True(webView.PostWebMessageAsString("ping"));
        Assert.True(webView.PostWebMessageAsJson("{\"cmd\":\"sign\",\"docId\":88}"));
        Assert.Equal(2, ctrl.PostedMessagesToPage.Count);

        // JS -> C# inbound from allowlisted wildcard subdomain and app:// custom scheme
        Assert.True(ctrl.SimulatePageMessage("https://forms.corp.local/approve?id=9", "approved"));
        Assert.True(ctrl.SimulatePageMessage("app://erp/embed/widget.html", "{\"ok\":true}", isJsonPayload: true));
        Assert.Equal(2, received.Count);
        Assert.Equal("https://forms.corp.local", received[0].NormalizedOrigin);
        Assert.Equal("approved", received[0].MessageAsString);
        Assert.Equal("app://erp", received[1].NormalizedOrigin);
        Assert.Equal("{\"ok\":true}", received[1].MessageAsJson);

        // Untrusted origin is rejected and audited
        Assert.False(ctrl.SimulatePageMessage("https://evil.attacker.example/phish", "steal-token"));
        Assert.False(ctrl.SimulatePageMessage("http://forms.corp.local/downgrade", "wrong-scheme"));
        Assert.Equal(2, rejected.Count);
        Assert.Equal(2, webView.ReceivedMessageCount);
        Assert.Equal(2, webView.RejectedMessageCount);

        // Engine app:// URI rewrite round-trip
        var rewritten = WebViewOriginGuard.RewriteCustomAppUriForEngine("app://erp/docs/a.html?x=1#top", out var didRewrite);
        Assert.True(didRewrite);
        Assert.Equal("https://erp.app.wowui.internal/docs/a.html?x=1#top", rewritten);
        Assert.Equal("app://erp/docs/a.html?x=1#top", WebViewOriginGuard.RestoreCanonicalAppUri(rewritten));
        Assert.Equal("app://erp", WebViewOriginGuard.NormalizeOrigin(rewritten));

        webView.RemoveInitScript(scriptId);
        Assert.Empty(ctrl.ActiveInitScripts);
        using (scheduler.EnterScope())
        {
            webView.Unmount(arena);
        }
    }

    [Fact]
    public void OverlayAirspaceOcclusion_AndKeyboardFocusEntryExit_CollaborateWithPortalAndFocusManager()
    {
        var builder = WowUIDesktopApplication.CreateBuilder();
        builder.Window.Headless = true;
        builder.Window.Width = 1024;
        builder.Window.Height = 720;
        using var app = builder.Build();
        using var session = app.CreateSession();
        SynchronizationContext.SetSynchronizationContext(null);

        using var scope = session.Scheduler.EnterScope();
        var arena = session.Arena;
        var container = arena.CreateNode(ElementTag.Div, "PageContainer");
        arena.AppendChild(session.Context.Root, container);

        var beforeBtn = arena.CreateNode(ElementTag.Button, "BeforeButton");
        arena.SetTabIndex(beforeBtn, 0);
        arena.AppendChild(container, beforeBtn);

        var webView = new ArcWebView
        {
            Html = "<html><head><title>Doc</title></head><body>Form</body></html>",
            OverlayManager = session.Context.Overlays,
            FocusManager = session.Context.Focus
        };
        webView.Mount(arena, container);

        var afterBtn = arena.CreateNode(ElementTag.Button, "AfterButton");
        arena.SetTabIndex(afterBtn, 0);
        arena.AppendChild(container, afterBtn);

        _ = session.RenderFrame(16.0);
        var ctrl = Assert.IsType<InMemoryWebViewController>(webView.Controller);
        Assert.False(webView.IsAirspaceOccluded);
        Assert.False(ctrl.IsAirspaceOccluded);

        // Opening a modal/dropdown immediately hides native child window airspace so upper popup isn't occluded
        var modal = session.Context.Overlays.Open(new OverlayOptions
        {
            Kind = OverlayKind.Modal,
            ShowBackdrop = true,
            CenterInViewport = true,
            Width = 360f,
            Height = 200f
        });
        Assert.True(webView.IsAirspaceOccluded);
        Assert.True(ctrl.IsAirspaceOccluded);

        // Closing the overlay restores native WebView visibility
        Assert.True(modal.Close());
        Assert.False(webView.IsAirspaceOccluded);
        Assert.False(ctrl.IsAirspaceOccluded);

        // Focus entry into WebView and Tab / Shift+Tab exit to surrounding WowUI controls
        Assert.True(session.Context.Focus.Focus(webView.ViewportHostNode, FocusOrigin.Keyboard));
        Assert.True(webView.IsWebViewFocused);
        Assert.True(ctrl.IsFocused);

        ctrl.SimulateTabExit(WebViewFocusReason.Next);
        Assert.False(webView.IsWebViewFocused);
        Assert.Equal(afterBtn, session.Context.Focus.FocusedNode);

        webView.FocusWebView();
        Assert.Equal(webView.ViewportHostNode, session.Context.Focus.FocusedNode);
        ctrl.SimulateTabExit(WebViewFocusReason.Previous);
        // Shift+Tab exits the WebView viewport to its preceding focusable toolbar Reload button, then to beforeBtn
        Assert.NotEqual(webView.ViewportHostNode, session.Context.Focus.FocusedNode);
        Assert.Equal(beforeBtn, session.Context.Focus.MoveFocusPrevious(session.Context.Root));

        webView.Unmount(arena);
    }

    [Fact]
    public void Lifecycle_RepeatedCreateDestroy_DisposesAllHandlesWithZeroLeaks_AndProbesPlatformCapabilities()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "LifecycleRoot");
        var service = new InMemoryWebViewService();

        for (var i = 0; i < 10; i++)
        {
            var wv = new ArcWebView
            {
                WebViewService = service,
                Html = $"<html><head><title>Cycle {i}</title></head><body>Ok</body></html>"
            };
            wv.Mount(arena, root);
            Assert.Equal(1, service.AliveControllerCount);
            wv.Unmount(arena);
            scheduler.FlushFrame();
            Assert.Equal(0, service.AliveControllerCount);
            Assert.Equal(1, arena.ActiveCount);
        }

        Assert.Equal(10, service.CreatedControllers.Count);
        Assert.All(service.CreatedControllers, c => Assert.True(c.IsDisposed));

        // Unsupported fallback reports clear diagnostic state without throwing
        var unsupported = new UnsupportedWebViewService("WebKitGTK is not installed on this host.");
        var fallbackWv = new ArcWebView
        {
            WebViewService = unsupported,
            Source = "https://example.com"
        };
        fallbackWv.Mount(arena, root);
        Assert.False(fallbackWv.IsEngineSupported);
        Assert.Contains("WebKitGTK", fallbackWv.Capabilities.UnavailableReason, StringComparison.Ordinal);
        fallbackWv.Unmount(arena);

        // Windows runtime probe returns deterministic capability record
        var winCaps = Win32WebView2Service.ProbeCapabilities(hasValidParentWindow: true);
        if (OperatingSystem.IsWindows())
        {
            Assert.NotNull(winCaps.EngineName);
            if (winCaps.IsSupported)
            {
                Assert.False(string.IsNullOrWhiteSpace(winCaps.EngineVersion));
            }
            else
            {
                Assert.False(string.IsNullOrWhiteSpace(winCaps.UnavailableReason));
            }
        }
        else
        {
            Assert.False(winCaps.IsSupported);
        }
    }
}
