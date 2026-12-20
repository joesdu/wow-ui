using WowUI.AntDesign;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Style;

namespace WowUI.Demo.Gallery;

public sealed partial class GalleryApp
{
    // =========================================================================
    // Page 5: Data Entry (ALL 18 AntD Data Entry components / 28 .wowui types)
    // =========================================================================
    private void MountDataEntryPage(NodeId host)
    {
        MountPageBanner(
            host,
            "Data Entry Components",
            "Form · Input / TextArea / Password / Search / OTP · InputNumber · Select · Checkbox · Radio · Switch · Rate · Slider · AutoComplete · Mentions · ColorPicker · Date/TimePickers · Cascader · TreeSelect · Transfer · Upload",
            "18 Components");

        // Row 1: Input family + Form validation
        var row1 = Track(new AntRow
        {
            GutterHorizontal = 14f,
            Wrap = false,
            Children =
            [
                Track(new AntCol
                {
                    Span = 12,
                    Children =
                    [
                        Track(new AntCard
                        {
                            Title = "Input Suite · Input, TextArea, Password, Search, OTP & Number",
                            Bordered = true,
                            Size = AntCardSize.Small,
                            DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
                            {
                                _projectInput = Track(new AntInput
                                {
                                    Clipboard = _clipboard,
                                    ImeBridge = _imeBridge,
                                    TextMeasurer = _pipeline?.TextMeasurer ?? EstimatedTextMeasurer.Instance,
                                    Value = "WowUI AntDesign",
                                    Placeholder = "Type text here...",
                                    AllowClear = true,
                                    Size = AntControlSize.Middle
                                });
                                _passwordInput = Track(new AntInputPassword
                                {
                                    DefaultValue = "NativeAOT2026",
                                    Placeholder = "Enter password",
                                    Size = AntControlSize.Middle
                                });
                                _searchInput = Track(new AntInputSearch
                                {
                                    DefaultValue = "AntTable",
                                    Placeholder = "Search components...",
                                    EnterButtonText = "Search",
                                    AllowClear = true,
                                    OnSearch = q => _messageApi?.Info($"Searched: \"{q}\"")
                                });
                                _textArea = Track(new AntTextArea
                                {
                                    DefaultValue = "Multi-line TextArea with live character count and clear button.",
                                    Placeholder = "Enter notes...",
                                    Rows = 2,
                                    MaxLength = 120,
                                    ShowCount = true,
                                    AllowClear = true
                                });
                                _otpInput = Track(new AntInputOtp
                                {
                                    Length = 6,
                                    DefaultValue = "2026",
                                    Size = AntControlSize.Small,
                                    OnChange = code => { if (code.Length == 6) _messageApi?.Success($"OTP Complete: {code}"); }
                                });
                                _inputNumber = Track(new AntInputNumber
                                {
                                    Clipboard = _clipboard,
                                    TextMeasurer = _pipeline?.TextMeasurer ?? EstimatedTextMeasurer.Instance,
                                    Value = 42,
                                    Min = 0,
                                    Max = 100,
                                    Step = 2,
                                    Size = AntControlSize.Small
                                });

                                var stack = Track(new AntSpace
                                {
                                    Direction = AntSpaceDirection.Vertical,
                                    Size = AntSpaceSize.Small,
                                    Children =
                                    [
                                        _projectInput,
                                        _passwordInput,
                                        _searchInput,
                                        _textArea,
                                        Track(new AntSpace
                                        {
                                            Size = AntSpaceSize.Middle,
                                            Align = AntSpaceAlign.Center,
                                            Wrap = true,
                                            Children =
                                            [
                                                Track(new AntText { Text = "OTP:", Type = AntTypographyType.Secondary, Pipeline = _pipeline }),
                                                _otpInput,
                                                Track(new AntText { Text = "Number:", Type = AntTypographyType.Secondary, Pipeline = _pipeline }),
                                                _inputNumber
                                            ]
                                        })
                                    ]
                                });
                                stack.Mount(ctx.Arena, parent, before);
                            }
                        })
                    ]
                }),
                Track(new AntCol
                {
                    Span = 12,
                    Children =
                    [
                        Track(new AntCard
                        {
                            Title = "Selection, Toggles, Rate, Slider, AutoComplete & Mentions",
                            Bordered = true,
                            Size = AntCardSize.Small,
                            DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
                            {
                                var cbGroup = Track(new AntCheckboxGroup
                                {
                                    Options =
                                    [
                                        new AntCheckboxOption("aot", "Native AOT"),
                                        new AntCheckboxOption("vulkan", "Vulkan GPU"),
                                        new AntCheckboxOption("signals", "Signals")
                                    ],
                                    SelectedValues = ["aot", "vulkan"]
                                });

                                var radioDefault = Track(new AntRadioGroup<string>
                                {
                                    FocusManager = _focus,
                                    Options =
                                    [
                                        new AntRadioOption<string>("light", "Light"),
                                        new AntRadioOption<string>("dark", "Dark"),
                                        new AntRadioOption<string>("compact", "Compact")
                                    ],
                                    Value = "light"
                                });

                                _rate = Track(new AntRate
                                {
                                    DefaultValue = 4.5f,
                                    AllowHalf = true,
                                    OnChange = v => _messageApi?.Info($"Rated {v:0.#} / 5")
                                });

                                _slider = Track(new AntSlider
                                {
                                    DefaultValue = 68f,
                                    TrackLengthPx = 180f,
                                    Marks = new Dictionary<float, string> { [0f] = "0%", [50f] = "50%", [100f] = "100%" }
                                });

                                var rangeSlider = Track(new AntSlider
                                {
                                    Range = true,
                                    DefaultRangeValue = (20f, 75f),
                                    TrackLengthPx = 180f
                                });

                                _autoComplete = Track(new AntAutoComplete
                                {
                                    OverlayManager = _overlays,
                                    ViewportRect = new LayoutRect(0f, 0f, _viewportWidth, _viewportHeight),
                                    Placeholder = "AutoComplete (type @wowui)...",
                                    AllowClear = true,
                                    Size = AntControlSize.Small,
                                    Options =
                                    [
                                        new AntAutoCompleteOption("team@wowui.dev"),
                                        new AntAutoCompleteOption("design@wowui.dev"),
                                        new AntAutoCompleteOption("gpu@wowui.dev")
                                    ],
                                    OnSelect = (val, _) => _messageApi?.Success($"AutoComplete: {val}")
                                });

                                _mentions = Track(new AntMentions
                                {
                                    OverlayManager = _overlays,
                                    ViewportRect = new LayoutRect(0f, 0f, _viewportWidth, _viewportHeight),
                                    Placeholder = "Mentions (type @ or #)...",
                                    Prefixes = ["@", "#"],
                                    Options =
                                    [
                                        new AntMentionOption("impeller", "Impeller GPU"),
                                        new AntMentionOption("antdesign", "Ant Design v5"),
                                        new AntMentionOption("nativeaot", "Native AOT")
                                    ],
                                    OnSelect = (opt, pfx) => _messageApi?.Info($"Mentioned {pfx}{opt.Value}")
                                });

                                var standaloneRadio = Track(new AntRadio
                                {
                                    Label = "Standalone Radio",
                                    Checked = true,
                                    Animations = _animations
                                });

                                var stack = Track(new AntSpace
                                {
                                    Direction = AntSpaceDirection.Vertical,
                                    Size = AntSpaceSize.Small,
                                    Children =
                                    [
                                        cbGroup,
                                        Track(new AntSpace
                                        {
                                            Size = AntSpaceSize.Middle,
                                            Align = AntSpaceAlign.Center,
                                            Wrap = true,
                                            Children =
                                            [
                                                radioDefault,
                                                standaloneRadio,
                                                Track(new AntSwitch { Checked = true, Animations = _animations }),
                                                _rate
                                            ]
                                        }),
                                        Track(new AntSpace
                                        {
                                            Size = AntSpaceSize.Large,
                                            Align = AntSpaceAlign.Center,
                                            Wrap = true,
                                            Children = [_slider, rangeSlider]
                                        }),
                                        _autoComplete,
                                        _mentions
                                    ]
                                });
                                stack.Mount(ctx.Arena, parent, before);
                            }
                        })
                    ]
                })
            ]
        });
        row1.Mount(_arena, host);

        // Row 2: Pickers (DatePicker, RangePicker, TimePicker, TimeRangePicker, ColorPicker, Select, Cascader, TreeSelect)
        var pickersCard = Track(new AntCard
        {
            Title = "Pickers & Overlay Selectors · Date, Range, Time, Color, Select, Cascader & TreeSelect",
            Bordered = true,
            Size = AntCardSize.Small,
            DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
            {
                _datePicker = Track(new AntDatePicker
                {
                    OverlayManager = _overlays,
                    ViewportRect = new LayoutRect(0f, 0f, _viewportWidth, _viewportHeight),
                    DefaultValue = new DateOnly(2026, 12, 17),
                    Size = AntControlSize.Small,
                    Presets =
                    [
                        new AntDatePreset("Today", new DateOnly(2026, 12, 17)),
                        new AntDatePreset("New Year", new DateOnly(2027, 1, 1))
                    ],
                    OnChange = (_, text) => _messageApi?.Info($"Date: {text}")
                });

                _dateTimePicker = Track(new AntDatePicker
                {
                    OverlayManager = _overlays,
                    ViewportRect = new LayoutRect(0f, 0f, _viewportWidth, _viewportHeight),
                    TimeProvider = _clock,
                    ShowTime = true,
                    DefaultValue = new DateOnly(2026, 12, 17),
                    DefaultTime = new TimeOnly(14, 30, 0),
                    Size = AntControlSize.Small,
                    OnDateTimeChange = (_, text) => _messageApi?.Info($"DateTime: {text}")
                });

                _rangePicker = Track(new AntRangePicker
                {
                    OverlayManager = _overlays,
                    OnChange = r => _messageApi?.Info($"Range: {r.Start} ~ {r.End}")
                });

                _timePicker = Track(new AntTimePicker
                {
                    OverlayManager = _overlays,
                    ViewportRect = new LayoutRect(0f, 0f, _viewportWidth, _viewportHeight),
                    TimeProvider = _clock,
                    DefaultValue = new TimeOnly(14, 30, 0),
                    Size = AntControlSize.Small,
                    OnChange = (_, text) => _messageApi?.Info($"Time: {text}")
                });

                _timeRangePicker = Track(new AntTimeRangePicker
                {
                    OverlayManager = _overlays,
                    OnChange = r => _messageApi?.Info($"Time Range: {r.Start} ~ {r.End}")
                });

                _colorPicker = Track(new AntColorPicker
                {
                    OverlayManager = _overlays,
                    ViewportRect = new LayoutRect(0f, 0f, _viewportWidth, _viewportHeight),
                    DefaultValue = _primaryColor,
                    ShowText = true,
                    AllowClear = true,
                    Size = AntControlSize.Small,
                    OnChange = (color, hex) => _messageApi?.Info($"Picked color {hex}")
                });

                _backendSelect = Track(new AntSelect<string>
                {
                    OverlayManager = _overlays,
                    ViewportRect = new LayoutRect(0f, 0f, _viewportWidth, _viewportHeight),
                    Size = AntControlSize.Small,
                    ShowSearch = true,
                    Options =
                    [
                        new AntSelectOption<string>("vulkan", "Vulkan Impeller"),
                        new AntSelectOption<string>("metal", "Metal Impeller"),
                        new AntSelectOption<string>("skwasm", "Skwasm WASM")
                    ],
                    Value = "vulkan"
                });

                _cascader = Track(new AntCascader
                {
                    OverlayManager = _overlays,
                    ViewportRect = new LayoutRect(0f, 0f, _viewportWidth, _viewportHeight),
                    Placeholder = "Select region...",
                    Options =
                    [
                        new AntCascaderOption("asia", "Asia",
                        [
                            new AntCascaderOption("cn", "China",
                            [
                                new AntCascaderOption("hangzhou", "Hangzhou"),
                                new AntCascaderOption("shanghai", "Shanghai")
                            ]),
                            new AntCascaderOption("jp", "Japan",
                            [
                                new AntCascaderOption("tokyo", "Tokyo")
                            ])
                        ]),
                        new AntCascaderOption("eu", "Europe",
                        [
                            new AntCascaderOption("de", "Germany", [new AntCascaderOption("berlin", "Berlin")])
                        ])
                    ],
                    SelectedPath = ["asia", "cn", "hangzhou"],
                    OnChange = path => _messageApi?.Info($"Cascader: {string.Join(" / ", path)}")
                });

                _treeSelect = Track(new AntTreeSelect
                {
                    OverlayManager = _overlays,
                    ViewportRect = new LayoutRect(0f, 0f, _viewportWidth, _viewportHeight),
                    TreeCheckable = true,
                    TreeDefaultExpandAll = true,
                    Placeholder = "Select modules...",
                    TreeData =
                    [
                        new AntTreeNode("core", "WowUI Core",
                        [
                            new AntTreeNode("arena", "NodeArena"),
                            new AntTreeNode("signals", "Reactive Signals")
                        ]),
                        new AntTreeNode("antd", "WowUI.AntDesign",
                        [
                            new AntTreeNode("tokens", "57 Design Tokens"),
                            new AntTreeNode("vectors", "86 Vector Icons")
                        ])
                    ],
                    SelectedKeys = ["arena", "tokens"]
                });

                var stack = Track(new AntSpace
                {
                    Direction = AntSpaceDirection.Vertical,
                    Size = AntSpaceSize.Middle,
                    Children =
                    [
                        Track(new AntSpace
                        {
                            Size = AntSpaceSize.Middle,
                            Align = AntSpaceAlign.Center,
                            Wrap = true,
                            Children = [_datePicker, _dateTimePicker, _rangePicker, _timePicker, _timeRangePicker, _colorPicker]
                        }),
                        Track(new AntSpace
                        {
                            Size = AntSpaceSize.Middle,
                            Align = AntSpaceAlign.Center,
                            Wrap = true,
                            Children = [_backendSelect, _cascader, _treeSelect]
                        })
                    ]
                });
                stack.Mount(ctx.Arena, parent, before);
            }
        });
        pickersCard.Mount(_arena, host);

        // Row 3: Transfer & Upload / Upload.Dragger
        var row3 = Track(new AntRow
        {
            GutterHorizontal = 14f,
            Wrap = false,
            Children =
            [
                Track(new AntCol
                {
                    Span = 13,
                    Children =
                    [
                        Track(new AntCard
                        {
                            Title = "Transfer · Dual-List Shuttle",
                            Bordered = true,
                            Size = AntCardSize.Small,
                            DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
                            {
                                _transfer = Track(new AntTransfer
                                {
                                    SourceTitle = "Available",
                                    TargetTitle = "Enabled",
                                    DataSource =
                                    [
                                        new AntTransferItem("vulkan", "Vulkan Impeller"),
                                        new AntTransferItem("aot", "Native AOT"),
                                        new AntTransferItem("tokens", "AntD 57 Tokens"),
                                        new AntTransferItem("signals", "Signal Graph"),
                                        new AntTransferItem("virtual", "VirtualListHost")
                                    ],
                                    TargetKeys = ["vulkan", "aot"],
                                    OnChange = (keys, dir, moved) => _messageApi?.Info($"Moved {moved.Count} item(s) {dir}")
                                });
                                _transfer.Mount(ctx.Arena, parent, before);
                            }
                        })
                    ]
                }),
                Track(new AntCol
                {
                    Span = 11,
                    Children =
                    [
                        Track(new AntCard
                        {
                            Title = "Upload & Upload.Dragger",
                            Bordered = true,
                            Size = AntCardSize.Small,
                            Extra = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
                            {
                                var addFileCounter = 1;
                                Track(new AntButton
                                {
                                    Text = "+ Add Sample File",
                                    Type = AntButtonType.Link,
                                    Size = AntButtonSize.Small,
                                    Animations = _animations,
                                    OnClick = () =>
                                    {
                                        var idx = addFileCounter++;
                                        _upload?.AddFile(new AntUploadFile($"u-{idx}", $"theme-bundle-{idx}.json", 2048));
                                        _messageApi?.Success($"Uploaded theme-bundle-{idx}.json");
                                    }
                                }).Mount(ctx.Arena, parent, before);
                            },
                            DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
                            {
                                _upload = Track(new AntUpload
                                {
                                    Multiple = true,
                                    FileList =
                                    [
                                        new AntUploadFile("f1", "wowui-tokens.json", 4096, AntUploadFileStatus.Done, 100f),
                                        new AntUploadFile("f2", "impeller-shader.vk", 18432, AntUploadFileStatus.Done, 100f)
                                    ]
                                });

                                _uploadDragger = Track(new AntUploadDragger
                                {
                                    Title = "Click or drag files to upload",
                                    Hint = "Supports single or bulk upload with progress & remove callbacks."
                                });

                                var stack = Track(new AntSpace
                                {
                                    Direction = AntSpaceDirection.Vertical,
                                    Size = AntSpaceSize.Small,
                                    Children = [_upload, _uploadDragger]
                                });
                                stack.Mount(ctx.Arena, parent, before);
                            }
                        })
                    ]
                })
            ]
        });
        row3.Mount(_arena, host);
    }
}
