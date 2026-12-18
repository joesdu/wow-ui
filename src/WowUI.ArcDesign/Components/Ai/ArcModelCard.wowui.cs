using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Selectable AI model card (<c>ArcModelCard.wowui</c> + <c>ArcModelCard.wowui.cs</c>)
/// presenting model name, provider, description, context length, cost &amp; latency tier pills, and capability tags.
/// </summary>
public partial class ArcModelCard
{
    internal readonly record struct ModelTagEntry(string Key, string Label);

    private string DisplayModelName => string.IsNullOrWhiteSpace(ModelName) ? "AI Model" : ModelName;

    private bool HasMetrics =>
        !string.IsNullOrEmpty(ContextWindowLabel)
        || !string.IsNullOrEmpty(CostLabel)
        || !string.IsNullOrEmpty(LatencyLabel);

    internal ModelTagEntry[] SafeTags
    {
        get
        {
            var src = Tags;
            if (src is null || src.Count == 0) return Array.Empty<ModelTagEntry>();
            var list = new List<ModelTagEntry>(src.Count);
            for (var i = 0; i < src.Count; i++)
            {
                if (!string.IsNullOrWhiteSpace(src[i]))
                {
                    list.Add(new ModelTagEntry($"{i}:{src[i]}", src[i]));
                }
            }
            return list.ToArray();
        }
    }

    /// <summary>Marks this model card selected and invokes <see cref="OnSelect"/>.</summary>
    public void Select()
    {
        if (Disabled) return;
        Selected = true;
        OnSelect?.Invoke();
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = ModelName;
            _ = Provider;
            _ = Selected;
            _ = Disabled;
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
        var token = ArcAiToken.FromTheme(in theme, config, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.RadioButton,
            name: !string.IsNullOrEmpty(Provider) ? $"{DisplayModelName} ({Provider})" : DisplayModelName,
            value: ContextWindowLabel,
            isEnabled: !Disabled,
            isFocusable: !Disabled,
            isChecked: Selected);
    }

    private void HandleKeyDown(RoutedEvent evt)
    {
        if (Disabled) return;
        var vk = (VirtualKey)evt.KeyCode;
        if (vk is VirtualKey.Enter or VirtualKey.Space)
        {
            evt.PreventDefault();
            Select();
        }
    }
}
