using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Mobile;

/// <summary>Label/field layout arrangement for <see cref="AdmForm"/> and <see cref="AdmFormItem"/>.</summary>
public enum AdmFormLayout : byte
{
    /// <summary>Stacked label above control (mobile default).</summary>
    Vertical = 0,

    /// <summary>Inline label beside control.</summary>
    Horizontal = 1
}

/// <summary>
/// Ant Design Mobile v5 FormItem field wrapper supporting layout direction, required indicator,
/// help hint, validation error display, and imperative <see cref="Validate"/> / <see cref="Reset"/> hooks.
/// </summary>
public sealed class AdmFormItem : AdmComponentBase
{
    /// <summary>Scoped style key for <see cref="AdmFormItem"/>.</summary>
    public static readonly ComponentStyleKey ComponentKey = ComponentStyleKey.Register("WowUI.AntDesign.Mobile.AdmFormItem");

    private AdmFormLayout _layout = AdmFormLayout.Vertical;
    private Signal<AdmFormLayout>? _layoutSig;

    private string? _label;
    private Signal<string?>? _labelSig;

    private bool _required;
    private Signal<bool>? _requiredSig;

    private string? _help;
    private Signal<string?>? _helpSig;

    private string? _error;
    private Signal<string?>? _errorSig;

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ComponentKey;

    /// <summary>Logical field name used in form validation summaries.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Field layout orientation (<see cref="AdmFormLayout.Vertical"/> or <see cref="AdmFormLayout.Horizontal"/>).</summary>
    public AdmFormLayout Layout
    {
        get => _layoutSig is not null ? _layoutSig.Value : _layout;
        set
        {
            if (_layoutSig is not null) _layoutSig.Value = value;
            _layout = value;
        }
    }

    /// <summary>Field label text.</summary>
    public string? Label
    {
        get => _labelSig is not null ? _labelSig.Value : _label;
        set
        {
            if (_labelSig is not null) _labelSig.Value = value;
            _label = value;
        }
    }

    /// <summary>Displays a red required asterisk next to <see cref="Label"/>.</summary>
    public bool Required
    {
        get => _requiredSig is not null ? _requiredSig.Value : _required;
        set
        {
            if (_requiredSig is not null) _requiredSig.Value = value;
            _required = value;
        }
    }

    /// <summary>Optional helper text displayed beneath the control.</summary>
    public string? Help
    {
        get => _helpSig is not null ? _helpSig.Value : _help;
        set
        {
            if (_helpSig is not null) _helpSig.Value = value;
            _help = value;
        }
    }

    /// <summary>Active validation error message (shown in danger color beneath the control).</summary>
    public string? Error
    {
        get => _errorSig is not null ? _errorSig.Value : _error;
        set
        {
            if (_errorSig is not null) _errorSig.Value = value;
            _error = value;
        }
    }

    /// <summary>Optional custom validator delegate returning an error string on failure or <see langword="null"/> when valid.</summary>
    public Func<string?>? Validator { get; set; }

    /// <summary>Optional reset delegate invoked when <see cref="Reset"/> is called.</summary>
    public Action? ResetAction { get; set; }

    /// <summary>Executes <see cref="Validator"/>, updates <see cref="Error"/>, and returns true when valid.</summary>
    public bool Validate()
    {
        if (Validator is not null)
        {
            Error = Validator();
        }
        return string.IsNullOrEmpty(Error);
    }

    /// <summary>Clears <see cref="Error"/> and invokes <see cref="ResetAction"/>.</summary>
    public void Reset()
    {
        Error = null;
        ResetAction?.Invoke();
    }

    /// <inheritdoc />
    protected override void BuildAdmStyles(StyleSheetBuilder css, in AdmThemeToken token)
    {
        css.Rule(".adm-form-item")
           .FlexColumn()
           .Width(CssLength.Percent(100f))
           .Padding(12f)
           .Gap(6f)
           .Background(token.ColorBackground)
           .BorderWidth(token.HairlineWidth)
           .BorderColor(token.ColorBorder);

        css.Rule(".adm-form-item-horizontal")
           .FlexRow()
           .AlignCenter()
           .Gap(12f);

        css.Rule(".adm-form-item-label")
           .FlexRow()
           .AlignCenter()
           .Gap(4f)
           .Color(token.ColorTextSecondary)
           .FontSize(token.FontSizeMD);

        css.Rule(".adm-form-item-label-horizontal")
           .Width(96f);

        css.Rule(".adm-form-item-required")
           .Color(token.ColorDanger);

        css.Rule(".adm-form-item-control")
           .FlexColumn()
           .FlexGrow(1f)
           .Gap(4f);

        css.Rule(".adm-form-item-help")
           .FontSize(token.FontSizeSM)
           .Color(token.ColorWeak);

        css.Rule(".adm-form-item-error")
           .FontSize(token.FontSizeSM)
           .Color(token.ColorDanger);
    }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var scheduler = ReactiveScheduler.Current;
        _layoutSig = new Signal<AdmFormLayout>(_layout, scheduler);
        _labelSig = new Signal<string?>(_label, scheduler);
        _requiredSig = new Signal<bool>(_required, scheduler);
        _helpSig = new Signal<string?>(_help, scheduler);
        _errorSig = new Signal<string?>(_error, scheduler);

        var root = Ui.Div("adm-form-item")
            .ClassWhen("adm-form-item-horizontal", () => Layout == AdmFormLayout.Horizontal)
            .Children(b =>
            {
                b.If(
                    () => !string.IsNullOrEmpty(Label),
                    () => Ui.Div("adm-form-item-label")
                        .ClassWhen("adm-form-item-label-horizontal", () => Layout == AdmFormLayout.Horizontal)
                        .Children(lbl =>
                        {
                            lbl.If(() => Required, () => Ui.Text("*").Class("adm-form-item-required"));
                            lbl.Text(() => Label);
                        }));

                b.Div("adm-form-item-control", ctrl =>
                {
                    ctrl.Slot();
                    ctrl.If(() => !string.IsNullOrEmpty(Error), () => Ui.Text(() => Error).Class("adm-form-item-error"));
                    ctrl.If(() => string.IsNullOrEmpty(Error) && !string.IsNullOrEmpty(Help), () => Ui.Text(() => Help).Class("adm-form-item-help"));
                });
            });

        return ConfigureRoot(
            root,
            defaultRole: SemanticsRole.Group,
            defaultNameGetter: () => Label ?? Name,
            helpTextGetter: () => !string.IsNullOrEmpty(Error) ? Error : Help);
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        base.OnUnmounting();
        _layoutSig = null;
        _labelSig = null;
        _requiredSig = null;
        _helpSig = null;
        _errorSig = null;
    }
}

/// <summary>
/// Ant Design Mobile v5 Form container coordinating field layout, aggregate <see cref="Validate"/>, and <see cref="Reset"/>.
/// </summary>
public sealed class AdmForm : AdmComponentBase
{
    /// <summary>Scoped style key for <see cref="AdmForm"/>.</summary>
    public static readonly ComponentStyleKey ComponentKey = ComponentStyleKey.Register("WowUI.AntDesign.Mobile.AdmForm");

    private readonly List<AdmFormItem> _registeredItems = new(8);

    private AdmFormLayout _layout = AdmFormLayout.Vertical;
    private Signal<AdmFormLayout>? _layoutSig;

    private bool _disabled;
    private Signal<bool>? _disabledSig;

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ComponentKey;

    /// <summary>Default layout applied to registered <see cref="AdmFormItem"/> fields.</summary>
    public AdmFormLayout Layout
    {
        get => _layoutSig is not null ? _layoutSig.Value : _layout;
        set
        {
            if (_layoutSig is not null) _layoutSig.Value = value;
            _layout = value;
            for (var i = 0; i < _registeredItems.Count; i++)
            {
                _registeredItems[i].Layout = value;
            }
        }
    }

    /// <summary>Disables form submission.</summary>
    public bool Disabled
    {
        get => _disabledSig is not null ? _disabledSig.Value : _disabled;
        set
        {
            if (_disabledSig is not null) _disabledSig.Value = value;
            _disabled = value;
        }
    }

    /// <summary>Registered <see cref="AdmFormItem"/> fields controlled by this form.</summary>
    public IReadOnlyList<AdmFormItem> Items => _registeredItems;

    /// <summary>Raised when <see cref="Validate"/> succeeds.</summary>
    public Action? OnFinish { get; set; }

    /// <summary>Raised when <see cref="Validate"/> fails, reporting failing item names and error messages.</summary>
    public Action<IReadOnlyList<(string Name, string Error)>>? OnFinishFailed { get; set; }

    /// <summary>Registers a field with this form for aggregate validation and reset.</summary>
    public void RegisterItem(AdmFormItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (!_registeredItems.Contains(item))
        {
            item.Layout = Layout;
            _registeredItems.Add(item);
        }
    }

    /// <summary>Validates all registered <see cref="AdmFormItem"/> fields and invokes <see cref="OnFinish"/> or <see cref="OnFinishFailed"/>.</summary>
    public bool Validate()
    {
        List<(string Name, string Error)>? failures = null;
        for (var i = 0; i < _registeredItems.Count; i++)
        {
            var item = _registeredItems[i];
            if (!item.Validate())
            {
                failures ??= new List<(string, string)>(2);
                failures.Add((item.Name, item.Error ?? string.Empty));
            }
        }

        if (failures is null || failures.Count == 0)
        {
            OnFinish?.Invoke();
            return true;
        }

        OnFinishFailed?.Invoke(failures);
        return false;
    }

    /// <summary>Resets all registered <see cref="AdmFormItem"/> fields and clears validation errors.</summary>
    public void Reset()
    {
        for (var i = 0; i < _registeredItems.Count; i++)
        {
            _registeredItems[i].Reset();
        }
    }

    /// <inheritdoc />
    protected override void BuildAdmStyles(StyleSheetBuilder css, in AdmThemeToken token)
    {
        css.Rule(".adm-form")
           .FlexColumn()
           .Width(CssLength.Percent(100f))
           .Background(token.ColorBox)
           .Gap(12f);

        css.Rule(".adm-form-footer")
           .Padding(12f);
    }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var scheduler = ReactiveScheduler.Current;
        _layoutSig = new Signal<AdmFormLayout>(_layout, scheduler);
        _disabledSig = new Signal<bool>(_disabled, scheduler);

        var root = Ui.Div("adm-form", b =>
        {
            b.Slot();
            b.If(() => HasSlot("footer"), () => Ui.Div("adm-form-footer", f => f.Slot("footer")));
        });

        return ConfigureRoot(root, defaultRole: SemanticsRole.Group, defaultNameGetter: () => "Form");
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        base.OnUnmounting();
        _layoutSig = null;
        _disabledSig = null;
    }
}
