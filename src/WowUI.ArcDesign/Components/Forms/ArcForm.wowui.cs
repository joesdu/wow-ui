using System.Runtime.CompilerServices;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Label and field layout mode for <see cref="ArcForm"/> and <see cref="ArcFormItem{TValue}"/>.</summary>
public enum ArcFormLayout : byte
{
    /// <summary>Label stacked vertically above each field control (Arc Design default).</summary>
    Vertical = 0,

    /// <summary>Label placed horizontally beside each field control.</summary>
    Horizontal = 1,

    /// <summary>Form items arranged horizontally in a wrapping flex row.</summary>
    Inline = 2
}

/// <summary>Immutable outcome produced by evaluating <see cref="ArcFormRule{TValue}"/> validation rules.</summary>
public readonly record struct ArcValidationResult(
    bool IsValid,
    string? Message = null,
    ArcStatus Status = ArcStatus.Default)
{
    /// <summary>Successful validation result with no error or warning message.</summary>
    public static readonly ArcValidationResult Ok = new(true, null, ArcStatus.Default);

    /// <summary>Failed validation result carrying <see cref="ArcStatus.Danger"/>.</summary>
    public static ArcValidationResult Error(string message)
        => new(false, message ?? "Validation failed.", ArcStatus.Danger);

    /// <summary>Non-blocking warning result carrying <see cref="ArcStatus.Warning"/>.</summary>
    public static ArcValidationResult Warning(string message)
        => new(true, message, ArcStatus.Warning);
}

/// <summary>
/// Zero-reflection, strongly typed validation rule evaluated by <see cref="ArcFormItem{TValue}"/>.
/// Construct instances via <see cref="ArcFormRules"/> or the public constructor.
/// </summary>
public sealed class ArcFormRule<TValue>
{
    private readonly Func<TValue, ArcValidationResult> _evaluator;

    /// <summary>Creates a strongly typed validation rule without reflection.</summary>
    public ArcFormRule(Func<TValue, ArcValidationResult> evaluator, bool isRequired = false)
    {
        ArgumentNullException.ThrowIfNull(evaluator);
        _evaluator = evaluator;
        IsRequired = isRequired;
    }

    /// <summary>True when this rule marks the field as required (displays the required indicator).</summary>
    public bool IsRequired { get; }

    /// <summary>Evaluates this rule against <paramref name="value"/>.</summary>
    public ArcValidationResult Evaluate(TValue value) => _evaluator(value);
}

/// <summary>
/// Zero-reflection factory methods constructing composable <see cref="ArcFormRule{TValue}"/> rules for
/// <see cref="ArcFormItem{TValue}"/> (<see cref="Required{TValue}"/>, <see cref="MinLength"/>, <see cref="MaxLength"/>,
/// <see cref="Email"/>, <see cref="Range{TValue}"/>, <see cref="DecimalRange"/>, <see cref="Predicate{TValue}"/>,
/// and <see cref="Custom{TValue}"/>).
/// </summary>
public static class ArcFormRules
{
    /// <summary>Requires a non-null value (and non-whitespace for <see cref="string"/>).</summary>
    public static ArcFormRule<TValue> Required<TValue>(string? message = null)
    {
        var msg = message ?? "This field is required.";
        return new ArcFormRule<TValue>(value =>
        {
            if (value is null) return ArcValidationResult.Error(msg);
            if (value is string s && string.IsNullOrWhiteSpace(s)) return ArcValidationResult.Error(msg);
            return ArcValidationResult.Ok;
        }, isRequired: true);
    }

    /// <summary>Requires string values to contain at least <paramref name="minLength"/> characters.</summary>
    public static ArcFormRule<string> MinLength(int minLength, string? message = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(minLength);
        var msg = message ?? $"Must be at least {minLength} characters.";
        return new ArcFormRule<string>(value =>
            value is null || value.Length >= minLength ? ArcValidationResult.Ok : ArcValidationResult.Error(msg));
    }

    /// <summary>Requires string values to contain at most <paramref name="maxLength"/> characters.</summary>
    public static ArcFormRule<string> MaxLength(int maxLength, string? message = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxLength);
        var msg = message ?? $"Must be at most {maxLength} characters.";
        return new ArcFormRule<string>(value =>
            value is null || value.Length <= maxLength ? ArcValidationResult.Ok : ArcValidationResult.Error(msg));
    }

    /// <summary>Validates basic email address syntax for non-empty strings without regular expression reflection.</summary>
    public static ArcFormRule<string> Email(string? message = null)
    {
        var msg = message ?? "Please enter a valid email address.";
        return new ArcFormRule<string>(value =>
        {
            if (string.IsNullOrWhiteSpace(value)) return ArcValidationResult.Ok;
            var trimmed = value.Trim();
            var at = trimmed.IndexOf('@');
            if (at <= 0 || at >= trimmed.Length - 3) return ArcValidationResult.Error(msg);
            if (trimmed.IndexOf('@', at + 1) >= 0) return ArcValidationResult.Error(msg);
            var dot = trimmed.LastIndexOf('.');
            return dot > at + 1 && dot < trimmed.Length - 1 ? ArcValidationResult.Ok : ArcValidationResult.Error(msg);
        });
    }

    /// <summary>Requires numeric values to fall within [<paramref name="min"/>, <paramref name="max"/>].</summary>
    public static ArcFormRule<TValue> Range<TValue>(double min, double max, string? message = null)
    {
        var msg = message ?? $"Value must be between {min} and {max}.";
        return new ArcFormRule<TValue>(value =>
        {
            if (!TryExtractDouble(value, out var num)) return ArcValidationResult.Ok;
            return num >= min && num <= max ? ArcValidationResult.Ok : ArcValidationResult.Error(msg);
        });
    }

    /// <summary>Requires exact <see cref="decimal"/> values to fall within [<paramref name="min"/>, <paramref name="max"/>].</summary>
    public static ArcFormRule<decimal> DecimalRange(decimal min, decimal max, string? message = null)
    {
        var msg = message ?? $"Value must be between {min} and {max}.";
        return new ArcFormRule<decimal>(value =>
            value >= min && value <= max ? ArcValidationResult.Ok : ArcValidationResult.Error(msg));
    }

    /// <summary>Validates using a strongly typed predicate delegate.</summary>
    public static ArcFormRule<TValue> Predicate<TValue>(
        Func<TValue, bool> predicate,
        string message,
        ArcStatus failureStatus = ArcStatus.Danger)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        return new ArcFormRule<TValue>(value =>
        {
            if (predicate(value)) return ArcValidationResult.Ok;
            return failureStatus == ArcStatus.Warning
                ? ArcValidationResult.Warning(message)
                : ArcValidationResult.Error(message);
        });
    }

    /// <summary>Validates using a custom typed evaluator returning an <see cref="ArcValidationResult"/>.</summary>
    public static ArcFormRule<TValue> Custom<TValue>(Func<TValue, ArcValidationResult> validator)
    {
        ArgumentNullException.ThrowIfNull(validator);
        return new ArcFormRule<TValue>(validator);
    }

    private static bool TryExtractDouble<TValue>(TValue value, out double numeric)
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

/// <summary>
/// Non-generic form field contract allowing <see cref="ArcFormController"/> to validate and reset
/// heterogeneous typed <see cref="ArcFormItem{TValue}"/> fields with zero reflection.
/// </summary>
public interface IArcFormField
{
    /// <summary>Unique field name registered inside <see cref="ArcFormController"/>.</summary>
    string Name { get; }

    /// <summary>Current validation status.</summary>
    ArcStatus Status { get; }

    /// <summary>Current validation error or warning text, or <see langword="null"/> when clean.</summary>
    string? ErrorText { get; }

    /// <summary>Evaluates all rules on this field and synchronizes status/message.</summary>
    ArcValidationResult Validate();

    /// <summary>Restores the field's initial value and clears validation errors.</summary>
    void Reset();

    /// <summary>Clears validation status and message without altering the field's value.</summary>
    void ClearValidation();
}

/// <summary>
/// Zero-reflection controller orchestrating <see cref="Validate"/>, <see cref="ValidateField"/>,
/// <see cref="ResetFields"/>, and <see cref="ClearValidate"/> across typed <see cref="ArcFormItem{TValue}"/> fields.
/// </summary>
public sealed class ArcFormController
{
    private readonly List<IArcFormField> _fields = [];

    /// <summary>Number of currently registered fields.</summary>
    public int FieldCount => _fields.Count;

    /// <summary>True when at least one registered field currently has <see cref="ArcStatus.Danger"/>.</summary>
    public bool HasErrors
    {
        get
        {
            for (var i = 0; i < _fields.Count; i++)
            {
                if (_fields[i].Status == ArcStatus.Danger) return true;
            }
            return false;
        }
    }

    /// <summary>Raised after <see cref="Validate"/> completes with the aggregate validity boolean.</summary>
    public event Action<bool>? ValidationCompleted;

    /// <summary>Registers a form field with this controller.</summary>
    public void RegisterField(IArcFormField field)
    {
        ArgumentNullException.ThrowIfNull(field);
        for (var i = 0; i < _fields.Count; i++)
        {
            if (ReferenceEquals(_fields[i], field)) return;
        }
        _fields.Add(field);
    }

    /// <summary>Unregisters a form field from this controller.</summary>
    public bool UnregisterField(IArcFormField field)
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

    /// <summary>Validates all registered fields and returns <see langword="true"/> when every field passes.</summary>
    public bool Validate()
    {
        var allValid = true;
        for (var i = 0; i < _fields.Count; i++)
        {
            var result = _fields[i].Validate();
            if (!result.IsValid || result.Status == ArcStatus.Danger)
            {
                allValid = false;
            }
        }

        ValidationCompleted?.Invoke(allValid);
        return allValid;
    }

    /// <summary>Validates a single registered field identified by <paramref name="fieldName"/>.</summary>
    public ArcValidationResult ValidateField(string fieldName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fieldName);
        for (var i = 0; i < _fields.Count; i++)
        {
            if (string.Equals(_fields[i].Name, fieldName, StringComparison.Ordinal))
            {
                return _fields[i].Validate();
            }
        }
        throw new KeyNotFoundException($"Form field '{fieldName}' is not registered in this ArcFormController.");
    }

    /// <summary>Resets all registered fields to their initial values and clears all validation messages.</summary>
    public void ResetFields()
    {
        for (var i = 0; i < _fields.Count; i++)
        {
            _fields[i].Reset();
        }
    }

    /// <summary>Clears validation state on <paramref name="fieldName"/>, or all fields when <see langword="null"/>.</summary>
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

    /// <summary>Returns a snapshot dictionary mapping field names to active error messages.</summary>
    public Dictionary<string, string> GetErrors()
    {
        var errors = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i < _fields.Count; i++)
        {
            var f = _fields[i];
            if (f.Status == ArcStatus.Danger && !string.IsNullOrEmpty(f.ErrorText))
            {
                errors[f.Name] = f.ErrorText;
            }
        }
        return errors;
    }
}

/// <summary>Internal zero-reflection hook allowing <see cref="ArcForm"/> to cascade context into <see cref="ArcFormItem{TValue}"/>.</summary>
internal interface IArcFormItemHostTarget
{
    void AttachFormContext(ArcFormController controller, ArcFormLayout layout, ArcControlSize size, bool disabled, bool colon, float labelWidth);
}

/// <summary>
/// Arc Design form container (<c>ArcForm.wowui</c> + <c>ArcForm.wowui.cs</c>) coordinating
/// <see cref="ArcFormController"/>, <see cref="ArcFormLayout"/>, <see cref="Size"/>, <see cref="Disabled"/>,
/// <see cref="Validate"/>, <see cref="Submit"/>, <see cref="ResetFields"/>, and compact-responsive <c>FormItemGap</c>.
/// </summary>
/// <remarks>Creates a new <see cref="ArcForm"/> with an optional external <see cref="ArcFormController"/>.</remarks>
public partial class ArcForm(ArcFormController? controller)
{
    private static readonly ConditionalWeakTable<NodeArena, Stack<ArcForm>> AmbientFormStacks = [];

    private readonly List<IArcFormItemHostTarget> _attachedItems = [];
    private ArcFormController _controller = controller ?? new ArcFormController();
    private ActionDisposable? _ambientPushHandle;

    /// <summary>Creates a new <see cref="ArcForm"/> with a default <see cref="ArcFormController"/>.</summary>
    public ArcForm() : this(null)
    {
    }

    /// <summary>Form validation and reset controller shared with all mounted <see cref="ArcFormItem{TValue}"/> fields.</summary>
    public ArcFormController Controller
    {
        get => _controller;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (ReferenceEquals(_controller, value)) return;
            _controller = value;
            SyncAttachedItems();
        }
    }

    /// <summary>Optional declarative child components mounted inside this form.</summary>
    public IReadOnlyList<WowComponent>? Children { get; set; }

    /// <summary>Validates every registered field and returns <see langword="true"/> if all rules pass.</summary>
    public bool Validate() => _controller.Validate();

    /// <summary>Validates all registered fields and invokes <see cref="OnSubmit"/> or <see cref="OnSubmitFailed"/>.</summary>
    public bool Submit()
    {
        if (Disabled) return false;
        if (_controller.Validate())
        {
            OnSubmit?.Invoke();
            return true;
        }

        OnSubmitFailed?.Invoke(_controller.GetErrors());
        return false;
    }

    /// <summary>Resets all registered fields to their initial values and clears validation messages.</summary>
    public void ResetFields() => _controller.ResetFields();

    /// <summary>Clears validation state on <paramref name="fieldName"/>, or all fields when <see langword="null"/>.</summary>
    public void ClearValidate(string? fieldName = null) => _controller.ClearValidate(fieldName);

    /// <summary>Returns a snapshot dictionary mapping field names to active error messages.</summary>
    public Dictionary<string, string> GetErrors() => _controller.GetErrors();

    internal static ArcForm? TryGetAmbientForm(NodeArena arena)
        => AmbientFormStacks.TryGetValue(arena, out var stack) && stack.Count > 0 ? stack.Peek() : null;

    internal void RegisterAmbientItem(IArcFormItemHostTarget item)
    {
        if (!_attachedItems.Contains(item))
        {
            _attachedItems.Add(item);
        }
        item.AttachFormContext(_controller, Layout, Size, Disabled, Colon, LabelWidth);
    }

    internal void UnregisterAmbientItem(IArcFormItemHostTarget item)
    {
        _attachedItems.Remove(item);
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        var stack = AmbientFormStacks.GetValue(ctx.Arena, static _ => new Stack<ArcForm>());
        stack.Push(this);
        var popped = false;
        _ambientPushHandle = new ActionDisposable(() =>
        {
            if (popped) return;
            popped = true;
            PopAmbientForm(stack, this);
        });
        disposables.Add(_ambientPushHandle);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        try
        {
            if (Children is not null)
            {
                for (var i = 0; i < Children.Count; i++)
                {
                    if (Children[i] is IArcFormItemHostTarget item)
                    {
                        RegisterAmbientItem(item);
                    }
                }
            }

            var childCtx = ctx.ForChildContainer();
            MountDeclarativeChildren(Children, ref childCtx, rootNode, ref disposables);
        }
        finally
        {
            _ambientPushHandle?.Dispose();
            _ambientPushHandle = null;
        }

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Layout;
            _ = Size;
            _ = Disabled;
            _ = Colon;
            _ = LabelWidth;
            SyncAttachedItems();
            if (arena.IsAlive(rootNode))
            {
                SyncSemantics(arena, rootNode);
            }
        }, scheduler));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var global = ResolveArcToken(in theme, config, out var patchHash);
        var token = ArcFormToken.FromGlobal(in global);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: AriaLabel ?? "Form",
            isEnabled: !Disabled);
    }

    private void SyncAttachedItems()
    {
        var layout = Layout;
        var size = Size;
        var disabled = Disabled;
        var colon = Colon;
        var labelWidth = MathF.Max(0f, LabelWidth);

        for (var i = 0; i < _attachedItems.Count; i++)
        {
            _attachedItems[i].AttachFormContext(_controller, layout, size, disabled, colon, labelWidth);
        }
    }

    private static void PopAmbientForm(Stack<ArcForm> stack, ArcForm form)
    {
        if (stack.Count == 0) return;
        if (ReferenceEquals(stack.Peek(), form))
        {
            stack.Pop();
            return;
        }

        var temp = new List<ArcForm>(stack.Count);
        while (stack.Count > 0)
        {
            var item = stack.Pop();
            if (!ReferenceEquals(item, form))
            {
                temp.Add(item);
            }
        }
        for (var i = temp.Count - 1; i >= 0; i--)
        {
            stack.Push(temp[i]);
        }
    }
}
