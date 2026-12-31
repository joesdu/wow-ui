using System.Globalization;
using WowUI.ArcDesign;
using WowUI.Style;

namespace WowUI.Demo.ArcGallery;

public static partial class ArcComponentCatalog
{
    private static void AddCoreControlEntries(List<ArcCatalogEntry> list)
    {
        // ═══════════════════════════════════════════════════════════════════════
        // 1. BUTTONS, ICONS & THEME (13 = 1 Icon + 1 Theme + 11 Buttons)
        // ═══════════════════════════════════════════════════════════════════════
        list.Add(new("ArcIcon", typeof(ArcIcon), ArcGalleryPage.Buttons, "Icons",
            "GPU vector Lucide icon glyph set (24px).", false,
            _ => new ArcDemoGroup(
            [
                new ArcIcon { Name = ArcIconName.Sparkles, Size = 22f },
                new ArcIcon { Name = ArcIconName.Zap, Size = 22f },
                new ArcIcon { Name = ArcIconName.ShieldCheck, Size = 22f },
                new ArcIcon { Name = ArcIconName.ChartBar, Size = 22f },
                new ArcIcon { Name = ArcIconName.Brain, Size = 22f },
                new ArcIcon { Name = ArcIconName.Cpu, Size = 22f }
            ], horizontal: true, gap: 12f)));

        list.Add(new("ArcThemeProvider", typeof(ArcThemeProvider), ArcGalleryPage.Buttons, "Theme",
            "Scoped nested theme override provider (Violet accent).", false,
            ctx => new ArcThemeProvider
            {
                Appearance = ctx.Config.CurrentConfig.Appearance,
                Accent = ArcAccentPreset.Violet,
                Density = ctx.Config.CurrentConfig.Density,
                Children =
                [
                    new ArcButton
                    {
                        Text = "Nested Violet Scope",
                        Variant = ArcButtonVariant.Primary,
                        Icon = ArcIconName.Sparkles,
                        OnClick = () => ctx.LogInteraction("ArcThemeProvider child clicked")
                    }
                ]
            }));

        list.Add(new("ArcButton", typeof(ArcButton), ArcGalleryPage.Buttons, "Buttons",
            "Primary, Secondary, Outline, Ghost & Danger button variants.", false,
            ctx => new ArcDemoGroup(
            [
                new ArcButton { Text = "Primary", Variant = ArcButtonVariant.Primary, Icon = ArcIconName.Check, OnClick = () => ctx.LogInteraction("ArcButton: Primary") },
                new ArcButton { Text = "Secondary", Variant = ArcButtonVariant.Secondary, OnClick = () => ctx.LogInteraction("ArcButton: Secondary") },
                new ArcButton { Text = "Outline", Variant = ArcButtonVariant.Outline, OnClick = () => ctx.LogInteraction("ArcButton: Outline") },
                new ArcButton { Text = "Danger", Variant = ArcButtonVariant.Danger, Icon = ArcIconName.Trash2, OnClick = () => ctx.LogInteraction("ArcButton: Danger") }
            ], horizontal: true)));

        list.Add(new("ArcActionButton", typeof(ArcActionButton), ArcGalleryPage.Buttons, "Buttons",
            "Compact toolbar icon/label action button with active toggle.", false,
            ctx =>
            {
                ArcActionButton? btn = null;
                btn = new ArcActionButton
                {
                    Icon = ArcIconName.Star,
                    Label = "Bookmark",
                    Variant = ArcButtonVariant.Outline,
                    OnClick = () =>
                    {
                        btn!.Active = !btn.Active;
                        ctx.LogInteraction($"ArcActionButton active={btn.Active}");
                    }
                };
                return btn;
            }));

        list.Add(new("ArcActionSwap", typeof(ArcActionSwap), ArcGalleryPage.Buttons, "Buttons",
            "Two-state Play/Pause swap toggle button.", false,
            ctx => new ArcActionSwap
            {
                PrimaryIcon = ArcIconName.Play,
                AlternateIcon = ArcIconName.Pause,
                PrimaryLabel = "Run",
                AlternateLabel = "Pause",
                Variant = ArcButtonVariant.Outline,
                OnToggle = v => ctx.LogInteraction($"ArcActionSwap swapped={v}")
            }));

        list.Add(new("ArcButtonGroup", typeof(ArcButtonGroup), ArcGalleryPage.Buttons, "Buttons",
            "Attached horizontal button group.", false,
            ctx => new ArcButtonGroup
            {
                Attached = true,
                Children =
                [
                    new ArcButton { Text = "Left", OnClick = () => ctx.LogInteraction("ArcButtonGroup: Left") },
                    new ArcButton { Text = "Center", OnClick = () => ctx.LogInteraction("ArcButtonGroup: Center") },
                    new ArcButton { Text = "Right", OnClick = () => ctx.LogInteraction("ArcButtonGroup: Right") }
                ]
            }));

        list.Add(new("ArcConfirmMorph", typeof(ArcConfirmMorph), ArcGalleryPage.Buttons, "Buttons",
            "Two-step inline delete confirmation morph.", false,
            ctx => new ArcConfirmMorph
            {
                PromptText = "Delete Item",
                ConfirmText = "Confirm?",
                CancelText = "Cancel",
                Danger = true,
                OnConfirm = () => ctx.LogInteraction("ArcConfirmMorph confirmed"),
                OnCancel = () => ctx.LogInteraction("ArcConfirmMorph canceled")
            }));

        list.Add(new("ArcCopyButton", typeof(ArcCopyButton), ArcGalleryPage.Buttons, "Buttons",
            "One-click clipboard copy button with timed Copied badge.", false,
            ctx => new ArcCopyButton
            {
                TextToCopy = "dotnet add package WowUI.ArcDesign",
                Label = "Copy CLI",
                CopiedLabel = "Copied!",
                Clipboard = ctx.Clipboard,
                OnCopied = txt => ctx.LogInteraction($"ArcCopyButton copied '{txt}'")
            }));

        list.Add(new("ArcExpandingButtonGroup", typeof(ArcExpandingButtonGroup), ArcGalleryPage.Buttons, "Buttons",
            "Expandable action fan-out button group.", false,
            ctx => new ArcExpandingButtonGroup
            {
                TriggerLabel = "Quick Actions",
                Items =
                [
                    new("new", "New", ArcIconName.Plus),
                    new("share", "Share", ArcIconName.Share2),
                    new("export", "Export", ArcIconName.Download)
                ],
                OnExpandedChange = e => ctx.LogInteraction($"ArcExpandingButtonGroup expanded={e}"),
                OnItemClick = item => ctx.LogInteraction($"ArcExpandingButtonGroup: {item.Label}")
            }));

        list.Add(new("ArcFloatingButtonGroup", typeof(ArcFloatingButtonGroup), ArcGalleryPage.Buttons, "Buttons",
            "Floating FAB speed-dial menu button.", false,
            ctx => new ArcFloatingButtonGroup
            {
                Items =
                [
                    new("note", "New Note", ArcIconName.FileText),
                    new("upload", "Upload", ArcIconName.CloudUpload),
                    new("ai", "Ask AI", ArcIconName.Sparkles)
                ],
                OnExpandedChange = e => ctx.LogInteraction($"ArcFloatingButtonGroup expanded={e}"),
                OnItemClick = item => ctx.LogInteraction($"ArcFloatingButtonGroup: {item.Label}")
            }));

        list.Add(new("ArcIconMorph", typeof(ArcIconMorph), ArcGalleryPage.Buttons, "Buttons",
            "Morphing Menu <-> Close icon toggle button.", false,
            ctx => new ArcIconMorph
            {
                FromIcon = ArcIconName.Menu,
                ToIcon = ArcIconName.X,
                Variant = ArcButtonVariant.Outline,
                OnToggle = v => ctx.LogInteraction($"ArcIconMorph active={v}")
            }));

        list.Add(new("ArcSplitButton", typeof(ArcSplitButton), ArcGalleryPage.Buttons, "Buttons",
            "Primary action + anchored dropdown menu portal.", false,
            ctx => new ArcSplitButton
            {
                Text = "Deploy",
                PrimaryIcon = ArcIconName.Zap,
                Variant = ArcButtonVariant.Primary,
                OverlayManager = ctx.Overlays,
                MenuItems =
                [
                    new("prod", "Deploy Production", ArcIconName.Globe),
                    new("stage", "Deploy Staging", ArcIconName.Layers),
                    new("rollback", "Rollback Release", ArcIconName.Undo2)
                ],
                OnPrimaryClick = () => ctx.LogInteraction("ArcSplitButton: Primary Deploy"),
                OnMenuItemClick = item => ctx.LogInteraction($"ArcSplitButton menu: {item.Label}")
            }));

        list.Add(new("ArcThemeSwitcher", typeof(ArcThemeSwitcher), ArcGalleryPage.Buttons, "Buttons",
            "Live Light/Dark, Compact density & Accent switcher control.", false,
            ctx => new ArcThemeSwitcher
            {
                TargetConfig = ctx.Config,
                ShowCompactToggle = true,
                ShowAccentCycle = true,
                OnAppearanceChanged = cfg => ctx.LogInteraction($"ArcThemeSwitcher -> {cfg.Appearance}/{cfg.Density}/{cfg.Accent}")
            }));

        // ═══════════════════════════════════════════════════════════════════════
        // 2. TOGGLES & SLIDERS (14 = 9 Toggles + 5 Sliders)
        // ═══════════════════════════════════════════════════════════════════════
        list.Add(new("ArcBillingToggle", typeof(ArcBillingToggle), ArcGalleryPage.Toggles, "Toggles",
            "Monthly / Annual billing switch with savings pill.", false,
            ctx => new ArcBillingToggle
            {
                IsAnnual = true,
                BadgeText = "Save 20%",
                OnChange = annual => ctx.LogInteraction($"ArcBillingToggle annual={annual}")
            }));

        list.Add(new("ArcCheckbox", typeof(ArcCheckbox), ArcGalleryPage.Toggles, "Toggles",
            "Checkbox with label, description and indeterminate support.", false,
            ctx => new ArcCheckbox
            {
                Checked = true,
                Label = "Enable Native AOT trimming",
                Description = "Zero runtime reflection across all 276 components",
                OnChange = c => ctx.LogInteraction($"ArcCheckbox checked={c}")
            }));

        list.Add(new("ArcEnumSelector", typeof(ArcEnumSelector<>), ArcGalleryPage.Toggles, "Toggles",
            "Zero-reflection generic enum selector bound to ArcDensity.", false,
            ctx => new ArcEnumSelector<ArcDensity>
            {
                Value = ctx.Config.CurrentConfig.Density,
                OnChange = v => ctx.LogInteraction($"ArcEnumSelector -> {v}")
            }));

        list.Add(new("ArcRadioCards", typeof(ArcRadioCards<>), ArcGalleryPage.Toggles, "Toggles",
            "Rich selectable card options with titles and descriptions.", false,
            ctx => new ArcRadioCards<string>
            {
                Columns = 2,
                Value = "impeller",
                Options =
                [
                    new("impeller", "NImpeller GPU", "Vulkan / Metal native pipeline"),
                    new("skwasm", "Skwasm Web", "WebAssembly Skia backend")
                ],
                OnChange = v => ctx.LogInteraction($"ArcRadioCards -> {v}")
            }));

        list.Add(new("ArcRadioGroup", typeof(ArcRadioGroup<>), ArcGalleryPage.Toggles, "Toggles",
            "Accessible single-selection radio group.", false,
            ctx => new ArcRadioGroup<string>
            {
                Orientation = ArcOrientation.Horizontal,
                Value = "antd",
                Options =
                [
                    new("antd", "AntD 6px"),
                    new("compact", "Compact 4px"),
                    new("square", "Square 0px")
                ],
                OnChange = v => ctx.LogInteraction($"ArcRadioGroup -> {v}")
            }));

        list.Add(new("ArcRating", typeof(ArcRating), ArcGalleryPage.Toggles, "Toggles",
            "Interactive star rating with half-star hover preview.", false,
            ctx => new ArcRating
            {
                Value = 4.5f,
                AllowHalf = true,
                OnChange = v => ctx.LogInteraction($"ArcRating -> {v:0.#}/5")
            }));

        list.Add(new("ArcSegmentedControl", typeof(ArcSegmentedControl), ArcGalleryPage.Toggles, "Toggles",
            "Crisp segmented option bar with keyboard navigation.", false,
            ctx => new ArcSegmentedControl
            {
                SelectedIndex = 1,
                Options =
                [
                    new("day", "Day"),
                    new("week", "Week"),
                    new("month", "Month")
                ],
                OnChange = v => ctx.LogInteraction($"ArcSegmentedControl -> {v}")
            }));

        list.Add(new("ArcSwitch", typeof(ArcSwitch), ArcGalleryPage.Toggles, "Toggles",
            "Animated pill switch with compositor TranslateX thumb.", false,
            ctx => new ArcSwitch
            {
                Checked = true,
                Label = "Hardware GPU Acceleration",
                Description = "Vulkan Impeller pipelined presentation",
                OnChange = v => ctx.LogInteraction($"ArcSwitch checked={v}")
            }));

        list.Add(new("ArcToggleGroup", typeof(ArcToggleGroup), ArcGalleryPage.Toggles, "Toggles",
            "Multi-select formatting toggle toolbar.", false,
            ctx => new ArcToggleGroup
            {
                Multiple = true,
                SelectedKeys = ["bold", "code"],
                Items =
                [
                    new("bold", "B", ArcIconName.Bold),
                    new("italic", "I", ArcIconName.Italic),
                    new("code", "Code", ArcIconName.Code)
                ],
                OnSelectionChange = keys => ctx.LogInteraction($"ArcToggleGroup -> [{string.Join(",", keys)}]")
            }));

        list.Add(new("ArcSlider", typeof(ArcSlider), ArcGalleryPage.Toggles, "Sliders",
            "Precision drag & keyboard slider with live value readout.", false,
            ctx => new ArcSlider
            {
                Value = 68.0,
                ShowValue = true,
                OnChange = v => ctx.LogInteraction($"ArcSlider -> {v:0}")
            }));

        list.Add(new("ArcElasticSlider", typeof(ArcElasticSlider), ArcGalleryPage.Toggles, "Sliders",
            "Tactile elastic overscroll slider.", false,
            ctx => new ArcElasticSlider
            {
                Value = 42.0,
                OnChange = v => ctx.LogInteraction($"ArcElasticSlider -> {v:0.#}")
            }));

        list.Add(new("ArcLensRange", typeof(ArcLensRange), ArcGalleryPage.Toggles, "Sliders",
            "Dual-thumb range lens selector.", false,
            ctx => new ArcLensRange
            {
                Start = 20.0,
                End = 78.0,
                OnRangeChange = (s, e) => ctx.LogInteraction($"ArcLensRange -> [{s:0}, {e:0}]")
            }));

        list.Add(new("ArcRangeHistogramSlider", typeof(ArcRangeHistogramSlider), ArcGalleryPage.Toggles, "Sliders",
            "Distribution histogram with dual range thumbs.", false,
            ctx => new ArcRangeHistogramSlider
            {
                Buckets = [6, 14, 24, 38, 45, 32, 20, 15, 9, 4],
                Start = 20.0,
                End = 75.0,
                OnRangeChange = (s, e) => ctx.LogInteraction($"ArcRangeHistogramSlider -> [{s:0}, {e:0}]")
            }));

        list.Add(new("ArcRulerSlider", typeof(ArcRulerSlider), ArcGalleryPage.Toggles, "Sliders",
            "Calibrated tick-mark ruler slider.", false,
            ctx => new ArcRulerSlider
            {
                Value = 36.0,
                Unit = "px",
                OnChange = v => ctx.LogInteraction($"ArcRulerSlider -> {v:0.#}px")
            }));

        // ═══════════════════════════════════════════════════════════════════════
        // 3. INPUTS & FORMS (20 = 9 TextFields + 9 SpecialInputs + 2 Forms)
        // ═══════════════════════════════════════════════════════════════════════
        list.Add(new("ArcInput", typeof(ArcInput), ArcGalleryPage.Inputs, "TextFields",
            "Single-line text field with prefix icon and clear button.", false,
            ctx => new ArcInput
            {
                Value = "WowUI.ArcDesign",
                Placeholder = "Type here...",
                AllowClear = true,
                PrefixIcon = ArcIconName.Sparkles,
                OnChange = v => ctx.LogInteraction($"ArcInput -> '{v}'")
            }));

        list.Add(new("ArcTextarea", typeof(ArcTextarea), ArcGalleryPage.Inputs, "TextFields",
            "Multiline text area with live character counter.", false,
            ctx => new ArcTextarea
            {
                Value = "Native GPU declarative UI built with .NET 11 and Native AOT.",
                Rows = 3,
                MaxLength = 200,
                ShowCount = true,
                OnChange = v => ctx.LogInteraction($"ArcTextarea len={v.Length}")
            }));

        list.Add(new("ArcPasswordField", typeof(ArcPasswordField), ArcGalleryPage.Inputs, "TextFields",
            "Masked password input with visibility toggle.", false,
            ctx => new ArcPasswordField
            {
                Value = "ArcDesign#2026",
                Placeholder = "Enter password",
                OnVisibleChange = vis => ctx.LogInteraction($"ArcPasswordField visible={vis}")
            }));

        list.Add(new("ArcPasswordStrength", typeof(ArcPasswordStrength), ArcGalleryPage.Inputs, "TextFields",
            "Live entropy meter and password rule checklist.", false,
            _ => new ArcPasswordStrength { Password = "ArcDesign#2026", ShowRules = true }));

        list.Add(new("ArcSearchBox", typeof(ArcSearchBox), ArcGalleryPage.Inputs, "TextFields",
            "Search box with Ctrl+K hint chip and submit action.", false,
            ctx => new ArcSearchBox
            {
                Placeholder = "Search components...",
                ShortcutHint = "Ctrl+K",
                OnSearch = q => ctx.LogInteraction($"ArcSearchBox search='{q}'")
            }));

        list.Add(new("ArcSearchField", typeof(ArcSearchField), ArcGalleryPage.Inputs, "TextFields",
            "Scoped search field with category pill and submit button.", false,
            ctx => new ArcSearchField
            {
                Placeholder = "Filter docs...",
                Scopes = ["All", "Charts", "AI", "Mobile"],
                ScopeLabel = "All",
                OnSearch = q => ctx.LogInteraction($"ArcSearchField -> '{q}'"),
                OnScopeChange = s => ctx.LogInteraction($"ArcSearchField scope={s}")
            }));

        list.Add(new("ArcExpandingSearch", typeof(ArcExpandingSearch), ArcGalleryPage.Inputs, "TextFields",
            "Icon button that expands into an inline search input.", false,
            ctx => new ArcExpandingSearch
            {
                Placeholder = "Quick filter...",
                OnExpandedChange = e => ctx.LogInteraction($"ArcExpandingSearch expanded={e}"),
                OnSearch = q => ctx.LogInteraction($"ArcExpandingSearch -> '{q}'")
            }));

        list.Add(new("ArcInlineEdit", typeof(ArcInlineEdit), ArcGalleryPage.Inputs, "TextFields",
            "Click-to-edit inline text heading with Save/Cancel.", false,
            ctx => new ArcInlineEdit
            {
                Value = "Release v1.0 Milestone",
                OnCommit = v => ctx.LogInteraction($"ArcInlineEdit committed '{v}'")
            }));

        list.Add(new("ArcLazyValueField", typeof(ArcLazyValueField), ArcGalleryPage.Inputs, "TextFields",
            "Deferred-commit text field with Draft badge, Revert & Save.", false,
            ctx => new ArcLazyValueField
            {
                Value = "api.wowui.dev",
                Placeholder = "Endpoint URL",
                OnCommit = v => ctx.LogInteraction($"ArcLazyValueField saved '{v}'")
            }));

        list.Add(new("ArcNumberField", typeof(ArcNumberField), ArcGalleryPage.Inputs, "SpecialInputs",
            "Numeric stepper input with min/max bounds and precision.", false,
            ctx => new ArcNumberField
            {
                Value = 42m,
                Min = 0m,
                Max = 100m,
                Step = 2m,
                OnChange = v => ctx.LogInteraction($"ArcNumberField -> {v}")
            }));

        list.Add(new("ArcMoneyInput", typeof(ArcMoneyInput), ArcGalleryPage.Inputs, "SpecialInputs",
            "Formatted currency amount field.", false,
            ctx => new ArcMoneyInput
            {
                Amount = 199.95m,
                CurrencyCode = "USD",
                CurrencySymbol = "$",
                OnChange = v => ctx.LogInteraction($"ArcMoneyInput -> ${v:0.00}")
            }));

        list.Add(new("ArcPhoneInput", typeof(ArcPhoneInput), ArcGalleryPage.Inputs, "SpecialInputs",
            "International dial-code dropdown + phone number field.", false,
            ctx => new ArcPhoneInput
            {
                DialCode = "+1",
                Number = "555-0194",
                OnDialCodeChange = c => ctx.LogInteraction($"ArcPhoneInput dial={c}"),
                OnChange = n => ctx.LogInteraction($"ArcPhoneInput -> {n}")
            }));

        list.Add(new("ArcScrubInput", typeof(ArcScrubInput), ArcGalleryPage.Inputs, "SpecialInputs",
            "Drag-scrub numeric parameter input.", false,
            ctx => new ArcScrubInput
            {
                Label = "Radius",
                Unit = "px",
                Value = 6.0,
                Min = 0.0,
                Max = 32.0,
                Step = 1.0,
                OnChange = v => ctx.LogInteraction($"ArcScrubInput -> {v:0.#}px")
            }));

        list.Add(new("ArcTagInput", typeof(ArcTagInput), ArcGalleryPage.Inputs, "SpecialInputs",
            "Multi-tag token field (Enter/Comma to add, Backspace to remove).", false,
            ctx => new ArcTagInput
            {
                Tags = ["wowui", "native-aot", "vulkan"],
                MaxTags = 6,
                OnTagsChange = tags => ctx.LogInteraction($"ArcTagInput count={tags.Count}")
            }));

        list.Add(new("ArcMentionInput", typeof(ArcMentionInput), ArcGalleryPage.Inputs, "SpecialInputs",
            "Mention autocomplete field (type @ to open suggestions).", false,
            ctx => new ArcMentionInput
            {
                Value = "Reviewing with ",
                Suggestions =
                [
                    new("ada", "Ada Lovelace", "Architecture"),
                    new("grace", "Grace Hopper", "Compiler"),
                    new("alan", "Alan Turing", "Runtime")
                ],
                OnMentionSelect = m => ctx.LogInteraction($"ArcMentionInput -> @{m.Label}")
            }));

        list.Add(new("ArcShortcutRecorder", typeof(ArcShortcutRecorder), ArcGalleryPage.Inputs, "SpecialInputs",
            "Interactive hotkey recorder (click to capture key combo).", false,
            ctx => new ArcShortcutRecorder
            {
                Shortcut = "Ctrl+Shift+P",
                OnChange = s => ctx.LogInteraction($"ArcShortcutRecorder -> '{s}'")
            }));

        list.Add(new("ArcTokenTextEditor", typeof(ArcTokenTextEditor), ArcGalleryPage.Inputs, "SpecialInputs",
            "Inline {{variable}} pill token text editor.", false,
            ctx => new ArcTokenTextEditor
            {
                Text = "Deploy {{service}} to {{region}} with {{replicas}} pods",
                OnTextChange = t => ctx.LogInteraction($"ArcTokenTextEditor len={t.Length}")
            }));

        list.Add(new("ArcOnScreenKeyboard", typeof(ArcOnScreenKeyboard), ArcGalleryPage.Inputs, "SpecialInputs",
            "Touch-friendly virtual keyboard with Shift & Backspace.", true,
            ctx => new ArcOnScreenKeyboard
            {
                OnKeyPress = k => ctx.LogInteraction($"ArcOnScreenKeyboard key='{k}'"),
                OnEnter = () => ctx.LogInteraction("ArcOnScreenKeyboard Enter")
            }));

        list.Add(new("ArcForm", typeof(ArcForm), ArcGalleryPage.Inputs, "Forms",
            "Form container with validation controller and submit handling.", false,
            ctx =>
            {
                var email = new ArcInput { Value = "dev@wowui.io", Placeholder = "Email" };
                var item = new ArcFormItem<string>
                {
                    Label = "Work Email",
                    Name = "email",
                    Required = true,
                    Control = email,
                    ValueGetter = () => email.Value,
                    ValueSetter = v => email.Value = v ?? string.Empty
                };
                var form = new ArcForm
                {
                    OnSubmit = () => ctx.LogInteraction("ArcForm submitted OK")
                };
                form.Children =
                [
                    item,
                    new ArcButton { Text = "Validate & Submit", Variant = ArcButtonVariant.Primary, Size = ArcControlSize.Small, OnClick = () => form.Submit() }
                ];
                return form;
            }));

        list.Add(new("ArcFormItem", typeof(ArcFormItem<>), ArcGalleryPage.Inputs, "Forms",
            "Standalone validated form field wrapper with status/help text.", false,
            ctx => new ArcFormItem<string>
            {
                Label = "Project Slug",
                Name = "slug",
                Required = true,
                HelpText = "Lowercase letters and hyphens only.",
                Status = ArcStatus.Success,
                Control = new ArcInput { Value = "wowui-arcdesign", OnChange = v => ctx.LogInteraction($"ArcFormItem -> '{v}'") }
            }));

        list.Add(new("ArcFormSchemaRenderer", typeof(ArcFormSchemaRenderer), ArcGalleryPage.Inputs, "Forms",
            "JSON Schema-driven dynamic form with conditional Visible/Enabled/Required/ReadOnly rules.", true,
            ctx => new ArcFormSchemaRenderer
            {
                ShowActions = true,
                OverlayManager = ctx.Overlays,
                Schema = new ArcFormSchema
                {
                    Id = "vendor-onboarding",
                    Title = "Vendor Onboarding Schema",
                    Columns = 2,
                    Fields =
                    [
                        new() { Key = "vendorName", Label = "Vendor Name", FieldType = ArcFormSchemaFieldType.Text, DefaultValue = "Apex Precision", Required = true, ColSpan = 1 },
                        new()
                        {
                            Key = "tier",
                            Label = "Account Tier",
                            FieldType = ArcFormSchemaFieldType.Enum,
                            DefaultValue = "Enterprise",
                            ColSpan = 1,
                            Options = [new("Standard", "Standard"), new("Enterprise", "Enterprise")]
                        },
                        new()
                        {
                            Key = "creditLimit",
                            Label = "Credit Limit",
                            FieldType = ArcFormSchemaFieldType.Money,
                            DefaultValue = "50000",
                            ColSpan = 1,
                            Conditions =
                            [
                                new()
                                {
                                    Action = ArcFormConditionAction.Visible,
                                    ValueWhenMatched = true,
                                    Condition = new()
                                    {
                                        Logic = ArcFormConditionLogic.And,
                                        Clauses = [new() { SourceFieldKey = "tier", Operator = ArcFormConditionOperator.Equals, CompareValue = "Enterprise" }]
                                    }
                                }
                            ]
                        },
                        new() { Key = "effectiveDate", Label = "Effective Date", FieldType = ArcFormSchemaFieldType.Date, DefaultValue = "2026-12-31", ColSpan = 1 }
                    ]
                },
                OnSubmitValues = vals => ctx.LogInteraction($"ArcFormSchemaRenderer submitted ({vals.Count} fields)")
            }));

        list.Add(new("ArcFormDesigner", typeof(ArcFormDesigner), ArcGalleryPage.Inputs, "Forms",
            "Visual FormSchema designer with palette, grid span canvas, rules inspector, Undo/Redo & live preview.", true,
            ctx => new ArcFormDesigner
            {
                OverlayManager = ctx.Overlays,
                OnSchemaChanged = s => ctx.LogInteraction($"ArcFormDesigner -> {s.Fields.Count} fields")
            }));

        list.Add(new("ArcRecordEditor", typeof(ArcRecordEditor), ArcGalleryPage.Inputs, "Forms",
            "Master-detail ERP record editor with Add/Edit/View modes, dirty tracking, totals & async save.", true,
            ctx =>
            {
                var editor = new ArcRecordEditor
                {
                    Title = "Purchase Order Editor",
                    Mode = ArcRecordEditMode.Edit,
                    Compact = ctx.IsCompact,
                    OverlayManager = ctx.Overlays,
                    HeaderSchema = new ArcFormSchema
                    {
                        Id = "po-header",
                        Columns = 2,
                        Fields =
                        [
                            new() { Key = "poNo", Label = "PO Number", FieldType = ArcFormSchemaFieldType.Text, Required = true },
                            new() { Key = "vendor", Label = "Vendor", FieldType = ArcFormSchemaFieldType.Text, Required = true }
                        ]
                    },
                    DetailColumns =
                    [
                        new("sku", "SKU", 120f) { ValidationRules = [ArcDataGridRules.Required()] },
                        new("qty", "Qty", 80f, Numeric: true, Align: ArcDataGridColumnAlign.Right) { DataType = ArcDataGridColumnDataType.WholeNumber, DefaultValue = 1 },
                        new("amount", "Amount", 110f, Numeric: true, Align: ArcDataGridColumnAlign.Right) { DataType = ArcDataGridColumnDataType.Currency, DefaultValue = 0m }
                    ],
                    DetailAggregations =
                    [
                        new("sku", "Lines", ArcRecordAggregationKind.Count),
                        new("qty", "Total Qty", ArcRecordAggregationKind.Sum, DecimalPlaces: 0),
                        new("amount", "Grand Total", ArcRecordAggregationKind.Sum, DecimalPlaces: 2, Prefix: "$")
                    ],
                    OnSaveAsync = (req, _) =>
                    {
                        ctx.LogInteraction($"ArcRecordEditor saved #{req.Document.RecordId} ({req.Document.DetailRows.Count} lines)");
                        return Task.FromResult(ArcRecordSaveResult.Ok());
                    }
                };

                editor.LoadDocument(new ArcRecordDocument
                {
                    RecordId = "PO-2026-089",
                    HeaderFields = new Dictionary<string, string> { ["poNo"] = "PO-2026-089", ["vendor"] = "Apex Precision Metals" },
                    DetailRows =
                    [
                        new("l1", new Dictionary<string, string> { ["sku"] = "CNC-401", ["qty"] = "10", ["amount"] = "1250.00" }),
                        new("l2", new Dictionary<string, string> { ["sku"] = "WAF-108", ["qty"] = "5", ["amount"] = "840.50" })
                    ]
                });
                return editor;
            }));

        list.Add(new("ArcBarcodeScannerInput", typeof(ArcBarcodeScannerInput), ArcGalleryPage.Inputs, "TextFields",
            "Keyboard-wedge barcode scanner & pluggable camera scanner input preserving normal typing.", false,
            ctx => new ArcBarcodeScannerInput
            {
                Placeholder = "Scan barcode gun or type SKU...",
                OnScanCompleted = rec => ctx.LogInteraction($"ArcBarcodeScannerInput scanned '{rec.Payload}' ({rec.Source})"),
                OnScanRejected = err => ctx.LogInteraction($"ArcBarcodeScannerInput rejected: {err}")
            }));

        // ═══════════════════════════════════════════════════════════════════════
        // 4. SELECTS & PICKERS (16 = 10 Selects + 6 Pickers)
        // ═══════════════════════════════════════════════════════════════════════
        list.Add(new("ArcSelect", typeof(ArcSelect<>), ArcGalleryPage.Selects, "Selects",
            "Searchable portal dropdown select with icons & clear action.", false,
            ctx => new ArcSelect<string>
            {
                Value = "vulkan",
                Searchable = true,
                AllowClear = true,
                OverlayManager = ctx.Overlays,
                Options =
                [
                    new("vulkan", "Vulkan Impeller", "Hardware desktop GPU", ArcIconName.Cpu),
                    new("metal", "Metal Impeller", "macOS / iOS GPU", ArcIconName.Sparkles),
                    new("skwasm", "Skwasm Web", "WebAssembly canvas", ArcIconName.Globe)
                ],
                OnChange = v => ctx.LogInteraction($"ArcSelect -> {v ?? "null"}")
            }));

        list.Add(new("ArcLookup", typeof(ArcLookup), ArcGalleryPage.Selects, "Selects",
            "Multi-column F7 ERP lookup selector with async pagination, tabs & cascading filters.", false,
            ctx => new ArcLookup
            {
                Value = "sup-01",
                AllowClear = true,
                PageSize = 4,
                OverlayManager = ctx.Overlays,
                QuickCreateText = "New Supplier",
                Columns =
                [
                    new("code", "Code", 88f),
                    new("name", "Supplier", 168f),
                    new("region", "Region", 96f)
                ],
                Items =
                [
                    new("sup-01", "SUP-001", "Apex Precision Metals", "APM", "Tier-1 CNC vendor", new Dictionary<string, string> { ["region"] = "East" }, isFavorite: true),
                    new("sup-02", "SUP-002", "Northstar Silicon Wafer", "NSW", "Semiconductor substrates", new Dictionary<string, string> { ["region"] = "North" }),
                    new("sup-03", "SUP-003", "Veridian Logistics Co.", "VLC", "Cold-chain freight", new Dictionary<string, string> { ["region"] = "South" }, isFavorite: true),
                    new("sup-04", "SUP-004", "Helios Optics Lab", "HOL", "Laser & lens assemblies", new Dictionary<string, string> { ["region"] = "West" }),
                    new("sup-05", "SUP-005", "Cobalt Industrial Fasteners", "CIF", "ISO 9001 hardware", new Dictionary<string, string> { ["region"] = "East" })
                ],
                OnChange = v => ctx.LogInteraction($"ArcLookup -> {v ?? "null"}"),
                OnQuickCreate = q => ctx.LogInteraction($"ArcLookup QuickCreate('{q}')")
            }));

        list.Add(new("ArcSelectItem", typeof(ArcSelectItem), ArcGalleryPage.Selects, "Selects",
            "Reusable dropdown option row with icon & description.", false,
            ctx =>
            {
                ArcSelectItem? item = null;
                item = new ArcSelectItem
                {
                    Label = "Native AOT Profile",
                    Description = "Zero-reflection single-file executable",
                    Icon = ArcIconName.Zap,
                    Selected = true,
                    OnClick = () =>
                    {
                        item!.Selected = !item.Selected;
                        ctx.LogInteraction($"ArcSelectItem selected={item.Selected}");
                    }
                };
                return item;
            }));

        list.Add(new("ArcMultiSelect", typeof(ArcMultiSelect<>), ArcGalleryPage.Selects, "Selects",
            "Multi-select dropdown with removable chips & All/Clear toolbar.", false,
            ctx => new ArcMultiSelect<string>
            {
                SelectedValues = ["win", "linux"],
                Options =
                [
                    new("win", "Windows x64"),
                    new("linux", "Linux x64"),
                    new("mac", "macOS arm64"),
                    new("wasm", "WebAssembly")
                ],
                OnChange = vals => ctx.LogInteraction($"ArcMultiSelect count={vals.Count}")
            }));

        list.Add(new("ArcCombobox", typeof(ArcCombobox), ArcGalleryPage.Selects, "Selects",
            "Autocomplete combobox with live filtering & custom values.", false,
            ctx => new ArcCombobox
            {
                AllowCustomValue = true,
                Placeholder = "Type or pick framework...",
                Options =
                [
                    new("wowui", "WowUI .NET 11", "Native GPU UI"),
                    new("arc", "WowUI.ArcDesign", "276 components"),
                    new("impeller", "NImpeller", "Flutter GPU backend")
                ],
                OnChange = v => ctx.LogInteraction($"ArcCombobox -> '{v ?? ""}'")
            }));

        list.Add(new("ArcMorphSelect", typeof(ArcMorphSelect), ArcGalleryPage.Selects, "Selects",
            "Inline morphing selector expanding smoothly in place.", false,
            ctx => new ArcMorphSelect
            {
                SelectedValue = "fast",
                Options =
                [
                    new("fast", "Balanced", ArcIconName.Zap),
                    new("turbo", "Uncapped", ArcIconName.Sparkles),
                    new("eco", "Battery", ArcIconName.ShieldCheck)
                ],
                OnChange = v => ctx.LogInteraction($"ArcMorphSelect -> {v}")
            }));

        list.Add(new("ArcCascader", typeof(ArcCascader), ArcGalleryPage.Selects, "Selects",
            "Multi-level hierarchical column cascader.", false,
            ctx => new ArcCascader
            {
                SelectedPath = ["americas", "us", "sf"],
                Options =
                [
                    new("americas", "Americas",
                    [
                        new("us", "United States", [new("sf", "San Francisco"), new("nyc", "New York")]),
                        new("ca", "Canada", [new("tor", "Toronto")])
                    ]),
                    new("eu", "Europe",
                    [
                        new("de", "Germany", [new("ber", "Berlin")])
                    ])
                ],
                OnChange = path => ctx.LogInteraction($"ArcCascader -> {string.Join(" / ", path)}")
            }));

        list.Add(new("ArcTreeSelect", typeof(ArcTreeSelect), ArcGalleryPage.Selects, "Selects",
            "Expandable searchable tree dropdown picker.", false,
            ctx => new ArcTreeSelect
            {
                Checkable = true,
                SelectedKeys = ["core"],
                Nodes =
                [
                    new("ui", "WowUI",
                    [
                        new("core", "WowUI.Core", Icon: ArcIconName.Cpu),
                        new("arc", "WowUI.ArcDesign", Icon: ArcIconName.Sparkles)
                    ], ArcIconName.Folder)
                ],
                OnChange = keys => ctx.LogInteraction($"ArcTreeSelect -> [{string.Join(",", keys)}]")
            }));

        list.Add(new("ArcChipGroup", typeof(ArcChipGroup), ArcGalleryPage.Selects, "Selects",
            "Selectable & removable filter chip wrap group.", false,
            ctx => new ArcChipGroup
            {
                Multiple = true,
                Removable = true,
                SelectedKeys = ["gpu", "aot"],
                Items =
                [
                    new("gpu", "Vulkan GPU", ArcIconName.Cpu),
                    new("aot", "Native AOT", ArcIconName.Zap),
                    new("oklch", "OKLCH", ArcIconName.Sparkles),
                    new("wasm", "Skwasm", ArcIconName.Globe)
                ],
                OnSelectionChange = keys => ctx.LogInteraction($"ArcChipGroup selected=[{string.Join(",", keys)}]")
            }));

        list.Add(new("ArcTransferBox", typeof(ArcTransferBox), ArcGalleryPage.Selects, "Selects",
            "Dual-pane searchable transfer list with wheel scroll.", true,
            ctx => new ArcTransferBox
            {
                SourceTitle = "Available Modules",
                TargetTitle = "Active Bundle",
                TargetKeys = ["core", "arc"],
                Items =
                [
                    new("core", "WowUI.Core", "NodeArena & signals"),
                    new("arc", "WowUI.ArcDesign", "276 components"),
                    new("charts", "ArcCharts", "23 GPU charts"),
                    new("ai", "ArcAI", "22 agent blocks"),
                    new("mobile", "ArcMobile", "16 touch controls")
                ],
                OnChange = keys => ctx.LogInteraction($"ArcTransferBox target={keys.Count}")
            }));

        list.Add(new("ArcCalendar", typeof(ArcCalendar), ArcGalleryPage.Selects, "Pickers",
            "Month grid calendar with Today button and date selection.", false,
            ctx => new ArcCalendar
            {
                SelectedDate = new DateOnly(2026, 12, 20),
                OnSelect = d => ctx.LogInteraction($"ArcCalendar -> {d:yyyy-MM-dd}")
            }));

        list.Add(new("ArcColorPicker", typeof(ArcColorPicker), ArcGalleryPage.Selects, "Pickers",
            "2D HSV pad + spectrum hue/alpha bars + OKLCH readout.", false,
            ctx => new ArcColorPicker
            {
                Value = ColorRgba.FromHex("#7747FF"),
                ShowAlpha = true,
                OnChange = c => ctx.LogInteraction($"ArcColorPicker -> {c.ToHex()}")
            }));

        list.Add(new("ArcDatePicker", typeof(ArcDatePicker), ArcGalleryPage.Selects, "Pickers",
            "Trigger input opening an interactive calendar popup.", false,
            ctx => new ArcDatePicker
            {
                Value = new DateOnly(2026, 12, 20),
                OnChange = d => ctx.LogInteraction($"ArcDatePicker -> {d?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "null"}")
            }));

        list.Add(new("ArcDateRangePicker", typeof(ArcDateRangePicker), ArcGalleryPage.Selects, "Pickers",
            "Start & end date range picker with quick presets.", false,
            ctx => new ArcDateRangePicker
            {
                StartDate = new DateOnly(2026, 12, 10),
                EndDate = new DateOnly(2026, 12, 20),
                OnRangeChange = (s, e) => ctx.LogInteraction($"ArcDateRangePicker -> {s:MM-dd}..{e:MM-dd}")
            }));

        list.Add(new("ArcDateTimePicker", typeof(ArcDateTimePicker), ArcGalleryPage.Selects, "Pickers",
            "Combined calendar + scrollable time column picker.", false,
            ctx => new ArcDateTimePicker
            {
                Value = new DateTime(2026, 12, 20, 14, 30, 0),
                OnChange = dt => ctx.LogInteraction($"ArcDateTimePicker -> {dt:yyyy-MM-dd HH:mm}")
            }));

        list.Add(new("ArcTimePicker", typeof(ArcTimePicker), ArcGalleryPage.Selects, "Pickers",
            "Scrollable HH:mm:ss time column selector.", false,
            ctx => new ArcTimePicker
            {
                Value = new TimeOnly(14, 30, 15),
                ShowSeconds = true,
                OnChange = t => ctx.LogInteraction($"ArcTimePicker -> {t:HH:mm:ss}")
            }));

        // ═══════════════════════════════════════════════════════════════════════
        // 5. OVERLAYS & MENUS (11 = 7 Overlays + 4 Menus)
        // ═══════════════════════════════════════════════════════════════════════
        list.Add(new("ArcDialog", typeof(ArcDialog), ArcGalleryPage.Overlays, "Overlays",
            "Modal dialog rendered via ambient PortalOverlayManager.", false,
            ctx =>
            {
                ArcOverlayDemoHost? host = null;
                var dlg = new ArcDialog
                {
                    Open = false,
                    Title = "Confirm Deployment",
                    Description = "Publish 276 Native AOT components to production?",
                    ConfirmText = "Deploy",
                    CancelText = "Cancel",
                    OverlayManager = ctx.Overlays,
                    OnConfirm = () =>
                    {
                        host?.SetStatus("Confirmed!");
                        ctx.LogInteraction("ArcDialog confirmed");
                    },
                    OnCancel = () =>
                    {
                        host?.SetStatus("Canceled");
                        ctx.LogInteraction("ArcDialog canceled");
                    }
                };
                dlg.OnConfirm = () =>
                {
                    dlg.Open = false;
                    host?.SetStatus("Confirmed!");
                    ctx.LogInteraction("ArcDialog confirmed");
                };
                host = new ArcOverlayDemoHost("Open ArcDialog", "Backdrop & Esc dismiss supported", dlg, () =>
                {
                    dlg.Open = true;
                    ctx.LogInteraction("ArcDialog opened");
                });
                return host;
            }));

        list.Add(new("ArcDrawer", typeof(ArcDrawer), ArcGalleryPage.Overlays, "Overlays",
            "Viewport-height slide-out inspector drawer via Portal.", false,
            ctx =>
            {
                ArcOverlayDemoHost? host = null;
                var drawer = new ArcDrawer
                {
                    Open = false,
                    Title = "Component Inspector",
                    Placement = ArcDrawerPlacement.Right,
                    SizePx = 380f,
                    OverlayManager = ctx.Overlays,
                    OnClose = () =>
                    {
                        host?.SetStatus("Closed");
                        ctx.LogInteraction("ArcDrawer closed");
                    }
                };
                drawer.SetSlot("default", TextSlot("Live portal drawer filling full viewport height. Click outside or press Esc to close."));
                host = new ArcOverlayDemoHost("Open ArcDrawer", "Right-anchored full-height drawer", drawer, () =>
                {
                    drawer.Open = true;
                    ctx.LogInteraction("ArcDrawer opened");
                });
                return host;
            }));

        list.Add(new("ArcBottomSheet", typeof(ArcBottomSheet), ArcGalleryPage.Overlays, "Overlays",
            "Bottom sheet drawer with drag handle via Portal.", false,
            ctx =>
            {
                ArcOverlayDemoHost? host = null;
                var sheet = new ArcBottomSheet
                {
                    Open = false,
                    Title = "Quick Share Sheet",
                    HeightPx = 280f,
                    OverlayManager = ctx.Overlays,
                    OnClose = () =>
                    {
                        host?.SetStatus("Closed");
                        ctx.LogInteraction("ArcBottomSheet closed");
                    }
                };
                sheet.SetSlot("default", TextSlot("Bottom sheet mounted via ambient PortalOverlayManager."));
                host = new ArcOverlayDemoHost("Open ArcBottomSheet", "Bottom slide-up sheet", sheet, () =>
                {
                    sheet.Open = true;
                    ctx.LogInteraction("ArcBottomSheet opened");
                });
                return host;
            }));

        list.Add(new("ArcPopover", typeof(ArcPopover), ArcGalleryPage.Overlays, "Overlays",
            "Click-triggered anchored popover bubble.", false,
            ctx =>
            {
                var pop = new ArcPopover
                {
                    Title = "Token Details",
                    Content = "RadiusControl = 6px (4px Compact), OKLCH contrast verified.",
                    OverlayManager = ctx.Overlays,
                    OnOpenChange = o => ctx.LogInteraction($"ArcPopover open={o}")
                };
                pop.SetSlot("trigger", ChildSlot(() => new ArcButton { Text = "Toggle Popover", Size = ArcControlSize.Small, Variant = ArcButtonVariant.Outline }));
                return pop;
            }));

        list.Add(new("ArcTooltip", typeof(ArcTooltip), ArcGalleryPage.Overlays, "Overlays",
            "Hover tooltip with IgnoreHitTest (zero flicker).", false,
            ctx =>
            {
                var tip = new ArcTooltip
                {
                    Text = "Zero-flicker GPU portal tooltip!",
                    DelayMs = 0,
                    OverlayManager = ctx.Overlays
                };
                tip.SetSlot("default", ChildSlot(() => new ArcButton { Text = "Hover for Tooltip", Size = ArcControlSize.Small, Variant = ArcButtonVariant.Secondary, OnClick = () => ctx.LogInteraction("ArcTooltip target clicked") }));
                return tip;
            }));

        list.Add(new("ArcHoverCard", typeof(ArcHoverCard), ArcGalleryPage.Overlays, "Overlays",
            "Rich preview card shown on pointer hover.", false,
            ctx =>
            {
                var hc = new ArcHoverCard
                {
                    Title = "WowUI.ArcDesign",
                    Subtitle = "276 Native GPU Components",
                    Description = "Compiled .wowui templates + LESS design tokens + Native AOT.",
                    OpenDelayMs = 0,
                    OverlayManager = ctx.Overlays,
                    OnOpenChange = o => ctx.LogInteraction($"ArcHoverCard open={o}")
                };
                hc.SetSlot("trigger", ChildSlot(() => new ArcBadge { Text = "Hover @ArcDesign", Status = ArcStatus.Info }));
                return hc;
            }));

        list.Add(new("ArcSplashScreen", typeof(ArcSplashScreen), ArcGalleryPage.Overlays, "Overlays",
            "Branded full-screen launch overlay with progress bar.", false,
            ctx =>
            {
                ArcOverlayDemoHost? host = null;
                var splash = new ArcSplashScreen
                {
                    Visible = false,
                    Title = "WowUI.ArcDesign",
                    Subtitle = "Initializing Vulkan Impeller GPU...",
                    Progress = 78f
                };
                host = new ArcOverlayDemoHost("Show Splash (2s preview)", "Click again to hide", splash, () =>
                {
                    splash.Visible = !splash.Visible;
                    host?.SetStatus(splash.Visible ? "Visible (click button again to hide)" : "Hidden");
                    ctx.LogInteraction($"ArcSplashScreen visible={splash.Visible}");
                }, extraButtonText: "Hide Splash", onToggleExtra: () =>
                {
                    splash.Visible = false;
                    host?.SetStatus("Hidden");
                });
                return host;
            }));

        list.Add(new("ArcContextMenu", typeof(ArcContextMenu), ArcGalleryPage.Overlays, "Menus",
            "Right-click context menu anchored at cursor position.", false,
            ctx =>
            {
                var cm = new ArcContextMenu
                {
                    OverlayManager = ctx.Overlays,
                    Items =
                    [
                        new("copy", "Copy", Icon: ArcIconName.Copy, Shortcut: "Ctrl+C"),
                        new("dup", "Duplicate", Icon: ArcIconName.Layers, Shortcut: "Ctrl+D"),
                        new("del", "Delete", Icon: ArcIconName.Trash2, Danger: true)
                    ],
                    OnItemSelect = item => ctx.LogInteraction($"ArcContextMenu -> {item.Label}")
                };
                cm.SetSlot("default", ChildSlot(() => new ArcButton
                {
                    Text = "Right-Click Area (or click to test)",
                    Variant = ArcButtonVariant.Outline,
                    Size = ArcControlSize.Small,
                    OnClick = () =>
                    {
                        cm.Open = true;
                        ctx.LogInteraction("ArcContextMenu opened");
                    }
                }));
                return cm;
            }));

        list.Add(new("ArcDropdownMenu", typeof(ArcDropdownMenu), ArcGalleryPage.Overlays, "Menus",
            "Anchored dropdown menu with shortcuts and keyboard arrows.", false,
            ctx => new ArcDropdownMenu
            {
                TriggerLabel = "Actions",
                OverlayManager = ctx.Overlays,
                Items =
                [
                    new("new", "New File", Icon: ArcIconName.FileText, Shortcut: "Ctrl+N"),
                    new("save", "Save All", Icon: ArcIconName.Download, Shortcut: "Ctrl+S"),
                    new("settings", "Settings", Icon: ArcIconName.Settings)
                ],
                OnItemSelect = item => ctx.LogInteraction($"ArcDropdownMenu -> {item.Label}")
            }));

        list.Add(new("ArcRadialMenu", typeof(ArcRadialMenu), ArcGalleryPage.Overlays, "Menus",
            "Circular radial quick-action menu around trigger button.", false,
            ctx => new ArcRadialMenu
            {
                RadiusPx = 64f,
                Items =
                [
                    new("edit", "Edit", Icon: ArcIconName.Pencil),
                    new("share", "Share", Icon: ArcIconName.Share2),
                    new("star", "Star", Icon: ArcIconName.Star),
                    new("del", "Delete", Icon: ArcIconName.Trash2, Danger: true)
                ],
                OnItemSelect = item => ctx.LogInteraction($"ArcRadialMenu -> {item.Label}")
            }));

        list.Add(new("ArcUserMenu", typeof(ArcUserMenu), ArcGalleryPage.Overlays, "Menus",
            "Account profile avatar trigger with portal dropdown & Sign Out.", false,
            ctx => new ArcUserMenu
            {
                UserName = "Alex Rivera",
                UserEmail = "alex@wowui.dev",
                AvatarInitials = "AR",
                StatusText = "Online",
                OverlayManager = ctx.Overlays,
                Items =
                [
                    new("profile", "Profile", Icon: ArcIconName.User),
                    new("keys", "API Keys", Icon: ArcIconName.Lock)
                ],
                OnItemSelect = item => ctx.LogInteraction($"ArcUserMenu -> {item.Label}"),
                OnSignOut = () => ctx.LogInteraction("ArcUserMenu: Sign Out")
            }));

        // ═══════════════════════════════════════════════════════════════════════
        // 6. FEEDBACK, NAVIGATION, PROGRESS & GESTURES (19 = 5 + 4 + 7 + 3)
        // ═══════════════════════════════════════════════════════════════════════
        list.Add(new("ArcAlert", typeof(ArcAlert), ArcGalleryPage.Feedback, "Messages",
            "Semantic alert banner with icon and dismiss button.", false,
            ctx => new ArcAlert
            {
                Status = ArcStatus.Success,
                Title = "All 276 Components Ready",
                Description = "Zero runtime reflection, crisp AntD radii, Vulkan Impeller GPU.",
                Closable = true,
                OnClose = () => ctx.LogInteraction("ArcAlert closed")
            }));

        list.Add(new("ArcAnnouncementBar", typeof(ArcAnnouncementBar), ArcGalleryPage.Feedback, "Messages",
            "Top announcement ribbon with CTA button.", false,
            ctx => new ArcAnnouncementBar
            {
                Text = "WowUI.ArcDesign v1.0 ships 23 hover-interactive GPU charts!",
                ActionLabel = "Explore",
                Status = ArcStatus.Info,
                OnAction = () => ctx.LogInteraction("ArcAnnouncementBar action"),
                OnDismiss = () => ctx.LogInteraction("ArcAnnouncementBar dismissed")
            }));

        list.Add(new("ArcCookieConsent", typeof(ArcCookieConsent), ArcGalleryPage.Feedback, "Messages",
            "Privacy consent banner with preferences toggle.", false,
            ctx => new ArcCookieConsent
            {
                Visible = true,
                OnAcceptAll = () => ctx.LogInteraction("ArcCookieConsent: Accept all"),
                OnAcceptEssential = () => ctx.LogInteraction("ArcCookieConsent: Essential only"),
                OnSavePreferences = p => ctx.LogInteraction($"ArcCookieConsent saved analytics={p.Analytics}")
            }));

        list.Add(new("ArcToast", typeof(ArcToast), ArcGalleryPage.Feedback, "Messages",
            "Single notification toast with optional action.", false,
            ctx => new ArcToast
            {
                Id = "t-1",
                Title = "Snapshot Saved",
                Description = "Exported 1280x820 Vulkan frame.",
                Status = ArcStatus.Success,
                ActionLabel = "Undo",
                OnAction = () => ctx.LogInteraction("ArcToast Undo"),
                OnClose = () => ctx.LogInteraction("ArcToast closed")
            }));

        list.Add(new("ArcToastStack", typeof(ArcToastStack), ArcGalleryPage.Feedback, "Messages",
            "Managed stacked toast queue with live push button.", false,
            ctx =>
            {
                var stack = new ArcToastStack { Placement = ArcToastPlacement.TopRight };
                var counter = 0;
                return new ArcDemoGroup(
                [
                    new ArcButton
                    {
                        Text = "Push Toast Notification",
                        Size = ArcControlSize.Small,
                        Variant = ArcButtonVariant.Primary,
                        OnClick = () =>
                        {
                            counter++;
                            stack.Show($"Notification #{counter}", "Pushed live into ArcToastStack", counter % 2 == 0 ? ArcStatus.Success : ArcStatus.Info);
                            ctx.LogInteraction($"ArcToastStack pushed #{counter}");
                        }
                    },
                    stack
                ]);
            }));

        list.Add(new("ArcBreadcrumb", typeof(ArcBreadcrumb), ArcGalleryPage.Feedback, "Navigation",
            "Clickable hierarchical breadcrumb trail.", false,
            ctx => new ArcBreadcrumb
            {
                Items =
                [
                    new("home", "Workspace", Icon: ArcIconName.House),
                    new("pkg", "WowUI.ArcDesign"),
                    new("nav", "Navigation")
                ],
                OnNavigate = item => ctx.LogInteraction($"ArcBreadcrumb -> {item.Label}")
            }));

        list.Add(new("ArcFluidTabControl", typeof(ArcFluidTabControl), ArcGalleryPage.Feedback, "Navigation",
            "Spring-gliding capsule indicator tab bar.", false,
            ctx => new ArcFluidTabControl
            {
                ActiveKey = "design",
                Items =
                [
                    new("design", "Design", ArcIconName.Sparkles),
                    new("code", "Code", ArcIconName.Code),
                    new("preview", "Preview", ArcIconName.Eye)
                ],
                OnChange = k => ctx.LogInteraction($"ArcFluidTabControl -> {k}")
            }));

        list.Add(new("ArcPagination", typeof(ArcPagination), ArcGalleryPage.Feedback, "Navigation",
            "Page switcher with ellipsis and prev/next buttons.", false,
            ctx => new ArcPagination
            {
                CurrentPage = 2,
                TotalItems = 140,
                PageSize = 10,
                OnPageChange = p => ctx.LogInteraction($"ArcPagination -> page {p}")
            }));

        list.Add(new("ArcTabs", typeof(ArcTabs), ArcGalleryPage.Feedback, "Navigation",
            "Underline / Pill / Card tab strip with badges.", false,
            ctx => new ArcTabs
            {
                ActiveKey = "overview",
                Items =
                [
                    new("overview", "Overview", ArcIconName.LayoutGrid),
                    new("metrics", "Metrics", ArcIconName.ChartBar, Badge: "23"),
                    new("logs", "Logs", ArcIconName.Terminal)
                ],
                OnChange = k => ctx.LogInteraction($"ArcTabs -> {k}")
            }));

        list.Add(new("ArcCountdown", typeof(ArcCountdown), ArcGalleryPage.Feedback, "Progress",
            "Live countdown clock display.", false,
            _ => new ArcCountdown { Remaining = TimeSpan.FromMinutes(12) + TimeSpan.FromSeconds(34), Label = "Launch Window", Running = false }));

        list.Add(new("ArcOnboardingChecklist", typeof(ArcOnboardingChecklist), ArcGalleryPage.Feedback, "Progress",
            "Interactive getting-started step checklist.", false,
            ctx =>
            {
                var listComp = new ArcOnboardingChecklist
                {
                    Title = "Setup Checklist",
                    OnToggleStep = (s, done) => ctx.LogInteraction($"ArcOnboardingChecklist '{s.Title}'={done}")
                };
                listComp.Items =
                [
                    new("s1", "Install .NET 11 SDK", "TargetFramework net11.0", Completed: true),
                    new("s2", "Enable ArcDesign Tokens", "AntD 6px / Compact 4px", Completed: true),
                    new("s3", "Publish Native AOT", "0 IL2xxx/IL3xxx warnings", Completed: false)
                ];
                return listComp;
            }));

        list.Add(new("ArcProgress", typeof(ArcProgress), ArcGalleryPage.Feedback, "Progress",
            "Linear determinate & semantic progress bar.", false,
            _ => new ArcProgress { Value = 76f, ShowLabel = true, Label = "Build Verification", Status = ArcStatus.Success }));

        list.Add(new("ArcProgressRing", typeof(ArcProgressRing), ArcGalleryPage.Feedback, "Progress",
            "Circular GPU VectorPath progress ring.", false,
            _ => new ArcDemoGroup(
            [
                new ArcProgressRing { Value = 84f, SizePx = 64f, Status = ArcStatus.Info },
                new ArcProgressRing { Value = 98f, SizePx = 64f, Status = ArcStatus.Success }
            ], horizontal: true, gap: 14f)));

        list.Add(new("ArcSkeleton", typeof(ArcSkeleton), ArcGalleryPage.Feedback, "Progress",
            "Shimmer loading placeholder lines.", false,
            _ => new ArcSkeleton { Lines = 3, Animated = true }));

        list.Add(new("ArcStepper", typeof(ArcStepper), ArcGalleryPage.Feedback, "Progress",
            "Clickable multi-step wizard progress indicator.", false,
            ctx =>
            {
                var st = new ArcStepper
                {
                    ActiveStep = 1,
                    Clickable = true,
                    OnStepClick = idx => ctx.LogInteraction($"ArcStepper -> step {idx + 1}")
                };
                st.Steps =
                [
                    new("1", "Audit", "276 components"),
                    new("2", "Tooltips", "25 charts"),
                    new("3", "Verify", "AOT + GPU")
                ];
                return st;
            }));

        list.Add(new("ArcUsageMeter", typeof(ArcUsageMeter), ArcGalleryPage.Feedback, "Progress",
            "Quota utilization bar with warning/danger thresholds.", false,
            _ => new ArcUsageMeter { Label = "GPU Memory", Used = 7.8, Limit = 10.0, Unit = "GB", ShowRemaining = true }));

        list.Add(new("ArcHoldToConfirm", typeof(ArcHoldToConfirm), ArcGalleryPage.Feedback, "Gestures",
            "Press-and-hold destructive confirmation button.", false,
            ctx => new ArcHoldToConfirm
            {
                Label = "Hold to Reset",
                HoldingLabel = "Keep holding...",
                ConfirmedLabel = "Reset Done!",
                HoldDurationMs = 700,
                Danger = true,
                OnConfirmed = () => ctx.LogInteraction("ArcHoldToConfirm confirmed!")
            }));

        list.Add(new("ArcReactions", typeof(ArcReactions), ArcGalleryPage.Feedback, "Gestures",
            "Interactive emoji reaction counter pills.", false,
            ctx =>
            {
                var r = new ArcReactions
                {
                    AllowAdd = true,
                    OnToggleReaction = (item, active) => ctx.LogInteraction($"ArcReactions {item.Label} active={active}"),
                    OnAddReaction = () => ctx.LogInteraction("ArcReactions +Add")
                };
                r.Items =
                [
                    new("rocket", "🚀", 12, Active: true),
                    new("fire", "🔥", 8, Active: false),
                    new("sparkles", "✨", 5, Active: false)
                ];
                return r;
            }));

        list.Add(new("ArcSwipeActions", typeof(ArcSwipeActions), ArcGalleryPage.Feedback, "Gestures",
            "Swipeable action tray revealing Archive / Delete buttons.", false,
            ctx =>
            {
                var sw = new ArcSwipeActions
                {
                    OnAction = act => ctx.LogInteraction($"ArcSwipeActions -> {act.Label}")
                };
                sw.LeadingActions = [new("pin", "Pin", ArcIconName.Pin)];
                sw.TrailingActions = [new("del", "Delete", ArcIconName.Trash2, Status: ArcStatus.Danger)];
                sw.SetSlot("default", TextSlot("Swipe left/right or press arrow keys to reveal actions"));
                return sw;
            }));
    }
}
