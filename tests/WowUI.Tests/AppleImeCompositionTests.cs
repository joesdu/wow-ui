using WowUI.Controls;
using WowUI.Core;
using WowUI.Platform.Desktop.MacOs;
using WowUI.Platform.Mobile.Ios;
using Xunit;

namespace WowUI.Tests;

public sealed class AppleImeCompositionTests
{
    [Fact]
    public void Mac_PreeditDoesNotInsertRawKeys_CommitIsOneUndoStep()
    {
        using var bridge = new MacOsImeBridge();
        var model = new TextEditModel("A");
        using var subscription = model.AttachImeBridge(bridge);
        bridge.BeginTextInput(new LayoutRect(20, 30, 1, 16));
        bridge.HandleSetMarkedText("ni", 2);
        bridge.HandleSetMarkedText("nihao", 5);
        Assert.Equal("A", model.Text);
        Assert.Equal("Anihao", model.DisplayText);
        bridge.HandleInsertText("你好");
        bridge.HandleUnmarkText();
        Assert.Equal("A你好", model.Text);
        Assert.False(model.IsComposing);
        Assert.True(model.Undo());
        Assert.Equal("A", model.Text);
    }

    [Fact]
    public void Ios_EmptyMarkedTextCancelsWithoutDeletingCommittedText()
    {
        using var bridge = new IosImeBridge();
        var model = new TextEditModel("文");
        using var subscription = model.AttachImeBridge(bridge);
        bridge.BeginTextInput(default);
        bridge.SetMarkedText("zi", 2);
        Assert.Equal("文zi", model.DisplayText);
        bridge.SetMarkedText("", 0);
        Assert.False(bridge.IsComposing);
        Assert.False(model.IsComposing);
        Assert.Equal("文", model.DisplayText);

        bridge.SetMarkedText("zi", 2);
        bridge.InsertText("字");
        bridge.UnmarkText();
        Assert.Equal("文字", model.Text);
        Assert.True(model.Undo());
        Assert.Equal("文", model.Text);
    }
}
