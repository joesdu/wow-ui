using Microsoft.Extensions.Logging;
using WowUI.AntDesign;
using WowUI.Core;
using WowUI.Desktop;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// Regression tests for Issue #3: WowUIDesktopSession must automatically register ambient
/// IClipboard, IImeBridge, and ITextMeasurer on NodeArena, and AntInput / AntInputSearch /
/// AntTextArea / AntInputPassword / AntAutoComplete / AntMentions must resolve them on mount
/// with strict focus isolation when multiple inputs share one window IME bridge.
/// </summary>
public sealed class Issue3InputAmbientTests
{
    private sealed class MultiInputHostRoot : WowComponent
    {
        public AntInput Input { get; } = new() { Placeholder = "Name" };
        public AntInputSearch Search { get; } = new() { Placeholder = "Search music" };
        public AntTextArea TextArea { get; } = new() { Placeholder = "Lyrics" };
        public AntInputPassword Password { get; } = new() { Placeholder = "Password" };

        protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
        {
            var root = ctx.CreateElement(ElementTag.Div, "multi-input-root");
            MountChild(Input, ctx.Arena, root);
            MountChild(Search, ctx.Arena, root);
            MountChild(TextArea, ctx.Arena, root);
            MountChild(Password, ctx.Arena, root);
            return root;
        }
    }

    private static WowUIDesktopApplicationBuilder CreateHeadlessBuilder()
    {
        var builder = WowUIDesktopApplication.CreateBuilder(["--headless"]);
        builder.Logging.ClearProviders();
        builder.Window.Width = 640;
        builder.Window.Height = 480;
        builder.UseAntDesign();
        return builder;
    }

    [Fact]
    public void DesktopSession_AutoInjectsClipboardImeAndTextMeasurer_IntoAllAntInputs_WithFocusIsolatedIme()
    {
        using var app = CreateHeadlessBuilder().Build();
        NodeArena arena;
        using (var session = app.CreateSession<MultiInputHostRoot>())
        {
            arena = session.Arena;
            var root = Assert.IsType<MultiInputHostRoot>(session.RootComponent);
            _ = session.RenderFrame(16.0);

            // 1. All 4 AntD input controls resolve session platform Clipboard, ImeBridge, and Layout.TextMeasurer automatically
            Assert.Same(session.Platform.Clipboard, root.Input.Clipboard);
            Assert.Same(session.Platform.Clipboard, root.Search.Clipboard);
            Assert.Same(session.Platform.Clipboard, root.TextArea.Clipboard);
            Assert.Same(session.Platform.Clipboard, root.Password.Clipboard);

            Assert.Same(session.Platform.ImeBridge, root.Input.ImeBridge);
            Assert.Same(session.Platform.ImeBridge, root.Search.ImeBridge);
            Assert.Same(session.Platform.ImeBridge, root.TextArea.ImeBridge);
            Assert.Same(session.Platform.ImeBridge, root.Password.ImeBridge);

            Assert.Same(session.Context.Layout.TextMeasurer, root.Input.TextMeasurer);
            Assert.Same(session.Context.Layout.TextMeasurer, root.Search.TextMeasurer);
            Assert.Same(session.Context.Layout.TextMeasurer, root.TextArea.TextMeasurer);
            Assert.Same(session.Context.Layout.TextMeasurer, root.Password.TextMeasurer);

            // 2. System clipboard Ctrl+V / Ctrl+C works out-of-the-box without manual Clipboard assignment
            Assert.True(session.Platform.Clipboard.SetText("晴天 - 周杰伦"));
            Assert.True(session.Context.Focus.Focus(root.Search.InputNode, FocusOrigin.PointerInput));
            _ = session.Context.Focus.HandleKeyDown(session.Context.Root, VirtualKey.V, KeyModifiers.Control);
            Assert.Equal("晴天 - 周杰伦", root.Search.Query);

            Assert.True(session.Context.Focus.Focus(root.Input.InputNode, FocusOrigin.PointerInput));
            _ = session.Context.Focus.HandleKeyDown(session.Context.Root, VirtualKey.V, KeyModifiers.Control);
            Assert.Equal("晴天 - 周杰伦", root.Input.Value);

            // Modify Input and Ctrl+A + Ctrl+C back into platform clipboard
            root.Input.Value = "稻香";
            _ = session.Context.Focus.HandleKeyDown(session.Context.Root, VirtualKey.A, KeyModifiers.Control);
            _ = session.Context.Focus.HandleKeyDown(session.Context.Root, VirtualKey.C, KeyModifiers.Control);
            Assert.True(session.Platform.Clipboard.TryGetText(out var clipText));
            Assert.Equal("稻香", clipText);

            // Paste into AntTextArea and AntInputPassword
            Assert.True(session.Context.Focus.Focus(root.TextArea.InputNode, FocusOrigin.PointerInput));
            _ = session.Context.Focus.HandleKeyDown(session.Context.Root, VirtualKey.V, KeyModifiers.Control);
            Assert.Equal("稻香", root.TextArea.TextValue);

            Assert.True(session.Context.Focus.Focus(root.Password.InputNode, FocusOrigin.PointerInput));
            _ = session.Context.Focus.HandleKeyDown(session.Context.Root, VirtualKey.V, KeyModifiers.Control);
            Assert.Equal("稻香", root.Password.PasswordValue);

            // 3. IME composition commits ONLY into the currently focused input (never broadcasts to unfocused siblings!)
            var ime = Assert.IsType<InMemoryImeBridge>(session.Platform.ImeBridge);
            root.Input.Value = string.Empty;
            root.Search.Query = string.Empty;
            root.TextArea.TextValue = string.Empty;
            root.Password.PasswordValue = string.Empty;

            Assert.True(session.Context.Focus.Focus(root.Search.InputNode, FocusOrigin.PointerInput));
            Assert.True(ime.IsTextInputActive);
            ime.SimulateCompositionStart();
            ime.SimulateCompositionUpdate("qingtian", 8);
            Assert.Equal("qingtian", root.Search.EditModel.DisplayText);
            Assert.Equal(string.Empty, root.Input.EditModel.DisplayText);

            ime.SimulateCompositionCommit("晴天");
            Assert.Equal("晴天", root.Search.Query);
            Assert.Equal(string.Empty, root.Input.Value);
            Assert.Equal(string.Empty, root.TextArea.TextValue);
            Assert.Equal(string.Empty, root.Password.PasswordValue);

            // Switch focus to TextArea -> IME now targets TextArea exclusively
            Assert.True(session.Context.Focus.Focus(root.TextArea.InputNode, FocusOrigin.PointerInput));
            Assert.True(ime.IsTextInputActive);
            ime.SimulateCompositionStart();
            ime.SimulateCompositionCommit("七里香");
            Assert.Equal("七里香", root.TextArea.TextValue);
            Assert.Equal("晴天", root.Search.Query);
            Assert.Equal(string.Empty, root.Input.Value);

            // 4. Explicit per-control override still takes precedence over ambient services
            var customClip = new InMemoryClipboard();
            customClip.SetText("CustomOverride");
            root.Input.Clipboard = customClip;
            Assert.Same(customClip, root.Input.Clipboard);
            Assert.True(session.Context.Focus.Focus(root.Input.InputNode, FocusOrigin.PointerInput));
            _ = session.Context.Focus.HandleKeyDown(session.Context.Root, VirtualKey.V, KeyModifiers.Control);
            Assert.Equal("CustomOverride", root.Input.Value);
        }

        // 5. Session disposal cleans up ambient input services with zero leaks
        Assert.Null(InputServicesAmbient.TryGet(arena));
    }
}
