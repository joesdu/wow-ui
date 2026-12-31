using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using WowUI.AntDesign;
using WowUI.Core;
using WowUI.Desktop;
using WowUI.Reactive;
using WowUI.Router;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// Comprehensive deterministic tests for standalone zero-reflection <c>WowUI.Router</c> (M25-01):
/// typed route pattern matching &amp; specificity, nested layout <see cref="RouterOutlet"/> preservation,
/// sync/async <c>CanActivate</c>/<c>CanDeactivate</c> &amp; <see cref="ICanDeactivateAware"/> guards,
/// superseded async navigation cancellation, history stack &amp; Browser/Mobile adapters, <see cref="RouterLink"/>,
/// <c>UseRouter()</c> host integration, and zero-leak lifecycle verification.
/// </summary>
public sealed class RouterTests
{
    [Fact]
    public void RoutePattern_AndRouteTable_MatchStaticTypedParamsOptionalWildcardAndSpecificity()
    {
        var table = new RouteTableBuilder()
            .Map("/users/:id", ctx => new LeafPage($"user-any:{ctx.Params.GetString("id")}"))
            .Map("/users/:id:int", ctx => new LeafPage($"user-int:{ctx.Params.GetInt32("id")}"), r => r.Name("user-int"))
            .Map("/users/new", () => new LeafPage("user-new"))
            .Map("/orders/:key:guid", ctx => new LeafPage($"order:{ctx.Params.GetString("key")}"))
            .Map("/flags/:enabled:bool", ctx => new LeafPage($"flag:{ctx.Params.GetString("enabled")}"))
            .Map("/docs/:section?", ctx => new LeafPage($"docs:{ctx.Params.GetString("section", "index")}"))
            .Map("/files/*path", ctx => new LeafPage($"files:{ctx.Params.GetString("path")}"))
            .MapFallback(() => new LeafPage("not-found"))
            .Build();

        // Static beats constrained param beats unconstrained param regardless of registration order
        var mNew = table.Match("/users/new");
        Assert.False(mNew.IsNotFound);
        Assert.Equal("/users/new", mNew.Leaf!.Route.FullPattern);

        var mInt = table.Match("/users/42");
        Assert.Equal("/users/:id:int", mInt.Leaf!.Route.FullPattern);
        Assert.True(mInt.Params.TryGetInt32("id", out var parsedId));
        Assert.Equal(42, parsedId);

        var mAny = table.Match("/users/alice");
        Assert.Equal("/users/:id", mAny.Leaf!.Route.FullPattern);
        Assert.Equal("alice", mAny.Params["id"]);

        var guid = Guid.NewGuid();
        var mGuid = table.Match($"/orders/{guid}?page=3&tag=gpu&tag=aot#details");
        Assert.False(mGuid.IsNotFound);
        Assert.True(mGuid.Params.TryGetGuid("key", out var parsedGuid));
        Assert.Equal(guid, parsedGuid);
        Assert.True(mGuid.Location.Query.TryGetInt32("page", out var page));
        Assert.Equal(3, page);
        Assert.Equal(["gpu", "aot"], mGuid.Location.Query.GetValues("tag"));
        Assert.Equal("details", mGuid.Location.Hash);

        Assert.False(table.Match("/orders/not-a-guid").Leaf!.Route.FullPattern == "/orders/:key:guid");
        Assert.True(table.Match("/orders/not-a-guid").IsNotFound);

        var mFlag = table.Match("/flags/true");
        Assert.True(mFlag.Params.TryGetBool("enabled", out var flagVal) && flagVal);

        var mDocsRoot = table.Match("/docs");
        Assert.False(mDocsRoot.IsNotFound);
        Assert.False(mDocsRoot.Params.ContainsKey("section"));

        var mDocsIntro = table.Match("/docs/getting-started");
        Assert.Equal("getting-started", mDocsIntro.Params["section"]);

        var mFiles = table.Match("/files/assets/icons/home%20page.svg");
        Assert.Equal("assets/icons/home page.svg", mFiles.Params["path"]);

        // Reverse pattern formatting
        Assert.True(table.TryGetByName("user-int", out var namedRoute));
        Assert.True(namedRoute!.CompiledFull.TryFormat(new Dictionary<string, string> { ["id"] = "99" }, out var formatted));
        Assert.Equal("/users/99", formatted);
        Assert.False(namedRoute.CompiledFull.TryFormat(new Dictionary<string, string> { ["id"] = "abc" }, out _));
    }

    [Fact]
    public async Task RouterOutlet_NestedLayouts_PreserveParentLayoutAndZeroLeakOnChildSwitch()
    {
        var scheduler = new ReactiveScheduler();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var sharedSignal = new Signal<int>(0, scheduler);

        var layoutMounts = 0;
        var layoutDisposes = 0;
        var overviewMounts = 0;
        var overviewDisposes = 0;
        var settingsMounts = 0;
        var settingsDisposes = 0;

        var table = new RouteTableBuilder()
            .Map("/dashboard", _ => new LayoutShell(() => layoutMounts++, () => layoutDisposes++, sharedSignal), r => r
                .Children(c => c
                    .Map("overview", _ => new TrackedPage("overview", () => overviewMounts++, () => overviewDisposes++, sharedSignal))
                    .Map("settings", _ => new TrackedPage("settings", () => settingsMounts++, () => settingsDisposes++, sharedSignal))))
            .Map("/about", () => new LeafPage("about"))
            .MapFallback(() => new LeafPage("404"))
            .Build();

        using var router = new WowRouter(table, initialPath: "/dashboard/overview", scheduler: scheduler);
        var baseNodes = arena.ActiveCount;

        var outlet = new RouterOutlet { Router = router };
        using (scheduler.EnterScope())
        {
            outlet.Mount(arena, root);
            scheduler.FlushFrame();
        }

        Assert.Equal(1, layoutMounts);
        Assert.Equal(1, overviewMounts);
        Assert.Equal(0, settingsMounts);
        Assert.Equal(2, sharedSignal.SubscriberCount);

        // Navigating between sibling nested routes MUST preserve DashboardLayout without remounting it
        var toSettings = await router.NavigateAsync("/dashboard/settings");
        using (scheduler.EnterScope()) scheduler.FlushFrame();
        Assert.Equal(NavigationStatus.Succeeded, toSettings.Status);
        Assert.Equal(1, layoutMounts);
        Assert.Equal(0, layoutDisposes);
        Assert.Equal(1, overviewDisposes);
        Assert.Equal(1, settingsMounts);
        Assert.Equal(2, sharedSignal.SubscriberCount);

        // Leaving /dashboard tears down both SettingsPage and LayoutShell cleanly
        var toAbout = await router.NavigateAsync("/about");
        using (scheduler.EnterScope()) scheduler.FlushFrame();
        Assert.Equal(NavigationStatus.Succeeded, toAbout.Status);
        Assert.Equal(1, layoutDisposes);
        Assert.Equal(1, settingsDisposes);
        Assert.Equal(0, sharedSignal.SubscriberCount);

        // ForceReload remounts even when URL matches current location
        var aboutPageBefore = outlet.ActiveChild;
        var reloadRes = await router.NavigateAsync("/about", new NavigationOptions { ForceReload = true });
        using (scheduler.EnterScope()) scheduler.FlushFrame();
        Assert.Equal(NavigationStatus.Succeeded, reloadRes.Status);
        Assert.NotSame(aboutPageBefore, outlet.ActiveChild);

        // Fallback 404 route
        var notFound = await router.NavigateAsync("/does/not/exist");
        using (scheduler.EnterScope()) scheduler.FlushFrame();
        Assert.True(notFound.Match.IsNotFound);
        var leaf404 = Assert.IsType<LeafPage>(outlet.ActiveChild);
        Assert.Equal("404", leaf404.Label);

        // Unmount outlet -> zero leaked nodes and zero leaked reactive subscriptions
        using (scheduler.EnterScope())
        {
            outlet.Unmount(arena);
            outlet.Dispose();
            scheduler.FlushFrame();
        }

        Assert.Equal(baseNodes, arena.ActiveCount);
        Assert.Equal(0, sharedSignal.SubscriberCount);
    }

    [Fact]
    public async Task NavigationGuards_CanActivateCanDeactivateRedirectAndLoopDetection_WorkCorrectly()
    {
        var scheduler = new ReactiveScheduler();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");

        var isAuthed = false;
        var isFormDirty = true;
        var log = new List<string>();

        var table = new RouteTableBuilder()
            .Map("/", () => new LeafPage("home"))
            .Map("/editor", () => new DirtyAwarePage(() => isFormDirty, log), r => r
                .CanDeactivate((_, _) =>
                {
                    log.Add("route-deactivate");
                    return NavigationGuardResult.Allow();
                }))
            .Map("/admin", () => new LeafPage("admin"), r => r
                .CanActivate(ctx =>
                {
                    log.Add("admin-activate");
                    var result = isAuthed
                        ? NavigationGuardResult.Allow()
                        : NavigationGuardResult.Redirect($"/login?returnUrl={Uri.EscapeDataString(ctx.To.Location.Path)}");
                    return ValueTask.FromResult(result);
                }))
            .Map("/login", () => new LeafPage("login"))
            .MapRedirect("/loop-a", "/loop-b")
            .MapRedirect("/loop-b", "/loop-a")
            .Build();

        using var router = new WowRouter(table, initialPath: "/", scheduler: scheduler);
        using var beforeSub = router.AddBeforeEach(ctx =>
        {
            log.Add($"before:{ctx.To.Location.Path}");
            return NavigationGuardResult.Allow();
        });
        using var afterSub = router.AddAfterEach(res => log.Add($"after:{res.Match.Location.Path}"));

        var outlet = new RouterOutlet { Router = router };
        using (scheduler.EnterScope())
        {
            outlet.Mount(arena, root);
            scheduler.FlushFrame();
        }

        // 1. CanActivate redirects unauthenticated user to /login?returnUrl=/admin
        var adminBlocked = await router.NavigateAsync("/admin");
        using (scheduler.EnterScope()) scheduler.FlushFrame();
        Assert.Equal(NavigationStatus.Succeeded, adminBlocked.Status);
        Assert.Equal("/login", router.CurrentLocation.Value.Path);
        Assert.Equal("/admin", router.CurrentLocation.Value.Query["returnUrl"]);

        // 2. Authenticate and enter /admin
        isAuthed = true;
        var adminOk = await router.NavigateAsync("/admin");
        using (scheduler.EnterScope()) scheduler.FlushFrame();
        Assert.Equal(NavigationStatus.Succeeded, adminOk.Status);
        Assert.Equal("/admin", router.CurrentLocation.Value.Path);

        // 3. Enter /editor with dirty form -> ICanDeactivateAware blocks BackAsync WITHOUT moving history index
        Assert.Equal(NavigationStatus.Succeeded, (await router.NavigateAsync("/editor")).Status);
        using (scheduler.EnterScope()) scheduler.FlushFrame();
        var historyIdxBefore = router.History.Index;

        var blockedBack = await router.BackAsync();
        Assert.Equal(NavigationStatus.Cancelled, blockedBack.Status);
        Assert.Equal("/editor", router.CurrentLocation.Value.Path);
        Assert.Equal(historyIdxBefore, router.History.Index);

        // 4. Clear dirty flag -> BackAsync succeeds and restores /admin
        isFormDirty = false;
        var allowedBack = await router.BackAsync();
        using (scheduler.EnterScope()) scheduler.FlushFrame();
        Assert.Equal(NavigationStatus.Succeeded, allowedBack.Status);
        Assert.Equal("/admin", router.CurrentLocation.Value.Path);

        // 5. Redirect cycle fails cleanly without infinite loop
        var loopRes = await router.NavigateAsync("/loop-a");
        Assert.Equal(NavigationStatus.Failed, loopRes.Status);
        Assert.Equal("/admin", router.CurrentLocation.Value.Path);

        using (scheduler.EnterScope())
        {
            outlet.Unmount(arena);
            outlet.Dispose();
        }
    }

    [Fact]
    public async Task ConcurrentAsyncNavigation_SupersedesStaleRequestDeterministically()
    {
        var scheduler = new ReactiveScheduler();
        var slowGate = new TaskCompletionSource<NavigationGuardResult>(TaskCreationOptions.RunContinuationsAsynchronously);

        var table = new RouteTableBuilder()
            .Map("/", () => new LeafPage("home"))
            .Map("/slow", () => new LeafPage("slow"), r => r.CanActivate(async _ => await slowGate.Task))
            .Map("/fast", () => new LeafPage("fast"))
            .Build();

        using var router = new WowRouter(table, initialPath: "/", scheduler: scheduler);

        var slowTask = router.NavigateAsync("/slow").AsTask();
        Assert.True(router.IsNavigating.Value);

        var fastRes = await router.NavigateAsync("/fast");
        Assert.Equal(NavigationStatus.Succeeded, fastRes.Status);
        Assert.Equal("/fast", router.CurrentLocation.Value.Path);
        Assert.False(router.IsNavigating.Value);

        slowGate.SetResult(NavigationGuardResult.Allow());
        var slowRes = await slowTask;
        Assert.Equal(NavigationStatus.Superseded, slowRes.Status);
        Assert.Equal("/fast", router.CurrentLocation.Value.Path);
        Assert.False(router.IsNavigating.Value);
    }

    [Fact]
    public async Task HistoryStack_NamedNavigation_BrowserBridge_AndMobileBackHandler_WorkEndToEnd()
    {
        var scheduler = new ReactiveScheduler();

        var table = new RouteTableBuilder()
            .Map("/", () => new LeafPage("home"), r => r.Name("home"))
            .Map("/a", () => new LeafPage("a"))
            .Map("/b", () => new LeafPage("b"))
            .Map("/c", () => new LeafPage("c"))
            .Map("/users/:id:int", () => new LeafPage("user"), r => r.Name("user-detail"))
            .Build();

        var pushedUrls = new List<string>();
        var replacedUrls = new List<string>();
        var goDeltas = new List<int>();

        using var bridge = new BrowserHistoryBridgeAdapter(
            readInitialLocation: () => "/",
            pushState: pushedUrls.Add,
            replaceState: replacedUrls.Add,
            go: goDeltas.Add);

        using var router = new WowRouter(table, history: bridge, scheduler: scheduler);

        Assert.False(router.CanGoBack.Value);
        Assert.False(await router.HandleBackPressedAsync()); // At root -> OS may exit

        await router.NavigateAsync("/a");
        await router.NavigateAsync("/b");
        Assert.True(router.CanGoBack.Value);
        Assert.False(router.CanGoForward.Value);

        // Mobile hardware back consumes event and navigates to /a
        Assert.True(await router.HandleBackPressedAsync());
        Assert.Equal("/a", router.CurrentLocation.Value.Path);
        Assert.True(router.CanGoForward.Value);
        Assert.Equal([-1], goDeltas);

        // Forward restores /b
        await router.ForwardAsync();
        Assert.Equal("/b", router.CurrentLocation.Value.Path);

        // Back to /a then push /c truncates /b
        await router.BackAsync();
        await router.NavigateAsync("/c");
        Assert.False(router.CanGoForward.Value);
        Assert.Equal(["/a", "/b", "/c"], pushedUrls);

        // Replace updates entry without pushing
        var namedRes = await router.NavigateByNameAsync(
            "user-detail",
            new Dictionary<string, string> { ["id"] = "7" },
            new Dictionary<string, string> { ["tab"] = "roles" },
            new NavigationOptions { Replace = true });
        Assert.Equal(NavigationStatus.Succeeded, namedRes.Status);
        Assert.Equal("/users/7?tab=roles", router.CurrentLocation.Value.FullPath);
        Assert.Contains("/users/7?tab=roles", replacedUrls);

        // Unknown named route fails gracefully
        var badName = await router.NavigateByNameAsync("missing-route");
        Assert.Equal(NavigationStatus.Failed, badName.Status);

        // External Browser popstate updates router location and preserves forward stack
        bridge.NotifyPopState("/a");
        Assert.Equal("/a", router.CurrentLocation.Value.Path);
        Assert.Equal(1, bridge.Index);
        Assert.True(bridge.CanGoForward);
        Assert.True(router.CanGoForward.Value);
    }

    [Fact]
    public async Task BrowserHistoryBridgeAdapter_NotifyPopState_MovesShadowIndexPreservesStackAndSupportsBackForward()
    {
        var scheduler = new ReactiveScheduler();
        var table = new RouteTableBuilder()
            .Map("/", () => new LeafPage("home"))
            .Map("/a", () => new LeafPage("a"))
            .Map("/b", () => new LeafPage("b"))
            .Map("/c", () => new LeafPage("c"))
            .Build();

        var pushed = new List<string>();
        var replaced = new List<string>();
        var deltas = new List<int>();

        using var h = new BrowserHistoryBridgeAdapter(() => "/", pushed.Add, replaced.Add, deltas.Add);
        using var router = new WowRouter(table, history: h, scheduler: scheduler);

        await router.NavigateAsync("/a");
        await router.NavigateAsync("/b");
        Assert.Equal(["/", "/a", "/b"], h.Entries);
        Assert.Equal(2, h.Index);

        // Simulate Browser Back via popstate to "/a"
        h.NotifyPopState("/a");
        Assert.Equal(["/", "/a", "/b"], h.Entries);
        Assert.Equal(1, h.Index);
        Assert.True(h.CanGoBack);
        Assert.True(h.CanGoForward);
        Assert.True(router.CanGoBack.Value);
        Assert.True(router.CanGoForward.Value);
        Assert.Equal("/a", router.CurrentLocation.Value.Path);
        Assert.Empty(replaced);

        // App-initiated ForwardAsync moves back to "/b" (Index = 2)
        var fwd = await router.ForwardAsync();
        Assert.Equal(NavigationStatus.Succeeded, fwd.Status);
        Assert.Equal("/b", router.CurrentLocation.Value.Path);
        Assert.Equal(2, h.Index);
        Assert.False(router.CanGoForward.Value);
        Assert.Equal([1], deltas);

        // Browser Back to "/a", then app-initiated BackAsync reaches "/" (not stuck on duplicate "/a")
        h.NotifyPopState("/a");
        Assert.Equal(1, h.Index);
        var back = await router.BackAsync();
        Assert.Equal(NavigationStatus.Succeeded, back.Status);
        Assert.Equal("/", router.CurrentLocation.Value.Path);
        Assert.Equal(0, h.Index);
        Assert.False(router.CanGoBack.Value);
        Assert.True(router.CanGoForward.Value);

        // Browser Forward to "/a", then app pushes "/c" -> truncates "/b" cleanly
        h.NotifyPopState("/a");
        Assert.Equal(1, h.Index);
        await router.NavigateAsync("/c");
        Assert.Equal(["/", "/a", "/c"], h.Entries);
        Assert.Equal(2, h.Index);
        Assert.False(router.CanGoForward.Value);

        // Duplicate entries disambiguated via optional historyIndex or outward search
        await router.NavigateAsync("/a");
        Assert.Equal(["/", "/a", "/c", "/a"], h.Entries);
        Assert.Equal(3, h.Index);
        h.NotifyPopState("/a", historyIndex: 1);
        Assert.Equal(1, h.Index);
        Assert.True(router.CanGoForward.Value);
    }

    [Fact]
    public async Task OptionalParameter_BacktracksForStaticAndTypedChildRoutes_AndFallsBackWhenNoChildMatches()
    {
        var scheduler = new ReactiveScheduler();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");

        var layoutSignal = new Signal<int>(0, scheduler);
        var table = new RouteTableBuilder()
            .Map("/users/:tab?", _ => new LayoutShell(static () => { }, static () => { }, layoutSignal), r => r
                .Children(c => c
                    .Map("settings", () => new LeafPage("settings-page"))
                    .Map("audit/:year:int", ctx => new LeafPage($"audit:{ctx.Params.GetInt32("year")}"))))
            .Map("/docs/:lang?/intro", ctx => new LeafPage($"intro:{ctx.Params.GetString("lang", "default")}"))
            .Build();

        // 1. Static child "/users/settings" wins over parent's optional ":tab?", omitting "tab" parameter
        var mSettings = table.Match("/users/settings");
        Assert.False(mSettings.IsNotFound);
        Assert.Equal(2, mSettings.MatchedChain.Count);
        Assert.Equal("/users/:tab?/settings", mSettings.Leaf!.Route.FullPattern);
        Assert.False(mSettings.Params.ContainsKey("tab"));

        // 2. Non-child "/users/general" falls back cleanly to parent "/users/:tab?" with tab = "general"
        var mGeneral = table.Match("/users/general");
        Assert.False(mGeneral.IsNotFound);
        Assert.Single(mGeneral.MatchedChain);
        Assert.Equal("/users/:tab?", mGeneral.Leaf!.Route.FullPattern);
        Assert.Equal("general", mGeneral.Params["tab"]);

        // 3. Root "/users" matches parent "/users/:tab?" with tab omitted
        var mUsers = table.Match("/users");
        Assert.False(mUsers.IsNotFound);
        Assert.Single(mUsers.MatchedChain);
        Assert.False(mUsers.Params.ContainsKey("tab"));

        // 4. Multi-segment child "/users/audit/2026" wins when ":tab?" is omitted, and "/users/security/audit/2026" consumes ":tab?" + child!
        var mAuditNoTab = table.Match("/users/audit/2026");
        Assert.Equal(2, mAuditNoTab.MatchedChain.Count);
        Assert.False(mAuditNoTab.Params.ContainsKey("tab"));
        Assert.Equal(2026, mAuditNoTab.Params.GetInt32("year"));

        var mAuditWithTab = table.Match("/users/security/audit/2026");
        Assert.Equal(2, mAuditWithTab.MatchedChain.Count);
        Assert.Equal("security", mAuditWithTab.Params["tab"]);
        Assert.Equal(2026, mAuditWithTab.Params.GetInt32("year"));

        // 5. Intra-pattern optional segment "/docs/:lang?/intro" matches both "/docs/intro" and "/docs/zh/intro"
        var mIntroDefault = table.Match("/docs/intro");
        Assert.False(mIntroDefault.IsNotFound);
        Assert.False(mIntroDefault.Params.ContainsKey("lang"));

        var mIntroZh = table.Match("/docs/zh/intro");
        Assert.False(mIntroZh.IsNotFound);
        Assert.Equal("zh", mIntroZh.Params["lang"]);

        // 6. Verify RouterOutlet actually mounts SettingsPage under LayoutShell on "/users/settings"
        using var router = new WowRouter(table, initialPath: "/users/settings", scheduler: scheduler);
        var outlet = new RouterOutlet { Router = router };
        using (scheduler.EnterScope())
        {
            outlet.Mount(arena, root);
            scheduler.FlushFrame();
        }

        Assert.IsType<LayoutShell>(outlet.ActiveChild);
        var toGeneral = await router.NavigateAsync("/users/general");
        using (scheduler.EnterScope()) scheduler.FlushFrame();
        Assert.Equal(NavigationStatus.Succeeded, toGeneral.Status);
        Assert.Equal("general", router.CurrentMatch.Value.Params["tab"]);

        using (scheduler.EnterScope())
        {
            outlet.Unmount(arena);
            outlet.Dispose();
            scheduler.FlushFrame();
        }
    }

    [Fact]
    public async Task RoutePattern_TryFormat_CatchAllAndNamedNavigation_RoundTripSpecialCharactersAndMultiSegments()
    {
        var pattern = RoutePattern.Parse("/files/*path");

        // 1. Single segment with '#', space, '?', '%'
        Assert.True(pattern.TryFormat(new Dictionary<string, string> { ["path"] = "a#b c?d 100%" }, out var formattedSingle));
        Assert.Equal("/files/a%23b%20c%3Fd%20100%25", formattedSingle);

        var table = new RouteTableBuilder()
            .Map("/files/*path", ctx => new LeafPage(ctx.Params.GetString("path")), r => r.Name("file-view"))
            .Map("/docs/:category/*slug", ctx => new LeafPage($"{ctx.Params["category"]}:{ctx.Params["slug"]}"), r => r.Name("doc-view"))
            .Build();

        var matchSingle = table.Match(formattedSingle);
        Assert.False(matchSingle.IsNotFound);
        Assert.Equal("a#b c?d 100%", matchSingle.Params["path"]);
        Assert.Equal(string.Empty, matchSingle.Location.QueryString);
        Assert.Equal(string.Empty, matchSingle.Location.Hash);

        // 2. Multi-segment hierarchy with '?', '#', '%', '+', Unicode, and leading/duplicate slashes
        const string multiSegment = "/dir 1/sub?v=2&x=3/报告#终稿 50%+50%.pdf";
        Assert.True(pattern.TryFormat(new Dictionary<string, string> { ["path"] = multiSegment }, out var formattedMulti));
        var matchMulti = table.Match(formattedMulti);
        Assert.False(matchMulti.IsNotFound);
        Assert.Equal("dir 1/sub?v=2&x=3/报告#终稿 50%+50%.pdf", matchMulti.Params["path"]);

        // 3. End-to-end NavigateByNameAsync combining normal param + catch-all with '?/#' + real route query parameters
        var scheduler = new ReactiveScheduler();
        using var router = new WowRouter(table, initialPath: "/files/readme.md", scheduler: scheduler);
        var navRes = await router.NavigateByNameAsync(
            "doc-view",
            parameters: new Dictionary<string, string>
            {
                ["category"] = "C# & AOT?",
                ["slug"] = "guide/faq?q=1/sec#2"
            },
            query: new Dictionary<string, string>
            {
                ["mode"] = "preview"
            });

        Assert.Equal(NavigationStatus.Succeeded, navRes.Status);
        Assert.Equal("C# & AOT?", router.CurrentMatch.Value.Params["category"]);
        Assert.Equal("guide/faq?q=1/sec#2", router.CurrentMatch.Value.Params["slug"]);
        Assert.Equal("preview", router.CurrentLocation.Value.Query["mode"]);
    }

    [Fact]
    public async Task RouterLink_TracksActiveClassAndNavigatesOnClick_ZeroLeaks()
    {
        var scheduler = new ReactiveScheduler();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var baseNodes = arena.ActiveCount;

        var table = new RouteTableBuilder()
            .Map("/", () => new LeafPage("home"))
            .Map("/users", () => new LeafPage("users"))
            .Map("/users/:id:int", () => new LeafPage("user-detail"))
            .Build();

        using var router = new WowRouter(table, initialPath: "/", scheduler: scheduler);
        using var routerScope = WowRouter.Push(arena, router);

        var homeLink = new RouterLink { To = "/", Text = "Home", Exact = true };
        var usersLink = new RouterLink { To = "/users", Text = "Users" };
        using (scheduler.EnterScope())
        {
            homeLink.Mount(arena, root);
            usersLink.Mount(arena, root);
            scheduler.FlushFrame();
        }

        Assert.True(homeLink.IsActive);
        Assert.False(usersLink.IsActive);
        Assert.Equal("true", StyleResolver.GetDataAttribute(arena, homeLink.RootNode, "active"));
        Assert.Equal("false", StyleResolver.GetDataAttribute(arena, usersLink.RootNode, "active"));

        // Clicking Users link navigates router and flips active state
        using (scheduler.EnterScope())
        {
            arena.DispatchEvent(new RoutedEvent(EventKind.Click, usersLink.RootNode));
            scheduler.FlushFrame();
        }
        Assert.Equal("/users", router.CurrentLocation.Value.Path);
        Assert.False(homeLink.IsActive);
        Assert.True(usersLink.IsActive);

        // Prefix match stays active on /users/42
        await router.NavigateAsync("/users/42");
        using (scheduler.EnterScope()) scheduler.FlushFrame();
        Assert.True(usersLink.IsActive);
        Assert.Equal("true", StyleResolver.GetDataAttribute(arena, usersLink.RootNode, "active"));

        using (scheduler.EnterScope())
        {
            homeLink.Unmount(arena);
            homeLink.Dispose();
            usersLink.Unmount(arena);
            usersLink.Dispose();
            scheduler.FlushFrame();
        }

        Assert.Equal(baseNodes, arena.ActiveCount);
    }

    [Fact]
    public async Task UseRouter_WithDesktopHostAndUseAntDesign_InjectsDiServicesAndAutoThemesPages()
    {
        var builder = WowUIDesktopApplication.CreateBuilder(["--headless"]);
        builder.Logging.ClearProviders();
        builder.Window.Width = 640;
        builder.Window.Height = 480;
        builder.Services.AddSingleton(new AppTitleService("WowUI App"));

        builder.UseAntDesign()
            .UseRouter(routes => routes
                .Map("/", ctx => new HostedAntPage("Home", ctx.Services!.GetRequiredService<AppTitleService>().Title))
                .Map("/profile/:id:int", ctx => new HostedAntPage($"User #{ctx.Params.GetInt32("id")}", ctx.Services!.GetRequiredService<AppTitleService>().Title)));

        using var app = builder.Build();
        using var session = app.CreateSession<RouterOutlet>();

        var outlet = Assert.IsType<RouterOutlet>(session.RootComponent);
        var router = app.Services.GetRequiredService<WowRouter>();
        var mobileBack = app.Services.GetRequiredService<IMobileBackNavigationHandler>();
        var antProvider = app.Services.GetRequiredService<ConfigProvider>();

        Assert.Same(router, mobileBack);
        _ = session.RenderFrame(16.0);

        var homePage = Assert.IsType<HostedAntPage>(outlet.ActiveChild);
        Assert.Equal("Home:WowUI App", homePage.FullCaption);
        var lightBg = ColorRgba.FromPacked(StyleResolver.GetComputedStyle(session.Arena, homePage.ActionButton.RootNode).BackgroundRgba);
        Assert.Equal(antProvider.Theme.Value.Alias.ColorPrimary, lightBg);

        // Navigate to /profile/42 -> newly mounted AntD page automatically resolves ambient theme & DI service
        var navRes = await router.NavigateAsync("/profile/42");
        Assert.Equal(NavigationStatus.Succeeded, navRes.Status);
        _ = session.RenderFrame(16.0);

        var profilePage = Assert.IsType<HostedAntPage>(outlet.ActiveChild);
        Assert.Equal("User #42:WowUI App", profilePage.FullCaption);
        var profileBtnBg = ColorRgba.FromPacked(StyleResolver.GetComputedStyle(session.Arena, profilePage.ActionButton.RootNode).BackgroundRgba);
        Assert.Equal(antProvider.Theme.Value.Alias.ColorPrimary, profileBtnBg);

        // Switch theme to Dark -> active routed page & ClearColorRgba update cleanly
        var lightClear = session.Pipeline.ClearColorRgba;
        antProvider.UpdateTheme(new ThemeConfig { Algorithms = [ThemeAlgorithm.Dark] });
        _ = session.RenderFrame(16.0);
        _ = session.RenderFrame(16.0);
        Assert.NotEqual(lightClear, session.Pipeline.ClearColorRgba);
    }

    [Fact]
    public async Task RepeatedNavigations_FiftyRoundTrips_LeaveZeroNodeAndSubscriptionLeaks()
    {
        var scheduler = new ReactiveScheduler();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var sharedSignal = new Signal<int>(0, scheduler);

        var table = new RouteTableBuilder()
            .Map("/p1", _ => new TrackedPage("p1", static () => { }, static () => { }, sharedSignal))
            .Map("/p2", _ => new TrackedPage("p2", static () => { }, static () => { }, sharedSignal))
            .Build();

        using var router = new WowRouter(table, initialPath: "/p1", scheduler: scheduler);
        var baseNodes = arena.ActiveCount;

        var outlet = new RouterOutlet { Router = router };
        using (scheduler.EnterScope())
        {
            outlet.Mount(arena, root);
            scheduler.FlushFrame();
        }
        var steadyNodes = arena.ActiveCount;

        for (var i = 0; i < 50; i++)
        {
            var target = (i & 1) == 0 ? "/p2" : "/p1";
            var res = await router.NavigateAsync(target);
            using (scheduler.EnterScope()) scheduler.FlushFrame();
            Assert.Equal(NavigationStatus.Succeeded, res.Status);
            Assert.Equal(steadyNodes, arena.ActiveCount);
            Assert.Equal(1, sharedSignal.SubscriberCount);
        }

        using (scheduler.EnterScope())
        {
            outlet.Unmount(arena);
            outlet.Dispose();
            scheduler.FlushFrame();
        }
        Assert.Equal(baseNodes, arena.ActiveCount);
        Assert.Equal(0, sharedSignal.SubscriberCount);
    }

    private sealed record AppTitleService(string Title);

    private sealed class LeafPage(string label) : WowComponent
    {
        public string Label => label;

        protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
        {
            var div = ctx.CreateElement(ElementTag.Div, $"leaf-{label}");
            ctx.CreateText(div, label);
            return div;
        }
    }

    private sealed class TrackedPage(string label, Action onMount, Action onDispose, Signal<int> signal) : WowComponent
    {
        protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
        {
            onMount();
            var arena = ctx.Arena;
            var div = ctx.CreateElement(ElementTag.Div, $"tracked-{label}");
            var txt = ctx.CreateText(div, label);
            disposables.Add(new ReactiveEffect(() =>
            {
                if (arena.IsAlive(txt))
                {
                    arena.SetText(txt, $"{label}:{signal.Value}");
                }
            }, signal.Scheduler));
            return div;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) onDispose();
            base.Dispose(disposing);
        }
    }

    private sealed class LayoutShell(Action onMount, Action onDispose, Signal<int> signal) : WowComponent
    {
        protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
        {
            onMount();
            var arena = ctx.Arena;
            var shell = ctx.CreateElement(ElementTag.Div, "layout-shell");
            var header = ctx.CreateText(shell, "Header");
            disposables.Add(new ReactiveEffect(() =>
            {
                if (arena.IsAlive(header))
                {
                    arena.SetText(header, $"Header:{signal.Value}");
                }
            }, signal.Scheduler));
            ctx.MountChild(new RouterOutlet(), shell, ref disposables);
            return shell;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) onDispose();
            base.Dispose(disposing);
        }
    }

    private sealed class DirtyAwarePage(Func<bool> isDirty, List<string> log) : WowComponent, ICanDeactivateAware
    {
        public ValueTask<NavigationGuardResult> CanDeactivateAsync(NavigationContext context)
        {
            log.Add("component-deactivate");
            return ValueTask.FromResult(isDirty()
                ? NavigationGuardResult.Cancel("Unsaved edits")
                : NavigationGuardResult.Allow());
        }

        protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
        {
            var div = ctx.CreateElement(ElementTag.Div, "dirty-page");
            ctx.CreateText(div, "Editor");
            return div;
        }
    }

    private sealed class HostedAntPage(string heading, string appTitle) : WowComponent
    {
        public string FullCaption => $"{heading}:{appTitle}";
        public AntButton ActionButton { get; } = new() { Type = AntButtonType.Primary, Text = heading };

        protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
        {
            var div = ctx.CreateElement(ElementTag.Div, "hosted-ant-page");
            ctx.CreateText(div, FullCaption);
            ctx.MountChild(ActionButton, div, ref disposables);
            return div;
        }
    }
}
