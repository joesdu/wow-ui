using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Axis orientation for <see cref="ArcStepper"/>.</summary>
public enum ArcStepperOrientation : byte
{
    Horizontal = 0,
    Vertical = 1
}

/// <summary>Completion state of an individual step inside <see cref="ArcStepper"/>.</summary>
public enum ArcStepState : byte
{
    Pending = 0,
    Active = 1,
    Completed = 2,
    Error = 3
}

/// <summary>Step definition rendered inside <see cref="ArcStepper"/>.</summary>
public sealed record ArcStepItem(
    string Key,
    string Title,
    string? Description = null,
    ArcIconName Icon = ArcIconName.None,
    ArcStepState? State = null,
    bool Disabled = false);

/// <summary>
/// Multi-step workflow progress indicator (<c>ArcStepper.wowui</c> + <c>ArcStepper.wowui.cs</c>)
/// supporting horizontal/vertical orientations, compact density, clickable step navigation,
/// explicit per-step state overrides, and keyboard activation.
/// </summary>
public partial class ArcStepper
{
    internal readonly record struct ResolvedStep(
        int Index,
        ArcStepItem Item,
        ArcStepState State,
        bool IsLast,
        bool CanClick,
        string NumberLabel);

    private readonly ArcScopedState<IReadOnlyList<ArcStepItem>> _steps = new(Array.Empty<ArcStepItem>());

    /// <summary>Ordered workflow steps.</summary>
    public IReadOnlyList<ArcStepItem> Steps
    {
        get => _steps.Value;
        set => _steps.Value = value ?? Array.Empty<ArcStepItem>();
    }

    internal IReadOnlyList<ResolvedStep> ResolvedSteps
    {
        get
        {
            var src = _steps.Value;
            if (src.Count == 0) return Array.Empty<ResolvedStep>();

            var active = ActiveStep;
            var allowClick = Clickable;
            var res = new ResolvedStep[src.Count];
            for (var i = 0; i < src.Count; i++)
            {
                var item = src[i];
                var state = item.State ?? (i < active ? ArcStepState.Completed : (i == active ? ArcStepState.Active : ArcStepState.Pending));
                res[i] = new ResolvedStep(
                    i,
                    item,
                    state,
                    i == src.Count - 1,
                    allowClick && !item.Disabled,
                    (i + 1).ToString(CultureInfo.InvariantCulture));
            }
            return res;
        }
    }

    /// <summary>Computes the effective <see cref="ArcStepState"/> for step <paramref name="index"/>.</summary>
    public ArcStepState GetStepState(int index)
    {
        var src = _steps.Peek();
        if (index < 0 || index >= src.Count) return ArcStepState.Pending;
        return src[index].State ?? (index < ActiveStep ? ArcStepState.Completed : (index == ActiveStep ? ArcStepState.Active : ArcStepState.Pending));
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _steps.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = _steps.Value;
            _ = ActiveStep;
            SyncSemantics(arena, rootNode);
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
        var token = ArcProgressToken.FromGlobal(in global);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        var total = _steps.Peek().Count;
        var clamped = total > 0 ? Math.Clamp(ActiveStep + 1, 1, total) : 0;
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.List,
            name: "Stepper",
            value: string.Create(CultureInfo.InvariantCulture, $"Step {clamped} of {total}"));
    }

    private void HandleStepClick(ResolvedStep entry)
    {
        if (!entry.CanClick) return;
        ActiveStep = entry.Index;
        OnStepClick?.Invoke(entry.Index);
    }

    private void HandleStepKeyDown(RoutedEvent evt, ResolvedStep entry)
    {
        if (!entry.CanClick) return;
        var key = (VirtualKey)evt.KeyCode;
        if (key == VirtualKey.Enter || key == VirtualKey.Space)
        {
            evt.PreventDefault();
            HandleStepClick(entry);
        }
    }
}
