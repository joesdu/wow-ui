using WowUI.AntDesign;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.X;

/// <summary>
/// Ant Design X collapsible AI reasoning status pill (<c>XThink.wowui</c> + <c>XThink.wowui.cs</c>)
/// presenting chain-of-thought reasoning progress with expandable detail body.
/// </summary>
public partial class XThink
{
    private readonly ScopedState<bool> _uncontrolledExpanded = new(true);
    private NodeId _toggleBtnNode = NodeId.None;

    /// <summary>Header toggle pill button node.</summary>
    public NodeId ToggleButtonNode => _toggleBtnNode;

    /// <summary>True when the reasoning detail body is currently expanded.</summary>
    public bool IsExpanded => Expanded ?? _uncontrolledExpanded.Value;

    private string EffectiveTitle
    {
        get
        {
            if (!string.IsNullOrEmpty(Title))
            {
                return Title;
            }
            return Loading ? AmbientLocale.ThinkingText : AmbientLocale.ThoughtDoneText;
        }
    }

    /// <summary>Toggles expanded/collapsed state and invokes <see cref="OnExpandedChange"/>.</summary>
    public void Toggle() => SetExpanded(!IsExpanded);

    /// <summary>Sets the expanded state programmatically and invokes <see cref="OnExpandedChange"/>.</summary>
    public void SetExpanded(bool expanded)
    {
        if (Expanded is null)
        {
            _uncontrolledExpanded.Value = expanded;
        }
        OnExpandedChange?.Invoke(expanded);
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _uncontrolledExpanded.Value = DefaultExpanded;
        _uncontrolledExpanded.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;
        disposables.Add(new ReactiveEffect(() =>
        {
            ApplyRootSemantics(
                arena,
                rootNode,
                role: SemanticsRole.Group,
                name: EffectiveTitle,
                isChecked: IsExpanded);
        }, scheduler));
        BindXThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ConfigProvider? config)
    {
        var token = ResolveXToken(in theme, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    protected override void OnUnmounting()
    {
        _toggleBtnNode = NodeId.None;
        base.OnUnmounting();
    }
}
