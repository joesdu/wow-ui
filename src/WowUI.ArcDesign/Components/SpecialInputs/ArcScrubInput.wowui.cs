using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Arc Design numeric scrub input (<c>ArcScrubInput.wowui</c> + <c>ArcScrubInput.wowui.cs</c>)
/// supporting horizontal pointer-drag scrubbing (with Shift 10x / Alt 0.1x precision modifiers),
/// keyboard Up/Down stepping, and direct numeric typing.
/// </summary>
public partial class ArcScrubInput : IArcFormStatusTarget, IArcFormDisabledTarget
{
    private readonly TextEditModel _editModel = new(isMultiline: false);
    private readonly ArcScopedState<bool> _focused = new(false);
    private readonly ArcScopedState<bool> _scrubbing = new(false);
    private readonly ArcScopedState<int> _editVersion = new(0);
    private readonly ITextMeasurer _textMeasurer = EstimatedTextMeasurer.Instance;
    private IClipboard _clipboard = ArcTextEditHelper.DefaultSharedClipboard;
    private NodeId _handleNode = NodeId.None;
    private NodeId _inputNode = NodeId.None;
    private int _activePointerId = -1;
    private float _dragStartX;
    private double _dragStartValue;
    private bool _isEditingRaw;
    private bool _suppressModelSync;

    /// <summary>Underlying text editing model.</summary>
    public TextEditModel EditModel => _editModel;

    /// <summary>Clipboard integration used by editing shortcuts.</summary>
    public IClipboard Clipboard
    {
        get => _clipboard;
        set => _clipboard = value ?? ArcTextEditHelper.DefaultSharedClipboard;
    }

    /// <summary>Inner <see cref="ElementTag.Input"/> node.</summary>
    public NodeId InputNode => _inputNode;

    /// <summary>Pointer-drag scrub handle node.</summary>
    public NodeId HandleNode => _handleNode;

    /// <summary>True while the text input holds keyboard focus.</summary>
    public bool IsFocused => _focused.Value;

    /// <summary>True while a horizontal pointer-drag scrub gesture is active.</summary>
    public bool IsScrubbing => _scrubbing.Value;

    /// <summary>Formatted numeric display string.</summary>
    public string FormattedValue => FormatDouble(Value, Precision);

    /// <summary>Applies a horizontal scrub delta in logical pixels starting from the current value.</summary>
    public void ApplyScrubDelta(float deltaX, KeyModifiers modifiers = KeyModifiers.None)
    {
        if (Disabled) return;
        ApplyScrubFromOrigin(Value, deltaX, modifiers);
    }

    /// <summary>Clamps, rounds, assigns <paramref name="next"/>, and invokes <see cref="OnChange"/> if changed.</summary>
    public void SetClampedValue(double next)
    {
        var clamped = ClampAndRound(next, Min, Max, Precision);
        _isEditingRaw = false;
        SyncModelText(FormatDouble(clamped, Precision));
        if (clamped.Equals(Value))
        {
            _editVersion.Value = _editVersion.Peek() + 1;
            return;
        }
        Value = clamped;
        _editVersion.Value = _editVersion.Peek() + 1;
        OnChange?.Invoke(clamped);
    }

    /// <summary>Parses and commits the raw draft input buffer.</summary>
    public bool CommitRawText()
    {
        _isEditingRaw = false;
        var raw = _editModel.Text.Trim();
        if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) && double.IsFinite(parsed))
        {
            SetClampedValue(parsed);
            return true;
        }

        SyncModelText(FormatDouble(Value, Precision));
        _editVersion.Value = _editVersion.Peek() + 1;
        return false;
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _focused.Attach(ref disposables);
        _scrubbing.Attach(ref disposables);
        _editVersion.Attach(ref disposables);
        SyncModelText(FormatDouble(ClampAndRound(Value, Min, Max, Precision), Precision));
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var inputNode = _inputNode;
        var handleNode = _handleNode;
        var scheduler = ReactiveScheduler.Current;

        if (!inputNode.IsNone)
        {
            void OnModelTextChanged()
            {
                if (_suppressModelSync) return;
                _isEditingRaw = true;
                var raw = _editModel.Text.Trim();
                if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) && double.IsFinite(parsed))
                {
                    var clamped = ClampAndRound(parsed, Min, Max, Precision);
                    if (!clamped.Equals(Value))
                    {
                        Value = clamped;
                        OnChange?.Invoke(clamped);
                    }
                }
                _editVersion.Value = _editVersion.Peek() + 1;
            }

            void OnModelSelectionChanged()
            {
                _editVersion.Value = _editVersion.Peek() + 1;
                if (arena.IsAlive(inputNode))
                {
                    ArcTextEditHelper.SyncCaretState(arena, inputNode, _editModel, isShowingPlaceholder: false, isReadOnly: false, forceActivityBump: true);
                }
            }

            _editModel.TextChanged += OnModelTextChanged;
            _editModel.SelectionChanged += OnModelSelectionChanged;

            disposables.Add(new ReactiveEffect(() =>
            {
                _ = _editVersion.Value;
                var currentVal = Value;
                var precision = Precision;
                _ = Disabled;
                _editModel.IsReadOnly = Disabled;

                if (!_isEditingRaw)
                {
                    SyncModelText(FormatDouble(currentVal, precision));
                }

                if (arena.IsAlive(inputNode))
                {
                    arena.SetText(inputNode, _editModel.Text);
                    ArcTextEditHelper.SyncCaretState(arena, inputNode, _editModel, isShowingPlaceholder: false, isReadOnly: false, forceActivityBump: true);
                    SyncInputSemantics(arena, inputNode);
                }
            }, scheduler));

            disposables.Add(new ActionDisposable(() =>
            {
                if (_activePointerId >= 0 && !handleNode.IsNone && arena.IsAlive(handleNode))
                {
                    _ = arena.ReleasePointerCapture(handleNode, _activePointerId);
                    _activePointerId = -1;
                }
                _editModel.TextChanged -= OnModelTextChanged;
                _editModel.SelectionChanged -= OnModelSelectionChanged;
                TextInputStateTable.TryGetFor(arena)?.Clear(arena, inputNode);
            }));
        }

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var global = ResolveArcToken(in theme, config, out var patchHash);
        var token = ArcFieldToken.FromGlobal(in global);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        if (!_inputNode.IsNone && arena.IsAlive(_inputNode))
        {
            SyncInputSemantics(arena, _inputNode);
        }
    }

    private void SyncInputSemantics(NodeArena arena, NodeId inputNode)
    {
        var valueLabel = string.IsNullOrEmpty(Unit) ? FormattedValue : $"{FormattedValue}{Unit}";
        SemanticsTree.SetSemantics(
            arena,
            inputNode,
            role: AriaRole ?? SemanticsRole.TextBox,
            name: AriaLabel ?? (!string.IsNullOrEmpty(Label) ? Label : "Scrub value"),
            value: valueLabel,
            helpText: AriaHelpText,
            isEnabled: !Disabled,
            isFocusable: !Disabled,
            isFocused: _focused.Peek(),
            isHidden: AriaHidden ? true : null);
    }

    private void SyncModelText(string text)
    {
        _editModel.IsReadOnly = Disabled;
        if (string.Equals(_editModel.Text, text, StringComparison.Ordinal)) return;

        _suppressModelSync = true;
        try
        {
            _editModel.SetText(text);
        }
        finally
        {
            _suppressModelSync = false;
        }
    }

    private void ApplyScrubFromOrigin(double origin, float deltaX, KeyModifiers modifiers)
    {
        var sens = Sensitivity > 0.0 ? Sensitivity : 0.25;
        var step = Step > 0.0 ? Step : 1.0;
        var mult = 1.0;
        if ((modifiers & KeyModifiers.Shift) != 0) mult = 10.0;
        else if ((modifiers & KeyModifiers.Alt) != 0) mult = 0.1;

        var steps = Math.Round(deltaX * sens, MidpointRounding.AwayFromZero);
        SetClampedValue(origin + steps * step * mult);
    }

    private void HandleScrubDown(RoutedEvent evt)
    {
        if (Disabled || MountedArena is not { } arena || _handleNode.IsNone) return;
        _dragStartX = evt.PointerX;
        _dragStartValue = Value;
        _activePointerId = evt.PointerId;
        _scrubbing.Value = true;
        arena.SetPointerCapture(_handleNode, evt.PointerId);
        evt.StopPropagation();
    }

    private void HandleScrubMove(RoutedEvent evt)
    {
        if (Disabled || !_scrubbing.Peek() || evt.PointerId != _activePointerId) return;
        var deltaX = evt.PointerX - _dragStartX;
        ApplyScrubFromOrigin(_dragStartValue, deltaX, evt.Modifiers);
    }

    private void HandleScrubUp(RoutedEvent evt)
    {
        if (!_scrubbing.Peek() || evt.PointerId != _activePointerId) return;
        EndScrub();
    }

    private void HandleScrubCancel()
    {
        if (!_scrubbing.Peek()) return;
        EndScrub();
    }

    private void EndScrub()
    {
        if (MountedArena is { } arena && !_handleNode.IsNone && arena.IsAlive(_handleNode) && _activePointerId >= 0)
        {
            _ = arena.ReleasePointerCapture(_handleNode, _activePointerId);
        }
        _activePointerId = -1;
        _scrubbing.Value = false;
    }

    private void HandleFocus()
    {
        if (Disabled) return;
        _focused.Value = true;
    }

    private void HandleBlur()
    {
        _focused.Value = false;
        _ = CommitRawText();
    }

    private void HandleTextInput(RoutedEvent evt)
    {
        if (Disabled || string.IsNullOrEmpty(evt.Text)) return;
        var filtered = ArcTextEditHelper.FilterChars(evt.Text, ArcTextEditHelper.IsNumericChar);
        if (filtered.Length > 0 && _editModel.HandleTextInput(filtered))
        {
            evt.PreventDefault();
        }
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        if (Disabled) return;
        var key = (VirtualKey)evt.KeyCode;
        var step = Step > 0.0 ? Step : 1.0;
        var mult = (evt.Modifiers & KeyModifiers.Shift) != 0 ? 10.0 : 1.0;
        if (key == VirtualKey.Up)
        {
            evt.PreventDefault();
            SetClampedValue(Value + step * mult);
            return;
        }
        if (key == VirtualKey.Down)
        {
            evt.PreventDefault();
            SetClampedValue(Value - step * mult);
            return;
        }
        if (key == VirtualKey.Enter)
        {
            evt.PreventDefault();
            _ = CommitRawText();
            return;
        }
        if (key == VirtualKey.Escape)
        {
            evt.PreventDefault();
            _isEditingRaw = false;
            SyncModelText(FormatDouble(Value, Precision));
            _editVersion.Value = _editVersion.Peek() + 1;
            return;
        }

        if (_editModel.HandleKeyDown(key, evt.Modifiers, _clipboard))
        {
            evt.PreventDefault();
        }
    }

    private void HandleInputPointerDown(RoutedEvent evt)
    {
        if (Disabled || MountedArena is not { } arena || _inputNode.IsNone) return;
        ArcTextEditHelper.MoveCaretFromPointer(arena, _inputNode, _editModel, _textMeasurer, evt, isShowingPlaceholder: false, isReadOnly: false);
    }

    private static double ClampAndRound(double value, double min, double max, int precision)
    {
        var result = value;
        if (!double.IsNaN(min) && result < min) result = min;
        if (!double.IsNaN(max) && result > max) result = max;
        var digits = Math.Clamp(precision, 0, 12);
        return Math.Round(result, digits, MidpointRounding.AwayFromZero);
    }

    private static string FormatDouble(double value, int precision)
    {
        var digits = Math.Clamp(precision, 0, 12);
        var rounded = Math.Round(value, digits, MidpointRounding.AwayFromZero);
        return rounded.ToString("G", CultureInfo.InvariantCulture);
    }
}
