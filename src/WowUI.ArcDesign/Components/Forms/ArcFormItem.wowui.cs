using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Generic Arc Design form field wrapper (<c>ArcFormItem.wowui</c> + <c>ArcFormItem.wowui.cs</c>)
/// pairing a label, required indicator, child control, zero-reflection <see cref="ArcFormRule{TValue}"/>
/// validation, and reactive help/error messaging. Automatically attaches to an enclosing <see cref="ArcForm"/>
/// and propagates <see cref="ArcStatus"/> / <c>Disabled</c> into child Arc inputs.
/// </summary>
public partial class ArcFormItem<TValue> : IArcFormField, IArcFormItemHostTarget
{
    private readonly ArcScopedState<ArcFormLayout> _inheritedLayout = new(ArcFormLayout.Vertical);
    private readonly ArcScopedState<bool> _inheritedColon = new(false);
    private readonly ArcScopedState<float> _inheritedLabelWidth = new(120f);
    private readonly ArcScopedState<bool> _inheritedDisabled = new(false);
    private readonly ArcScopedState<ArcFormLayout?> _explicitLayout = new(null);
    private NodeId _controlHostNode = NodeId.None;
    private Dictionary<IArcFormDisabledTarget, bool>? _ownDisabledValues;
    private ArcFormController? _explicitController;
    private ArcFormController? _inheritedController;
    private ArcFormController? _registeredController;
    private bool _isMountedForRegistration;

    /// <summary>Initial value restored when <see cref="Reset"/> or <see cref="ArcFormController.ResetFields"/> executes.</summary>
    public TValue InitialValue { get; set; } = default!;

    /// <summary>Zero-reflection delegate reading the field's live value during <see cref="Validate"/>.</summary>
    public Func<TValue>? ValueGetter { get; set; }

    /// <summary>Zero-reflection delegate restoring <see cref="InitialValue"/> during <see cref="Reset"/>.</summary>
    public Action<TValue>? ValueSetter { get; set; }

    /// <summary>Owning form controller (auto-attached when mounted inside an <see cref="ArcForm"/>).</summary>
    public ArcFormController? Controller
    {
        get => _explicitController ?? _inheritedController;
        set
        {
            if (ReferenceEquals(_explicitController, value)) return;
            _explicitController = value;
            SyncControllerRegistration();
        }
    }

    /// <summary>Optional declarative child input control mounted inside this item.</summary>
    public WowComponent? Control { get; set; }

    /// <summary>Optional per-item layout override (inherits from enclosing <see cref="ArcForm"/> when <see langword="null"/>).</summary>
    public ArcFormLayout? Layout
    {
        get => _explicitLayout.Value;
        set => _explicitLayout.Value = value;
    }

    /// <summary>Effective layout orientation combining <see cref="Layout"/> and inherited <see cref="ArcForm.Layout"/>.</summary>
    public ArcFormLayout EffectiveLayout => _explicitLayout.Value ?? _inheritedLayout.Value;

    /// <summary>True when <see cref="Required"/> is true or any rule in <see cref="Rules"/> marks the field required.</summary>
    public bool IsEffectivelyRequired
    {
        get
        {
            if (Required) return true;
            var rules = Rules;
            if (rules is null) return false;
            for (var i = 0; i < rules.Count; i++)
            {
                if (rules[i].IsRequired) return true;
            }
            return false;
        }
    }

    /// <summary>Message currently rendered under the control (<see cref="ErrorText"/> takes precedence over <see cref="HelpText"/>).</summary>
    public string? DisplayedMessage => !string.IsNullOrEmpty(ErrorText) ? ErrorText : HelpText;

    private string FormattedLabel
    {
        get
        {
            var label = Label ?? string.Empty;
            return _inheritedColon.Value && EffectiveLayout == ArcFormLayout.Horizontal && label.Length > 0
                ? $"{label}:"
                : label;
        }
    }

    private CssLength EffectiveLabelWidth
        => EffectiveLayout == ArcFormLayout.Horizontal && _inheritedLabelWidth.Value > 0f
            ? CssLength.Px(_inheritedLabelWidth.Value)
            : CssLength.Auto;

    private bool IsErrorTone => Status == ArcStatus.Danger || !string.IsNullOrEmpty(ErrorText);
    private bool IsWarningTone => !IsErrorTone && Status == ArcStatus.Warning;
    private bool IsSuccessTone => !IsErrorTone && Status == ArcStatus.Success;
    private bool IsInfoTone => !IsErrorTone && Status == ArcStatus.Info;

    void IArcFormItemHostTarget.AttachFormContext(
        ArcFormController controller,
        ArcFormLayout layout,
        ArcControlSize size,
        bool disabled,
        bool colon,
        float labelWidth)
    {
        _inheritedController = controller;
        _inheritedLayout.Value = layout;
        _inheritedColon.Value = colon;
        _inheritedLabelWidth.Value = labelWidth;
        _inheritedDisabled.Value = disabled;
        SyncControllerRegistration();
        SyncControlTargets();
    }

    private void SyncControllerRegistration()
    {
        var target = _isMountedForRegistration ? (_explicitController ?? _inheritedController) : null;
        if (ReferenceEquals(_registeredController, target))
        {
            return;
        }

        _registeredController?.UnregisterField(this);
        _registeredController = target;
        _registeredController?.RegisterField(this);
    }

    /// <summary>Evaluates all <see cref="Rules"/> against the live value, updating <see cref="Status"/>, <see cref="ErrorText"/>, and child input status.</summary>
    public ArcValidationResult Validate()
    {
        var current = ValueGetter is not null ? ValueGetter() : InitialValue;
        var result = ArcValidationResult.Ok;

        var rules = Rules;
        if (rules is not null)
        {
            for (var i = 0; i < rules.Count; i++)
            {
                var r = rules[i].Evaluate(current);
                if (!r.IsValid || r.Status == ArcStatus.Danger)
                {
                    result = r;
                    break;
                }
                if (r.Status == ArcStatus.Warning && result.Status == ArcStatus.Default)
                {
                    result = r;
                }
            }
        }

        ApplyValidationState(result.Status, result.Message);
        return result;
    }

    /// <summary>Restores <see cref="InitialValue"/> via <see cref="ValueSetter"/> and clears validation status/errors.</summary>
    public void Reset()
    {
        ValueSetter?.Invoke(InitialValue);
        ClearValidation();
    }

    /// <summary>Clears validation <see cref="Status"/> and <see cref="ErrorText"/> on both this item and its bound control.</summary>
    public void ClearValidation() => ApplyValidationState(ArcStatus.Default, null);

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _inheritedLayout.Attach(ref disposables);
        _inheritedColon.Attach(ref disposables);
        _inheritedLabelWidth.Attach(ref disposables);
        _inheritedDisabled.Attach(ref disposables);
        _explicitLayout.Attach(ref disposables);

        if (ArcForm.TryGetAmbientForm(ctx.Arena) is { } ambientForm)
        {
            ambientForm.RegisterAmbientItem(this);
            disposables.Add(new ActionDisposable(() => ambientForm.UnregisterAmbientItem(this)));
        }
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        if (Control is not null && !_controlHostNode.IsNone && arena.IsAlive(_controlHostNode))
        {
            var childCtx = ctx.ForChildContainer();
            MountDeclarativeChildren([Control], ref childCtx, _controlHostNode, ref disposables);
        }

        _isMountedForRegistration = true;
        SyncControllerRegistration();
        disposables.Add(new ActionDisposable(() =>
        {
            _isMountedForRegistration = false;
            _inheritedController = null;
            SyncControllerRegistration();
        }));

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Status;
            _ = ErrorText;
            _ = _inheritedDisabled.Value;
            SyncControlTargets();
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
            name: AriaLabel ?? (!string.IsNullOrEmpty(Label) ? Label : (!string.IsNullOrEmpty(Name) ? Name : "Form item")),
            helpText: AriaHelpText ?? DisplayedMessage,
            isEnabled: !_inheritedDisabled.Peek());
    }

    private void ApplyValidationState(ArcStatus nextStatus, string? nextError)
    {
        Status = nextStatus;
        ErrorText = nextError;
        SyncControlTargets();
    }

    private void SyncControlTargets()
    {
        var effectiveStatus = Status;
        var inheritedDisabled = _inheritedDisabled.Peek();

        if (Control is IArcFormStatusTarget directStatus)
        {
            directStatus.Status = effectiveStatus;
        }
        if (Control is IArcFormDisabledTarget directDisabled)
        {
            ApplyInheritedDisabled(directDisabled, inheritedDisabled);
        }

        var owned = MountedChildren;
        for (var i = 0; i < owned.Count; i++)
        {
            if (owned[i] is IArcFormStatusTarget childStatus)
            {
                childStatus.Status = effectiveStatus;
            }
            if (owned[i] is IArcFormDisabledTarget childDisabled)
            {
                ApplyInheritedDisabled(childDisabled, inheritedDisabled);
            }
        }

        if (MountedArena is { } arena && !_controlHostNode.IsNone && arena.IsAlive(_controlHostNode))
        {
            var nestedItemRoots = CollectNestedItemRoots(arena);
            var allMounted = arena.MountedComponents;
            for (var i = 0; i < allMounted.Count; i++)
            {
                var comp = allMounted[i];
                if (ReferenceEquals(comp, this) || ReferenceEquals(comp, Control) || comp is IArcFormField)
                {
                    continue;
                }
                if (comp is not IArcFormStatusTarget and not IArcFormDisabledTarget)
                {
                    continue;
                }
                if (!IsUnderControlHost(arena, comp.RootNode, nestedItemRoots))
                {
                    continue;
                }
                if (comp is IArcFormStatusTarget slotStatus)
                {
                    slotStatus.Status = effectiveStatus;
                }
                if (comp is IArcFormDisabledTarget slotDisabled)
                {
                    ApplyInheritedDisabled(slotDisabled, inheritedDisabled);
                }
            }
        }

        if (!inheritedDisabled)
        {
            // Anything left belongs to controls that were removed while the form was disabled.
            _ownDisabledValues?.Clear();
        }
    }

    /// <summary>Disables <paramref name="target"/> with the form and later restores the value the control had on its own.</summary>
    private void ApplyInheritedDisabled(IArcFormDisabledTarget target, bool inheritedDisabled)
    {
        if (inheritedDisabled)
        {
            _ownDisabledValues ??= [];
            if (!_ownDisabledValues.ContainsKey(target))
            {
                _ownDisabledValues[target] = ReactiveScheduler.RunUntracked(() => target.Disabled);
            }
            target.Disabled = true;
        }
        else if (_ownDisabledValues is not null && _ownDisabledValues.Remove(target, out var ownDisabled))
        {
            target.Disabled = ownDisabled;
        }
    }

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="node"/> sits under this item's control host without crossing one of
    /// <paramref name="nestedItemRoots"/>, whose controls belong to that nearer form item.
    /// </summary>
    private bool IsUnderControlHost(NodeArena arena, NodeId node, List<NodeId>? nestedItemRoots)
    {
        var cur = node;
        while (!cur.IsNone && arena.IsAlive(cur))
        {
            if (cur == _controlHostNode) return true;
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
            if (comp is IArcFormField && !ReferenceEquals(comp, this) && IsUnderControlHost(arena, comp.RootNode, nestedItemRoots: null))
            {
                (roots ??= []).Add(comp.RootNode);
            }
        }
        return roots;
    }
}
