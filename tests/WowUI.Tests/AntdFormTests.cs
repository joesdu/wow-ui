using WowUI.AntDesign;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Impeller;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

public sealed class AntdFormTests
{
    private static ThemeConfig LightConfig(bool motion = true) => new()
    {
        Algorithms = [ThemeAlgorithm.Default],
        Token = new SeedTokenPatch { Motion = motion }
    };

    private static ThemeConfig DarkConfig(bool motion = true) => new()
    {
        Algorithms = [ThemeAlgorithm.Dark],
        Token = new SeedTokenPatch { Motion = motion }
    };

    private static ThemeConfig CompactConfig(bool motion = true) => new()
    {
        Algorithms = [ThemeAlgorithm.Default, ThemeAlgorithm.Compact],
        Token = new SeedTokenPatch { Motion = motion }
    };

    // -------------------------------------------------------------------------
    // 1. AntInput (TextEditModel, IClipboard, IImeBridge, Sizes, Status, Clear, Slots, Focus Ring)
    // -------------------------------------------------------------------------

    [Fact]
    public void AntInput_SupportsTextEditing_Clipboard_Ime_StatusFocusRing_AllowClear_AndSlots()
    {
        var arena = new NodeArena();
        var focus = new FocusManager(arena);
        var clipboard = new InMemoryClipboard();
        var ime = new InMemoryImeBridge();
        var light = new ConfigProvider(LightConfig());
        var dark = new ConfigProvider(DarkConfig());
        var compact = new ConfigProvider(CompactConfig());
        var root = arena.CreateNode(ElementTag.Root, "Root");

        var changes = new List<string>();
        var enterValues = new List<string>();
        var clears = 0;

        using var input = new AntInput
        {
            Placeholder = "Enter username",
            AllowClear = true,
            MaxLength = 12,
            Clipboard = clipboard,
            ImeBridge = ime,
            PrefixText = "@",
            SuffixText = ".io",
            ValueChanged = v => changes.Add(v),
            OnPressEnter = v => enterValues.Add(v),
            OnClear = () => clears++
        };
        input.Mount(arena, root);
        input.ApplyTheme(arena, light);

        // Placeholder shown while empty, clear button hidden
        Assert.True(input.IsShowingPlaceholder);
        Assert.Equal("Enter username", arena.GetText(input.InputNode));
        Assert.False(input.IsClearVisible);
        Assert.Equal("@", arena.GetText(input.PrefixNode));
        Assert.Equal(".io", arena.GetText(input.SuffixNode));
        Assert.Equal(32f, arena.GetLayoutSpec(input.RootNode).Height);

        // Focus -> activates ControlOutline focus ring and starts IME input
        Assert.True(focus.Focus(input.InputNode, FocusOrigin.PointerInput));
        Assert.True(input.IsFocused);
        Assert.True(ime.IsTextInputActive);
        Assert.True(StyleResolver.TryGetComputedBoxShadow(arena, input.RootNode, out var focusShadow));
        Assert.Equal(light.Theme.Value.Alias.ControlOutline, focusShadow.Layer1.Color);

        // TextInput + MaxLength enforcement
        _ = arena.DispatchEvent(new RoutedEvent(EventKind.TextInput, input.InputNode) { Text = "Hello" });
        Assert.Equal("Hello", input.Value);
        Assert.True(input.IsClearVisible);
        Assert.False(input.IsShowingPlaceholder);

        // Clipboard Copy & Paste via Ctrl+A, Ctrl+C, End, Ctrl+V (truncated at MaxLength=12)
        _ = focus.HandleKeyDown(root, VirtualKey.A, KeyModifiers.Control);
        _ = focus.HandleKeyDown(root, VirtualKey.C, KeyModifiers.Control);
        Assert.True(clipboard.TryGetText(out var copied));
        Assert.Equal("Hello", copied);
        _ = focus.HandleKeyDown(root, VirtualKey.End);
        _ = focus.HandleKeyDown(root, VirtualKey.V, KeyModifiers.Control);
        Assert.Equal("HelloHello", input.Value);

        // IME preedit updates DisplayText without changing committed Value, then commits
        ime.SimulateCompositionUpdate("中文", 2);
        Assert.Equal("HelloHello", input.Value);
        Assert.Equal("HelloHello中文", arena.GetText(input.InputNode));
        ime.SimulateCompositionCommit("中国");
        Assert.Equal("HelloHello中国", input.Value); // exactly 12 chars (MaxLength)

        // Enter callback
        _ = focus.HandleKeyDown(root, VirtualKey.Enter);
        Assert.Single(enterValues);
        Assert.Equal("HelloHello中国", enterValues[0]);

        // Status Warning / Error focus ring colors
        input.Status = AntFormStatus.Warning;
        Assert.True(StyleResolver.TryGetComputedBoxShadow(arena, input.RootNode, out var warnShadow));
        Assert.Equal(light.Theme.Value.Alias.ColorWarningOutline, warnShadow.Layer1.Color);
        Assert.Equal(light.Theme.Value.Alias.ColorWarning.Packed, arena.GetVisualStyle(input.RootNode).BorderColorRgba);

        input.Status = AntFormStatus.Error;
        Assert.True(StyleResolver.TryGetComputedBoxShadow(arena, input.RootNode, out var errShadow));
        Assert.Equal(light.Theme.Value.Alias.ColorErrorOutline, errShadow.Layer1.Color);
        Assert.Equal(light.Theme.Value.Alias.ColorError.Packed, arena.GetVisualStyle(input.RootNode).BorderColorRgba);

        // Clear button click clears value and fires callbacks
        _ = arena.DispatchEvent(new RoutedEvent(EventKind.Click, input.ClearButtonNode));
        Assert.Equal(string.Empty, input.Value);
        Assert.Equal(1, clears);
        Assert.False(input.IsClearVisible);

        // ReadOnly blocks typing/clear
        input.Value = "locked";
        input.ReadOnly = true;
        _ = arena.DispatchEvent(new RoutedEvent(EventKind.TextInput, input.InputNode) { Text = "!" });
        Assert.Equal("locked", input.Value);
        Assert.False(input.Clear());
        input.ReadOnly = false;

        // Sizes + Dark / Compact themes
        input.Size = AntControlSize.Small;
        Assert.Equal(24f, arena.GetLayoutSpec(input.RootNode).Height);
        input.Size = AntControlSize.Large;
        Assert.Equal(40f, arena.GetLayoutSpec(input.RootNode).Height);

        input.ApplyTheme(arena, dark);
        Assert.Equal(ColorRgba.FromHex("#141414").Packed, arena.GetVisualStyle(input.RootNode).BackgroundRgba);

        input.Size = AntControlSize.Middle;
        input.ApplyTheme(arena, compact);
        Assert.Equal(28f, arena.GetLayoutSpec(input.RootNode).Height);

        // Blur & Unmount cleanly detach IME and leave zero leaked subscriptions
        input.Unmount(arena);
        Assert.False(ime.IsTextInputActive);
        ime.SimulateCompositionCommit("after-unmount");
        Assert.Equal("locked", input.Value);
    }

    // -------------------------------------------------------------------------
    // 2. AntInputNumber (Min/Max/Step/Precision, Buttons, Arrows, Clamping, Formatting)
    // -------------------------------------------------------------------------

    [Fact]
    public void AntInputNumber_SupportsStepPrecisionClamping_ButtonsKeyboardAndFormatting()
    {
        var arena = new NodeArena();
        var focus = new FocusManager(arena);
        var light = new ConfigProvider(LightConfig());
        var root = arena.CreateNode(ElementTag.Root, "Root");

        var emitted = new List<double?>();
        using var num = new AntInputNumber(0.1)
        {
            Min = 0.0,
            Max = 0.5,
            Step = 0.2,
            Precision = 2,
            ValueChanged = v => emitted.Add(v)
        };
        num.Mount(arena, root);
        num.ApplyTheme(arena, light);

        Assert.Equal(0.1, num.Value);
        Assert.Equal("0.10", num.FormattedText);
        Assert.Equal("0.10", arena.GetText(num.InputNode));

        // Step Up button: 0.1 + 0.2 = 0.30 (exact decimal math, zero float drift)
        _ = arena.DispatchEvent(new RoutedEvent(EventKind.Click, num.StepUpButtonNode));
        Assert.Equal(0.3, num.Value);
        Assert.Equal("0.30", num.FormattedText);

        // Keyboard Up arrow: 0.3 + 0.2 = 0.50 (clamped at Max, up button disabled)
        Assert.True(focus.Focus(num.InputNode, FocusOrigin.Keyboard));
        _ = focus.HandleKeyDown(root, VirtualKey.Up);
        Assert.Equal(0.5, num.Value);
        Assert.Equal("0.50", num.FormattedText);
        Assert.True((arena.GetState(num.StepUpButtonNode) & ElementStateFlags.Disabled) != 0);

        // Additional StepUp stays clamped at 0.5 and does not fire redundant ValueChanged
        var countBefore = emitted.Count;
        _ = focus.HandleKeyDown(root, VirtualKey.Up);
        Assert.Equal(0.5, num.Value);
        Assert.Equal(countBefore, emitted.Count);

        // Keyboard Down arrow + Step Down button clamps to Min=0.0
        _ = focus.HandleKeyDown(root, VirtualKey.Down);
        Assert.Equal(0.3, num.Value);
        _ = arena.DispatchEvent(new RoutedEvent(EventKind.Click, num.StepDownButtonNode));
        Assert.Equal(0.1, num.Value);
        _ = arena.DispatchEvent(new RoutedEvent(EventKind.Click, num.StepDownButtonNode));
        Assert.Equal(0.0, num.Value);
        Assert.Equal("0.00", num.FormattedText);
        Assert.True((arena.GetState(num.StepDownButtonNode) & ElementStateFlags.Disabled) != 0);

        // Typing out-of-range value clamps on Enter; typing invalid text reverts on Blur
        num.EditModel.SetText("99.999");
        _ = focus.HandleKeyDown(root, VirtualKey.Enter);
        Assert.Equal(0.5, num.Value);
        Assert.Equal("0.50", arena.GetText(num.InputNode));

        num.EditModel.SetText("not-a-number");
        _ = focus.ClearFocus();
        Assert.Equal(0.5, num.Value);
        Assert.Equal("0.50", arena.GetText(num.InputNode));

        // Disabled blocks stepping
        num.Disabled = true;
        Assert.False(num.StepDown());
        Assert.Equal(0.5, num.Value);
    }

    [Fact]
    public void AntInputNumber_ArrowUpDownAndStepButtons_StepFromUncommittedTypedText_AndPreserveInvalidDraft()
    {
        var arena = new NodeArena();
        var focus = new FocusManager(arena);
        var light = new ConfigProvider(LightConfig());
        var root = arena.CreateNode(ElementTag.Root, "Root");

        var emitted = new List<double?>();
        using var num = new AntInputNumber(0)
        {
            Step = 1,
            ValueChanged = emitted.Add
        };
        num.Mount(arena, root);
        num.ApplyTheme(arena, light);

        // 1. Focus, replace text with uncommitted "5" via keyboard TextInput, then press ArrowUp -> 6 (not 0 + 1 = 1)
        Assert.True(focus.Focus(num.InputNode, FocusOrigin.Keyboard));
        num.EditModel.SelectAll();
        _ = arena.DispatchEvent(new RoutedEvent(EventKind.TextInput, num.InputNode) { Text = "5" });
        Assert.Equal("5", num.EditModel.Text);
        Assert.Equal(0, num.Value);

        _ = focus.HandleKeyDown(root, VirtualKey.Up);
        Assert.Equal(6, num.Value);
        Assert.Equal("6", num.EditModel.Text);
        Assert.Equal("6", arena.GetText(num.InputNode));
        Assert.Equal(1, num.EditModel.CaretIndex);
        Assert.Equal(0, num.EditModel.SelectionLength);
        Assert.Equal([6.0], emitted);

        // 2. Append digit without replacing ("0" + TextInput "5" -> "05") + ArrowDown -> 4
        num.Value = 0;
        emitted.Clear();
        _ = arena.DispatchEvent(new RoutedEvent(EventKind.TextInput, num.InputNode) { Text = "5" });
        Assert.Equal("05", num.EditModel.Text);

        _ = focus.HandleKeyDown(root, VirtualKey.Down);
        Assert.Equal(4, num.Value);
        Assert.Equal("4", num.EditModel.Text);
        Assert.Equal("4", arena.GetText(num.InputNode));
        Assert.Equal([4.0], emitted);

        // 3. Invalid uncommitted text ("5abc") with selection: ArrowUp/ArrowDown rejects stepping and preserves draft & selection
        emitted.Clear();
        num.EditModel.SetText("5abc");
        num.EditModel.SetSelection(1, 4);
        _ = focus.HandleKeyDown(root, VirtualKey.Up);
        Assert.Equal("5abc", num.EditModel.Text);
        Assert.Equal(1, num.EditModel.SelectionStart);
        Assert.Equal(3, num.EditModel.SelectionLength);
        Assert.Equal(4, num.Value);
        Assert.Empty(emitted);
    }

    [Fact]
    public void AntInputNumber_StepperButtonsStayWithinWrapperBounds_AcrossAllSizesThemesAndCustomHeights()
    {
        var arena = new NodeArena();
        var layout = new FlexLayoutEngine();
        var light = new ConfigProvider(LightConfig());
        var compact = new ConfigProvider(CompactConfig());
        var root = arena.CreateNode(ElementTag.Root, "Root");
        ref var rootSpec = ref arena.GetLayoutSpec(root);
        rootSpec.Width = 320f;
        rootSpec.HasExplicitWidth = true;

        using var num = new AntInputNumber(8)
        {
            Min = 1,
            Max = 64,
            Size = AntControlSize.Small
        };
        num.Mount(arena, root);

        var handlerWrap = arena.GetTopology(num.StepUpButtonNode).Parent;
        Assert.False(handlerWrap.IsNone);
        Assert.True(LayoutStyleTable.TryGetClipRect(arena, num.RootNode, out _, out _));

        foreach (var provider in new[] { light, compact })
        {
            num.ApplyTheme(arena, provider);
            foreach (var size in new[] { AntControlSize.Small, AntControlSize.Middle, AntControlSize.Large })
            {
                num.Size = size;
                _ = layout.ComputeLayout(arena, root, 320f, 200f);
                AssertStepperContained(arena, num, handlerWrap);
            }
        }

        // Custom compact inline height override (18px outer -> 16px inner -> two 8px buttons)
        num.ApplyTheme(arena, light);
        StyleResolver.SetInlineStyle(arena, num.RootNode, new StyleDeclaration { Height = 18f });
        StyleResolver.ResolveTree(arena, num.RootNode);
        _ = layout.ComputeLayout(arena, root, 320f, 200f);
        Assert.Equal(18f, arena.GetBoxModel(num.RootNode).BorderBox.Height, 2);
        AssertStepperContained(arena, num, handlerWrap);

        // Controls=false collapses the stepper to zero width so InputNode takes the full inner width; Controls=true restores it
        StyleResolver.ClearInlineStyle(arena, num.RootNode);
        num.Size = AntControlSize.Small;
        StyleResolver.ResolveTree(arena, num.RootNode);
        num.Controls = false;
        _ = layout.ComputeLayout(arena, root, 320f, 200f);
        var wrapperBoxNoControls = arena.GetBoxModel(num.RootNode);
        Assert.Equal(0f, arena.GetBoxModel(handlerWrap).BorderBox.Width, 2);
        Assert.Equal(wrapperBoxNoControls.BorderBox.Width - wrapperBoxNoControls.Border.Horizontal, arena.GetBoxModel(num.InputNode).BorderBox.Width, 2);

        num.Controls = true;
        _ = layout.ComputeLayout(arena, root, 320f, 200f);
        Assert.Equal(22f, arena.GetBoxModel(handlerWrap).BorderBox.Width, 2);
        AssertStepperContained(arena, num, handlerWrap);

        static void AssertStepperContained(NodeArena a, AntInputNumber ctrl, NodeId wrap)
        {
            ref var wrapperModel = ref a.GetBoxModel(ctrl.RootNode);
            var innerTop = wrapperModel.BorderBox.Y + wrapperModel.Border.Top;
            var innerBottom = wrapperModel.BorderBox.Bottom - wrapperModel.Border.Bottom;
            var innerRight = wrapperModel.BorderBox.Right - wrapperModel.Border.Right;
            var innerHeight = wrapperModel.BorderBox.Height - wrapperModel.Border.Vertical;

            ref var inputModel = ref a.GetBoxModel(ctrl.InputNode);
            ref var wrapModel = ref a.GetBoxModel(wrap);
            ref var upModel = ref a.GetBoxModel(ctrl.StepUpButtonNode);
            ref var downModel = ref a.GetBoxModel(ctrl.StepDownButtonNode);

            // Inner border only: left divider on handler-wrap, top divider on down-button (no 4-sided box bleeding over outer border)
            Assert.Equal(new EdgeInsets(0f, 0f, 0f, 1f), wrapModel.Border);
            Assert.Equal(new EdgeInsets(1f, 0f, 0f, 0f), downModel.Border);

            Assert.InRange(inputModel.BorderBox.Y, innerTop - 0.01f, innerTop + 0.01f);
            Assert.InRange(inputModel.BorderBox.Bottom, innerBottom - 0.01f, innerBottom + 0.01f);

            Assert.InRange(wrapModel.BorderBox.Y, innerTop - 0.01f, innerTop + 0.01f);
            Assert.InRange(wrapModel.BorderBox.Bottom, innerBottom - 0.01f, innerBottom + 0.01f);
            Assert.InRange(wrapModel.BorderBox.Right, innerRight - 0.01f, innerRight + 0.01f);
            Assert.Equal(innerHeight, wrapModel.BorderBox.Height, 2);

            Assert.Equal(innerHeight * 0.5f, upModel.BorderBox.Height, 2);
            Assert.Equal(innerHeight * 0.5f, downModel.BorderBox.Height, 2);
            Assert.InRange(upModel.BorderBox.Y, innerTop - 0.01f, innerTop + 0.01f);
            Assert.InRange(downModel.BorderBox.Bottom, innerBottom - 0.01f, innerBottom + 0.01f);
        }
    }

    // -------------------------------------------------------------------------
    // 3. AntCheckbox & AntCheckboxGroup
    // -------------------------------------------------------------------------

    [Fact]
    public void AntCheckbox_AndGroup_SupportClickSpaceIndeterminateDisabledAndThemes()
    {
        var arena = new NodeArena();
        var focus = new FocusManager(arena);
        var animations = new AnimationController();
        animations.AttachToArena(arena);
        var light = new ConfigProvider(LightConfig());
        var compact = new ConfigProvider(CompactConfig());
        var root = arena.CreateNode(ElementTag.Root, "Root");

        var events = new List<bool>();
        using var cb = new AntCheckbox
        {
            Label = "Accept Terms",
            Indeterminate = true,
            CheckedChanged = v => events.Add(v)
        };
        cb.Mount(arena, root);
        cb.ApplyTheme(arena, light);

        Assert.False(cb.Checked);
        Assert.True(cb.Indeterminate);
        Assert.Equal("true", StyleResolver.GetDataAttribute(arena, cb.RootNode, "data-indeterminate"));
        Assert.Equal("−", arena.GetText(cb.IndicatorNode));
        Assert.Equal(16f, arena.GetLayoutSpec(cb.BoxNode).Width);

        // Click toggles Checked=true, clears Indeterminate, triggers Wave
        _ = arena.DispatchEvent(new RoutedEvent(EventKind.Click, cb.RootNode));
        Assert.True(cb.Checked);
        Assert.False(cb.Indeterminate);
        Assert.Equal("✓", arena.GetText(cb.IndicatorNode));
        Assert.Equal(light.Theme.Value.Alias.ColorPrimary.Packed, arena.GetVisualStyle(cb.BoxNode).BackgroundRgba);
        Assert.Equal(1, cb.Wave.TriggerCount);
        Assert.Equal([true], events);

        // Keyboard Space toggles back to false
        Assert.True(focus.Focus(cb.RootNode, FocusOrigin.Keyboard));
        _ = focus.HandleKeyDown(root, VirtualKey.Space);
        Assert.False(cb.Checked);
        Assert.Equal([true, false], events);

        // Disabled blocks both click and Space
        cb.Disabled = true;
        _ = arena.DispatchEvent(new RoutedEvent(EventKind.Click, cb.RootNode));
        Assert.False(cb.Checked);
        Assert.False(cb.Toggle());

        // Compact theme scales CheckboxSize to 14px
        cb.ApplyTheme(arena, compact);
        Assert.Equal(14f, arena.GetLayoutSpec(cb.BoxNode).Width);

        // AntCheckboxGroup multi-select
        IReadOnlyList<string>? lastGroupValues = null;
        using var group = new AntCheckboxGroup
        {
            Options =
            [
                new AntCheckboxOption("a", "Apple"),
                new AntCheckboxOption("b", "Banana", Disabled: true),
                new AntCheckboxOption("c", "Cherry")
            ],
            SelectedValues = ["a"],
            ValueChanged = vals => lastGroupValues = vals
        };
        group.Mount(arena, root);
        group.ApplyTheme(arena, light);

        Assert.True(group.Checkboxes[0].Checked);
        Assert.True(group.Checkboxes[1].Disabled);
        Assert.False(group.Checkboxes[2].Checked);

        _ = arena.DispatchEvent(new RoutedEvent(EventKind.Click, group.Checkboxes[1].RootNode)); // disabled
        Assert.Null(lastGroupValues);

        _ = arena.DispatchEvent(new RoutedEvent(EventKind.Click, group.Checkboxes[2].RootNode));
        Assert.NotNull(lastGroupValues);
        Assert.Equal(["a", "c"], lastGroupValues!);
    }

    // -------------------------------------------------------------------------
    // 4. AntRadio & AntRadioGroup<TValue>
    // -------------------------------------------------------------------------

    [Fact]
    public void AntRadioGroup_EnforcesMutualExclusion_ButtonOptionType_AndArrowNavigation()
    {
        var arena = new NodeArena();
        var focus = new FocusManager(arena);
        var light = new ConfigProvider(LightConfig());
        var root = arena.CreateNode(ElementTag.Root, "Root");

        var selectedHistory = new List<string>();
        using var group = new AntRadioGroup<string>
        {
            Options =
            [
                new AntRadioOption<string>("small", "Small"),
                new AntRadioOption<string>("middle", "Middle", Disabled: true),
                new AntRadioOption<string>("large", "Large")
            ],
            Value = "small",
            OptionType = AntRadioOptionType.Button,
            ButtonStyle = AntRadioButtonStyle.Solid,
            FocusManager = focus,
            ValueChanged = v => selectedHistory.Add(v)
        };
        group.Mount(arena, root);
        group.ApplyTheme(arena, light);

        // Initial mutually exclusive state + solid primary fill on checked button radio
        Assert.True(group.Radios[0].Checked);
        Assert.False(group.Radios[1].Checked);
        Assert.False(group.Radios[2].Checked);
        Assert.Equal(light.Theme.Value.Alias.ColorPrimary.Packed, arena.GetVisualStyle(group.Radios[0].RootNode).BackgroundRgba);

        // Focus first radio & press Right arrow -> skips disabled "middle" and lands on "large"
        Assert.True(focus.Focus(group.Radios[0].RootNode, FocusOrigin.Keyboard));
        _ = focus.HandleKeyDown(root, VirtualKey.Right);
        Assert.Equal("large", group.Value);
        Assert.False(group.Radios[0].Checked);
        Assert.True(group.Radios[2].Checked);
        Assert.Equal(group.Radios[2].RootNode, focus.FocusedNode);

        // Left arrow skips disabled "middle" backwards -> returns to "small"
        _ = focus.HandleKeyDown(root, VirtualKey.Left);
        Assert.Equal("small", group.Value);
        Assert.True(group.Radios[0].Checked);
        Assert.False(group.Radios[2].Checked);
        Assert.Equal(["large", "small"], selectedHistory);

        // Default circular radio dot visibility
        group.OptionType = AntRadioOptionType.Default;
        group.ApplyTheme(arena, light);
        Assert.Equal(1f, arena.GetVisualStyle(group.Radios[0].DotNode).Opacity, 3);
        Assert.Equal(0f, arena.GetVisualStyle(group.Radios[2].DotNode).Opacity, 3);
    }

    // -------------------------------------------------------------------------
    // 5. AntSwitch (CompositorOnly Thumb Slide & Instant Snap on Motion=false)
    // -------------------------------------------------------------------------

    [Fact]
    public void AntSwitch_SlidesThumbCompositorOnly_AndSnapsInstantlyWhenMotionDisabled()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        var layout = new FlexLayoutEngine();
        using var backend = new ImpellerRenderBackend();
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);
        var animations = new AnimationController();
        animations.AttachToArena(arena);
        pipeline.Animations = animations;

        var motionConfig = new ConfigProvider(LightConfig(motion: true));
        var noMotionConfig = new ConfigProvider(LightConfig(motion: false));
        var root = arena.CreateNode(ElementTag.Root, "Root");

        var toggleLog = new List<bool>();
        using var sw = new AntSwitch
        {
            CheckedText = "ON",
            UncheckedText = "OFF",
            CheckedChanged = v => toggleLog.Add(v)
        };
        sw.Mount(arena, root);
        sw.ApplyTheme(arena, motionConfig);

        _ = pipeline.TickFrame(root, 400, 200, 1f, deltaMs: 0);
        Assert.Equal("OFF", arena.GetText(sw.InnerTextNode));
        Assert.Equal(0f, arena.GetVisualStyle(sw.ThumbNode).TranslateX, 3);
        Assert.Equal(0f, sw.TargetThumbTranslateX);

        // The track grows beyond 44px to fit the wider label ("OFF") next to the 18px thumb.
        var trackWidth = arena.GetBoxModel(sw.RootNode).BorderBox.Width;
        Assert.True(trackWidth > 44f, $"Expected labelled track wider than 44px, got {trackWidth}");

        // Toggle ON -> smooth CompositorOnly TranslateX slide (0 -> track - thumb - 2x2px padding over 200ms)
        _ = arena.DispatchEvent(new RoutedEvent(EventKind.Click, sw.RootNode));
        Assert.True(sw.Checked);
        Assert.Equal("ON", arena.GetText(sw.InnerTextNode));
        Assert.Equal([true], toggleLog);
        Assert.True(animations.HasActiveTransition(sw.ThumbNode, AnimatableProperty.TranslateX));

        // First tick lays out newly attached wave child (if any); subsequent slide frame lays out 0 nodes!
        _ = pipeline.TickFrame(root, 400, 200, 1f, deltaMs: 16);
        var midFrame = pipeline.TickFrame(root, 400, 200, 1f, deltaMs: 84);
        Assert.Equal(0, midFrame.NodesLaidOut);
        var midX = arena.GetVisualStyle(sw.ThumbNode).TranslateX;
        var slideDistance = trackWidth - 18f - 4f;
        Assert.InRange(midX, 2f, slideDistance - 2f);

        // Complete slide (total 200ms) -> settles at the right edge of a track whose width did not change
        _ = pipeline.TickFrame(root, 400, 200, 1f, deltaMs: 250);
        Assert.Equal(trackWidth, arena.GetBoxModel(sw.RootNode).BorderBox.Width, 2);
        Assert.Equal(slideDistance, arena.GetVisualStyle(sw.ThumbNode).TranslateX, 2);
        Assert.False(animations.HasActiveAnimations);

        // Motion = false -> instant 0-frame snap back to 0px
        sw.ApplyTheme(arena, noMotionConfig);
        _ = arena.DispatchEvent(new RoutedEvent(EventKind.Click, sw.RootNode));
        Assert.False(sw.Checked);
        Assert.Equal(0f, arena.GetVisualStyle(sw.ThumbNode).TranslateX, 3);
        Assert.False(animations.HasActiveAnimations);

        // Small size + Loading / Disabled guards
        sw.Size = AntSwitchSize.Small;
        sw.Checked = true;
        Assert.Equal(sw.TargetThumbTranslateX, arena.GetVisualStyle(sw.ThumbNode).TranslateX, 2);
        Assert.True(sw.TargetThumbTranslateX > 12f); // labelled small track is wider than the bare 28px one

        // Without labels the track keeps the fixed 28px / 44px width and the plain slide distance
        sw.CheckedText = null;
        sw.UncheckedText = null;
        Assert.Equal(12f, arena.GetVisualStyle(sw.ThumbNode).TranslateX, 2);
        sw.Size = AntSwitchSize.Default;
        Assert.Equal(22f, arena.GetVisualStyle(sw.ThumbNode).TranslateX, 2);
        sw.Loading = true;
        Assert.False(sw.Toggle());
        sw.Loading = false;
        sw.Disabled = true;
        Assert.False(sw.Toggle());
    }

    // -------------------------------------------------------------------------
    // 6. AntForm & AntFormItem<TValue> (Zero-Reflection Validation & Reset)
    // -------------------------------------------------------------------------

    [Fact]
    public void AntForm_ValidatesTypedRules_SyncsErrorStatusToChildControls_ResetsAndCleansUp()
    {
        var arena = new NodeArena();
        var light = new ConfigProvider(LightConfig());
        var dark = new ConfigProvider(DarkConfig());
        var compact = new ConfigProvider(CompactConfig());
        var root = arena.CreateNode(ElementTag.Root, "Root");

        var nameInput = new AntInput { Placeholder = "Name" };
        var ageInput = new AntInputNumber(null) { Min = 0, Max = 150 };

        var nameItem = new AntFormItem<string>
        {
            Name = "username",
            Label = "Username",
            InitialValue = "",
            Control = nameInput,
            ValueGetter = () => nameInput.Value,
            ValueSetter = v => nameInput.Value = v,
            Rules =
            [
                FormRules.Required<string>("Username is required"),
                FormRules.MinLength(3, "At least 3 characters"),
                FormRules.MaxLength(10, "At most 10 characters"),
                FormRules.Predicate<string>(s => !s.Contains(' ', StringComparison.Ordinal), "No spaces allowed")
            ]
        };

        var ageItem = new AntFormItem<double?>
        {
            Name = "age",
            Label = "Age",
            InitialValue = 18.0,
            Control = ageInput,
            ValueGetter = () => ageInput.Value,
            ValueSetter = v => ageInput.Value = v,
            Rules =
            [
                FormRules.Required<double?>("Age is required"),
                FormRules.Range<double?>(18, 65, "Age must be 18..65")
            ]
        };

        var finished = 0;
        IReadOnlyDictionary<string, string>? lastErrors = null;
        using var form = new AntForm
        {
            Layout = AntFormLayout.Horizontal,
            Children = [nameItem, ageItem],
            OnFinish = () => finished++,
            OnFinishFailed = errs => lastErrors = errs
        };
        form.Mount(arena, root);
        form.ApplyTheme(arena, light);

        Assert.Equal(2, form.Controller.FieldCount);
        Assert.True(nameItem.IsEffectivelyRequired);
        Assert.Equal("*", arena.GetText(nameItem.RequiredMarkNode));
        Assert.Equal("Username:", arena.GetText(nameItem.LabelTextNode));
        Assert.Equal(24f, arena.GetLayoutSpec(nameItem.RootNode).Margin.Bottom);

        // Submit empty -> both fail, syncing AntFormStatus.Error to both items AND child inputs!
        Assert.False(form.Submit());
        Assert.Equal(0, finished);
        Assert.NotNull(lastErrors);
        Assert.Equal("Username is required", lastErrors!["username"]);
        Assert.Equal("Age is required", lastErrors["age"]);
        Assert.Equal(AntFormStatus.Error, nameItem.Status);
        Assert.Equal(AntFormStatus.Error, nameInput.Status);
        Assert.Equal("Username is required", arena.GetText(nameItem.ExplainNode));
        Assert.Equal(light.Theme.Value.Alias.ColorError.Packed, arena.GetVisualStyle(nameInput.RootNode).BorderColorRgba);
        Assert.Equal(AntFormStatus.Error, ageInput.Status);

        // Single-field validation: MinLength + Predicate + Range
        nameInput.Value = "ab";
        var minLenRes = form.Controller.ValidateField("username");
        Assert.False(minLenRes.IsValid);
        Assert.Equal("At least 3 characters", arena.GetText(nameItem.ExplainNode));

        nameInput.Value = "bad name";
        Assert.False(form.Controller.ValidateField("username").IsValid);
        Assert.Equal("No spaces allowed", arena.GetText(nameItem.ExplainNode));

        // Fix both fields -> Submit passes and clears error status on items & child controls
        nameInput.Value = "Alice";
        ageInput.Value = 25.0;
        Assert.True(form.Submit());
        Assert.Equal(1, finished);
        Assert.False(form.Controller.HasErrors);
        Assert.Equal(AntFormStatus.Default, nameInput.Status);
        Assert.Equal(AntFormStatus.Default, ageInput.Status);
        Assert.Equal(string.Empty, arena.GetText(nameItem.ExplainNode));

        // ResetFields restores InitialValue ("", 18.0) and clears validation
        nameInput.Value = "x";
        _ = form.Controller.Validate();
        Assert.True(form.Controller.HasErrors);
        form.ResetFields();
        Assert.Equal(string.Empty, nameInput.Value);
        Assert.Equal(18.0, ageInput.Value);
        Assert.False(form.Controller.HasErrors);
        Assert.Equal(AntFormStatus.Default, nameInput.Status);
        Assert.Equal(AntFormStatus.Default, ageInput.Status);

        // Compact + Dark theme cascading through AntForm -> AntFormItem -> AntInput
        form.ApplyTheme(arena, compact);
        Assert.Equal(16f, arena.GetLayoutSpec(nameItem.RootNode).Margin.Bottom);
        Assert.Equal(28f, arena.GetLayoutSpec(nameInput.RootNode).Height);

        form.ApplyTheme(arena, dark);
        Assert.Equal(ColorRgba.FromHex("#141414").Packed, arena.GetVisualStyle(nameInput.RootNode).BackgroundRgba);

        // Unmount unregisters all fields cleanly (0 leaked references)
        form.Unmount(arena);
        Assert.Equal(0, form.Controller.FieldCount);
    }

    // -------------------------------------------------------------------------
    // 7. AntSelect<TValue> (PortalOverlayManager + OverlayPositioner, AutoFlip, Click Outside)
    // -------------------------------------------------------------------------

    [Fact]
    public void AntSelect_DropdownPositioning_AutoFlip_ClickSelection_AndClickOutsideDismissal()
    {
        var arena = new NodeArena();
        var focus = new FocusManager(arena);
        var layout = new FlexLayoutEngine();
        var light = new ConfigProvider(LightConfig());
        var dark = new ConfigProvider(DarkConfig());
        var compact = new ConfigProvider(CompactConfig());
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var viewport = new LayoutRect(0f, 0f, 800f, 600f);

        ref var rootExt = ref LayoutStyleTable.Edit(arena, root);
        rootExt.Position = PositionType.Relative;

        using var overlayManager = PortalOverlayManager.Create(arena, root, focus);

        // Place select at (40, 60) with width 220 so BottomLeft fits comfortably
        var anchorWrap = arena.CreateNode(ElementTag.Div, "AnchorWrap");
        arena.AppendChild(root, anchorWrap);
        ref var wrapExt = ref LayoutStyleTable.Edit(arena, anchorWrap);
        wrapExt.Position = PositionType.Absolute;
        wrapExt.InsetLeft = LayoutLength.Px(40f);
        wrapExt.InsetTop = LayoutLength.Px(60f);
        wrapExt.Width = LayoutLength.Px(220f);

        var selectedValues = new List<string?>();
        var openStates = new List<bool>();
        using var select = new AntSelect<string>
        {
            OverlayManager = overlayManager,
            ViewportRect = viewport,
            Placeholder = "Choose fruit",
            AllowClear = true,
            Options =
            [
                new AntSelectOption<string>("apple", "Apple"),
                new AntSelectOption<string>("banana", "Banana"),
                new AntSelectOption<string>("cherry", "Cherry")
            ],
            ValueChanged = v => selectedValues.Add(v),
            OpenChanged = o => openStates.Add(o)
        };
        select.Mount(arena, anchorWrap);
        select.ApplyTheme(arena, light);

        layout.ComputeLayout(arena, root, viewport.Width, viewport.Height);

        Assert.False(select.HasValue);
        Assert.Null(select.SelectedLabel);
        Assert.Equal("Choose fruit", arena.GetText(select.SelectionTextNode));
        Assert.False(select.IsClearVisible);
        Assert.Equal(32f, arena.GetLayoutSpec(select.RootNode).Height);

        // Click trigger -> opens dropdown via PortalOverlayManager + OverlayPositioner below anchor
        _ = arena.DispatchEvent(new RoutedEvent(EventKind.Click, select.RootNode));
        Assert.True(select.IsOpen);
        Assert.Equal(1, overlayManager.Count);
        Assert.NotNull(select.LastPlacementResult);
        Assert.Equal(OverlayPlacement.BottomLeft, select.LastPlacementResult!.Value.ResolvedPlacement);
        Assert.False(select.LastPlacementResult.Value.WasFlipped);

        var triggerBox = OverlayPositioner.ComputeNodeViewportRect(arena, select.RootNode);
        var popupRect = select.LastPlacementResult.Value.PopupRect;
        Assert.Equal(triggerBox.X, popupRect.X, 1);
        Assert.Equal(triggerBox.Bottom + 4f, popupRect.Y, 1);
        Assert.Equal(220f, popupRect.Width, 1);

        layout.ComputeLayout(arena, root, viewport.Width, viewport.Height);

        // Pointer down INSIDE dropdown option -> ContentHit (HandlePointerDown returns false so click dispatches!)
        Assert.Equal(3, select.OptionNodes.Count);
        var opt1Box = OverlayPositioner.ComputeNodeViewportRect(arena, select.OptionNodes[1]);
        Assert.Equal(OverlayPointerOutcome.ContentHit, overlayManager.ProcessPointerDown(opt1Box.X + 10f, opt1Box.Y + 10f));
        Assert.False(overlayManager.HandlePointerDown(opt1Box.X + 10f, opt1Box.Y + 10f));

        // Clicking option selects "banana", updates label, shows clear button, and closes overlay
        _ = arena.DispatchEvent(new RoutedEvent(EventKind.Click, select.OptionNodes[1]));
        Assert.False(select.IsOpen);
        Assert.Equal(0, overlayManager.Count);
        Assert.True(select.HasValue);
        Assert.Equal("banana", select.Value);
        Assert.Equal("Banana", select.SelectedLabel);
        Assert.Equal("Banana", arena.GetText(select.SelectionTextNode));
        Assert.True(select.IsClearVisible);
        Assert.Equal(["banana"], selectedValues);
        Assert.Equal([true, false], openStates);

        // Open again and click OUTSIDE -> Dismissed & swallowed (HandlePointerDown returns true, no click leak)
        Assert.True(select.OpenDropdown());
        layout.ComputeLayout(arena, root, viewport.Width, viewport.Height);
        Assert.Equal(OverlayPointerOutcome.Dismissed, overlayManager.ProcessPointerDown(5f, 5f));
        Assert.False(select.IsOpen);
        Assert.Equal(0, overlayManager.Count);

        Assert.True(select.OpenDropdown());
        layout.ComputeLayout(arena, root, viewport.Width, viewport.Height);
        Assert.True(overlayManager.HandlePointerDown(750f, 550f));
        Assert.False(select.IsOpen);

        // AutoFlip when trigger is near bottom of viewport -> flips to TopLeft above anchor!
        wrapExt = ref LayoutStyleTable.Edit(arena, anchorWrap);
        wrapExt.InsetTop = LayoutLength.Px(540f);
        layout.ComputeLayout(arena, root, viewport.Width, viewport.Height);

        Assert.True(select.OpenDropdown());
        Assert.NotNull(select.LastPlacementResult);
        Assert.True(select.LastPlacementResult!.Value.WasFlipped);
        Assert.Equal(OverlayPlacement.TopLeft, select.LastPlacementResult.Value.ResolvedPlacement);
        var bottomTriggerBox = OverlayPositioner.ComputeNodeViewportRect(arena, select.RootNode);
        Assert.True(select.LastPlacementResult.Value.PopupRect.Bottom <= bottomTriggerBox.Y);
        Assert.True(select.CloseDropdown());

        // Dark & Compact themes (and verifying AntdThemeRegistry stylesheet is NOT clobbered on OpenDropdown)
        select.ApplyTheme(arena, dark);
        Assert.Equal(ColorRgba.FromHex("#141414").Packed, arena.GetVisualStyle(select.RootNode).BackgroundRgba);
        select.ApplyTheme(arena, compact);
        Assert.Equal(28f, arena.GetLayoutSpec(select.RootNode).Height);

        // Standalone AntSelect styled exclusively via AntdThemeRegistry.ApplyFormTheme retains Dark dropdown bg
        var cache = new StyleSheetCache();
        using var darkRegistrySelect = new AntSelect<string>
        {
            OverlayManager = overlayManager,
            ViewportRect = viewport,
            Options = [new AntSelectOption<string>("k", "Key")]
        };
        darkRegistrySelect.Mount(arena, anchorWrap);
        _ = AntdThemeRegistry.ApplyFormTheme(arena, root, dark.Theme.Value, cache);
        Assert.True(darkRegistrySelect.OpenDropdown());
        Assert.Equal(ColorRgba.FromHex("#1F1F1F").Packed, arena.GetVisualStyle(darkRegistrySelect.DropdownNode).BackgroundRgba);
        darkRegistrySelect.Unmount(arena);
        Assert.Equal(0, overlayManager.Count);
    }

    // -------------------------------------------------------------------------
    // 8. AntSelect<TValue> (ShowSearch Live Filter, Keyboard Nav, AllowClear, Unmount Cleanup)
    // -------------------------------------------------------------------------

    [Fact]
    public void AntSelect_ShowSearch_LiveFiltering_KeyboardUpDownEnterEsc_AllowClear_AndUnmountCleanup()
    {
        var arena = new NodeArena();
        var focus = new FocusManager(arena);
        var layout = new FlexLayoutEngine();
        var reactiveConfig = new ConfigProvider(LightConfig());
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var viewport = new LayoutRect(0f, 0f, 800f, 600f);

        using var overlayManager = PortalOverlayManager.Create(arena, root, focus);

        var clearCount = 0;
        var searchHistory = new List<string>();
        var selectedHistory = new List<string?>();

        using var select = new AntSelect<string>
        {
            Config = reactiveConfig,
            OverlayManager = overlayManager,
            ViewportRect = viewport,
            Placeholder = "Select city",
            AllowClear = true,
            ShowSearch = true,
            EmptyText = "No matching city",
            Options =
            [
                new AntSelectOption<string>("bj", "Beijing"),
                new AntSelectOption<string>("sh", "Shanghai", Disabled: true),
                new AntSelectOption<string>("sz", "Shenzhen"),
                new AntSelectOption<string>("cd", "Chengdu")
            ],
            OnClear = () => clearCount++,
            OnSearch = q => searchHistory.Add(q),
            ValueChanged = v => selectedHistory.Add(v)
        };
        select.Mount(arena, root);
        layout.ComputeLayout(arena, root, viewport.Width, viewport.Height);

        Assert.Equal(1, ((Signal<ResolvedTheme>)reactiveConfig.Theme).SubscriberCount);

        // Focus trigger & press Down -> opens dropdown and moves focus to live search input
        Assert.True(focus.Focus(select.RootNode, FocusOrigin.Keyboard));
        _ = focus.HandleKeyDown(root, VirtualKey.Down);
        Assert.True(select.IsOpen);
        Assert.False(select.SearchInputNode.IsNone);
        Assert.Equal(select.SearchInputNode, focus.FocusedNode);
        Assert.Equal(0, select.ActiveOptionIndex); // Beijing

        // Down arrow skips disabled "Shanghai" (index 1) and lands on "Shenzhen" (index 2)
        _ = focus.HandleKeyDown(root, VirtualKey.Down);
        Assert.Equal(2, select.ActiveOptionIndex);
        // Up arrow skips disabled "Shanghai" backwards and returns to "Beijing" (index 0)
        _ = focus.HandleKeyDown(root, VirtualKey.Up);
        Assert.Equal(0, select.ActiveOptionIndex);

        // Live ShowSearch filtering via TextInput on SearchInputNode
        _ = arena.DispatchEvent(new RoutedEvent(EventKind.TextInput, select.SearchInputNode) { Text = "ch" });
        Assert.Equal("ch", select.SearchText);
        Assert.Single(select.FilteredOptions);
        Assert.Equal("cd", select.FilteredOptions[0].Value);
        Assert.Single(select.OptionNodes);
        Assert.Equal("Chengdu", arena.GetText(select.OptionNodes[0]));

        // Non-matching query displays EmptyText, Backspace restores matches
        _ = arena.DispatchEvent(new RoutedEvent(EventKind.TextInput, select.SearchInputNode) { Text = "z" });
        Assert.Empty(select.FilteredOptions);
        Assert.Empty(select.OptionNodes);
        _ = focus.HandleKeyDown(root, VirtualKey.Backspace);
        Assert.Equal("ch", select.SearchText);
        Assert.Single(select.FilteredOptions);

        // Enter selects active filtered option ("Chengdu"), closes dropdown, clears SearchText
        _ = focus.HandleKeyDown(root, VirtualKey.Enter);
        Assert.False(select.IsOpen);
        Assert.Equal("cd", select.Value);
        Assert.Equal("Chengdu", select.SelectedLabel);
        Assert.Equal(string.Empty, select.SearchText);
        Assert.Equal(4, select.FilteredOptions.Count);
        Assert.Equal(["cd"], selectedHistory);
        Assert.Contains("ch", searchHistory);

        // Escape dismisses open dropdown (both via key dispatch and PortalOverlayManager.HandleKeyDown)
        Assert.True(select.OpenDropdown());
        Assert.True(overlayManager.HandleKeyDown(VirtualKey.Escape));
        Assert.False(select.IsOpen);

        Assert.True(select.OpenDropdown());
        _ = focus.HandleKeyDown(root, VirtualKey.Escape);
        Assert.False(select.IsOpen);

        // Clear button clears selection WITHOUT opening dropdown
        _ = arena.DispatchEvent(new RoutedEvent(EventKind.Click, select.ClearButtonNode));
        Assert.False(select.IsOpen);
        Assert.False(select.HasValue);
        Assert.Null(select.Value);
        Assert.Null(select.SelectedLabel);
        Assert.Equal("Select city", arena.GetText(select.SelectionTextNode));
        Assert.Equal(1, clearCount);
        Assert.Equal(["cd", null], selectedHistory);

        // Unmount while dropdown is open closes overlay cleanly and leaks 0 Config.Theme subscriptions
        Assert.True(select.OpenDropdown());
        Assert.Equal(1, overlayManager.Count);
        select.Unmount(arena);
        Assert.False(select.IsOpen);
        Assert.Equal(0, overlayManager.Count);
        Assert.Equal(0, ((Signal<ResolvedTheme>)reactiveConfig.Theme).SubscriberCount);

        // Standalone AntSelect (fallback internal PortalOverlayManager) cleans up its own OverlayLayerRoot on unmount
        var countBefore = arena.ActiveCount;
        using var standalone = new AntSelect<int>
        {
            ViewportRect = viewport,
            Options = [new AntSelectOption<int>(1, "One"), new AntSelectOption<int>(2, "Two")]
        };
        standalone.Mount(arena, root);
        Assert.True(standalone.OpenDropdown());
        Assert.True(standalone.IsOpen);
        standalone.Unmount(arena);
        Assert.False(standalone.IsOpen);
        Assert.Equal(countBefore, arena.ActiveCount);
    }

    // -------------------------------------------------------------------------
    // 9. AntForm + AntSelect Integration, AntdThemeRegistry & Zero-Leak Suite
    // -------------------------------------------------------------------------

    [Fact]
    public void AntForm_WithAntSelect_CustomWarningRule_AntdThemeRegistry_AndZeroLeakedSubscriptions()
    {
        var arena = new NodeArena();
        var focus = new FocusManager(arena);
        var animations = new AnimationController();
        animations.AttachToArena(arena);

        var config = new ConfigProvider(LightConfig());
        var root = arena.CreateNode(ElementTag.Root, "Root");
        using var overlayManager = PortalOverlayManager.Create(arena, root, focus);

        // Verify ThemeSwitchCoordinator + AntdThemeRegistry.RegisterFoundationComponents & Use*Style extensions
        var coordinator = new ThemeSwitchCoordinator();
        AntdThemeRegistry.RegisterFoundationComponents(coordinator, config);
        Assert.Equal(13, coordinator.RegisteredComponentTypeCount);
        _ = config.UseInputStyle(out var inputTok);
        _ = config.UseInputNumberStyle(out var inputNumTok);
        _ = config.UseCheckboxStyle(out var cbTok);
        _ = config.UseRadioStyle(out var radioTok);
        _ = config.UseSwitchStyle(out var swTok);
        _ = config.UseSelectStyle(out var selTok);
        _ = config.UseFormStyle(out var formTok);
        Assert.Equal(32f, inputTok.ControlHeight);
        Assert.Equal(32f, inputNumTok.ControlHeight);
        Assert.Equal(16f, cbTok.CheckboxSize);
        Assert.Equal(16f, radioTok.RadioSize);
        Assert.Equal(22f, swTok.TrackHeight);
        Assert.Equal(32f, selTok.ControlHeight);
        Assert.Equal(24f, formTok.ItemMarginBottom);

        // Build full AntForm with AntSelect + AntInput + AntSwitch + AntCheckbox + AntRadioGroup bound to shared ConfigProvider
        var roleSelect = new AntSelect<string>
        {
            Config = config,
            OverlayManager = overlayManager,
            Placeholder = "Select role",
            Options =
            [
                new AntSelectOption<string>("guest", "Guest"),
                new AntSelectOption<string>("admin", "Admin")
            ]
        };

        var emailInput = new AntInput { Config = config, Placeholder = "user@example.com" };
        var termsCheckbox = new AntCheckbox { Config = config, Label = "Agree" };
        var planRadio = new AntRadioGroup<string>
        {
            Config = config,
            Options = [new AntRadioOption<string>("free", "Free"), new AntRadioOption<string>("pro", "Pro")],
            Value = "free"
        };
        var notifySwitch = new AntSwitch { Config = config, Checked = true };

        var roleItem = new AntFormItem<string?>
        {
            Config = config,
            Name = "role",
            Label = "Role",
            InitialValue = null,
            Control = roleSelect,
            ValueGetter = () => roleSelect.Value,
            ValueSetter = v => roleSelect.Value = v,
            Rules =
            [
                FormRules.Required<string?>("Role is required"),
                FormRules.Custom<string?>(v => string.Equals(v, "guest", StringComparison.Ordinal)
                    ? AntValidationResult.Warning("Guest has read-only access")
                    : AntValidationResult.Ok)
            ]
        };

        var emailItem = new AntFormItem<string>
        {
            Config = config,
            Name = "email",
            Label = "Email",
            InitialValue = "",
            Control = emailInput,
            ValueGetter = () => emailInput.Value,
            ValueSetter = v => emailInput.Value = v,
            Rules =
            [
                FormRules.Required<string>("Email is required"),
                FormRules.Predicate<string>(s => s.Contains('@', StringComparison.Ordinal), "Invalid email")
            ]
        };

        using var form = new AntForm
        {
            Config = config,
            Layout = AntFormLayout.Vertical,
            Children = [roleItem, emailItem, termsCheckbox, planRadio, notifySwitch]
        };
        form.Mount(arena, root);

        var subscriberCountWhileMounted = ((Signal<ResolvedTheme>)config.Theme).SubscriberCount;
        Assert.True(subscriberCountWhileMounted >= 7);

        // Submit empty -> AntSelect receives AntFormStatus.Error & red error border automatically
        Assert.False(form.Submit());
        Assert.Equal(AntFormStatus.Error, roleItem.Status);
        Assert.Equal(AntFormStatus.Error, roleSelect.Status);
        Assert.Equal("Role is required", arena.GetText(roleItem.ExplainNode));
        Assert.Equal(config.Theme.Value.Alias.ColorError.Packed, arena.GetVisualStyle(roleSelect.RootNode).BorderColorRgba);

        // Select "guest" & valid email -> non-blocking Warning passes Submit() and propagates AntFormStatus.Warning to AntSelect!
        Assert.True(roleSelect.OpenDropdown());
        Assert.True(roleSelect.SelectOption(0)); // "guest"
        emailInput.Value = "dev@wowui.dev";
        Assert.True(form.Submit());
        Assert.Equal(AntFormStatus.Warning, roleItem.Status);
        Assert.Equal(AntFormStatus.Warning, roleSelect.Status);
        Assert.Equal("Guest has read-only access", arena.GetText(roleItem.ExplainNode));
        Assert.Equal(config.Theme.Value.Alias.ColorWarning.Packed, arena.GetVisualStyle(roleSelect.RootNode).BorderColorRgba);

        // Live Dark + Compact reactive switch updates every Form component via ConfigProvider
        config.UpdateTheme(DarkConfig());
        ReactiveScheduler.Current.FlushFrame();
        Assert.Equal(ColorRgba.FromHex("#141414").Packed, arena.GetVisualStyle(roleSelect.RootNode).BackgroundRgba);
        Assert.Equal(ColorRgba.FromHex("#141414").Packed, arena.GetVisualStyle(emailInput.RootNode).BackgroundRgba);

        config.UpdateTheme(CompactConfig());
        ReactiveScheduler.Current.FlushFrame();
        Assert.Equal(28f, arena.GetLayoutSpec(roleSelect.RootNode).Height);
        Assert.Equal(28f, arena.GetLayoutSpec(emailInput.RootNode).Height);
        Assert.Equal(16f, arena.GetLayoutSpec(roleItem.RootNode).Margin.Bottom);

        // ResetFields restores AntSelect back to null/unselected and clears status
        form.ResetFields();
        Assert.False(roleSelect.HasValue);
        Assert.Null(roleSelect.Value);
        Assert.Equal(AntFormStatus.Default, roleSelect.Status);
        Assert.Equal(AntFormStatus.Default, roleItem.Status);
        Assert.Equal(string.Empty, arena.GetText(roleItem.ExplainNode));

        // Unmount entire form tree -> 0 fields registered AND 0 leaked subscriptions on ConfigProvider.Theme!
        form.Unmount(arena);
        Assert.Equal(0, form.Controller.FieldCount);
        Assert.Equal(0, ((Signal<ResolvedTheme>)config.Theme).SubscriberCount);
    }
}
