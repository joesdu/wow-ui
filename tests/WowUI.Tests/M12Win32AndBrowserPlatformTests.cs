using System.IO;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Platform.Browser;
using WowUI.Platform.Desktop;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Web;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// Regression tests for M12-04 (P1 Win32 desktop UIA/tray/borderless + Browser WASM &amp; Skwasm fixes).
/// </summary>
public sealed class M12Win32AndBrowserPlatformTests
{
    [Fact]
    public void Win32UiaConstants_MapsIsChecked_ToToggleStatePropertyId()
    {
        Assert.Equal(Win32UiaConstants.ToggleToggleStatePropertyId, Win32UiaConstants.MapPropertyId(AccessibilityPropertyKind.IsChecked));
        Assert.Equal(30086, Win32UiaConstants.ToggleToggleStatePropertyId);
    }

    [Fact]
    public void BrowserEventBridge_RoutesKeyEventsToFocusedNodeInsteadOfHoveredNode()
    {
        var jsHost = new InMemoryBrowserJsHost();
        var bridge = new BrowserEventBridge(jsHost);
        var arena = new NodeArena();
        var layout = new FlexLayoutEngine();
        var focus = new FocusManager(arena);

        var root = arena.CreateNode(ElementTag.Root, "Root");
        var input = arena.CreateNode(ElementTag.Input, "SearchInput");
        var other = arena.CreateNode(ElementTag.Div, "OtherBox");
        arena.GetLayoutSpec(input) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 100f, Height = 30f };
        arena.GetLayoutSpec(other) = new NodeLayoutSpec { HasExplicitWidth = true, HasExplicitHeight = true, Width = 100f, Height = 30f };
        arena.AppendChild(root, input);
        arena.AppendChild(root, other);
        layout.ComputeLayout(arena, root, 400f, 200f);

        bridge.AttachScene(arena, layout, root);
        bridge.FocusManager = focus;

        var inputKeys = 0;
        var otherKeys = 0;
        arena.AddEventListener(input, EventKind.KeyDown, _ => inputKeys++);
        arena.AddEventListener(other, EventKind.KeyDown, _ => otherKeys++);

        // Click input at (10, 10) to focus it, then hover over 'other' at (10, 45).
        bridge.HandlePointerEvent(BrowserPointerEventKind.Down, 1, 10f, 10f);
        bridge.HandlePointerEvent(BrowserPointerEventKind.Up, 1, 10f, 10f);
        bridge.HandlePointerEvent(BrowserPointerEventKind.Move, 1, 10f, 45f);

        Assert.Equal(input, focus.FocusedNode);
        Assert.Equal(other, bridge.HoveredNode);

        // KeyDown must dispatch to focused 'input', NOT hovered 'other'.
        bridge.HandleKeyEvent(isDown: true, code: "KeyA", key: "a");
        Assert.Equal(1, inputKeys);
        Assert.Equal(0, otherKeys);
    }

    [Fact]
    public async Task BrowserNotificationCenter_DismissDoesNotDoubleFire_WhenJsOnCloseArrives()
    {
        var jsHost = new InMemoryBrowserJsHost();
        using var nc = new BrowserNotificationCenter(jsHost);
        var dismissedEvents = new List<NotificationDismissedEvent>();
        nc.Dismissed += e => dismissedEvents.Add(e);

        Assert.Equal(NotificationPermissionStatus.Granted, await nc.RequestPermissionAsync());
        var res = await nc.ShowAsync(new NotificationRequest { Id = "notif-1", Title = "Title", Body = "Body" });
        Assert.True(res.Succeeded);

        Assert.True(nc.Dismiss("notif-1"));
        // Browser asynchronously fires onclose after instance.close(): must be ignored as duplicate.
        nc.HandleJsDismissed("notif-1", NotificationDismissReason.UserDismissed);

        Assert.Single(dismissedEvents);
        Assert.Equal(NotificationDismissReason.ApplicationHidden, dismissedEvents[0].Reason);
    }

    [Fact]
    public void BrowserAriaBridge_SupportsHighGenerationUnsignedNodeIds()
    {
        var jsHost = new InMemoryBrowserJsHost();
        using var host = new BrowserPlatformHost(jsHost: jsHost);
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");

        // Recycle a slot 130 times so its 8-bit Generation >= 128 (bit 31 set => RawValue > Int32.MaxValue).
        NodeId highGenNode = NodeId.None;
        for (var i = 0; i < 130; i++)
        {
            highGenNode = arena.CreateNode(ElementTag.Button, $"Btn{i}");
            arena.AppendChild(root, highGenNode);
            if (i < 129)
            {
                arena.DestroySubtree(highGenNode);
            }
        }
        Assert.True(highGenNode.RawValue > (uint)int.MaxValue, $"Expected RawValue > Int32.MaxValue, got {highGenNode.RawValue}");

        var invoked = 0;
        arena.BindEvent(highGenNode, EventKind.Click, () => invoked++);
        arena.SetText(highGenNode, "HighGen");
        host.AriaBridge.Attach(arena, root);
        _ = host.AriaBridge.SyncSemantics(force: true);

        Assert.True(host.AriaBridge.TryInvokeNode(highGenNode.RawValue));
        Assert.Equal(1, invoked);

        // Verify WASM JSInterop boundary uses double (safe 53-bit integer) instead of signed int32 for NodeId.RawValue.
        var repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        var interopCs = File.ReadAllText(Path.Combine(repoRoot, "src", "WowUI.Platform.Browser", "BrowserJsInterop.cs"));
        Assert.Contains("internal static partial void FocusAriaNode(double nodeRawId);", interopCs, StringComparison.Ordinal);
        Assert.Contains("public static bool OnAriaInvoke(double nodeRawId)", interopCs, StringComparison.Ordinal);
    }

    [Fact]
    public void SkiaWasmRenderBackend_ProvidesCaretMeasurer_AndAvoidsOnePixelDpiDriftRebuild()
    {
        using var skia = new SkiaWasmRenderBackend();
        Assert.NotNull(skia.CaretMeasurer);

        // 1. 1366x768 @ 1.5x DPI: logicalWidth = 1366/1.5f; Ceiling(logicalWidth * 1.5f) would drift to 1367 without fix.
        skia.OnSurfaceChanged(1366, 768, 1.5f);
        var dl = new DisplayList { ClearColorRgba = 0xFFFFFFFFu };
        skia.SubmitFrame(dl, 1366f / 1.5f, 768f / 1.5f, 1.5f);
        Assert.Equal(1366, skia.SurfacePhysicalWidth);
        Assert.Equal(768, skia.SurfacePhysicalHeight);

        // 2. Skia CaretMeasurer accurately measures caret, selection, and hit-test on wrapped multi-line text.
        var caret0 = skia.CaretMeasurer!.MeasureCaret("Hello\nWorld", 0, 14f, 200f, null);
        var caretLine2 = skia.CaretMeasurer.MeasureCaret("Hello\nWorld", 8, 14f, 200f, null);
        Assert.Equal(0f, caret0.Y, precision: 2);
        Assert.True(caretLine2.Y > caret0.Y);
        Assert.True(caretLine2.X > 0f);

        Span<LayoutRect> selRects = stackalloc LayoutRect[4];
        var selCount = skia.CaretMeasurer.MeasureSelectionRects("Hello\nWorld", 2, 9, 14f, 200f, null, selRects);
        Assert.Equal(2, selCount);
        Assert.True(selRects[0].Width > 0f && selRects[1].Width > 0f);

        var hitIdx = skia.CaretMeasurer.HitTestCaretIndex("Hello\nWorld", caretLine2.X, caretLine2.Y + 4f, 14f, 200f, null);
        Assert.Equal(8, hitIdx);
    }

    [Fact]
    public void BrowserHostJsScript_PreservesImeComposition_RescuesHtmlCollection_AndGuardsNotificationClose()
    {
        var repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        var jsPath = Path.Combine(repoRoot, "src", "WowUI.Platform.Browser", "wwwroot", "wowui-skwasm.js");
        var js = File.ReadAllText(jsPath);

        Assert.DoesNotContain("Array.isArray(existing.children)", js, StringComparison.Ordinal);
        Assert.Contains("Array.from(existing.children)", js, StringComparison.Ordinal);
        Assert.Contains("if (activeNotifications.get(id) !== instance) return;", js, StringComparison.Ordinal);
        Assert.Contains("Never mutate imeInput.value while an IME composition session is active", js, StringComparison.Ordinal);
    }
}
