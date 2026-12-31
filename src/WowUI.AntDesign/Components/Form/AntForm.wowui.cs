using WowUI.Core;
using WowUI.Layout;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Label/control layout orientation for <see cref="AntForm"/> and <see cref="AntFormItem{TValue}"/>.</summary>
public enum AntFormLayout : byte
{
    /// <summary>Label placed beside the control in a horizontal row.</summary>
    Horizontal = 0,
    /// <summary>Label stacked above the control in a vertical column.</summary>
    Vertical = 1,
    /// <summary>Form items arranged horizontally in a wrapping flex row.</summary>
    Inline = 2
}

/// <summary>Result of evaluating one or more <see cref="FormRule{TValue}"/> rules.</summary>
public readonly record struct AntValidationResult(
    bool IsValid,
    string? Message = null,
    AntFormStatus Status = AntFormStatus.Default)
{
    /// <summary>Successful validation result.</summary>
    public static readonly AntValidationResult Ok = new(true, null, AntFormStatus.Default);

    /// <summary>Failed validation result with <see cref="AntFormStatus.Error"/>.</summary>
    public static AntValidationResult Error(string message)
        => new(false, message ?? "Validation failed.", AntFormStatus.Error);

    /// <summary>Non-blocking warning result with <see cref="AntFormStatus.Warning"/>.</summary>
    public static AntValidationResult Warning(string message)
        => new(true, message, AntFormStatus.Warning);
}

/// <summary>
/// Zero-reflection, strongly typed, composable validation rule for <see cref="AntFormItem{TValue}"/>.
/// Construct instances via <see cref="FormRules"/> factory helpers or the public constructor.
/// </summary>
public sealed class FormRule<TValue>
{
    private readonly Func<TValue, AntValidationResult> _evaluator;

    /// <summary>Creates a custom typed validation rule.</summary>
    public FormRule(Func<TValue, AntValidationResult> evaluator, bool isRequired = false)
    {
        ArgumentNullException.ThrowIfNull(evaluator);
        _evaluator = evaluator;
        IsRequired = isRequired;
    }

    /// <summary>True when this rule marks the field as required (displays the required asterisk).</summary>
    public bool IsRequired { get; }

    /// <summary>Evaluates this rule against <paramref name="value"/>.</summary>
    public AntValidationResult Evaluate(TValue value) => _evaluator(value);
}

/// <summary>
/// Zero-reflection factory helpers creating composable <see cref="FormRule{TValue}"/> instances
/// (<see cref="Required{TValue}"/>, <see cref="MinLength"/>, <see cref="MaxLength"/>,
/// <see cref="Range{TValue}"/>, <see cref="Predicate{TValue}"/>, <see cref="Custom{TValue}"/>).
/// </summary>
public static class FormRules
{
    /// <summary>Requires a non-null value (and non-whitespace for <see cref="string"/> values).</summary>
    public static FormRule<TValue> Required<TValue>(string? message = null)
    {
        var msg = message ?? "This field is required.";
        return new FormRule<TValue>(value =>
        {
            if (value is null) return AntValidationResult.Error(msg);
            if (value is string s && string.IsNullOrWhiteSpace(s)) return AntValidationResult.Error(msg);
            return AntValidationResult.Ok;
        }, isRequired: true);
    }

    /// <summary>Requires string values to have length at least <paramref name="minLength"/>.</summary>
    public static FormRule<string> MinLength(int minLength, string? message = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(minLength);
        var msg = message ?? $"Must be at least {minLength} characters.";
        return new FormRule<string>(value =>
            value is null || value.Length >= minLength ? AntValidationResult.Ok : AntValidationResult.Error(msg));
    }

    /// <summary>Requires string values to have length at most <paramref name="maxLength"/>.</summary>
    public static FormRule<string> MaxLength(int maxLength, string? message = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxLength);
        var msg = message ?? $"Must be at most {maxLength} characters.";
        return new FormRule<string>(value =>
            value is null || value.Length <= maxLength ? AntValidationResult.Ok : AntValidationResult.Error(msg));
    }

    /// <summary>Requires numeric values (<c>int</c>, <c>long</c>, <c>float</c>, <c>double</c>, <c>decimal</c>) to lie within [<paramref name="min"/>, <paramref name="max"/>].</summary>
    public static FormRule<TValue> Range<TValue>(double min, double max, string? message = null)
    {
        var msg = message ?? $"Value must be between {min} and {max}.";
        return new FormRule<TValue>(value =>
        {
            if (!TryExtractNumeric(value, out var num))
            {
                return AntValidationResult.Ok;
            }
            return num >= min && num <= max ? AntValidationResult.Ok : AntValidationResult.Error(msg);
        });
    }

    /// <summary>Validates using a typed predicate delegate without reflection.</summary>
    public static FormRule<TValue> Predicate<TValue>(
        Func<TValue, bool> predicate,
        string message,
        AntFormStatus failureStatus = AntFormStatus.Error)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        return new FormRule<TValue>(value =>
        {
            if (predicate(value)) return AntValidationResult.Ok;
            return failureStatus == AntFormStatus.Warning
                ? AntValidationResult.Warning(message)
                : AntValidationResult.Error(message);
        });
    }

    /// <summary>Validates using a custom typed evaluator returning an <see cref="AntValidationResult"/>.</summary>
    public static FormRule<TValue> Custom<TValue>(Func<TValue, AntValidationResult> validator)
    {
        ArgumentNullException.ThrowIfNull(validator);
        return new FormRule<TValue>(validator);
    }

    private static bool TryExtractNumeric<TValue>(TValue value, out double numeric)
    {
        switch (value)
        {
            case double d: numeric = d; return double.IsFinite(d);
            case float f: numeric = f; return float.IsFinite(f);
            case decimal m: numeric = (double)m; return true;
            case int i: numeric = i; return true;
            case long l: numeric = l; return true;
            case short s: numeric = s; return true;
            case byte b: numeric = b; return true;
            default: numeric = 0.0; return false;
        }
    }
}

/// <summary>Non-generic field contract allowing <see cref="AntFormController"/> to validate/reset heterogeneous typed <see cref="AntFormItem{TValue}"/> fields with zero reflection.</summary>
public interface IAntFormField
{
    /// <summary>Unique field key inside the owning <see cref="AntFormController"/>.</summary>
    string Name { get; }

    /// <summary>Current validation status.</summary>
    AntFormStatus Status { get; }

    /// <summary>Current error or warning message, or <see langword="null"/> when clean.</summary>
    string? ErrorMessage { get; }

    /// <summary>Runs all configured rules for this field and updates UI status/explain text.</summary>
    AntValidationResult Validate();

    /// <summary>Resets this field to its initial value and clears validation status/messages.</summary>
    void Reset();

    /// <summary>Clears validation status and error message without modifying the field value.</summary>
    void ClearValidation();
}

/// <summary>
/// Zero-reflection controller orchestrating <see cref="Validate"/>, <see cref="ValidateField"/>,
/// <see cref="ResetFields"/>, and <see cref="ClearValidate"/> across typed <see cref="AntFormItem{TValue}"/> fields.
/// </summary>
public sealed class AntFormController
{
    private readonly List<IAntFormField> _fields = [];

    /// <summary>Number of currently registered form fields.</summary>
    public int FieldCount => _fields.Count;

    /// <summary>True when at least one registered field currently has <see cref="AntFormStatus.Error"/>.</summary>
    public bool HasErrors
    {
        get
        {
            for (var i = 0; i < _fields.Count; i++)
            {
                if (_fields[i].Status == AntFormStatus.Error) return true;
            }
            return false;
        }
    }

    /// <summary>Raised after <see cref="Validate"/> finishes with overall validity.</summary>
    public event Action<bool>? ValidationCompleted;

    /// <summary>Registers a form field with this controller.</summary>
    public void RegisterField(IAntFormField field)
    {
        ArgumentNullException.ThrowIfNull(field);
        for (var i = 0; i < _fields.Count; i++)
        {
            if (ReferenceEquals(_fields[i], field)) return;
        }
        _fields.Add(field);
    }

    /// <summary>Unregisters a form field from this controller.</summary>
    public bool UnregisterField(IAntFormField field)
    {
        ArgumentNullException.ThrowIfNull(field);
        for (var i = _fields.Count - 1; i >= 0; i--)
        {
            if (ReferenceEquals(_fields[i], field))
            {
                _fields.RemoveAt(i);
                return true;
            }
        }
        return false;
    }

    /// <summary>Validates all registered fields, syncing error status and messages to each item and child input.</summary>
    public bool Validate()
    {
        var allValid = true;
        for (var i = 0; i < _fields.Count; i++)
        {
            var result = _fields[i].Validate();
            if (!result.IsValid || result.Status == AntFormStatus.Error)
            {
                allValid = false;
            }
        }

        ValidationCompleted?.Invoke(allValid);
        return allValid;
    }

    /// <summary>Validates a single registered field by <paramref name="fieldName"/>.</summary>
    public AntValidationResult ValidateField(string fieldName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fieldName);
        for (var i = 0; i < _fields.Count; i++)
        {
            if (string.Equals(_fields[i].Name, fieldName, StringComparison.Ordinal))
            {
                return _fields[i].Validate();
            }
        }
        throw new KeyNotFoundException($"Form field '{fieldName}' is not registered in this AntFormController.");
    }

    /// <summary>Resets all registered fields to their initial values and clears all validation errors.</summary>
    public void ResetFields()
    {
        for (var i = 0; i < _fields.Count; i++)
        {
            _fields[i].Reset();
        }
    }

    /// <summary>Clears validation errors on a specific field (or all fields when <paramref name="fieldName"/> is null).</summary>
    public void ClearValidate(string? fieldName = null)
    {
        for (var i = 0; i < _fields.Count; i++)
        {
            if (fieldName is null || string.Equals(_fields[i].Name, fieldName, StringComparison.Ordinal))
            {
                _fields[i].ClearValidation();
            }
        }
    }

    /// <summary>Returns a snapshot map of all fields currently in <see cref="AntFormStatus.Error"/>.</summary>
    public Dictionary<string, string> GetErrors()
    {
        var errors = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i < _fields.Count; i++)
        {
            var f = _fields[i];
            if (f.Status == AntFormStatus.Error && !string.IsNullOrEmpty(f.ErrorMessage))
            {
                errors[f.Name] = f.ErrorMessage!;
            }
        }
        return errors;
    }
}

/// <summary>Non-generic CSS-in-C# stylesheet factory for <see cref="AntForm"/> and <see cref="AntFormItem{TValue}"/>.</summary>
public static class AntFormStyles
{
    public static readonly ComponentStyleKey StyleKey = ComponentStyleKey.Register("AntForm");
    public static readonly ushort ClassForm = CssAtomRegistry.Intern("ant-form");
    public static readonly ushort ClassFormInline = CssAtomRegistry.Intern("ant-form-inline");
    public static readonly ushort ClassItem = CssAtomRegistry.Intern("ant-form-item");
    public static readonly ushort ClassItemVertical = CssAtomRegistry.Intern("ant-form-item-vertical");
    public static readonly ushort ClassLabelWrap = CssAtomRegistry.Intern("ant-form-item-label");
    public static readonly ushort ClassLabelWrapVertical = CssAtomRegistry.Intern("ant-form-item-label-vertical");
    public static readonly ushort ClassRequiredMark = CssAtomRegistry.Intern("ant-form-item-required");
    public static readonly ushort ClassLabelText = CssAtomRegistry.Intern("ant-form-item-label-text");
    public static readonly ushort ClassControlWrap = CssAtomRegistry.Intern("ant-form-item-control");
    public static readonly ushort ClassExplain = CssAtomRegistry.Intern("ant-form-item-explain");
    public static readonly ushort ClassExplainError = CssAtomRegistry.Intern("ant-form-item-explain-error");
    public static readonly ushort ClassExplainWarning = CssAtomRegistry.Intern("ant-form-item-explain-warning");

    public static ResolvedStyleSheet Generate(in FormToken token)
    {
        var t = token;
        var a = t.Alias;
        var css = new StyleSheetBuilder(StyleKey.ScopeId);

        css.Rule(ClassForm)
            .FlexColumn()
            .Color(a.ColorText)
            .FontSize(a.FontSize);

        css.Rule(ClassForm, ClassFormInline)
            .FlexRow()
            .Gap(a.Margin);

        css.Rule(ClassItem)
            .FlexRow()
            .Margin(new CssEdgeInsets(CssLength.Px(0f), CssLength.Px(0f), CssLength.Px(t.ItemMarginBottom), CssLength.Px(0f)));

        css.Rule(ClassItem, ClassItemVertical)
            .FlexColumn();

        css.Rule(ClassLabelWrap)
            .FlexRow()
            .AlignCenter()
            .Height(t.LabelHeight)
            .Margin(new CssEdgeInsets(CssLength.Px(0f), CssLength.Px(t.LabelColonMarginInlineEnd), CssLength.Px(0f), CssLength.Px(0f)));

        css.Rule(ClassLabelWrap, ClassLabelWrapVertical)
            .Height(CssLength.Auto)
            .Padding(new CssEdgeInsets(CssLength.Px(0f), CssLength.Px(0f), CssLength.Px(t.VerticalLabelPaddingBottom), CssLength.Px(0f)))
            .Margin(0f);

        css.Rule(ClassRequiredMark)
            .Color(t.LabelRequiredMarkColor)
            .FontSize(t.LabelFontSize)
            .Margin(new CssEdgeInsets(CssLength.Px(0f), CssLength.Px(4f), CssLength.Px(0f), CssLength.Px(0f)));

        css.Rule(ClassLabelText)
            .Color(t.LabelColor)
            .FontSize(t.LabelFontSize);

        css.Rule(ClassControlWrap)
            .FlexColumn()
            .FlexGrow(1f);

        css.Rule(ClassExplain)
            .Color(a.ColorTextDescription)
            .FontSize(t.ExplainFontSize)
            .Margin(new CssEdgeInsets(CssLength.Px(2f), CssLength.Px(0f), CssLength.Px(0f), CssLength.Px(0f)));

        css.Rule(ClassExplain, ClassExplainError)
            .Color(t.ErrorColor);

        css.Rule(ClassExplain, ClassExplainWarning)
            .Color(t.WarningColor);

        return css.Build();
    }
}

/// <summary>Internal hook allowing <see cref="AntForm"/> to inject shared controller &amp; layout into child <see cref="AntFormItem{TValue}"/> instances without reflection.</summary>
internal interface IAntFormItemHostTarget
{
    void AttachFormContext(AntFormController controller, AntFormLayout layout, bool colon, float labelWidth);
}

/// <summary>
/// Ant Design v5 Form container coordinating <see cref="AntFormController"/>, layout orientation,
/// validation submission (<see cref="Submit"/>), and resetting (<see cref="ResetFields"/>).
/// </summary>
public sealed partial class AntForm(AntFormController? controller = null)
{

    /// <summary>Form validation and reset controller shared with all mounted <see cref="AntFormItem{TValue}"/> children.</summary>
    public AntFormController Controller { get; } = controller ?? new AntFormController();

    /// <summary>Form layout orientation (<c>Horizontal</c>, <c>Vertical</c>, or <c>Inline</c>).</summary>
    public AntFormLayout Layout { get; set { if (field == value) return; field = value; SyncLayoutAndItems(); } } = AntFormLayout.Horizontal;

    /// <summary>Appends a colon (<c>:</c>) after horizontal labels when <see langword="true"/>.</summary>
    public bool Colon { get; set { if (field == value) return; field = value; SyncLayoutAndItems(); } } = true;

    /// <summary>Default fixed label column width (in logical pixels) for horizontal form layouts.</summary>
    public float LabelWidth { get; set { var next = MathF.Max(0f, value); if (field == next) return; field = next; SyncLayoutAndItems(); } } = 120f;

    /// <summary>Declarative form items mounted inside this form.</summary>
    public IReadOnlyList<WowComponent>? Children { get; set; }

    /// <summary>Callback invoked when <see cref="Submit"/> succeeds with zero validation errors.</summary>
    public Action? OnFinish { get; set; }

    /// <summary>Callback invoked when <see cref="Submit"/> fails validation, receiving field error messages.</summary>
    public Action<IReadOnlyDictionary<string, string>>? OnFinishFailed { get; set; }

    internal static readonly System.Runtime.CompilerServices.ConditionalWeakTable<NodeArena, Stack<AntForm>> AmbientFormStacks = [];
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<NodeArena, Dictionary<NodeId, AntForm>> SubtreeForms = [];
    private readonly List<IAntFormItemHostTarget> _attachedSlotItems = [];

    internal static AntForm? TryGetAmbientForm(NodeArena arena, NodeId node = default)
    {
        if (!node.IsNone && arena.IsAlive(node) && SubtreeForms.TryGetValue(arena, out var map) && map.Count > 0)
        {
            var cur = node;
            while (!cur.IsNone && arena.IsAlive(cur))
            {
                if (map.TryGetValue(cur, out var form))
                {
                    return form;
                }
                cur = arena.GetTopology(cur).Parent;
            }
        }
        return AmbientFormStacks.TryGetValue(arena, out var stack) && stack.Count > 0 ? stack.Peek() : null;
    }

    internal void RegisterAmbientItem(IAntFormItemHostTarget item)
    {
        if (!_attachedSlotItems.Contains(item))
        {
            _attachedSlotItems.Add(item);
        }
        item.AttachFormContext(Controller, Layout, Colon, LabelWidth);
    }

    internal void UnregisterAmbientItem(IAntFormItemHostTarget item)
    {
        _attachedSlotItems.Remove(item);
    }

    /// <summary>Validates all registered fields and dispatches <see cref="OnFinish"/> or <see cref="OnFinishFailed"/>.</summary>
    public bool Submit()
    {
        if (Controller.Validate())
        {
            OnFinish?.Invoke();
            return true;
        }

        OnFinishFailed?.Invoke(Controller.GetErrors());
        return false;
    }

    /// <summary>Resets all registered fields to their initial values and clears validation messages.</summary>
    public void ResetFields() => Controller.ResetFields();

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables) => AttachArena(ctx.Arena);

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var formNode = rootNode;
        var arena = ctx.Arena;
        ApplyLayout(arena, formNode);
        ApplyRootSemantics(arena, formNode, role: SemanticsRole.Group, name: "Form");

        if (Children is not null)
        {
            for (var i = 0; i < Children.Count; i++)
            {
                if (Children[i] is IAntFormItemHostTarget item)
                {
                    item.AttachFormContext(Controller, Layout, Colon, LabelWidth);
                }
            }
        }
        for (var i = 0; i < _attachedSlotItems.Count; i++)
        {
            _attachedSlotItems[i].AttachFormContext(Controller, Layout, Colon, LabelWidth);
        }

        var formMap = SubtreeForms.GetValue(arena, static _ => []);
        formMap[formNode] = this;
        disposables.Add(new ActionDisposable(() =>
        {
            if (formMap.TryGetValue(formNode, out var cur) && ReferenceEquals(cur, this))
            {
                formMap.Remove(formNode);
            }
        }));

        var childCtx = ctx.ForChildContainer();
        var ambientStack = AmbientFormStacks.GetValue(arena, static _ => new Stack<AntForm>());
        ambientStack.Push(this);
        try
        {
            MountDeclarativeChildren(Children, ref childCtx, formNode, ref disposables);
            MountSlot(ref childCtx, formNode, ref disposables);
        }
        finally
        {
            if (ambientStack.Count > 0 && ReferenceEquals(ambientStack.Peek(), this))
            {
                ambientStack.Pop();
            }
        }

        BindConfigThemeIfPresent(arena, formNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ConfigProvider? config)
    {
        var patch = config?.ComponentOverrides.Form ?? default;
        var token = FormToken.FromAlias(theme.Alias, in patch);
        var handle = cache.GetOrCreate(in theme, AntFormStyles.StyleKey, in token, patch.GetHash(), AntFormStyles.Generate);
        if (cache.TryGetSheet(handle, out var sheet) && sheet is not null)
        {
            ActiveStyleSheet = sheet;
            StyleResolver.RegisterScopedStyleSheet(arena, sheet);
        }
    }

    private void SyncLayoutAndItems()
    {
        if (!IsMountedAlive || MountedArena is null) return;
        ApplyLayout(MountedArena, RootNode);
        if (Children is not null)
        {
            for (var i = 0; i < Children.Count; i++)
            {
                if (Children[i] is IAntFormItemHostTarget item)
                {
                    item.AttachFormContext(Controller, Layout, Colon, LabelWidth);
                }
            }
        }
        for (var i = 0; i < _attachedSlotItems.Count; i++)
        {
            _attachedSlotItems[i].AttachFormContext(Controller, Layout, Colon, LabelWidth);
        }
    }

    private void ApplyLayout(NodeArena arena, NodeId formNode)
    {
        arena.ToggleClass(formNode, AntFormStyles.ClassFormInline, Layout == AntFormLayout.Inline);
        var table = LayoutStyleTable.For(arena);
        ref var ext = ref table.GetMut(arena, formNode);
        ext.HasFlexDirection = true;
        ext.FlexDirection = Layout == AntFormLayout.Inline ? FlexDirection.Row : FlexDirection.Column;
        ext.FlexWrap = Layout == AntFormLayout.Inline ? FlexWrap.Wrap : FlexWrap.NoWrap;
    }
}

/// <summary>
/// Ant Design v5 strongly typed Form Item (<c>Form.Item</c>) pairing a label, required indicator,
/// child control, typed <see cref="FormRule{TValue}"/> validation rules, and live error/help explain text.
/// Automatically synchronizes <see cref="AntFormStatus.Error"/> / <see cref="AntFormStatus.Warning"/> /
/// <see cref="AntFormStatus.Default"/> to any child control implementing <see cref="IAntFormStatusTarget"/>.
/// </summary>
public sealed partial class AntFormItem<TValue> : IAntFormField, IAntFormItemHostTarget
{
    private AntFormLayout _layout = AntFormLayout.Horizontal;
    private bool _colon = true;
    private float _labelWidth = 120f;
    private bool _hasExplicitLayout;
    private NodeId _labelWrapNode = NodeId.None;
    private NodeId _controlWrapNode = NodeId.None;

    /// <summary>Unique field name used by <see cref="AntFormController.ValidateField"/> and error maps.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Optional human-readable field label.</summary>
    public string? Label { get; set; }

    /// <summary>Explicitly shows the required mark (<c>*</c>) even if no <see cref="FormRule{TValue}.Required"/> rule is present.</summary>
    public bool Required { get; set; }

    /// <summary>True when either <see cref="Required"/> is true or any rule in <see cref="Rules"/> is a required rule.</summary>
    public bool IsEffectivelyRequired
    {
        get
        {
            if (Required) return true;
            if (Rules is null) return false;
            for (var i = 0; i < Rules.Count; i++)
            {
                if (Rules[i].IsRequired) return true;
            }
            return false;
        }
    }

    /// <summary>Field layout orientation (inherited from parent <see cref="AntForm"/> unless explicitly set).</summary>
    public AntFormLayout Layout
    {
        get => _layout;
        set { _hasExplicitLayout = true; _layout = value; SyncLayoutAndExplain(); }
    }

    /// <summary>Initial value restored when <see cref="Reset"/> or <see cref="AntFormController.ResetFields"/> is invoked.</summary>
    public TValue InitialValue { get; set; } = default!;

    /// <summary>Delegate reading the field's live value for validation.</summary>
    public Func<TValue>? ValueGetter { get; set; }

    /// <summary>Delegate writing <see cref="InitialValue"/> back to the field on <see cref="Reset"/>.</summary>
    public Action<TValue>? ValueSetter { get; set; }

    /// <summary>Ordered validation rules evaluated on <see cref="Validate"/>.</summary>
    public IReadOnlyList<FormRule<TValue>>? Rules { get; set; }

    private AntFormController? _explicitController;
    private AntFormController? _inheritedController;
    private AntFormController? _registeredController;
    private bool _isItemMounted;

    /// <summary>Owning form controller (auto-attached when mounted inside <see cref="AntForm"/>).</summary>
    public AntFormController? Controller
    {
        get => _explicitController ?? _inheritedController;
        set
        {
            if (ReferenceEquals(_explicitController, value)) return;
            _explicitController = value;
            SyncControllerRegistration();
        }
    }

    /// <summary>Child form control mounted inside this item (auto-receives <see cref="Status"/> if implementing <see cref="IAntFormStatusTarget"/>).</summary>
    public WowComponent? Control { get; set; }

    /// <summary>Optional custom help text shown when no validation error or warning is active.</summary>
    public string? Help
    {
        get;
        set { field = value; SyncExplainText(); }
    }

    /// <summary>Current validation status.</summary>
    public AntFormStatus Status { get; private set; } = AntFormStatus.Default;

    /// <summary>Current error or warning text, or <see langword="null"/> when valid.</summary>
    public string? ErrorMessage { get; private set; }

    /// <summary>Explain / error message text node.</summary>
    public NodeId ExplainNode { get; private set; } = NodeId.None;

    /// <summary>Label text node.</summary>
    public NodeId LabelTextNode { get; private set; } = NodeId.None;

    /// <summary>Required asterisk (<c>*</c>) node if rendered.</summary>
    public NodeId RequiredMarkNode { get; private set; } = NodeId.None;

    void IAntFormItemHostTarget.AttachFormContext(AntFormController controller, AntFormLayout layout, bool colon, float labelWidth)
    {
        _inheritedController = controller;
        SyncControllerRegistration();
        if (!_hasExplicitLayout)
        {
            _layout = layout;
        }
        _colon = colon;
        _labelWidth = labelWidth;
        SyncLayoutAndExplain();
    }

    private void SyncControllerRegistration()
    {
        var target = _isItemMounted ? (_explicitController ?? _inheritedController) : null;
        if (ReferenceEquals(_registeredController, target)) return;
        _registeredController?.UnregisterField(this);
        _registeredController = target;
        _registeredController?.RegisterField(this);
    }

    /// <summary>Evaluates all <see cref="Rules"/> against the live value, updating <see cref="Status"/>, <see cref="ErrorMessage"/>, and child control status.</summary>
    public AntValidationResult Validate()
    {
        var current = ValueGetter is not null ? ValueGetter() : InitialValue;
        var result = AntValidationResult.Ok;

        if (Rules is not null)
        {
            for (var i = 0; i < Rules.Count; i++)
            {
                var r = Rules[i].Evaluate(current);
                if (!r.IsValid || r.Status == AntFormStatus.Error)
                {
                    result = r;
                    break;
                }
                if (r.Status == AntFormStatus.Warning && result.Status == AntFormStatus.Default)
                {
                    result = r;
                }
            }
        }

        ApplyValidationState(result.Status, result.Message);
        return result;
    }

    /// <summary>Resets the bound control value to <see cref="InitialValue"/> and clears validation state.</summary>
    public void Reset()
    {
        ValueSetter?.Invoke(InitialValue);
        ClearValidation();
    }

    /// <summary>Clears validation status and error text on both this item and its child control.</summary>
    public void ClearValidation() => ApplyValidationState(AntFormStatus.Default, null);

    private AntForm? _boundAmbientForm;

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        if (Controller is null && AntForm.TryGetAmbientForm(ctx.Arena) is { } ambientForm)
        {
            _boundAmbientForm = ambientForm;
            ambientForm.RegisterAmbientItem(this);
            disposables.Add(new ActionDisposable(() =>
            {
                ambientForm.UnregisterAmbientItem(this);
                _boundAmbientForm = null;
            }));
        }
    }

    protected override void OnMounted()
    {
        base.OnMounted();
        if (_explicitController is null && _inheritedController is null && _boundAmbientForm is null && MountedArena is { } arena && !RootNode.IsNone && arena.IsAlive(RootNode))
        {
            if (AntForm.TryGetAmbientForm(arena, RootNode) is { } ancestorForm)
            {
                _boundAmbientForm = ancestorForm;
                ancestorForm.RegisterAmbientItem(this);
                SyncControllerRegistration();
            }
        }
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var itemNode = rootNode;
        var arena = ctx.Arena;

        if (!string.IsNullOrEmpty(Label))
        {
            _labelWrapNode = ctx.CreateElement(ElementTag.Div, "ant-form-item-label");
            StyleResolver.SetNodeScope(arena, _labelWrapNode, AntFormStyles.StyleKey.ScopeId);
            arena.ToggleClass(_labelWrapNode, AntFormStyles.ClassLabelWrap, true);
            arena.AppendChild(itemNode, _labelWrapNode);

            if (IsEffectivelyRequired)
            {
                RequiredMarkNode = ctx.CreateText(_labelWrapNode, "*", "ant-form-item-required");
                StyleResolver.SetNodeScope(arena, RequiredMarkNode, AntFormStyles.StyleKey.ScopeId);
                arena.ToggleClass(RequiredMarkNode, AntFormStyles.ClassRequiredMark, true);
            }
            else
            {
                RequiredMarkNode = NodeId.None;
            }

            var labelFormatted = _colon && _layout == AntFormLayout.Horizontal ? $"{Label}:" : Label;
            LabelTextNode = ctx.CreateText(_labelWrapNode, labelFormatted, "ant-form-item-label-text");
            StyleResolver.SetNodeScope(arena, LabelTextNode, AntFormStyles.StyleKey.ScopeId);
            arena.ToggleClass(LabelTextNode, AntFormStyles.ClassLabelText, true);
        }
        else
        {
            _labelWrapNode = NodeId.None;
            RequiredMarkNode = NodeId.None;
            LabelTextNode = NodeId.None;
        }

        _controlWrapNode = ctx.CreateElement(ElementTag.Div, "ant-form-item-control");
        StyleResolver.SetNodeScope(arena, _controlWrapNode, AntFormStyles.StyleKey.ScopeId);
        arena.ToggleClass(_controlWrapNode, AntFormStyles.ClassControlWrap, true);
        LayoutStyleTable.Edit(arena, _controlWrapNode).MinWidth = LayoutLength.Px(0f);
        arena.AppendChild(itemNode, _controlWrapNode);

        var childCtx = ctx.ForChildContainer();
        if (Control is not null)
        {
            MountDeclarativeChildren([Control], ref childCtx, _controlWrapNode, ref disposables);
        }
        MountSlot(ref childCtx, _controlWrapNode, ref disposables);

        ExplainNode = ctx.CreateText(_controlWrapNode, string.Empty, "ant-form-item-explain");
        StyleResolver.SetNodeScope(arena, ExplainNode, AntFormStyles.StyleKey.ScopeId);
        arena.ToggleClass(ExplainNode, AntFormStyles.ClassExplain, true);

        ApplyLayout(arena, itemNode);
        ApplyExplainText(arena);

        _isItemMounted = true;
        SyncControllerRegistration();
        disposables.Add(new ActionDisposable(() =>
        {
            _isItemMounted = false;
            SyncControllerRegistration();
        }));

        BindConfigThemeIfPresent(arena, itemNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ConfigProvider? config)
    {
        var patch = config?.ComponentOverrides.Form ?? default;
        var token = FormToken.FromAlias(theme.Alias, in patch);
        var handle = cache.GetOrCreate(in theme, AntFormStyles.StyleKey, in token, patch.GetHash(), AntFormStyles.Generate);
        if (cache.TryGetSheet(handle, out var sheet) && sheet is not null)
        {
            ActiveStyleSheet = sheet;
            StyleResolver.RegisterScopedStyleSheet(arena, sheet);
        }
    }

    protected override void OnUnmounting()
    {
        _isItemMounted = false;
        SyncControllerRegistration();
        if (_boundAmbientForm is { } form)
        {
            form.UnregisterAmbientItem(this);
            _boundAmbientForm = null;
        }
        _inheritedController = null;
        _labelWrapNode = NodeId.None;
        RequiredMarkNode = NodeId.None;
        LabelTextNode = NodeId.None;
        _controlWrapNode = NodeId.None;
        ExplainNode = NodeId.None;
        base.OnUnmounting();
    }

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="candidate"/> sits under <paramref name="ancestor"/> without crossing
    /// one of <paramref name="nestedItemRoots"/>, whose controls belong to that nearer form item.
    /// </summary>
    private static bool IsDescendantOf(NodeArena arena, NodeId candidate, NodeId ancestor, List<NodeId>? nestedItemRoots)
    {
        var cur = candidate;
        while (!cur.IsNone && arena.IsAlive(cur))
        {
            if (cur == ancestor) return true;
            if (nestedItemRoots is not null && nestedItemRoots.Contains(cur)) return false;
            cur = arena.GetTopology(cur).Parent;
        }
        return false;
    }

    private List<NodeId>? CollectNestedItemRoots(NodeArena arena)
    {
        List<NodeId>? roots = null;
        var mounted = arena.MountedComponents;
        for (var i = 0; i < mounted.Count; i++)
        {
            var comp = mounted[i];
            if (comp is IAntFormItemHostTarget
                && !ReferenceEquals(comp, this)
                && !comp.RootNode.IsNone
                && IsDescendantOf(arena, comp.RootNode, _controlWrapNode, nestedItemRoots: null))
            {
                (roots ??= []).Add(comp.RootNode);
            }
        }
        return roots;
    }

    private void ApplyValidationState(AntFormStatus status, string? message)
    {
        Status = status;
        ErrorMessage = message;

        if (Control is IAntFormStatusTarget statusTarget)
        {
            statusTarget.Status = status;
        }

        if (MountedArena is { } arena && !_controlWrapNode.IsNone && arena.IsAlive(_controlWrapNode))
        {
            var nestedItemRoots = CollectNestedItemRoots(arena);
            var mounted = arena.MountedComponents;
            for (var i = 0; i < mounted.Count; i++)
            {
                var comp = mounted[i];
                if (!ReferenceEquals(comp, this)
                    && !ReferenceEquals(comp, Control)
                    && comp is IAntFormStatusTarget slotTarget
                    && !comp.RootNode.IsNone
                    && arena.IsAlive(comp.RootNode)
                    && IsDescendantOf(arena, comp.RootNode, _controlWrapNode, nestedItemRoots))
                {
                    slotTarget.Status = status;
                }
            }
        }

        SyncExplainText();
    }

    private void SyncLayoutAndExplain()
    {
        if (!IsMountedAlive || MountedArena is null) return;
        ApplyLayout(MountedArena, RootNode);
        ApplyExplainText(MountedArena);
        StyleResolver.ResolveTree(MountedArena, RootNode);
    }

    private void SyncExplainText()
    {
        if (!IsMountedAlive || MountedArena is null) return;
        ApplyExplainText(MountedArena);
    }

    private void ApplyLayout(NodeArena arena, NodeId itemNode)
    {
        var isVertical = _layout == AntFormLayout.Vertical;
        arena.ToggleClass(itemNode, AntFormStyles.ClassItemVertical, isVertical);

        var table = LayoutStyleTable.For(arena);
        ref var ext = ref table.GetMut(arena, itemNode);
        ext.HasFlexDirection = true;
        ext.FlexDirection = isVertical ? FlexDirection.Column : FlexDirection.Row;

        if (!_labelWrapNode.IsNone && arena.IsAlive(_labelWrapNode))
        {
            arena.ToggleClass(_labelWrapNode, AntFormStyles.ClassLabelWrapVertical, isVertical);
            ref var lblExt = ref table.GetMut(arena, _labelWrapNode);
            lblExt.Width = !isVertical && _labelWidth > 0f ? LayoutLength.Px(_labelWidth) : LayoutLength.Auto;
        }

        if (!LabelTextNode.IsNone && arena.IsAlive(LabelTextNode) && !string.IsNullOrEmpty(Label))
        {
            arena.SetText(LabelTextNode, _colon && _layout == AntFormLayout.Horizontal ? $"{Label}:" : Label);
        }
    }

    private void ApplyExplainText(NodeArena arena)
    {
        if (ExplainNode.IsNone || !arena.IsAlive(ExplainNode)) return;
        var text = !string.IsNullOrEmpty(ErrorMessage) ? ErrorMessage : (Help ?? string.Empty);
        arena.SetText(ExplainNode, text);
        arena.ToggleClass(ExplainNode, AntFormStyles.ClassExplainError, Status == AntFormStatus.Error);
        arena.ToggleClass(ExplainNode, AntFormStyles.ClassExplainWarning, Status == AntFormStatus.Warning);
        StyleResolver.SetDataAttribute(arena, ExplainNode, "data-status", Status switch
        {
            AntFormStatus.Error => "error",
            AntFormStatus.Warning => "warning",
            _ => null
        });
        StyleResolver.ResolveNode(arena, ExplainNode);
    }
}
