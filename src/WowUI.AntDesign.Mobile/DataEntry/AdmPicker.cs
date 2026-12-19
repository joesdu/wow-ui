using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Mobile;

/// <summary>Wheel item option for <see cref="AdmPickerView"/> and <see cref="AdmPicker"/>.</summary>
public readonly record struct AdmPickerOption(string Value, string Label, bool Disabled = false);

/// <summary>
/// Ant Design Mobile v5 PickerView inline multi-column wheel selector.
/// </summary>
public sealed class AdmPickerView : AdmComponentBase
{
    /// <summary>Scoped style key for <see cref="AdmPickerView"/>.</summary>
    public static readonly ComponentStyleKey ComponentKey = ComponentStyleKey.Register("WowUI.AntDesign.Mobile.AdmPickerView");

    private static readonly IReadOnlyList<AdmPickerOption>[] EmptyColumns = [];

    private IReadOnlyList<IReadOnlyList<AdmPickerOption>> _columns = EmptyColumns;
    private Signal<IReadOnlyList<IReadOnlyList<AdmPickerOption>>>? _columnsSig;

    private IReadOnlyList<string> _value = Array.Empty<string>();
    private Signal<IReadOnlyList<string>>? _valueSig;

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ComponentKey;

    /// <summary>Multi-column option arrays displayed side by side.</summary>
    public IReadOnlyList<IReadOnlyList<AdmPickerOption>> Columns
    {
        get => _columnsSig is not null ? _columnsSig.Value : _columns;
        set
        {
            var next = value ?? EmptyColumns;
            if (_columnsSig is not null) _columnsSig.Value = next;
            _columns = next;
        }
    }

    /// <summary>Selected value for each column.</summary>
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

    /// <summary>Raised whenever any column's selection changes.</summary>
    public Action<IReadOnlyList<string>>? OnChange { get; set; }

    /// <summary>Selects <paramref name="optionValue"/> in column <paramref name="columnIndex"/>.</summary>
    public void SelectColumnOption(int columnIndex, string optionValue)
    {
        var cols = Columns;
        if ((uint)columnIndex >= (uint)cols.Count)
        {
            return;
        }

        var col = cols[columnIndex];
        var valid = false;
        for (var i = 0; i < col.Count; i++)
        {
            if (string.Equals(col[i].Value, optionValue, StringComparison.Ordinal))
            {
                if (col[i].Disabled) return;
                valid = true;
                break;
            }
        }
        if (!valid) return;

        var current = Value;
        var next = new string[cols.Count];
        for (var c = 0; c < cols.Count; c++)
        {
            if (c == columnIndex)
            {
                next[c] = optionValue;
            }
            else if (c < current.Count)
            {
                next[c] = current[c];
            }
            else
            {
                next[c] = cols[c].Count > 0 ? cols[c][0].Value : string.Empty;
            }
        }

        Value = next;
        OnChange?.Invoke(next);
    }

    /// <inheritdoc />
    protected override void BuildAdmStyles(StyleSheetBuilder css, in AdmThemeToken token)
    {
        css.Rule(".adm-picker-view")
           .FlexRow()
           .Width(CssLength.Percent(100f))
           .Height(220f)
           .Background(token.ColorBackground);

        css.Rule(".adm-picker-column")
           .FlexColumn()
           .FlexGrow(1f)
           .JustifyCenter()
           .AlignCenter()
           .Gap(4f);

        css.Rule(".adm-picker-item")
           .FlexRow()
           .JustifyCenter()
           .AlignCenter()
           .Width(CssLength.Percent(100f))
           .Height(36f)
           .Background(new ColorRgba(0, 0, 0, 0))
           .BorderWidth(0f)
           .Color(token.ColorWeak)
           .FontSize(token.FontSizeBase);

        css.Rule(".adm-picker-item-selected")
           .Background(token.ColorFillContent)
           .Color(token.ColorText)
           .FontWeight(600);

        css.Rule(".adm-picker-item-disabled")
           .Opacity(0.35f);
    }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var scheduler = ReactiveScheduler.Current;
        _columnsSig = new Signal<IReadOnlyList<IReadOnlyList<AdmPickerOption>>>(_columns, scheduler);
        _valueSig = new Signal<IReadOnlyList<string>>(_value, scheduler);

        var root = Ui.Div("adm-picker-view", b =>
        {
            b.Dynamic(inner =>
            {
                var cols = Columns;
                var vals = Value;
                for (var c = 0; c < cols.Count; c++)
                {
                    var colIdx = c;
                    var col = cols[c];
                    var selectedVal = c < vals.Count ? vals[c] : (col.Count > 0 ? col[0].Value : string.Empty);
                    inner.Div("adm-picker-column", colBuilder =>
                    {
                        for (var r = 0; r < col.Count; r++)
                        {
                            var opt = col[r];
                            var isSelected = string.Equals(opt.Value, selectedVal, StringComparison.Ordinal);
                            colBuilder.Button(opt.Label)
                                .Class("adm-picker-item")
                                .ClassWhen("adm-picker-item-selected", () => isSelected)
                                .ClassWhen("adm-picker-item-disabled", () => opt.Disabled)
                                .StateWhen(ElementStateFlags.Disabled, () => opt.Disabled)
                                .OnClick(() => SelectColumnOption(colIdx, opt.Value));
                        }
                    });
                }
            });
        });

        return ConfigureRoot(root, defaultRole: SemanticsRole.List, defaultNameGetter: () => "PickerView");
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        base.OnUnmounting();
        _columnsSig = null;
        _valueSig = null;
    }
}

/// <summary>
/// Ant Design Mobile v5 Picker bottom popup sheet wrapping <see cref="AdmPickerView"/> with Cancel and Confirm buttons.
/// </summary>
public sealed class AdmPicker : AdmComponentBase
{
    /// <summary>Scoped style key for <see cref="AdmPicker"/>.</summary>
    public static readonly ComponentStyleKey ComponentKey = ComponentStyleKey.Register("WowUI.AntDesign.Mobile.AdmPicker");

    private static readonly IReadOnlyList<AdmPickerOption>[] EmptyColumns = [];

    private IReadOnlyList<IReadOnlyList<AdmPickerOption>> _columns = EmptyColumns;
    private Signal<IReadOnlyList<IReadOnlyList<AdmPickerOption>>>? _columnsSig;

    private IReadOnlyList<string> _value = Array.Empty<string>();
    private Signal<IReadOnlyList<string>>? _valueSig;

    private bool _visible;
    private Signal<bool>? _visibleSig;

    private string? _title;
    private Signal<string?>? _titleSig;

    private readonly NodeRef _overlayRef = new();
    private IReadOnlyList<string> _draftValue = Array.Empty<string>();

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ComponentKey;

    /// <summary>Multi-column picker options.</summary>
    public IReadOnlyList<IReadOnlyList<AdmPickerOption>> Columns
    {
        get => _columnsSig is not null ? _columnsSig.Value : _columns;
        set
        {
            var next = value ?? EmptyColumns;
            if (_columnsSig is not null) _columnsSig.Value = next;
            _columns = next;
        }
    }

    /// <summary>Confirmed column values.</summary>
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

    /// <summary>Controls visibility of the picker bottom sheet.</summary>
    public bool Visible
    {
        get => _visibleSig is not null ? _visibleSig.Value : _visible;
        set
        {
            if (_visibleSig is not null) _visibleSig.Value = value;
            _visible = value;
            if (value) _draftValue = Value;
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

    /// <summary>Optional confirm label (defaults to locale Confirm).</summary>
    public string? ConfirmText { get; set; }

    /// <summary>Optional cancel label (defaults to locale Cancel).</summary>
    public string? CancelText { get; set; }

    /// <summary>Raised when the user confirms the picker selection.</summary>
    public Action<IReadOnlyList<string>>? OnConfirm { get; set; }

    /// <summary>Raised when wheel columns change before confirmation.</summary>
    public Action<IReadOnlyList<string>>? OnChange { get; set; }

    /// <summary>Raised when the picker closes.</summary>
    public Action? OnClose { get; set; }

    /// <summary>Commits the draft selection, hides the picker, and invokes <see cref="OnConfirm"/>.</summary>
    public void Confirm()
    {
        var cols = Columns;
        var committed = _draftValue.Count == cols.Count ? _draftValue : BuildDefaultSelection(cols, _draftValue);
        Value = committed;
        Visible = false;
        OnConfirm?.Invoke(committed);
        OnClose?.Invoke();
    }

    /// <summary>Closes the picker without committing changes.</summary>
    public void Close()
    {
        if (!Visible) return;
        Visible = false;
        OnClose?.Invoke();
    }

    /// <inheritdoc />
    protected override void BuildAdmStyles(StyleSheetBuilder css, in AdmThemeToken token)
    {
        css.Rule(".adm-picker-overlay")
           .FlexColumn()
           .JustifyContent((byte)JustifyContent.End)
           .Background(token.ColorMask);

        css.Rule(".adm-picker-sheet")
           .FlexColumn()
           .Width(CssLength.Percent(100f))
           .Background(token.ColorBackground)
           .BorderRadius(token.RadiusL);

        css.Rule(".adm-picker-header")
           .FlexRow()
           .JustifyContent(3)
           .AlignCenter()
           .Height(46f)
           .Padding(0f, 12f)
           .BorderWidth(token.HairlineWidth)
           .BorderColor(token.ColorBorder);

        css.Rule(".adm-picker-title")
           .FontSize(token.FontSizeBase)
           .FontWeight(600)
           .Color(token.ColorText);

        css.Rule(".adm-picker-btn")
           .Background(new ColorRgba(0, 0, 0, 0))
           .BorderWidth(0f)
           .Padding(4f, 8f)
           .FontSize(token.FontSizeBase)
           .Color(token.ColorPrimary);

        css.Rule(".adm-picker-btn-cancel")
           .Color(token.ColorWeak);
    }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var scheduler = ReactiveScheduler.Current;
        _columnsSig = new Signal<IReadOnlyList<IReadOnlyList<AdmPickerOption>>>(_columns, scheduler);
        _valueSig = new Signal<IReadOnlyList<string>>(_value, scheduler);
        _visibleSig = new Signal<bool>(_visible, scheduler);
        _titleSig = new Signal<string?>(_title, scheduler);
        _draftValue = _value;

        var root = Ui.Div("adm-picker-host", b =>
        {
            b.If(() => Visible, () => Ui.Div("adm-picker-overlay")
                .Ref(_overlayRef)
                .OnClick(Close)
                .Child(Ui.Div("adm-picker-sheet", sheet =>
                {
                    sheet.Div("adm-picker-header", hdr =>
                    {
                        hdr.Button(() => CancelText ?? ResolvedConfig.Strings.Cancel)
                           .Class("adm-picker-btn adm-picker-btn-cancel")
                           .OnClick(Close);
                        hdr.Text(() => Title ?? string.Empty).Class("adm-picker-title");
                        hdr.Button(() => ConfirmText ?? ResolvedConfig.Strings.Confirm)
                           .Class("adm-picker-btn")
                           .OnClick(Confirm);
                    });

                    sheet.Component(() => new AdmPickerView())
                         .Bind(v =>
                         {
                             v.Columns = Columns;
                             v.Value = _draftValue;
                             v.OnChange = vals =>
                             {
                                 _draftValue = vals;
                                 OnChange?.Invoke(vals);
                             };
                         });
                }).OnClick((RoutedEvent e) => e.StopPropagation())));
        });

        return ConfigureRoot(
            root,
            defaultRole: SemanticsRole.Dialog,
            defaultNameGetter: () => Title ?? "Picker",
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

    private static string[] BuildDefaultSelection(
        IReadOnlyList<IReadOnlyList<AdmPickerOption>> cols,
        IReadOnlyList<string> draft)
    {
        var res = new string[cols.Count];
        for (var i = 0; i < cols.Count; i++)
        {
            res[i] = i < draft.Count ? draft[i] : (cols[i].Count > 0 ? cols[i][0].Value : string.Empty);
        }
        return res;
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        base.OnUnmounting();
        _columnsSig = null;
        _valueSig = null;
        _visibleSig = null;
        _titleSig = null;
    }
}
