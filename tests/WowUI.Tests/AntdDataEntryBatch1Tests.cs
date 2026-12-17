using WowUI.AntDesign;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

public sealed class AntdDataEntryBatch1Tests
{
    [Fact]
    public void AntRateAndAntSlider_HandleHalfStarsClearRangeSnappingAndKeyboard()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var root = arena.CreateNode(ElementTag.Root, "root");
        var cache = new StyleSheetCache();
        var theme = ThemeEngine.Resolve();

        using var scope = scheduler.EnterScope();

        var rate = new AntRate
        {
            Count = 5,
            AllowHalf = true,
            AllowClear = true,
            Tooltips = ["Terrible", "Bad", "Normal", "Good", "Wonderful"]
        };
        var rateNode = rate.Mount(arena, root);
        rate.ApplyTheme(arena, in theme, cache);

        rate.SetValue(3.5f);
        Assert.Equal(3.5f, rate.CurrentValue);
        Assert.Equal("Good", rate.ActiveTooltip);

        // Clicking same value clears when AllowClear=true
        rate.SetValue(3.5f);
        Assert.Equal(0f, rate.CurrentValue);

        arena.DispatchEvent(new RoutedEvent(EventKind.KeyDown, rateNode) { KeyCode = (int)VirtualKey.Right });
        Assert.Equal(0.5f, rate.CurrentValue);

        // Single slider with step=5
        var slider = new AntSlider { Min = 0f, Max = 100f, Step = 5f, DefaultValue = 20f };
        var sliderNode = slider.Mount(arena, root);
        slider.ApplyTheme(arena, in theme, cache);
        slider.SetNormalized(0.37f); // 37 -> snaps to 35
        Assert.Equal(35f, slider.CurrentValue);
        arena.DispatchEvent(new RoutedEvent(EventKind.KeyDown, sliderNode) { KeyCode = (int)VirtualKey.End });
        Assert.Equal(100f, slider.CurrentValue);

        // Range slider normalizes inverted bounds
        var rangeSlider = new AntSlider { Range = true, Min = 0f, Max = 100f, Step = 10f };
        rangeSlider.Mount(arena, root);
        rangeSlider.ApplyTheme(arena, in theme, cache);
        rangeSlider.SetRange(80f, 30f);
        Assert.Equal((30f, 80f), rangeSlider.CurrentRange);

        rate.Unmount(arena);
        slider.Unmount(arena);
        rangeSlider.Unmount(arena);
    }

    [Fact]
    public void AntAutoCompleteAndAntMentions_FilterOptionsAndInsertTokens()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var root = arena.CreateNode(ElementTag.Root, "root");
        var portalRoot = arena.CreateNode(ElementTag.Portal, "portal");
        arena.AppendChild(root, portalRoot);
        var overlays = new PortalOverlayManager(arena, portalRoot);
        var cache = new StyleSheetCache();
        var theme = ThemeEngine.Resolve();

        using var scope = scheduler.EnterScope();

        var ac = new AntAutoComplete
        {
            OverlayManager = overlays,
            Options =
            [
                new AntAutoCompleteOption("burns@gmail.com"),
                new AntAutoCompleteOption("burns@outlook.com"),
                new AntAutoCompleteOption("alice@wowui.dev")
            ]
        };
        ac.Mount(arena, root);
        ac.ApplyTheme(arena, in theme, cache);

        ac.TextValue = "burns";
        Assert.Equal(2, ac.FilteredOptions.Count);
        Assert.True(ac.IsDropdownOpen);
        ac.SelectOption(ac.FilteredOptions[1]);
        Assert.Equal("burns@outlook.com", ac.TextValue);
        Assert.False(ac.IsDropdownOpen);

        // Mentions with multi-prefix "@" and "#"
        var selectedPrefix = string.Empty;
        var mentions = new AntMentions
        {
            OverlayManager = overlays,
            Prefixes = ["@", "#"],
            Options =
            [
                new AntMentionOption("alice", "Alice"),
                new AntMentionOption("bob", "Bob"),
                new AntMentionOption("wowui", "WowUI")
            ],
            OnSelect = (_, p) => selectedPrefix = p
        };
        mentions.Mount(arena, root);
        mentions.ApplyTheme(arena, in theme, cache);

        mentions.TextValue = "Hello @al";
        Assert.True(mentions.IsPopupOpen);
        Assert.Equal("@", mentions.ActivePrefix);
        Assert.Single(mentions.FilteredOptions);
        mentions.SelectOption(mentions.FilteredOptions[0]);
        Assert.Equal("Hello @alice ", mentions.TextValue);
        Assert.Equal("@", selectedPrefix);
        Assert.False(mentions.IsPopupOpen);

        ac.Unmount(arena);
        mentions.Unmount(arena);
    }

    [Fact]
    public void AntColorPickerAndAntUpload_ConvertFormatsAndManageUploadLifecycle()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var root = arena.CreateNode(ElementTag.Root, "root");
        var portalRoot = arena.CreateNode(ElementTag.Portal, "portal");
        arena.AppendChild(root, portalRoot);
        var overlays = new PortalOverlayManager(arena, portalRoot);
        var cache = new StyleSheetCache();
        var theme = ThemeEngine.Resolve();

        using var scope = scheduler.EnterScope();

        var picker = new AntColorPicker
        {
            DefaultValue = ColorRgba.FromHex("#1677FF"),
            ShowText = true,
            AllowClear = true,
            OverlayManager = overlays
        };
        picker.Mount(arena, root);
        picker.ApplyTheme(arena, in theme, cache);

        Assert.Equal("#1677FF", picker.FormattedColor);
        picker.SetFormat(AntColorFormat.Rgb);
        Assert.Equal("rgb(22, 119, 255)", picker.FormattedColor);
        picker.SetHsb(120f, 1f, 1f, 1f);
        Assert.Equal(ColorRgba.FromHex("#00FF00"), picker.CurrentColor);

        picker.OpenPanel();
        Assert.True(picker.IsPanelOpen);
        picker.ClosePanel();
        Assert.False(picker.IsPanelOpen);

        // Upload customRequest progress -> done -> maxCount -> remove
        AntUploadRequestContext? capturedReq = null;
        var upload = new AntUpload
        {
            MaxCount = 2,
            CustomRequest = req => capturedReq = req
        };
        upload.Mount(arena, root);
        upload.ApplyTheme(arena, in theme, cache);

        Assert.True(upload.AddFile(new AntUploadFile("u1", "report.pdf", 1024)));
        Assert.NotNull(capturedReq);
        Assert.Equal(AntUploadFileStatus.Uploading, upload.FileList[0].Status);

        capturedReq!.OnProgress(55f);
        Assert.Equal(55f, upload.FileList[0].Percent);
        capturedReq.OnSuccess("https://cdn.local/report.pdf");
        Assert.Equal(AntUploadFileStatus.Done, upload.FileList[0].Status);

        upload.AddFile(new AntUploadFile("u2", "photo.png", 2048));
        upload.AddFile(new AntUploadFile("u3", "slides.pptx", 4096));
        Assert.Equal(2, upload.FileList.Count); // MaxCount=2 drops oldest u1
        Assert.Equal("u2", upload.FileList[0].Uid);

        Assert.True(upload.RemoveFile("u2"));
        Assert.Single(upload.FileList);

        var dragger = new AntUploadDragger { Hint = "PDF or PNG up to 10MB" };
        dragger.Mount(arena, root);
        dragger.ApplyTheme(arena, in theme, cache);

        picker.Unmount(arena);
        upload.Unmount(arena);
        dragger.Unmount(arena);
    }
}
