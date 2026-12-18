using WowUI.AntDesign;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.X;

/// <summary>
/// Ant Design X onboarding welcome banner (<c>XWelcome.wowui</c> + <c>XWelcome.wowui.cs</c>)
/// communicating AI assistant identity, capabilities, and optional action controls via <see cref="ExtraSlot"/>.
/// </summary>
public partial class XWelcome
{
    /// <summary>Optional named slot rendered on the right edge of the welcome title row.</summary>
    public WowSlot? ExtraSlot
    {
        get => GetSlot("extra");
        set => SetSlot("extra", value);
    }

    /// <summary>Optional named slot overriding the default <see cref="IconGlyph"/> visual.</summary>
    public WowSlot? IconSlot
    {
        get => GetSlot("icon");
        set => SetSlot("icon", value);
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
            ApplyRootSemantics(
                arena,
                rootNode,
                role: SemanticsRole.Group,
                name: !string.IsNullOrEmpty(Title) ? Title : "Welcome",
                helpText: Description);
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
}
