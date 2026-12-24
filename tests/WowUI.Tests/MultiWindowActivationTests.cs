using WowUI.Core;
using WowUI.Desktop;
using WowUI.Platform.Abstractions;
using WowUI.Platform.Desktop;
using WowUI.Platform.Desktop.Linux;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// Deterministic headless and cross-platform contract tests for GitHub Issue #15 covering:
/// newly opened window default activation &amp; keyboard focus routing, MRU activation history,
/// <see cref="IWowUIWindowManager.TryActivate"/> / <see cref="IWowUIWindowManager.CanActivate"/>,
/// close activation handoff policies (<see cref="WindowCloseActivationPolicy"/>), eligibility filtering
/// (closed, invisible, minimized, modal-blocked), external-app foreground respect, cascade shutdown
/// suppression, and Win32/X11/Wayland activation decoders.
/// </summary>
public sealed class MultiWindowActivationTests
{
    private static WowUIDesktopApplicationBuilder CreateHeadlessBuilder()
    {
        var builder = WowUIDesktopApplication.CreateSlimBuilder(["--headless"]);
        builder.Window.Width = 640;
        builder.Window.Height = 400;
        builder.Window.AutoExitAfterFrames = 0;
        return builder;
    }

    private sealed class KeyListeningWindowRoot : WowComponent
    {
        public NodeId ButtonNode { get; private set; } = NodeId.None;
        public List<VirtualKey> RootKeys { get; } = [];
        public Action? OnEscape { get; set; }

        protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
        {
            var arena = ctx.Arena;
            var root = ctx.CreateElement(ElementTag.Div, "ActivationWindowRoot");
            var btn = ctx.CreateElement(ElementTag.Button, "ActivationWindowButton");
            arena.SetTabIndex(btn, 0);
            arena.AppendChild(root, btn);
            ButtonNode = btn;

            void OnKeyDown(RoutedEvent evt)
            {
                var key = (VirtualKey)evt.KeyCode;
                RootKeys.Add(key);
                if (key == VirtualKey.Escape)
                {
                    OnEscape?.Invoke();
                }
            }

            arena.AddEventListener(root, EventKind.KeyDown, OnKeyDown);
            disposables.Add(new ActionDisposable(() =>
            {
                if (arena.IsAlive(root)) arena.RemoveEventListener(root, EventKind.KeyDown, OnKeyDown);
            }));
            return root;
        }
    }

    [Fact]
    public void NewlyOpenedWindows_ActivateByDefault_TrackMruHistory_AndReceiveRootKeyDownWithoutManualFocus()
    {
        using var app = CreateHeadlessBuilder().Build();
        var transitions = new List<WowUIDesktopSession?>();
        app.Windows.ActiveWindowChanged += cur => transitions.Add(cur);

        using var main = app.CreateSession<KeyListeningWindowRoot>();
        Assert.Same(main, app.Windows.ActiveWindow);
        Assert.True(main.IsActive);
        Assert.Equal([main], app.Windows.ActivationHistory);

        // Opening A, B, C automatically makes the newest window active and updates MRU history.
        var a = app.Windows.OpenWindow<KeyListeningWindowRoot>(new WowUIWindowOpenOptions { Title = "A", Owner = main });
        Assert.Same(a, app.Windows.ActiveWindow);
        Assert.True(a.IsActive);
        Assert.False(main.IsActive);
        Assert.Equal([a, main], app.Windows.ActivationHistory);

        // Newly opened window without manual Focus() still receives KeyDown on its mounted root component!
        var aRoot = Assert.IsType<KeyListeningWindowRoot>(a.RootComponent);
        Assert.Equal(NodeId.None, a.Context.Focus.FocusedNode);
        ((HeadlessDesktopWindow)a.Window).SimulateKeyDown(VirtualKey.Escape);
        Assert.Equal([VirtualKey.Escape], aRoot.RootKeys);

        // Non-activating window (ActivateOnShow = false) keeps A active.
        var passive = app.Windows.OpenWindow<KeyListeningWindowRoot>(new WowUIWindowOpenOptions
        {
            Title = "Passive",
            Owner = main,
            ActivateOnShow = false
        });
        Assert.Same(a, app.Windows.ActiveWindow);
        Assert.False(passive.IsActive);

        // Closing passive (non-active) does not disturb A.
        Assert.True(app.Windows.TryCloseWindow(passive));
        Assert.Same(a, app.Windows.ActiveWindow);

        var b = app.Windows.OpenWindow<KeyListeningWindowRoot>(new WowUIWindowOpenOptions { Title = "B", Owner = main });
        var c = app.Windows.OpenWindow<KeyListeningWindowRoot>(new WowUIWindowOpenOptions { Title = "C", Owner = main });
        Assert.Same(c, app.Windows.ActiveWindow);
        Assert.Equal([c, b, a, main], app.Windows.ActivationHistory);

        // Closing C -> B -> A -> main restores activation all the way back to main.
        Assert.True(app.Windows.TryCloseWindow(c));
        Assert.Same(b, app.Windows.ActiveWindow);
        Assert.True(b.IsActive);

        Assert.True(app.Windows.TryCloseWindow(b));
        Assert.Same(a, app.Windows.ActiveWindow);
        Assert.True(a.IsActive);

        Assert.True(app.Windows.TryCloseWindow(a));
        Assert.Same(main, app.Windows.ActiveWindow);
        Assert.True(main.IsActive);
        Assert.Equal([main], app.Windows.ActivationHistory);

        // No spurious null dips occurred during in-app window switches.
        Assert.DoesNotContain(transitions, cur => cur is null);
    }

    [Fact]
    public void IndependentWindowClose_BackgroundClose_CanceledClose_AndPointerCaptureRelease_BehaveCorrectly()
    {
        using var app = CreateHeadlessBuilder().Build();
        using var main = app.CreateSession<KeyListeningWindowRoot>();
        var mainWin = Assert.IsType<HeadlessDesktopWindow>(main.Window);
        var mainRoot = Assert.IsType<KeyListeningWindowRoot>(main.RootComponent);
        main.Context.Focus.Focus(mainRoot.ButtonNode);

        // Opening a non-modal window cancels active pointer capture on the previously active window.
        mainWin.CapturePointer();
        Assert.True(mainWin.IsPointerCaptured);

        var indep = app.Windows.OpenWindow<KeyListeningWindowRoot>(new WowUIWindowOpenOptions { Title = "Independent" });
        Assert.False(mainWin.IsPointerCaptured);
        Assert.Same(indep, app.Windows.ActiveWindow);

        // Closing independent window restores main and preserves main's FocusedNode.
        Assert.True(app.Windows.TryCloseWindow(indep));
        Assert.Same(main, app.Windows.ActiveWindow);
        Assert.Equal(mainRoot.ButtonNode, main.Context.Focus.FocusedNode);

        // Middle/background window close does not switch away from the active window.
        var a = app.Windows.OpenWindow<KeyListeningWindowRoot>(new WowUIWindowOpenOptions { Title = "A", Owner = main });
        var b = app.Windows.OpenWindow<KeyListeningWindowRoot>(new WowUIWindowOpenOptions { Title = "B", Owner = main });
        var c = app.Windows.OpenWindow<KeyListeningWindowRoot>(new WowUIWindowOpenOptions { Title = "C", Owner = main });
        Assert.Same(c, app.Windows.ActiveWindow);

        var changes = 0;
        app.Windows.ActiveWindowChanged += _ => changes++;
        Assert.True(app.Windows.TryCloseWindow(b));
        Assert.Same(c, app.Windows.ActiveWindow);
        Assert.Equal(0, changes);

        // Canceled close keeps the active window active without firing ActiveWindowChanged.
        var cancelClose = true;
        c.Closing += args => { if (cancelClose) args.Cancel = true; };
        Assert.False(app.Windows.TryCloseWindow(c));
        Assert.Same(c, app.Windows.ActiveWindow);
        Assert.Equal(0, changes);

        cancelClose = false;
        Assert.True(app.Windows.TryCloseWindow(c));
        Assert.Same(a, app.Windows.ActiveWindow);
        Assert.Equal(1, changes);
    }

    [Fact]
    public void CloseActivationPolicies_ModalOwnerVsMruVsNone_AndManualTryActivateWorkCorrectly()
    {
        using var app = CreateHeadlessBuilder().Build();
        using var main = app.CreateSession<KeyListeningWindowRoot>();
        var a = app.Windows.OpenWindow<KeyListeningWindowRoot>(new WowUIWindowOpenOptions { Title = "A", Owner = main });

        // 1. Default policy (OwnerForModalElseMostRecentlyActive): modal owned by main opened over A restores main, skipping A.
        var modalMain = app.Windows.OpenModal<KeyListeningWindowRoot>(main, new WowUIWindowOpenOptions { Title = "ModalMain" });
        Assert.Same(modalMain, app.Windows.ActiveWindow);
        Assert.False(app.Windows.CanActivate(main));
        Assert.False(app.Windows.TryActivate(main));

        Assert.True(app.Windows.TryCloseWindow(modalMain));
        Assert.Same(main, app.Windows.ActiveWindow);
        Assert.True(main.IsActive);

        // Manual TryActivate switches explicitly to A and updates MRU history.
        Assert.True(app.Windows.CanActivate(a));
        Assert.True(app.Windows.TryActivate(a));
        Assert.Same(a, app.Windows.ActiveWindow);
        Assert.Equal([a, main], app.Windows.ActivationHistory);

        // 2. Modal explicitly owned by A restores A.
        var modalA = app.Windows.OpenModal<KeyListeningWindowRoot>(a, new WowUIWindowOpenOptions { Title = "ModalA" });
        Assert.Same(modalA, app.Windows.ActiveWindow);
        Assert.False(app.Windows.CanActivate(a));
        Assert.True(app.Windows.TryCloseWindow(modalA));
        Assert.Same(a, app.Windows.ActiveWindow);

        // 3. MostRecentlyActive policy: modal owned by main opened over A restores A (most recently active).
        app.Windows.CloseActivationPolicy = WindowCloseActivationPolicy.MostRecentlyActive;
        var modalMainMru = app.Windows.OpenModal<KeyListeningWindowRoot>(main, new WowUIWindowOpenOptions { Title = "ModalMainMru" });
        Assert.True(app.Windows.TryCloseWindow(modalMainMru));
        Assert.Same(a, app.Windows.ActiveWindow);

        // 4. None policy: closing active window does not auto-activate; caller can activate manually via TryActivate.
        app.Windows.CloseActivationPolicy = WindowCloseActivationPolicy.None;
        var tool = app.Windows.OpenWindow<KeyListeningWindowRoot>(new WowUIWindowOpenOptions { Title = "Tool", Owner = main });
        Assert.Same(tool, app.Windows.ActiveWindow);
        Assert.True(app.Windows.TryCloseWindow(tool));
        Assert.Null(app.Windows.ActiveWindow);
        Assert.True(app.Windows.TryActivate(a));
        Assert.Same(a, app.Windows.ActiveWindow);
    }

    [Fact]
    public void CloseHandoff_SkipsIneligibleWindows_RespectsExternalForeground_AndSuppressesCascadeExit()
    {
        using var app = CreateHeadlessBuilder().Build();
        using var main = app.CreateSession<KeyListeningWindowRoot>();
        var a = app.Windows.OpenWindow<KeyListeningWindowRoot>(new WowUIWindowOpenOptions { Title = "A", Owner = main });
        var b = app.Windows.OpenWindow<KeyListeningWindowRoot>(new WowUIWindowOpenOptions { Title = "B", Owner = main });
        var c = app.Windows.OpenWindow<KeyListeningWindowRoot>(new WowUIWindowOpenOptions { Title = "C", Owner = main });
        var modalOnA = app.Windows.OpenModal<KeyListeningWindowRoot>(a, new WowUIWindowOpenOptions { Title = "ModalOnA" });
        Assert.True(app.Windows.TryActivate(c));

        // Minimize B and hide modalOnA; A is modal-blocked by modalOnA.
        ((HeadlessDesktopWindow)b.Window).Minimize();
        ((HeadlessDesktopWindow)modalOnA.Window).Hide();

        Assert.False(app.Windows.CanActivate(b));
        Assert.False(app.Windows.CanActivate(modalOnA));
        Assert.False(app.Windows.CanActivate(a));
        Assert.True(app.Windows.CanActivate(main));

        // Closing C skips minimized B, hidden modalOnA, and modal-blocked A -> activates main!
        Assert.True(app.Windows.TryCloseWindow(c));
        Assert.Same(main, app.Windows.ActiveWindow);

        // Clean up hidden modal so A becomes eligible again, then open tool T.
        Assert.True(app.Windows.TryCloseWindow(modalOnA));
        Assert.True(app.Windows.CanActivate(a));
        var t = app.Windows.OpenWindow<KeyListeningWindowRoot>(new WowUIWindowOpenOptions { Title = "T", Owner = main });
        Assert.Same(t, app.Windows.ActiveWindow);

        // User switches to an external application: all our windows lose foreground/activation.
        foreach (var open in app.Windows.OpenWindows)
        {
            var hw = Assert.IsType<HeadlessDesktopWindow>(open.Window);
            hw.IsHostProcessInForeground = false;
            hw.SimulateActivated(false);
        }
        Assert.Null(app.Windows.ActiveWindow);

        // Programmatic TryActivate and closing T must NOT steal focus from the external app.
        Assert.False(app.Windows.TryActivate(main));
        Assert.True(app.Windows.TryCloseWindow(t));
        Assert.Null(app.Windows.ActiveWindow);
        Assert.False(main.IsActive);
        Assert.False(a.IsActive);

        // Return foreground to our process and verify cascade exit on main does NOT switch to an independent window.
        foreach (var open in app.Windows.OpenWindows)
        {
            ((HeadlessDesktopWindow)open.Window).IsHostProcessInForeground = true;
        }
        Assert.True(app.Windows.TryActivate(main));

        var indep = app.Windows.OpenWindow<KeyListeningWindowRoot>(new WowUIWindowOpenOptions { Title = "Independent" });
        Assert.True(app.Windows.TryActivate(main));

        var switchedToIndepDuringMainClose = false;
        app.Windows.ActiveWindowChanged += cur =>
        {
            if (ReferenceEquals(cur, indep)) switchedToIndepDuringMainClose = true;
        };

        Assert.True(app.Windows.TryCloseWindow(main));
        Assert.False(switchedToIndepDuringMainClose);
    }

    [Fact]
    public void PlatformActivationDecoders_DecodeWin32X11WaylandAndChromeContractsAccurately()
    {
        // Win32 WM_ACTIVATE decoding & foreground protection rules.
        Assert.False(Win32ActivationDecoder.IsActivatedWParam(0));
        Assert.True(Win32ActivationDecoder.IsActivatedWParam(1)); // WA_ACTIVE
        Assert.True(Win32ActivationDecoder.IsActivatedWParam(2)); // WA_CLICKACTIVE
        Assert.True(Win32ActivationDecoder.IsActivatedWParam(0x0001_0001)); // active + minimized high word

        Assert.True(Win32ActivationDecoder.CanActivateWithoutStealingForeground(hasForegroundWindow: false, foregroundBelongsToCurrentProcess: false, threadHasManagedActiveWindow: false));
        Assert.True(Win32ActivationDecoder.CanActivateWithoutStealingForeground(hasForegroundWindow: true, foregroundBelongsToCurrentProcess: true, threadHasManagedActiveWindow: false));
        Assert.True(Win32ActivationDecoder.CanActivateWithoutStealingForeground(hasForegroundWindow: true, foregroundBelongsToCurrentProcess: false, threadHasManagedActiveWindow: true));
        Assert.False(Win32ActivationDecoder.CanActivateWithoutStealingForeground(hasForegroundWindow: true, foregroundBelongsToCurrentProcess: false, threadHasManagedActiveWindow: false));

        // Linux X11 focus-owner guard: None(0), PointerRoot(1), or own window permitted; external window denied.
        Assert.True(LinuxX11Window.CanActivateWithX11Focus(0));
        Assert.True(LinuxX11Window.CanActivateWithX11Focus(1));
        Assert.True(LinuxX11Window.CanActivateWithX11Focus(0x4200001, id => id == 0x4200001));
        Assert.False(LinuxX11Window.CanActivateWithX11Focus(0x9900001, id => id == 0x4200001));

        // Linux Wayland xdg_toplevel.configure states decoding (4 = XDG_TOPLEVEL_STATE_ACTIVATED).
        var (st1, act1) = LinuxWaylandWindow.DecodeXdgToplevelStates([1u, 4u]);
        Assert.Equal(WindowVisualState.Maximized, st1);
        Assert.True(act1);
        var (st2, act2) = LinuxWaylandWindow.DecodeXdgToplevelStates([2u]);
        Assert.Equal(WindowVisualState.FullScreen, st2);
        Assert.False(act2);

        // HeadlessDesktopWindow INativeDesktopWindow activation & visibility contract parity.
        using var headless = new HeadlessDesktopWindow();
        var activeEvents = new List<bool>();
        headless.ActivatedChanged += activeEvents.Add;
        Assert.True(headless.TryActivate());
        Assert.True(headless.IsActive);
        headless.Hide();
        Assert.False(headless.IsActive);
        Assert.False(headless.TryActivate());
        Assert.Equal([true, false], activeEvents);
    }
}
