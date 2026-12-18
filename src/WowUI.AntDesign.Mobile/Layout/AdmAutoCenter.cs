using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Style;

namespace WowUI.AntDesign.Mobile;

/// <summary>
/// Ant Design Mobile v5 AutoCenter layout primitive: centers single-line content horizontally while letting
/// multi-line content remain naturally left-aligned inside a centered container.
/// </summary>
public sealed class AdmAutoCenter : AdmComponentBase
{
    /// <summary>Scoped style key for <see cref="AdmAutoCenter"/>.</summary>
    public static readonly ComponentStyleKey ComponentKey = ComponentStyleKey.Register("WowUI.AntDesign.Mobile.AdmAutoCenter");

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ComponentKey;

    /// <inheritdoc />
    protected override void BuildAdmStyles(StyleSheetBuilder css, in AdmThemeToken token)
    {
        css.Rule(".adm-auto-center")
           .FlexRow()
           .JustifyCenter()
           .AlignCenter()
           .Width(CssLength.Percent(100f));

        css.Rule(".adm-auto-center-content")
           .FlexColumn();
    }

    private readonly NodeRef _contentRef = new();

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var root = Ui.Div("adm-auto-center", b =>
        {
            b.Div("adm-auto-center-content", inner =>
            {
                inner.Slot();
            }).Ref(_contentRef);
        });

        return ConfigureRoot(root);
    }

    /// <inheritdoc />
    protected override void OnRootMounted(NodeArena arena, NodeId rootNode, ref DisposableBag disposables)
    {
        var content = _contentRef.Current;
        if (!content.IsNone && arena.IsAlive(content))
        {
            LayoutStyleTable.Edit(arena, content).MaxWidth = LayoutLength.Percent(100f);
        }
    }
}
