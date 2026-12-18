using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Mobile;

/// <summary>Selectable card option for <see cref="AdmSelector"/>.</summary>
public readonly record struct AdmSelectorOption(
    string Value,
    string Label,
    string? Description = null,
    bool Disabled = false);

/// <summary>
/// Ant Design Mobile v5 Selector option grid supporting single/multi-select, configurable CSS Grid columns,
/// descriptions, and corner checkmark badges.
/// </summary>
public sealed class AdmSelector : AdmComponentBase
{
    /// <summary>Scoped style key for <see cref="AdmSelector"/>.</summary>
    public static readonly ComponentStyleKey ComponentKey = ComponentStyleKey.Register("WowUI.AntDesign.Mobile.AdmSelector");

    private static readonly AdmSelectorOption[] EmptyOptions = [];

    private IReadOnlyList<AdmSelectorOption> _options = EmptyOptions;
    private Signal<IReadOnlyList<AdmSelectorOption>>? _optionsSig;

    private IReadOnlyList<string> _value = Array.Empty<string>();
    private Signal<IReadOnlyList<string>>? _valueSig;

    private bool _multiple;
    private Signal<bool>? _multipleSig;

    private int _columns;
    private Signal<int>? _columnsSig;

    private bool _showCheckMark = true;
    private Signal<bool>? _showCheckMarkSig;

    private bool _disabled;
    private Signal<bool>? _disabledSig;

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ComponentKey;

    /// <summary>Selectable chip/card options.</summary>
    public IReadOnlyList<AdmSelectorOption> Options
    {
        get => _optionsSig is not null ? _optionsSig.Value : _options;
        set
        {
            var next = value ?? EmptyOptions;
            if (_optionsSig is not null) _optionsSig.Value = next;
            _options = next;
        }
    }

    /// <summary>Currently selected option values.</summary>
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

    /// <summary>Allows selecting multiple options simultaneously.</summary>
    public bool Multiple
    {
        get => _multipleSig is not null ? _multipleSig.Value : _multiple;
        set
        {
            if (_multipleSig is not null) _multipleSig.Value = value;
            _multiple = value;
        }
    }

    /// <summary>Optional fixed CSS Grid column count (<c>0</c> = wrapping flex row).</summary>
    public int Columns
    {
        get => _columnsSig is not null ? _columnsSig.Value : _columns;
        set
        {
            var safe = Math.Max(0, value);
            if (_columnsSig is not null) _columnsSig.Value = safe;
            _columns = safe;
        }
    }

    /// <summary>Displays a checkmark indicator on active options when true.</summary>
    public bool ShowCheckMark
    {
        get => _showCheckMarkSig is not null ? _showCheckMarkSig.Value : _showCheckMark;
        set
        {
            if (_showCheckMarkSig is not null) _showCheckMarkSig.Value = value;
            _showCheckMark = value;
        }
    }

    /// <summary>Disables all options.</summary>
    public bool Disabled
    {
        get => _disabledSig is not null ? _disabledSig.Value : _disabled;
        set
        {
            if (_disabledSig is not null) _disabledSig.Value = value;
            _disabled = value;
        }
    }

    /// <summary>Raised whenever <see cref="Value"/> changes.</summary>
    public Action<IReadOnlyList<string>>? OnChange { get; set; }

    /// <summary>Returns true when <paramref name="val"/> is selected.</summary>
    public bool IsSelected(string val)
    {
        var list = Value;
        for (var i = 0; i < list.Count; i++)
        {
            if (string.Equals(list[i], val, StringComparison.Ordinal)) return true;
        }
        return false;
    }

    /// <summary>Toggles or selects <paramref name="val"/>.</summary>
    public void Select(string val)
    {
        if (Disabled) return;

        var opts = Options;
        for (var i = 0; i < opts.Count; i++)
        {
            if (string.Equals(opts[i].Value, val, StringComparison.Ordinal) && opts[i].Disabled)
            {
                return;
            }
        }

        var exists = IsSelected(val);
        List<string> next;
        if (Multiple)
        {
            var current = Value;
            next = new List<string>(current.Count + 1);
            for (var i = 0; i < current.Count; i++)
            {
                if (!string.Equals(current[i], val, StringComparison.Ordinal))
                {
                    next.Add(current[i]);
                }
            }
            if (!exists) next.Add(val);
        }
        else
        {
            next = exists ? [] : [val];
        }

        Value = next;
        OnChange?.Invoke(next);
    }

    /// <inheritdoc />
    protected override void BuildAdmStyles(StyleSheetBuilder css, in AdmThemeToken token)
    {
        css.Rule(".adm-selector")
           .FlexRow()
           .Gap(8f)
           .Width(CssLength.Percent(100f));

        css.Rule(".adm-selector-item")
           .FlexColumn()
           .JustifyCenter()
           .AlignCenter()
           .Gap(2f)
           .Padding(8f, 14f)
           .BorderRadius(token.RadiusS)
           .Background(token.ColorFillContent)
           .Border(1f, new ColorRgba(0, 0, 0, 0))
           .Color(token.ColorText)
           .FontSize(token.FontSizeMD);

        css.Rule(".adm-selector-item-active")
           .Background(token.ColorPrimaryLight)
           .BorderColor(token.ColorPrimary)
           .Color(token.ColorPrimary)
           .FontWeight(500);

        css.Rule(".adm-selector-item-disabled")
           .Opacity(0.4f);

        css.Rule(".adm-selector-desc")
           .FontSize(token.FontSizeSM)
           .Color(token.ColorWeak);
    }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var scheduler = ReactiveScheduler.Current;
        _optionsSig = new Signal<IReadOnlyList<AdmSelectorOption>>(_options, scheduler);
        _valueSig = new Signal<IReadOnlyList<string>>(_value, scheduler);
        _multipleSig = new Signal<bool>(_multiple, scheduler);
        _columnsSig = new Signal<int>(_columns, scheduler);
        _showCheckMarkSig = new Signal<bool>(_showCheckMark, scheduler);
        _disabledSig = new Signal<bool>(_disabled, scheduler);

        var root = Ui.Div("adm-selector", b =>
        {
            b.ForReactive(
                () => Options,
                o => o.Value,
                optSig => Ui.Button()
                    .Class("adm-selector-item")
                    .ClassWhen("adm-selector-item-active", () => IsSelected(optSig.Value.Value))
                    .ClassWhen("adm-selector-item-disabled", () => Disabled || optSig.Value.Disabled)
                    .StateWhen(ElementStateFlags.Disabled, () => Disabled || optSig.Value.Disabled)
                    .StateWhen(ElementStateFlags.Selected, () => IsSelected(optSig.Value.Value))
                    .OnClick(() => Select(optSig.Value.Value))
                    .Children(item =>
                    {
                        item.Div(row =>
                        {
                            row.Text(() => optSig.Value.Label);
                            row.If(
                                () => ShowCheckMark && IsSelected(optSig.Value.Value),
                                () => Ui.Component(() => new AdmIcon { Name = AdmIconName.CheckOutline, Size = 12f }));
                        }).Style(s => s.FlexRow().AlignCenter().Gap(4f));

                        item.If(
                            () => !string.IsNullOrEmpty(optSig.Value.Description),
                            () => Ui.Text(() => optSig.Value.Description).Class("adm-selector-desc"));
                    }));
        });

        return ConfigureRoot(root, defaultRole: SemanticsRole.Group, defaultNameGetter: () => "Selector");
    }

    /// <inheritdoc />
    protected override void OnRootMounted(NodeArena arena, NodeId rootNode, ref DisposableBag disposables)
    {
        disposables.Add(new ReactiveEffect(() =>
        {
            var cols = Columns;
            if (!arena.IsAlive(rootNode)) return;
            ref var ext = ref LayoutStyleTable.Edit(arena, rootNode);
            if (cols > 0)
            {
                ext.Display = LayoutDisplayMode.Grid;
                ext.GridTemplateColumns = GridTemplateTracks.Repeat(cols, GridTrackSize.Fr(1f));
                ext.SetGap(8f);
            }
            else
            {
                ext.Display = LayoutDisplayMode.Flex;
                ext.FlexWrap = FlexWrap.Wrap;
                ext.SetGap(8f);
            }
        }, ReactiveScheduler.Current));
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        base.OnUnmounting();
        _optionsSig = null;
        _valueSig = null;
        _multipleSig = null;
        _columnsSig = null;
        _showCheckMarkSig = null;
        _disabledSig = null;
    }
}
