using WowUI.ArcDesign;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Desktop;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using WowUI.Rendering.Abstractions;
using WowUI.Rendering.Web;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

/// <summary>
/// Regression suite verifying that all Arc Design select dropdowns and date/time/color pickers:
/// 1. Mount their floating panels in <see cref="PortalOverlayManager"/> above sibling cards and <c>overflow: hidden</c> containers.
/// 2. Never stretch or enlarge their parent <see cref="ArcCard"/> / form container when opened.
/// 3. Size <see cref="ArcDateTimePicker"/> tightly to its calendar + time columns without trailing right-side whitespace.
/// 4. Support hit-tested selection inside the floating overlay, light-dismiss on outside click, and zero-leak teardown.
/// </summary>
public sealed class ArcSelectsAndPickersOverlayTests
{
    [Fact]
    public void AllSelectsAndPickers_OpenInTopmostPortal_EscapeCardOverflow_AndNeverEnlargeParentContainer()
    {
        var builder = WowUIDesktopApplication.CreateSlimBuilder(["--headless"]);
        builder.Window.Width = 1280;
        builder.Window.Height = 920;
        builder.UseArcDesign(o => o.Theme = ArcThemeConfig.LightDefault);

        using var app = builder.Build();
        var exitCode = app.Run(session =>
        {
            var arena = session.Arena;
            var root = session.Context.Root;
            var window = Assert.IsType<HeadlessDesktopWindow>(session.Window);

            var stackHost = arena.CreateNode(ElementTag.Div, "CardStackHost");
            StyleResolver.SetInlineStyle(arena, stackHost, new StyleDeclaration
            {
                Width = 680f,
                Padding = EdgeInsets.All(24f),
                Gap = 12f
            });
            arena.AppendChild(root, stackHost);

            var lowerSiblingCard = new ArcCard
            {
                Title = "Lower Sibling Card",
                Subtitle = "Must remain occluded underneath open popups above it"
            };
            lowerSiblingCard.SetSlot("default", (ref ComponentMountContext c, NodeId p, NodeId before, ref DisposableBag _) =>
            {
                var filler = c.CreateElement(ElementTag.Div, "LowerFiller");
                StyleResolver.SetInlineStyle(c.Arena, filler, new StyleDeclaration { Height = 320f });
                c.AttachChild(p, filler, before);
            });
            lowerSiblingCard.Mount(arena, stackHost);
            _ = session.RenderFrame(16.0);
            var baselineNodes = arena.ActiveCount;

            void VerifyPopupComponent(
                string name,
                ArcComponentBase control,
                Action openControl,
                Func<bool> isControlOpen,
                bool expectMatchTriggerWidth,
                float? maxExpectedPopupWidth = null)
            {
                var upperCard = new ArcCard
                {
                    Title = name,
                    Subtitle = "Enclosed inside overflow:hidden card"
                };
                upperCard.SetSlot("default", (ref ComponentMountContext c, NodeId p, NodeId before, ref DisposableBag d) =>
                {
                    c.MountChild(control, p, ref d, before);
                });

                upperCard.Mount(arena, stackHost, lowerSiblingCard.RootNode);
                session.Context.InvalidateTheme();
                _ = session.RenderFrame(16.0);
                _ = session.RenderFrame(16.0);

                var closedCardBox = OverlayPositioner.ComputeNodeViewportRect(arena, upperCard.RootNode);
                Assert.True(closedCardBox.Width > 500f && closedCardBox.Height > 40f, $"{name}: unexpected closed card bounds {closedCardBox}.");
                Assert.Equal(0, session.Context.Overlays.Count);

                // Open the dropdown/picker and render two frames (layout + anchor sync).
                openControl();
                _ = session.RenderFrame(16.0);
                _ = session.RenderFrame(16.0);

                Assert.True(isControlOpen(), $"{name} did not report open state.");
                Assert.Equal(1, session.Context.Overlays.Count);

                // 1. Opening MUST NOT enlarge the parent ArcCard container!
                var openCardBox = OverlayPositioner.ComputeNodeViewportRect(arena, upperCard.RootNode);
                Assert.Equal(closedCardBox.Height, openCardBox.Height, precision: 1);
                Assert.Equal(closedCardBox.Width, openCardBox.Width, precision: 1);

                // 2. Popup MUST live in topmost PortalOverlayManager (z-index >= 1000) and extend past upperCard.Bottom over lowerSiblingCard!
                var overlayEntry = session.Context.Overlays.Topmost!;
                Assert.True(overlayEntry.ZIndex >= 1000, $"{name}: expected portal z-index >= 1000, got {overlayEntry.ZIndex}.");

                var popupContentNode = arena.GetTopology(overlayEntry.ContentNode).FirstChild;
                Assert.False(popupContentNode.IsNone, $"{name}: portal ContentNode had no hosted popup child.");
                var popupBox = OverlayPositioner.ComputeNodeViewportRect(arena, popupContentNode);
                Assert.True(popupBox.Width > 100f && popupBox.Height > 50f, $"{name}: popup has invalid bounds {popupBox}.");
                Assert.True(popupBox.Bottom > openCardBox.Bottom + 10f,
                    $"{name}: expected popup ({popupBox.Bottom}) to extend past card bottom ({openCardBox.Bottom}).");

                if (expectMatchTriggerWidth)
                {
                    var ctrlBox = OverlayPositioner.ComputeNodeViewportRect(arena, control.RootNode);
                    Assert.Equal(ctrlBox.Width, popupBox.Width, precision: 1);
                }

                if (maxExpectedPopupWidth.HasValue)
                {
                    Assert.True(popupBox.Width <= maxExpectedPopupWidth.Value,
                        $"{name}: popup stretched unexpectedly to {popupBox.Width:0.#}px (expected <= {maxExpectedPopupWidth.Value:0.#}px, no right-side whitespace).");
                }

                // 3. Hit-testing a point inside the popup BELOW upperCard.Bottom (directly over lowerSiblingCard!) MUST hit the popup, NOT lowerSiblingCard!
                var probeX = popupBox.X + MathF.Min(60f, popupBox.Width * 0.5f);
                var probeY = MathF.Min(popupBox.Bottom - 12f, openCardBox.Bottom + 24f);
                Assert.True(popupBox.Contains(probeX, probeY), $"{name}: probe ({probeX},{probeY}) outside popup {popupBox}.");
                var hitNode = session.Context.Layout.HitTest(arena, root, probeX, probeY);
                Assert.False(hitNode.IsNone, $"{name}: hit-test missed popup at ({probeX},{probeY}).");
                Assert.True(IsDescendantOrSelf(arena, hitNode, popupContentNode),
                    $"{name}: popup was occluded or clipped by card at ({probeX},{probeY}); hit {arena.GetDebugName(hitNode)} instead.");

                // 4. Clicking outside dismisses the popup cleanly.
                window.SimulateClick(1240f, 880f);
                _ = session.RenderFrame(16.0);
                _ = session.RenderFrame(16.0);
                Assert.False(isControlOpen(), $"{name} did not close on outside click.");
                Assert.Equal(0, session.Context.Overlays.Count);

                upperCard.Unmount(arena);
                session.Scheduler.FlushFrame();
                _ = session.RenderFrame(16.0);
                Assert.Equal(baselineNodes, arena.ActiveCount);
            }

            {
                var c = new ArcSelect<string>
                {
                    Value = "vulkan",
                    Searchable = true,
                    Options = [new("vulkan", "Vulkan"), new("metal", "Metal"), new("skwasm", "Skwasm"), new("d3d", "Direct3D")]
                };
                VerifyPopupComponent("ArcSelect", c, () => c.OpenDropdown(), () => c.Open, expectMatchTriggerWidth: true);
            }
            {
                var c = new ArcMultiSelect<string>
                {
                    SelectedValues = ["win", "linux"],
                    Options = [new("win", "Windows x64"), new("linux", "Linux x64"), new("mac", "macOS arm64"), new("wasm", "WebAssembly")]
                };
                VerifyPopupComponent("ArcMultiSelect", c, () => c.ToggleOpen(), () => c.Open, expectMatchTriggerWidth: true);
            }
            {
                var c = new ArcCombobox
                {
                    Placeholder = "Type or pick framework...",
                    Options = [new("wowui", "WowUI .NET 11", "Native GPU UI"), new("arc", "WowUI.ArcDesign", "276 components"), new("impeller", "NImpeller", "Flutter GPU")]
                };
                VerifyPopupComponent("ArcCombobox", c, () => c.Open = true, () => c.Open, expectMatchTriggerWidth: true);
            }
            {
                var c = new ArcMorphSelect
                {
                    SelectedValue = "fast",
                    Options = [new("fast", "Balanced", ArcIconName.Zap), new("turbo", "Uncapped", ArcIconName.Sparkles), new("eco", "Battery", ArcIconName.ShieldCheck)]
                };
                VerifyPopupComponent("ArcMorphSelect", c, () => c.Expand(), () => c.Expanded, expectMatchTriggerWidth: false, maxExpectedPopupWidth: 260f);
            }
            {
                var c = new ArcCascader
                {
                    SelectedPath = ["americas", "us", "sf"],
                    Options =
                    [
                        new("americas", "Americas", [new("us", "United States", [new("sf", "San Francisco"), new("nyc", "New York")])]),
                        new("eu", "Europe", [new("de", "Germany", [new("ber", "Berlin")])])
                    ]
                };
                VerifyPopupComponent("ArcCascader", c, () => c.ToggleOpen(), () => c.Open, expectMatchTriggerWidth: false, maxExpectedPopupWidth: 480f);
            }
            {
                var c = new ArcTreeSelect
                {
                    Checkable = true,
                    SelectedKeys = ["core"],
                    Nodes = [new("ui", "WowUI", [new("core", "WowUI.Core", Icon: ArcIconName.Cpu), new("arc", "WowUI.ArcDesign", Icon: ArcIconName.Sparkles)], ArcIconName.Folder)]
                };
                c.ExpandAll();
                VerifyPopupComponent("ArcTreeSelect", c, () => c.Open = true, () => c.Open, expectMatchTriggerWidth: true);
            }
            {
                var c = new ArcColorPicker
                {
                    Value = ColorRgba.FromHex("#7747FF"),
                    ShowAlpha = true
                };
                VerifyPopupComponent("ArcColorPicker", c, () => c.ToggleOpen(), () => c.Open, expectMatchTriggerWidth: false, maxExpectedPopupWidth: 260f);
            }
            {
                var c = new ArcDatePicker { Value = new DateOnly(2026, 12, 30) };
                VerifyPopupComponent("ArcDatePicker", c, () => c.ToggleOpen(), () => c.Open, expectMatchTriggerWidth: false, maxExpectedPopupWidth: 300f);
            }
            {
                var c = new ArcDateRangePicker { StartDate = new DateOnly(2026, 12, 10), EndDate = new DateOnly(2026, 12, 20) };
                VerifyPopupComponent("ArcDateRangePicker", c, () => c.ToggleOpen(), () => c.Open, expectMatchTriggerWidth: false, maxExpectedPopupWidth: 300f);
            }
            {
                var c = new ArcDateTimePicker { Value = new DateTime(2026, 12, 30, 14, 30, 0) };
                VerifyPopupComponent("ArcDateTimePicker", c, () => c.ToggleOpen(), () => c.Open, expectMatchTriggerWidth: false, maxExpectedPopupWidth: 416f);
            }
            {
                var c = new ArcDateTimePicker { Value = new DateTime(2026, 12, 30, 14, 30, 45), ShowSeconds = true };
                VerifyPopupComponent("ArcDateTimePicker(Seconds)", c, () => c.ToggleOpen(), () => c.Open, expectMatchTriggerWidth: false, maxExpectedPopupWidth: 468f);
            }
            {
                var c = new ArcTimePicker { Value = new TimeOnly(14, 30, 15), ShowSeconds = true };
                VerifyPopupComponent("ArcTimePicker", c, () => c.ToggleOpen(), () => c.Open, expectMatchTriggerWidth: false, maxExpectedPopupWidth: 240f);
            }
            {
                var c = new ArcPhoneInput { DialCode = "+1", Number = "555-0194" };
                VerifyPopupComponent("ArcPhoneInput", c, () => c.ToggleDropdown(), () => c.IsDropdownOpen, expectMatchTriggerWidth: false, maxExpectedPopupWidth: 280f);
            }
            {
                var c = new ArcMentionInput
                {
                    Value = "Ping ",
                    Suggestions =
                    [
                        new("ada", "Ada Lovelace", "Architecture"),
                        new("grace", "Grace Hopper", "Compiler"),
                        new("alan", "Alan Turing", "Runtime")
                    ]
                };
                VerifyPopupComponent(
                    "ArcMentionInput",
                    c,
                    () =>
                    {
                        _ = session.Context.Focus.Focus(c.InputNode);
                        c.EditModel.SetCaret(5);
                        _ = c.EditModel.HandleTextInput("@");
                    },
                    () => c.IsPopupOpen,
                    expectMatchTriggerWidth: true);
            }

            Assert.Equal(0, VectorPathTable.For(arena).Count);
            lowerSiblingCard.Unmount(arena);
            return 0;
        });

        Assert.Equal(0, exitCode);
    }

    [Fact]
    public void DateTimePicker_HasZeroRightWhitespace_AutoScrollsTimeColumns_AndRendersOverlaySnapshots()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "SnapshotRoot");
        var focus = new FocusManager(arena);
        using var overlays = PortalOverlayManager.Create(arena, root, focus);
        var layout = new FlexLayoutEngine();
        using var backend = new SkiaWasmRenderBackend();
        var pipeline = new RenderFramePipeline(arena, scheduler, layout, backend);
        pipeline.StyleRecalcHook = () => StyleResolver.ResolveDirtyTree(arena, root);

        var config = new ArcConfigProvider(ArcThemeConfig.LightDefault, scheduler);
        var theme = config.Theme.Value;
        var alias = theme.Alias;
        var globalToken = ArcGlobalToken.FromAlias(in alias);
        pipeline.ClearColorRgba = globalToken.Background.Packed;
        StyleResolver.SetInlineStyle(arena, root, new StyleDeclaration { Width = 1160f, Height = 760f, Background = globalToken.Background });

        var page = arena.CreateNode(ElementTag.Div, "PageGrid");
        ref var pageExt = ref LayoutStyleTable.Edit(arena, page);
        pageExt.Display = LayoutDisplayMode.Flex;
        pageExt.HasFlexDirection = true;
        pageExt.FlexDirection = FlexDirection.Column;
        pageExt.SetGap(14f);
        StyleResolver.SetInlineStyle(arena, page, new StyleDeclaration { Width = 1160f, Padding = EdgeInsets.All(20f) });
        arena.AppendChild(root, page);

        NodeId CreatePairRow(string name, WowComponent left, WowComponent right)
        {
            var row = arena.CreateNode(ElementTag.Div, name);
            ref var rExt = ref LayoutStyleTable.Edit(arena, row);
            rExt.Display = LayoutDisplayMode.Flex;
            rExt.HasFlexDirection = true;
            rExt.FlexDirection = FlexDirection.Row;
            rExt.HasAlignItems = true;
            rExt.AlignItems = AlignItems.Stretch;
            rExt.SetGap(14f);
            arena.AppendChild(page, row);

            var leftCell = arena.CreateNode(ElementTag.Div, $"{name}:L");
            ref var lExt = ref LayoutStyleTable.Edit(arena, leftCell);
            lExt.Display = LayoutDisplayMode.Flex;
            lExt.HasFlexDirection = true;
            lExt.FlexDirection = FlexDirection.Column;
            lExt.FlexBasis = LayoutLength.Px(0f);
            lExt.MinWidth = LayoutLength.Px(0f);
            StyleResolver.SetInlineStyle(arena, leftCell, new StyleDeclaration { FlexGrow = 1f });
            arena.AppendChild(row, leftCell);

            var rightCell = arena.CreateNode(ElementTag.Div, $"{name}:R");
            ref var rcExt = ref LayoutStyleTable.Edit(arena, rightCell);
            rcExt.Display = LayoutDisplayMode.Flex;
            rcExt.HasFlexDirection = true;
            rcExt.FlexDirection = FlexDirection.Column;
            rcExt.FlexBasis = LayoutLength.Px(0f);
            rcExt.MinWidth = LayoutLength.Px(0f);
            StyleResolver.SetInlineStyle(arena, rightCell, new StyleDeclaration { FlexGrow = 1f });
            arena.AppendChild(row, rightCell);

            left.Mount(arena, leftCell);
            right.Mount(arena, rightCell);
            return row;
        }

        var multiSelect = new ArcMultiSelect<string>
        {
            Open = true,
            SelectedValues = ["win", "linux"],
            Options =
            [
                new("win", "Windows x64"),
                new("linux", "Linux x64"),
                new("mac", "macOS arm64"),
                new("wasm", "WebAssembly")
            ],
            Config = config
        };

        var dateTimePicker = new ArcDateTimePicker
        {
            Open = true,
            Value = new DateTime(2026, 12, 30, 11, 18, 0),
            Config = config
        };

        var morphSelect = new ArcMorphSelect
        {
            SelectedValue = "fast",
            Options =
            [
                new("fast", "Balanced", ArcIconName.Zap),
                new("turbo", "Uncapped", ArcIconName.Sparkles),
                new("eco", "Battery", ArcIconName.ShieldCheck)
            ],
            Config = config
        };

        var colorPicker = new ArcColorPicker
        {
            Value = ColorRgba.FromHex("#7747FF"),
            ShowAlpha = true,
            Config = config
        };

        ArcCard WrapCard(string title, string sub, string group, WowComponent comp)
        {
            var card = new ArcCard { Title = title, Subtitle = sub, Config = config };
            card.SetSlot("extra", (ref ComponentMountContext c, NodeId p, NodeId b, ref DisposableBag d) =>
            {
                c.MountChild(new ArcBadge { Text = group, Status = ArcStatus.Info, Config = config }, p, ref d, b);
            });
            card.SetSlot("default", (ref ComponentMountContext c, NodeId p, NodeId b, ref DisposableBag d) =>
            {
                c.MountChild(comp, p, ref d, b);
            });
            return card;
        }

        var c1 = WrapCard("ArcMultiSelect", "Multi-select dropdown floating above cards.", "Selects", multiSelect);
        var c2 = WrapCard("ArcDateTimePicker", "Combined calendar + scrollable time column picker.", "Pickers", dateTimePicker);
        var c3 = WrapCard("ArcMorphSelect", "Morphing pill selector keeping card height stable.", "Selects", morphSelect);
        var c4 = WrapCard("ArcColorPicker", "2D HSV pad + spectrum bars floating cleanly.", "Pickers", colorPicker);

        _ = CreatePairRow("Row1", c1, c2);
        _ = CreatePairRow("Row2", c3, c4);

        ArcFullThemeRegistry.RegisterAllSheets(arena, in theme, config.StyleCache, config);
        StyleResolver.ResolveTree(arena, root);
        StyleResolver.ResolveTree(arena, overlays.OverlayLayerRoot);
        _ = pipeline.TickFrame(root, 1160f, 760f, 1f, 16.0);
        _ = overlays.SyncActiveAnchors(new LayoutRect(0f, 0f, 1160f, 760f));
        _ = pipeline.TickFrame(root, 1160f, 760f, 1f, 16.0);

        // Verify ArcDateTimePicker popup has zero trailing right whitespace:
        // popup.Right must tightly match timePane.Right + 1px outer border!
        var dtPopup = dateTimePicker.ActiveOverlay!.ContentNode;
        var dtPopupCard = arena.GetTopology(dtPopup).FirstChild;
        var dtBody = arena.GetTopology(dtPopupCard).FirstChild;
        var dtCalendar = arena.GetTopology(dtBody).FirstChild;
        var dtTimePane = arena.GetTopology(dtCalendar).NextSibling;

        var popupBox = OverlayPositioner.ComputeNodeViewportRect(arena, dtPopupCard);
        var calBox = OverlayPositioner.ComputeNodeViewportRect(arena, dtCalendar);
        var timeBox = OverlayPositioner.ComputeNodeViewportRect(arena, dtTimePane);
        Assert.InRange(popupBox.Width - (calBox.Width + timeBox.Width), 0f, 4f);
        Assert.InRange(MathF.Abs(calBox.Height - timeBox.Height), 0f, 2f);

        var dirInfo = new DirectoryInfo(AppContext.BaseDirectory);
        while (dirInfo is not null && !File.Exists(Path.Combine(dirInfo.FullName, "WowUI.slnx")))
        {
            dirInfo = dirInfo.Parent;
        }
        var outDir = Path.Combine(dirInfo!.FullName, "artifacts", "verify", "arcdesign");
        Directory.CreateDirectory(outDir);
        Assert.True(backend.SaveSnapshotPng(Path.Combine(outDir, "arc-selects-datetime-overlay-fix.png")));

        // Second snapshot: open ArcMorphSelect + ArcColorPicker and verify c3/c4 card heights stay compact!
        var c3HeightBefore = arena.GetBoxModel(c3.RootNode).BorderBox.Height;
        var c4HeightBefore = arena.GetBoxModel(c4.RootNode).BorderBox.Height;
        multiSelect.Open = false;
        dateTimePicker.Open = false;
        morphSelect.Expand();
        colorPicker.Open = true;
        scheduler.FlushFrame();
        StyleResolver.ResolveTree(arena, overlays.OverlayLayerRoot);
        _ = pipeline.TickFrame(root, 1160f, 760f, 1f, 16.0);
        _ = overlays.SyncActiveAnchors(new LayoutRect(0f, 0f, 1160f, 760f));
        _ = pipeline.TickFrame(root, 1160f, 760f, 1f, 16.0);

        Assert.Equal(c3HeightBefore, arena.GetBoxModel(c3.RootNode).BorderBox.Height, precision: 1);
        Assert.Equal(c4HeightBefore, arena.GetBoxModel(c4.RootNode).BorderBox.Height, precision: 1);
        Assert.True(backend.SaveSnapshotPng(Path.Combine(outDir, "arc-morph-colorpicker-overlay-fix.png")));

        c1.Unmount(arena);
        c2.Unmount(arena);
        c3.Unmount(arena);
        c4.Unmount(arena);
        scheduler.FlushFrame();
        Assert.Equal(0, overlays.Count);
        Assert.Equal(0, VectorPathTable.For(arena).Count);
    }

    [Fact]
    public void AllPopupComponents_DisablingWhileOpen_ResetsOpenFiresCallback_AndDoesNotReopenWhenReEnabled()
    {
        var builder = WowUIDesktopApplication.CreateSlimBuilder(["--headless"]);
        builder.Window.Width = 1280;
        builder.Window.Height = 920;
        builder.UseArcDesign(o => o.Theme = ArcThemeConfig.LightDefault);

        using var app = builder.Build();
        var exitCode = app.Run(session =>
        {
            var arena = session.Arena;
            var root = session.Context.Root;

            var host = arena.CreateNode(ElementTag.Div, "DisabledToggleHost");
            StyleResolver.SetInlineStyle(arena, host, new StyleDeclaration { Width = 680f, Padding = EdgeInsets.All(24f), Gap = 12f });
            arena.AppendChild(root, host);
            _ = session.RenderFrame(16.0);
            var baselineNodes = arena.ActiveCount;

            void VerifyDisabledDoesNotReopen(
                string name,
                ArcComponentBase control,
                Action openControl,
                Func<bool> isControlOpen,
                Action<bool> setDisabled,
                List<bool>? observedOpenEvents)
            {
                control.Mount(arena, host);
                session.Context.InvalidateTheme();
                _ = session.RenderFrame(16.0);

                openControl();
                _ = session.RenderFrame(16.0);
                Assert.True(isControlOpen(), $"{name}: expected open state after opening.");
                Assert.Equal(1, session.Context.Overlays.Count);

                observedOpenEvents?.Clear();

                // Disabling while open must dismiss the overlay, reset Open to false, and invoke OnOpenChange(false) once.
                setDisabled(true);
                _ = session.RenderFrame(16.0);
                Assert.False(isControlOpen(), $"{name}: expected Open to reset to false when Disabled becomes true.");
                Assert.Equal(0, session.Context.Overlays.Count);
                if (observedOpenEvents is not null)
                {
                    Assert.Equal([false], observedOpenEvents);
                }

                // Re-enabling must NOT reopen the popup automatically.
                setDisabled(false);
                _ = session.RenderFrame(16.0);
                Assert.False(isControlOpen(), $"{name}: unexpectedly reopened after Disabled returned to false.");
                Assert.Equal(0, session.Context.Overlays.Count);
                if (observedOpenEvents is not null)
                {
                    Assert.Equal([false], observedOpenEvents);
                }

                // Explicit user/programmatic open after re-enabling still works cleanly.
                openControl();
                _ = session.RenderFrame(16.0);
                Assert.True(isControlOpen(), $"{name}: failed to open explicitly after re-enabling.");
                Assert.Equal(1, session.Context.Overlays.Count);

                control.Unmount(arena);
                session.Scheduler.FlushFrame();
                _ = session.RenderFrame(16.0);
                Assert.Equal(0, session.Context.Overlays.Count);
                Assert.Equal(baselineNodes, arena.ActiveCount);
                Assert.Equal(0, VectorPathTable.For(arena).Count);
            }

            {
                var events = new List<bool>();
                var c = new ArcSelect<string>
                {
                    Options = [new("a", "Alpha"), new("b", "Beta")],
                    OnOpenChange = events.Add
                };
                VerifyDisabledDoesNotReopen("ArcSelect", c, () => c.OpenDropdown(), () => c.Open, v => c.Disabled = v, events);
            }
            {
                var events = new List<bool>();
                var c = new ArcMultiSelect<string>
                {
                    Options = [new("a", "Alpha"), new("b", "Beta")],
                    OnOpenChange = events.Add
                };
                VerifyDisabledDoesNotReopen("ArcMultiSelect", c, () => c.ToggleOpen(), () => c.Open, v => c.Disabled = v, events);
            }
            {
                var events = new List<bool>();
                var c = new ArcTreeSelect
                {
                    Nodes = [new("root", "Root", [new("leaf", "Leaf")])],
                    OnOpenChange = events.Add
                };
                VerifyDisabledDoesNotReopen("ArcTreeSelect", c, () => c.Open = true, () => c.Open, v => c.Disabled = v, events);
            }
            {
                var events = new List<bool>();
                var c = new ArcCascader
                {
                    Options = [new("us", "US", [new("ca", "California")])],
                    OnOpenChange = events.Add
                };
                VerifyDisabledDoesNotReopen("ArcCascader", c, () => c.ToggleOpen(), () => c.Open, v => c.Disabled = v, events);
            }
            {
                var events = new List<bool>();
                var c = new ArcCombobox
                {
                    Options = [new("wow", "WowUI")],
                    OnOpenChange = events.Add
                };
                VerifyDisabledDoesNotReopen("ArcCombobox", c, () => c.Open = true, () => c.Open, v => c.Disabled = v, events);
            }
            {
                var events = new List<bool>();
                var c = new ArcLookup
                {
                    Items = [new ArcLookupItem("k1", "C-01", "Customer One")],
                    OnOpenChange = events.Add
                };
                VerifyDisabledDoesNotReopen("ArcLookup", c, () => c.OpenLookup(), () => c.Open, v => c.Disabled = v, events);
            }
            {
                var events = new List<bool>();
                var c = new ArcMorphSelect
                {
                    Options = [new("fast", "Fast")],
                    OnExpandedChange = events.Add
                };
                VerifyDisabledDoesNotReopen("ArcMorphSelect", c, () => c.Expand(), () => c.Expanded, v => c.Disabled = v, events);
            }
            {
                var events = new List<bool>();
                var c = new ArcDatePicker { OnOpenChange = events.Add };
                VerifyDisabledDoesNotReopen("ArcDatePicker", c, () => c.ToggleOpen(), () => c.Open, v => c.Disabled = v, events);
            }
            {
                var events = new List<bool>();
                var c = new ArcDateRangePicker { OnOpenChange = events.Add };
                VerifyDisabledDoesNotReopen("ArcDateRangePicker", c, () => c.ToggleOpen(), () => c.Open, v => c.Disabled = v, events);
            }
            {
                var events = new List<bool>();
                var c = new ArcDateTimePicker { OnOpenChange = events.Add };
                VerifyDisabledDoesNotReopen("ArcDateTimePicker", c, () => c.ToggleOpen(), () => c.Open, v => c.Disabled = v, events);
            }
            {
                var events = new List<bool>();
                var c = new ArcTimePicker { OnOpenChange = events.Add };
                VerifyDisabledDoesNotReopen("ArcTimePicker", c, () => c.ToggleOpen(), () => c.Open, v => c.Disabled = v, events);
            }
            {
                var events = new List<bool>();
                var c = new ArcColorPicker { Value = ColorRgba.FromHex("#7747FF"), OnOpenChange = events.Add };
                VerifyDisabledDoesNotReopen("ArcColorPicker", c, () => c.ToggleOpen(), () => c.Open, v => c.Disabled = v, events);
            }
            {
                var c = new ArcPhoneInput { DialCode = "+1", Number = "555-0194" };
                VerifyDisabledDoesNotReopen("ArcPhoneInput", c, () => c.ToggleDropdown(), () => c.IsDropdownOpen, v => c.Disabled = v, null);
            }
            {
                var c = new ArcMentionInput
                {
                    Value = "Ping ",
                    Suggestions = [new("ada", "Ada Lovelace", "Architecture")]
                };
                VerifyDisabledDoesNotReopen(
                    "ArcMentionInput",
                    c,
                    () =>
                    {
                        _ = session.Context.Focus.Focus(c.InputNode);
                        c.EditModel.SetText("Ping ");
                        c.EditModel.SetCaret(5);
                        _ = c.EditModel.HandleTextInput("@");
                    },
                    () => c.IsPopupOpen,
                    v => c.Disabled = v,
                    null);
            }

            return 0;
        });

        Assert.Equal(0, exitCode);
    }

    [Fact]
    public void ArcSelect_NonNullableValueTypesAndNullableTypes_RepresentUnselectedPlaceholderAndClearCleanly()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");

        string ReadTriggerText(NodeId triggerNode)
        {
            var textNode = arena.GetTopology(triggerNode).FirstChild;
            return arena.GetText(textNode) ?? string.Empty;
        }

        // 1. int without 0 in options: uninitialized -> placeholder, select -> label, Clear() -> placeholder (even with controlled write-back)
        var lastIntChanged = -1;
        var intSelect = new ArcSelect<int>
        {
            Placeholder = "Pick number...",
            Options = [new(1, "One"), new(2, "Two")],
            AllowClear = true
        };
        intSelect.OnChange = v =>
        {
            lastIntChanged = v;
            intSelect.Value = v;
        };
        intSelect.Mount(arena, root);
        scheduler.FlushFrame();

        Assert.False(intSelect.HasSelection);
        Assert.Null(intSelect.SelectedLabel);
        Assert.Equal("Pick number...", ReadTriggerText(intSelect.TriggerNode));

        intSelect.Value = 2;
        scheduler.FlushFrame();
        Assert.True(intSelect.HasSelection);
        Assert.Equal("Two", intSelect.SelectedLabel);
        Assert.Equal("Two", ReadTriggerText(intSelect.TriggerNode));

        intSelect.Clear();
        scheduler.FlushFrame();
        Assert.Equal(0, lastIntChanged);
        Assert.False(intSelect.HasSelection);
        Assert.Null(intSelect.SelectedLabel);
        Assert.Equal("Pick number...", ReadTriggerText(intSelect.TriggerNode));
        intSelect.Unmount(arena);

        // 2. int WITH 0 in options: uninitialized still shows placeholder; explicit Value = 0 selects "Zero"; Clear() returns to placeholder
        var zeroSelect = new ArcSelect<int>
        {
            Placeholder = "Choose index...",
            Options = [new(0, "Zero"), new(1, "One")],
            AllowClear = true
        };
        zeroSelect.Mount(arena, root);
        scheduler.FlushFrame();
        Assert.False(zeroSelect.HasSelection);
        Assert.Equal("Choose index...", ReadTriggerText(zeroSelect.TriggerNode));

        zeroSelect.Value = 0;
        scheduler.FlushFrame();
        Assert.True(zeroSelect.HasSelection);
        Assert.Equal("Zero", zeroSelect.SelectedLabel);
        Assert.Equal("Zero", ReadTriggerText(zeroSelect.TriggerNode));

        zeroSelect.Clear();
        scheduler.FlushFrame();
        Assert.False(zeroSelect.HasSelection);
        Assert.Equal("Choose index...", ReadTriggerText(zeroSelect.TriggerNode));
        zeroSelect.Unmount(arena);

        // 3. Enum (DayOfWeek where default == DayOfWeek.Sunday == 0) and struct (DateTime)
        var enumSelect = new ArcSelect<DayOfWeek>
        {
            Placeholder = "Pick day...",
            Options = [new(DayOfWeek.Sunday, "Sunday"), new(DayOfWeek.Monday, "Monday")],
            AllowClear = true
        };
        enumSelect.Mount(arena, root);
        scheduler.FlushFrame();
        Assert.False(enumSelect.HasSelection);
        Assert.Equal("Pick day...", ReadTriggerText(enumSelect.TriggerNode));

        enumSelect.SelectValue(DayOfWeek.Sunday);
        scheduler.FlushFrame();
        Assert.True(enumSelect.HasSelection);
        Assert.Equal("Sunday", ReadTriggerText(enumSelect.TriggerNode));

        enumSelect.Clear();
        scheduler.FlushFrame();
        Assert.False(enumSelect.HasSelection);
        Assert.Equal("Pick day...", ReadTriggerText(enumSelect.TriggerNode));
        enumSelect.Unmount(arena);

        var targetDate = new DateTime(2026, 12, 31, 0, 0, 0, DateTimeKind.Utc);
        var dateSelect = new ArcSelect<DateTime>
        {
            Placeholder = "Pick date...",
            Options = [new(targetDate, "2026-12-31")],
            AllowClear = true
        };
        dateSelect.Mount(arena, root);
        scheduler.FlushFrame();
        Assert.False(dateSelect.HasSelection);
        Assert.Equal("Pick date...", ReadTriggerText(dateSelect.TriggerNode));

        dateSelect.Value = targetDate;
        scheduler.FlushFrame();
        Assert.True(dateSelect.HasSelection);
        Assert.Equal("2026-12-31", ReadTriggerText(dateSelect.TriggerNode));

        dateSelect.Clear();
        scheduler.FlushFrame();
        Assert.False(dateSelect.HasSelection);
        Assert.Equal("Pick date...", ReadTriggerText(dateSelect.TriggerNode));
        dateSelect.Unmount(arena);

        // 4. Nullable int? and string?
        var nullableIntSelect = new ArcSelect<int?>
        {
            Placeholder = "Optional number...",
            Options = [new(0, "Zero"), new(5, "Five")],
            AllowClear = true
        };
        nullableIntSelect.Mount(arena, root);
        scheduler.FlushFrame();
        Assert.False(nullableIntSelect.HasSelection);
        nullableIntSelect.Value = 0;
        scheduler.FlushFrame();
        Assert.True(nullableIntSelect.HasSelection);
        Assert.Equal("Zero", ReadTriggerText(nullableIntSelect.TriggerNode));
        nullableIntSelect.Value = null;
        scheduler.FlushFrame();
        Assert.False(nullableIntSelect.HasSelection);
        Assert.Equal("Optional number...", ReadTriggerText(nullableIntSelect.TriggerNode));
        nullableIntSelect.Unmount(arena);

        var stringSelect = new ArcSelect<string?>
        {
            Placeholder = "Pick string...",
            Options = [new("a", "Alpha"), new("b", "Beta")],
            AllowClear = true
        };
        stringSelect.Mount(arena, root);
        scheduler.FlushFrame();
        Assert.False(stringSelect.HasSelection);
        Assert.Equal("Pick string...", ReadTriggerText(stringSelect.TriggerNode));
        stringSelect.Value = "a";
        scheduler.FlushFrame();
        Assert.True(stringSelect.HasSelection);
        Assert.Equal("Alpha", ReadTriggerText(stringSelect.TriggerNode));
        stringSelect.Clear();
        scheduler.FlushFrame();
        Assert.False(stringSelect.HasSelection);
        Assert.Equal("Pick string...", ReadTriggerText(stringSelect.TriggerNode));
        stringSelect.Unmount(arena);
    }

    [Fact]
    public void ArcDateRangePicker_PresetsAndSetRange_HonorMinDateMaxDateAndDisabledDate()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var fixedNow = new DateTimeOffset(2026, 5, 15, 10, 30, 0, TimeSpan.Zero);
        var today = new DateOnly(2026, 5, 15);
        var timeProvider = new FixedLocalTimeProvider(fixedNow);

        // 1. MaxDate = Today - 1: Last 7d clamps to [Today - 6, Today - 1]; This Month clamps to [2026-05-01, Today - 1]
        var observedRanges = new List<(DateOnly? Start, DateOnly? End)>();
        var picker = new ArcDateRangePicker
        {
            TimeProvider = timeProvider,
            MaxDate = today.AddDays(-1),
            OnRangeChange = (s, e) => observedRanges.Add((s, e))
        };
        picker.Mount(arena, root);
        scheduler.FlushFrame();

        Assert.True(picker.CanSelectLast7Days);
        Assert.True(picker.CanSelectThisMonth);

        picker.Open = true;
        picker.SelectLast7Days();
        scheduler.FlushFrame();
        Assert.Equal(today.AddDays(-6), picker.StartDate);
        Assert.Equal(today.AddDays(-1), picker.EndDate);
        Assert.False(picker.Open);
        Assert.Single(observedRanges);
        Assert.Equal((today.AddDays(-6), today.AddDays(-1)), observedRanges[0]);

        picker.Open = true;
        picker.SelectThisMonth();
        scheduler.FlushFrame();
        Assert.Equal(new DateOnly(2026, 5, 1), picker.StartDate);
        Assert.Equal(today.AddDays(-1), picker.EndDate);

        // SetRange rejects out-of-range endpoints without mutating StartDate/EndDate or firing OnRangeChange
        var countBeforeInvalid = observedRanges.Count;
        picker.SetRange(new DateOnly(2026, 5, 10), today);
        Assert.Equal(countBeforeInvalid, observedRanges.Count);
        Assert.Equal(new DateOnly(2026, 5, 1), picker.StartDate);
        Assert.Equal(today.AddDays(-1), picker.EndDate);
        picker.Unmount(arena);

        // 2. MinDate completely after preset windows: presets disabled & rejected without writing invalid dates
        observedRanges.Clear();
        var futurePicker = new ArcDateRangePicker
        {
            TimeProvider = timeProvider,
            MinDate = new DateOnly(2026, 6, 1),
            Open = true,
            OnRangeChange = (s, e) => observedRanges.Add((s, e))
        };
        futurePicker.Mount(arena, root);
        scheduler.FlushFrame();

        Assert.False(futurePicker.CanSelectLast7Days);
        Assert.False(futurePicker.CanSelectThisMonth);
        futurePicker.SelectLast7Days();
        futurePicker.SelectThisMonth();
        Assert.Null(futurePicker.StartDate);
        Assert.Null(futurePicker.EndDate);
        Assert.Empty(observedRanges);
        futurePicker.Unmount(arena);

        // 3. DisabledDate filtering endpoints (Today and 2026-05-09 disabled)
        observedRanges.Clear();
        var filteredPicker = new ArcDateRangePicker
        {
            TimeProvider = timeProvider,
            DisabledDate = d => d == today || d == today.AddDays(-6),
            Open = true,
            OnRangeChange = (s, e) => observedRanges.Add((s, e))
        };
        filteredPicker.Mount(arena, root);
        scheduler.FlushFrame();

        Assert.True(filteredPicker.CanSelectLast7Days);
        filteredPicker.SelectLast7Days();
        Assert.Equal(today.AddDays(-5), filteredPicker.StartDate);
        Assert.Equal(today.AddDays(-1), filteredPicker.EndDate);
        Assert.Single(observedRanges);

        // SetRange rejects disabled endpoint
        filteredPicker.SetRange(today.AddDays(-3), today);
        Assert.Single(observedRanges);
        Assert.Equal(today.AddDays(-1), filteredPicker.EndDate);
        filteredPicker.Unmount(arena);
    }

    [Fact]
    public void ArcDateTimePicker_SelectTimeSelectNowAndConfirm_EnforceMinDateAndMaxDate()
    {
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var fixedNow = new DateTimeOffset(2026, 5, 15, 11, 25, 40, TimeSpan.Zero);
        var today = new DateOnly(2026, 5, 15);
        var timeProvider = new FixedLocalTimeProvider(fixedNow);

        // 1. MinDate = Tomorrow (Today is before MinDate)
        var changes = new List<DateTime?>();
        var minPicker = new ArcDateTimePicker
        {
            TimeProvider = timeProvider,
            MinDate = today.AddDays(1),
            Open = true,
            OnChange = changes.Add
        };
        minPicker.Mount(arena, root);
        scheduler.FlushFrame();

        Assert.False(minPicker.CanSelectNow);
        Assert.False(minPicker.CanConfirm);

        // Clicking Now, OK, or time columns while Today is out of range must NOT write an invalid date
        minPicker.SelectNow();
        Assert.Null(minPicker.Value);
        Assert.Empty(changes);
        Assert.True(minPicker.Open);

        minPicker.Confirm();
        Assert.Null(minPicker.Value);
        Assert.Empty(changes);
        Assert.True(minPicker.Open);

        minPicker.SelectHour(14);
        minPicker.SelectMinute(35);
        Assert.Null(minPicker.Value);
        Assert.Empty(changes);

        // Selecting a valid date in range applies the pending draft time (14:35) and enables Confirm
        var tomorrow = today.AddDays(1);
        minPicker.SelectDate(tomorrow);
        Assert.Equal(new DateTime(2026, 5, 16, 14, 35, 0), minPicker.Value);
        Assert.Single(changes);
        Assert.True(minPicker.CanConfirm);

        minPicker.Confirm();
        Assert.False(minPicker.Open);
        minPicker.Unmount(arena);

        // 2. MaxDate = Yesterday (Today is after MaxDate)
        changes.Clear();
        var maxPicker = new ArcDateTimePicker
        {
            TimeProvider = timeProvider,
            MaxDate = today.AddDays(-1),
            Open = true,
            OnChange = changes.Add
        };
        maxPicker.Mount(arena, root);
        scheduler.FlushFrame();

        Assert.False(maxPicker.CanSelectNow);
        Assert.False(maxPicker.CanConfirm);

        maxPicker.SelectHour(9);
        maxPicker.SelectNow();
        maxPicker.Confirm();
        Assert.Null(maxPicker.Value);
        Assert.Empty(changes);
        Assert.True(maxPicker.Open);

        var yesterday = today.AddDays(-1);
        maxPicker.SelectDate(yesterday);
        Assert.Equal(new DateTime(2026, 5, 14, 9, 0, 0), maxPicker.Value);
        Assert.Single(changes);
        maxPicker.Confirm();
        Assert.False(maxPicker.Open);
        maxPicker.Unmount(arena);

        // 3. Today within [MinDate, MaxDate]: Now, OK, and SelectTime commit normally
        changes.Clear();
        var validPicker = new ArcDateTimePicker
        {
            TimeProvider = timeProvider,
            MinDate = today.AddDays(-1),
            MaxDate = today.AddDays(1),
            Open = true,
            OnChange = changes.Add
        };
        validPicker.Mount(arena, root);
        scheduler.FlushFrame();

        Assert.True(validPicker.CanSelectNow);
        Assert.True(validPicker.CanConfirm);

        validPicker.SelectHour(16);
        Assert.Equal(new DateTime(2026, 5, 15, 16, 0, 0), validPicker.Value);

        validPicker.Clear();
        validPicker.Open = true;
        validPicker.SelectNow();
        Assert.Equal(new DateTime(2026, 5, 15, 11, 25, 0), validPicker.Value);
        Assert.False(validPicker.Open);
        validPicker.Unmount(arena);
    }

    private sealed class FixedLocalTimeProvider(DateTimeOffset fixedUtcAndLocal) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => fixedUtcAndLocal;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    private static bool IsDescendantOrSelf(NodeArena arena, NodeId candidate, NodeId ancestor)
    {
        if (candidate.IsNone || ancestor.IsNone || !arena.IsAlive(candidate) || !arena.IsAlive(ancestor))
        {
            return false;
        }
        var cur = candidate;
        while (!cur.IsNone && arena.IsAlive(cur))
        {
            if (cur == ancestor) return true;
            cur = arena.GetTopology(cur).Parent;
        }
        return false;
    }
}
