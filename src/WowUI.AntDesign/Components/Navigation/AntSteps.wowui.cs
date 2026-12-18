using WowUI.Core;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Orientation of <see cref="AntSteps"/>.</summary>
public enum AntStepsDirection : byte
{
    Horizontal = 0,
    Vertical = 1
}

/// <summary>Visual status of an individual step or active step in <see cref="AntSteps"/>.</summary>
public enum AntStepStatus : byte
{
    Wait = 0,
    Process = 1,
    Finish = 2,
    Error = 3
}

/// <summary>Size preset of <see cref="AntSteps"/>.</summary>
public enum AntStepsSize : byte
{
    Default = 0,
    Small = 1
}

/// <summary>Visual style preset of <see cref="AntSteps"/>.</summary>
public enum AntStepsType : byte
{
    Default = 0,
    Navigation = 1,
    Inline = 2
}

/// <summary>Single step definition for <see cref="AntSteps"/>.</summary>
public sealed record AntStepItem(
    string Title,
    string? Description = null,
    string? SubTitle = null,
    AntIconName Icon = AntIconName.None,
    AntStepStatus? Status = null,
    bool Disabled = false);

/// <summary>Ant Design v5 Steps (<c>AntSteps.wowui</c> + <c>AntSteps.wowui.cs</c>).</summary>
public partial class AntSteps
{
    internal sealed record ResolvedStepEntry(
        string Key,
        int Index,
        bool IsLast,
        AntStepStatus EffectiveStatus,
        bool IsClickable,
        AntStepItem Item);

    private readonly ScopedState<IReadOnlyList<AntStepItem>> _items = new(Array.Empty<AntStepItem>());

    /// <summary>Ordered list of step definitions.</summary>
    public IReadOnlyList<AntStepItem> Items
    {
        get => _items.Value;
        set => _items.Value = value ?? Array.Empty<AntStepItem>();
    }

    internal IReadOnlyList<ResolvedStepEntry> ResolvedSteps
    {
        get
        {
            var src = _items.Value;
            var res = new ResolvedStepEntry[src.Count];
            var cur = Current;
            var curStatus = Status;
            var clickable = OnChange is not null;
            for (var i = 0; i < src.Count; i++)
            {
                var item = src[i];
                var effective = item.Status ?? (i < cur ? AntStepStatus.Finish : (i == cur ? curStatus : AntStepStatus.Wait));
                res[i] = new ResolvedStepEntry($"{i}:{item.Title}", i, i == src.Count - 1, effective, clickable && !item.Disabled, item);
            }
            return res;
        }
    }

    /// <summary>Computes the effective <see cref="AntStepStatus"/> of step <paramref name="index"/>.</summary>
    public AntStepStatus GetEffectiveStatus(int index)
    {
        var src = _items.Peek();
        if (index < 0 || index >= src.Count) return AntStepStatus.Wait;
        return src[index].Status ?? (index < Current ? AntStepStatus.Finish : (index == Current ? Status : AntStepStatus.Wait));
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _items.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        ApplyRootSemantics(ctx.Arena, rootNode, role: SemanticsRole.List, name: "Steps");
        BindConfigThemeIfPresent(ctx.Arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config)
    {
        var token = StepsToken.FromAlias(theme.Alias);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, 0u);
    }

    private void HandleStepClick(int index, AntStepItem item)
    {
        if (item.Disabled || OnChange is null) return;
        Current = index;
        OnChange.Invoke(index);
    }
}
