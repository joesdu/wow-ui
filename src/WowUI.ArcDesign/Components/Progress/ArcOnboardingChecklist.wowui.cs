using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Single setup task rendered inside <see cref="ArcOnboardingChecklist"/>.</summary>
public sealed record ArcChecklistStep(
    string Key,
    string Title,
    string? Description = null,
    bool Completed = false,
    string? ActionLabel = null,
    ArcIconName Icon = ArcIconName.None);

/// <summary>
/// Interactive onboarding setup checklist (<c>ArcOnboardingChecklist.wowui</c> + <c>ArcOnboardingChecklist.wowui.cs</c>)
/// combining a live <see cref="ArcProgress"/> bar with toggleable setup steps and per-step action triggers.
/// </summary>
public partial class ArcOnboardingChecklist
{
    internal readonly record struct ResolvedChecklistRow(ArcChecklistStep Step, bool IsCompleted);

    private readonly ArcScopedState<IReadOnlyList<ArcChecklistStep>> _items = new(Array.Empty<ArcChecklistStep>());
    private readonly ArcScopedState<int> _toggleVersion = new(0);
    private readonly Dictionary<string, bool> _completionOverrides = new(StringComparer.Ordinal);

    /// <summary>Ordered onboarding checklist tasks.</summary>
    public IReadOnlyList<ArcChecklistStep> Items
    {
        get => _items.Value;
        set
        {
            _completionOverrides.Clear();
            _items.Value = value ?? Array.Empty<ArcChecklistStep>();
        }
    }

    /// <summary>Total number of currently completed checklist steps.</summary>
    public int CompletedCount
    {
        get
        {
            _ = _toggleVersion.Value;
            var src = _items.Value;
            var done = 0;
            for (var i = 0; i < src.Count; i++)
            {
                if (IsStepCompleted(src[i]))
                {
                    done++;
                }
            }
            return done;
        }
    }

    /// <summary>Completion percentage in <c>[0, 100]</c>.</summary>
    public float CompletionPercent
    {
        get
        {
            var total = _items.Value.Count;
            return total > 0 ? CompletedCount * 100f / total : 0f;
        }
    }

    private float ProgressMax => Math.Max(1, _items.Value.Count);

    private bool AllCompleted
    {
        get
        {
            var total = _items.Value.Count;
            return total > 0 && CompletedCount >= total;
        }
    }

    private string SummaryText
    {
        get
        {
            var total = _items.Value.Count;
            return string.Create(CultureInfo.InvariantCulture, $"{CompletedCount}/{total} completed");
        }
    }

    internal IReadOnlyList<ResolvedChecklistRow> ResolvedSteps
    {
        get
        {
            _ = _toggleVersion.Value;
            var src = _items.Value;
            if (src.Count == 0) return Array.Empty<ResolvedChecklistRow>();

            var res = new ResolvedChecklistRow[src.Count];
            for (var i = 0; i < src.Count; i++)
            {
                res[i] = new ResolvedChecklistRow(src[i], IsStepCompleted(src[i]));
            }
            return res;
        }
    }

    /// <summary>Toggles completion of the step matching <paramref name="key"/> and invokes <see cref="OnToggleStep"/>.</summary>
    public void ToggleStep(string key)
    {
        var step = FindStep(key);
        if (step is null) return;

        var next = !IsStepCompleted(step);
        _completionOverrides[step.Key] = next;
        _toggleVersion.Value = _toggleVersion.Peek() + 1;
        OnToggleStep?.Invoke(step with { Completed = next }, next);
    }

    /// <summary>Invokes <see cref="OnActionStep"/> for the step matching <paramref name="key"/>.</summary>
    public void TriggerAction(string key)
    {
        var step = FindStep(key);
        if (step is null) return;
        OnActionStep?.Invoke(step with { Completed = IsStepCompleted(step) });
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _items.Attach(ref disposables);
        _toggleVersion.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = _items.Value;
            _ = _toggleVersion.Value;
            _ = Title;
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
        var total = _items.Peek().Count;
        var done = 0;
        var src = _items.Peek();
        for (var i = 0; i < src.Count; i++)
        {
            if (IsStepCompleted(src[i])) done++;
        }
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.List,
            name: !string.IsNullOrEmpty(Title) ? Title : "Onboarding checklist",
            value: string.Create(CultureInfo.InvariantCulture, $"{done}/{total}"));
    }

    private void HandleToggleKeyDown(RoutedEvent evt, string key)
    {
        var vk = (VirtualKey)evt.KeyCode;
        if (vk == VirtualKey.Enter || vk == VirtualKey.Space)
        {
            evt.PreventDefault();
            ToggleStep(key);
        }
    }

    private bool IsStepCompleted(ArcChecklistStep step)
        => _completionOverrides.TryGetValue(step.Key, out var overridden) ? overridden : step.Completed;

    private ArcChecklistStep? FindStep(string key)
    {
        var src = _items.Peek();
        for (var i = 0; i < src.Count; i++)
        {
            if (string.Equals(src[i].Key, key, StringComparison.Ordinal))
            {
                return src[i];
            }
        }
        return null;
    }
}
