using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Mobile;

/// <summary>Hierarchical option node used by <see cref="AdmCascaderView"/> and <see cref="AdmCascader"/>.</summary>
public sealed record AdmCascaderOption(
    string Value,
    string Label,
    IReadOnlyList<AdmCascaderOption>? Children = null,
    bool Disabled = false);

/// <summary>
/// Ant Design Mobile v5 CascaderView inline multi-level drill-down selector.
/// </summary>
public sealed class AdmCascaderView : AdmComponentBase
{
    /// <summary>Scoped style key for <see cref="AdmCascaderView"/>.</summary>
    public static readonly ComponentStyleKey ComponentKey = ComponentStyleKey.Register("WowUI.AntDesign.Mobile.AdmCascaderView");

    private static readonly AdmCascaderOption[] EmptyOptions = [];

    private IReadOnlyList<AdmCascaderOption> _options = EmptyOptions;
    private Signal<IReadOnlyList<AdmCascaderOption>>? _optionsSig;

    private IReadOnlyList<string> _value = Array.Empty<string>();
    private Signal<IReadOnlyList<string>>? _valueSig;

    private int _activeLevel;
    private Signal<int>? _activeLevelSig;

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ComponentKey;

    /// <summary>Root hierarchical option tree.</summary>
    public IReadOnlyList<AdmCascaderOption> Options
    {
        get => _optionsSig is not null ? _optionsSig.Value : _options;
        set
        {
            var next = value ?? EmptyOptions;
            if (_optionsSig is not null) _optionsSig.Value = next;
            _options = next;
        }
    }

    /// <summary>Selected value path from root level down to current depth.</summary>
    public IReadOnlyList<string> Value
    {
        get => _valueSig is not null ? _valueSig.Value : _value;
        set
        {
            var next = value ?? Array.Empty<string>();
            if (_valueSig is not null) _valueSig.Value = next;
            _value = next;
        }
    }

    /// <summary>Zero-based active drill-down tab level.</summary>
    public int ActiveLevel
    {
        get => _activeLevelSig is not null ? _activeLevelSig.Value : _activeLevel;
        set
        {
            var safe = Math.Max(0, value);
            if (_activeLevelSig is not null) _activeLevelSig.Value = safe;
            _activeLevel = safe;
        }
    }

    /// <summary>Raised whenever the selected option path changes.</summary>
    public Action<IReadOnlyList<string>, IReadOnlyList<AdmCascaderOption>>? OnChange { get; set; }

    /// <summary>Resolves the option list available at <paramref name="level"/> given the current <see cref="Value"/> prefix.</summary>
    public IReadOnlyList<AdmCascaderOption> GetOptionsAtLevel(int level)
    {
        var current = Options;
        var path = Value;
        for (var depth = 0; depth < level; depth++)
        {
            if (depth >= path.Count)
            {
                return EmptyOptions;
            }

            AdmCascaderOption? match = null;
            for (var i = 0; i < current.Count; i++)
            {
                if (string.Equals(current[i].Value, path[depth], StringComparison.Ordinal))
                {
                    match = current[i];
                    break;
                }
            }

            if (match?.Children is not { Count: > 0 } children)
            {
                return EmptyOptions;
            }
            current = children;
        }

        return current;
    }

    /// <summary>Resolves the list of selected <see cref="AdmCascaderOption"/> nodes matching <see cref="Value"/>.</summary>
    public IReadOnlyList<AdmCascaderOption> ResolveSelectedOptions()
    {
        var result = new List<AdmCascaderOption>(4);
        var current = Options;
        var path = Value;
        for (var depth = 0; depth < path.Count; depth++)
        {
            AdmCascaderOption? match = null;
            for (var i = 0; i < current.Count; i++)
            {
                if (string.Equals(current[i].Value, path[depth], StringComparison.Ordinal))
                {
                    match = current[i];
                    break;
                }
            }

            if (match is null) break;
            result.Add(match);
            if (match.Children is not { Count: > 0 } nextChildren) break;
            current = nextChildren;
        }
        return result;
    }

    /// <summary>Selects <paramref name="optionValue"/> at <paramref name="level"/>, truncating deeper selections and advancing when children exist.</summary>
    public void SelectOption(int level, string optionValue)
    {
        var levelOptions = GetOptionsAtLevel(level);
        AdmCascaderOption? selected = null;
        for (var i = 0; i < levelOptions.Count; i++)
        {
            if (string.Equals(levelOptions[i].Value, optionValue, StringComparison.Ordinal))
            {
                selected = levelOptions[i];
                break;
            }
        }

        if (selected is null || selected.Disabled)
        {
            return;
        }

        var prev = Value;
        var next = new List<string>(level + 1);
        for (var i = 0; i < level && i < prev.Count; i++)
        {
            next.Add(prev[i]);
        }
        next.Add(selected.Value);

        Value = next;
        ActiveLevel = selected.Children is { Count: > 0 } ? level + 1 : level;
        OnChange?.Invoke(next, ResolveSelectedOptions());
    }

    /// <inheritdoc />
    protected override void BuildAdmStyles(StyleSheetBuilder css, in AdmThemeToken token)
    {
        css.Rule(".adm-cascader-view")
           .FlexColumn()
           .Width(CssLength.Percent(100f))
           .Background(token.ColorBackground);

        css.Rule(".adm-cascader-tabs")
           .FlexRow()
           .AlignCenter()
           .Gap(12f)
           .Padding(8f, 12f)
           .BorderWidth(token.HairlineWidth)
           .BorderColor(token.ColorBorder);

        css.Rule(".adm-cascader-tab")
           .Background(new ColorRgba(0, 0, 0, 0))
           .BorderWidth(0f)
           .Padding(4f, 2f)
           .Color(token.ColorText)
           .FontSize(token.FontSizeMD);

        css.Rule(".adm-cascader-tab-active")
           .Color(token.ColorPrimary)
           .FontWeight(600);

        css.Rule(".adm-cascader-list")
           .FlexColumn()
           .Height(240f);

        css.Rule(".adm-cascader-option")
           .FlexRow()
           .JustifyContent(3)
           .AlignCenter()
           .Height(44f)
           .Padding(0f, 12f)
           .Background(token.ColorBackground)
           .BorderWidth(0f)
           .Color(token.ColorText)
           .FontSize(token.FontSizeBase);

        css.Rule(".adm-cascader-option-selected")
           .Color(token.ColorPrimary)
           .FontWeight(500);

        css.Rule(".adm-cascader-option-disabled")
           .Opacity(0.4f);
    }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var scheduler = ReactiveScheduler.Current;
        _optionsSig = new Signal<IReadOnlyList<AdmCascaderOption>>(_options, scheduler);
        _valueSig = new Signal<IReadOnlyList<string>>(_value, scheduler);
        _activeLevelSig = new Signal<int>(_activeLevel, scheduler);

        var root = Ui.Div("adm-cascader-view", b =>
        {
            b.Div("adm-cascader-tabs", tabs =>
            {
                tabs.Dynamic(inner =>
                {
                    var selected = ResolveSelectedOptions();
                    var prompt = ResolvedConfig.Strings.SelectPrompt;
                    var hasNextLevel = selected.Count == 0
                        ? Options.Count > 0
                        : selected[^1].Children is { Count: > 0 };
                    var tabCount = selected.Count + (hasNextLevel ? 1 : 0);
                    var active = Math.Clamp(ActiveLevel, 0, Math.Max(0, tabCount - 1));

                    for (var lvl = 0; lvl < tabCount; lvl++)
                    {
                        var capturedLvl = lvl;
                        var label = lvl < selected.Count ? selected[lvl].Label : prompt;
                        inner.Button(label)
                             .Class("adm-cascader-tab")
                             .ClassWhen("adm-cascader-tab-active", () => capturedLvl == active)
                             .OnClick(() => ActiveLevel = capturedLvl);
                    }
                });
            });

            b.Div("adm-cascader-list", list =>
            {
                list.Dynamic(inner =>
                {
                    var lvl = ActiveLevel;
                    var opts = GetOptionsAtLevel(lvl);
                    var path = Value;
                    var selectedVal = lvl < path.Count ? path[lvl] : null;

                    for (var i = 0; i < opts.Count; i++)
                    {
                        var opt = opts[i];
                        var isSelected = string.Equals(opt.Value, selectedVal, StringComparison.Ordinal);
                        inner.Button()
                             .Class("adm-cascader-option")
                             .ClassWhen("adm-cascader-option-selected", () => isSelected)
                             .ClassWhen("adm-cascader-option-disabled", () => opt.Disabled)
                             .StateWhen(ElementStateFlags.Disabled, () => opt.Disabled)
                             .OnClick(() => SelectOption(lvl, opt.Value))
                             .Children(row =>
                             {
                                 row.Text(opt.Label);
                                 if (isSelected)
                                 {
                                     row.Component(() => new AdmIcon { Name = AdmIconName.CheckOutline, Size = 16f });
                                 }
                             });
                    }
                });
            });
        });

        return ConfigureRoot(root, defaultRole: SemanticsRole.List, defaultNameGetter: () => "CascaderView");
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        base.OnUnmounting();
        _optionsSig = null;
        _valueSig = null;
        _activeLevelSig = null;
    }
}

/// <summary>
/// Ant Design Mobile v5 Cascader bottom sheet popup wrapping <see cref="AdmCascaderView"/> with Cancel/Confirm actions.
/// </summary>
public sealed class AdmCascader : AdmComponentBase
{
    /// <summary>Scoped style key for <see cref="AdmCascader"/>.</summary>
    public static readonly ComponentStyleKey ComponentKey = ComponentStyleKey.Register("WowUI.AntDesign.Mobile.AdmCascader");

    private static readonly AdmCascaderOption[] EmptyOptions = [];

    private IReadOnlyList<AdmCascaderOption> _options = EmptyOptions;
    private Signal<IReadOnlyList<AdmCascaderOption>>? _optionsSig;

    private IReadOnlyList<string> _value = Array.Empty<string>();
    private Signal<IReadOnlyList<string>>? _valueSig;

    private bool _visible;
    private Signal<bool>? _visibleSig;

    private string? _title;
    private Signal<string?>? _titleSig;

    private string? _confirmText;
    private string? _cancelText;
    private readonly NodeRef _overlayRef = new();
    private IReadOnlyList<string> _draftValue = Array.Empty<string>();
    private IReadOnlyList<AdmCascaderOption> _draftOptions = EmptyOptions;

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ComponentKey;

    /// <summary>Root hierarchical option tree.</summary>
    public IReadOnlyList<AdmCascaderOption> Options
    {
        get => _optionsSig is not null ? _optionsSig.Value : _options;
        set
        {
            var next = value ?? EmptyOptions;
            if (_optionsSig is not null) _optionsSig.Value = next;
            _options = next;
        }
    }

    /// <summary>Confirmed selected value path.</summary>
    public IReadOnlyList<string> Value
    {
        get => _valueSig is not null ? _valueSig.Value : _value;
        set
        {
            var next = value ?? Array.Empty<string>();
            if (_valueSig is not null) _valueSig.Value = next;
            _value = next;
            _draftValue = next;
        }
    }

    /// <summary>Controls whether the cascader popup sheet is visible.</summary>
    public bool Visible
    {
        get => _visibleSig is not null ? _visibleSig.Value : _visible;
        set
        {
            if (_visibleSig is not null) _visibleSig.Value = value;
            _visible = value;
            if (value)
            {
                _draftValue = Value;
            }
        }
    }

    /// <summary>Optional header title.</summary>
    public string? Title
    {
        get => _titleSig is not null ? _titleSig.Value : _title;
        set
        {
            if (_titleSig is not null) _titleSig.Value = value;
            _title = value;
        }
    }

    /// <summary>Optional confirm button label (defaults to locale Confirm).</summary>
    public string? ConfirmText { get => _confirmText; set => _confirmText = value; }

    /// <summary>Optional cancel button label (defaults to locale Cancel).</summary>
    public string? CancelText { get => _cancelText; set => _cancelText = value; }

    /// <summary>Raised when the user confirms selection.</summary>
    public Action<IReadOnlyList<string>, IReadOnlyList<AdmCascaderOption>>? OnConfirm { get; set; }

    /// <summary>Raised whenever the draft selection changes inside the view.</summary>
    public Action<IReadOnlyList<string>, IReadOnlyList<AdmCascaderOption>>? OnChange { get; set; }

    /// <summary>Raised when the user cancels or closes the sheet.</summary>
    public Action? OnClose { get; set; }

    /// <summary>Commits the current draft path, closes the sheet, and raises <see cref="OnConfirm"/>.</summary>
    public void Confirm()
    {
        Value = _draftValue;
        Visible = false;
        OnConfirm?.Invoke(_draftValue, _draftOptions);
        OnClose?.Invoke();
    }

    /// <summary>Dismisses the sheet without committing draft changes.</summary>
    public void Close()
    {
        if (!Visible) return;
        Visible = false;
        OnClose?.Invoke();
    }

    /// <inheritdoc />
    protected override void BuildAdmStyles(StyleSheetBuilder css, in AdmThemeToken token)
    {
        css.Rule(".adm-cascader-overlay")
           .FlexColumn()
           .JustifyContent((byte)JustifyContent.End)
           .Background(token.ColorMask);

        css.Rule(".adm-cascader-sheet")
           .FlexColumn()
           .Width(CssLength.Percent(100f))
           .Background(token.ColorBackground)
           .BorderRadius(token.RadiusL);

        css.Rule(".adm-cascader-header")
           .FlexRow()
           .JustifyContent(3)
           .AlignCenter()
           .Height(46f)
           .Padding(0f, 12f)
           .BorderWidth(token.HairlineWidth)
           .BorderColor(token.ColorBorder);

        css.Rule(".adm-cascader-title")
           .FontSize(token.FontSizeBase)
           .FontWeight(600)
           .Color(token.ColorText);

        css.Rule(".adm-cascader-btn")
           .Background(new ColorRgba(0, 0, 0, 0))
           .BorderWidth(0f)
           .Padding(4f, 8f)
           .FontSize(token.FontSizeBase)
           .Color(token.ColorPrimary);

        css.Rule(".adm-cascader-btn-cancel")
           .Color(token.ColorWeak);
    }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var scheduler = ReactiveScheduler.Current;
        _optionsSig = new Signal<IReadOnlyList<AdmCascaderOption>>(_options, scheduler);
        _valueSig = new Signal<IReadOnlyList<string>>(_value, scheduler);
        _visibleSig = new Signal<bool>(_visible, scheduler);
        _titleSig = new Signal<string?>(_title, scheduler);
        _draftValue = _value;

        var root = Ui.Div("adm-cascader-host", b =>
        {
            b.If(() => Visible, () => Ui.Div("adm-cascader-overlay")
                .Ref(_overlayRef)
                .OnClick(Close)
                .Child(Ui.Div("adm-cascader-sheet", sheet =>
                {
                    sheet.Div("adm-cascader-header", hdr =>
                    {
                        hdr.Button(() => CancelText ?? ResolvedConfig.Strings.Cancel)
                           .Class("adm-cascader-btn adm-cascader-btn-cancel")
                           .OnClick(Close);
                        hdr.Text(() => Title ?? string.Empty).Class("adm-cascader-title");
                        hdr.Button(() => ConfirmText ?? ResolvedConfig.Strings.Confirm)
                           .Class("adm-cascader-btn")
                           .OnClick(Confirm);
                    });

                    sheet.Component(() => new AdmCascaderView())
                         .Bind(v =>
                         {
                             v.Options = Options;
                             v.Value = _draftValue;
                             v.OnChange = (vals, opts) =>
                             {
                                 _draftValue = vals;
                                 _draftOptions = opts;
                                 OnChange?.Invoke(vals, opts);
                             };
                         });
                }).OnClick((RoutedEvent e) => e.StopPropagation())));
        });

        return ConfigureRoot(
            root,
            defaultRole: SemanticsRole.Dialog,
            defaultNameGetter: () => Title ?? "Cascader",
            hiddenGetter: () => !Visible);
    }

    /// <inheritdoc />
    protected override void OnRootMounted(NodeArena arena, NodeId rootNode, ref DisposableBag disposables)
    {
        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Visible;
            var ov = _overlayRef.Current;
            if (!ov.IsNone && arena.IsAlive(ov))
            {
                ref var ext = ref LayoutStyleTable.Edit(arena, ov);
                ext.Position = PositionType.Fixed;
                ext.SetInset(LayoutLength.Px(0f));
                ext.SetZIndex(1000);
            }
        }, ReactiveScheduler.Current));
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        base.OnUnmounting();
        _optionsSig = null;
        _valueSig = null;
        _visibleSig = null;
        _titleSig = null;
    }
}
