using WowUI.Controls;
using WowUI.Core;
using WowUI.Demo.Shared.Interop.Localization;
using WowUI.Demo.Shared.Interop.Services;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.Demo.Shared.Interop.Pages.Owner;

/// <summary>
/// Pure C# <see cref="DeclarativeComponent"/> counterpart of <see cref="OwnerPage"/> (Proposal §4)
/// built solely with <see cref="Ui"/> and <see cref="StyleSheetBuilder"/> without any <c>.wowui</c> template.
/// </summary>
public sealed class PureOwnerPage : DeclarativeComponent
{
    private static readonly ComponentStyleKey Key =
        ComponentStyleKey.Register("WowUI.Demo.Shared.Interop.Pages.Owner.PureOwnerPage");

    private readonly Signal<OwnerText> _copy = new(OwnerText.ZhCN);

    /// <summary>Two-way bound plugin description draft text.</summary>
    public Signal<string> Txt { get; } = new("");

    /// <summary>Whether an asynchronous draft save is currently in flight.</summary>
    public Signal<bool> Saving { get; } = new(false);

    /// <summary>Active localized copy.</summary>
    public OwnerText T
    {
        get => _copy.Value;
        set => _copy.Value = value;
    }

    /// <summary>Optional per-instance save delegate override for deterministic testing without static globals.</summary>
    public Func<string, CancellationToken, Task>? SaveHandler { get; set; }

    /// <summary>Optional per-instance <see cref="IDraftSaver"/> override.</summary>
    public IDraftSaver? DraftSaver { get; set; }

    /// <summary>Active subscriber count on the internal copy signal (diagnostics and leak verification).</summary>
    public int CopySubscriberCount => _copy.SubscriberCount;

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => Key;

    /// <inheritdoc />
    protected override UiNode Render() =>
        Ui.Div("page",
            Ui.Div("toolbar",
                Ui.Text(() => T.MyPlugins),
                Ui.Button(() => Saving.Value ? T.Saving : T.Save)
                    .StateWhen(ElementStateFlags.Disabled, () => Saving.Value)
                    .OnClick(() => UiAsyncRuntime.RunFireAndForget(SaveTxtAsync))),
            Ui.Div("card",
                Ui.Text(() => T.Description),
                Ui.Input(Txt).Class("note")));

    private async Task SaveTxtAsync()
    {
        if (Saving.Value)
        {
            return;
        }

        var ct = UnmountToken;
        Saving.Value = true;
        try
        {
            await Drafts.SaveAsync(Txt.Value, SaveHandler, DraftSaver, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        finally
        {
            if (!ct.IsCancellationRequested)
            {
                Saving.Value = false;
            }
        }
    }

    /// <inheritdoc />
    protected override void BuildStyles(StyleSheetBuilder css, in AliasToken token)
    {
        css.Rule(".page").FlexColumn().Gap(token.MarginSM);
        css.Rule(".toolbar").FlexRow().AlignCenter().Gap(token.MarginSM);
        css.Rule(".card").FlexColumn().Padding(token.PaddingMD)
            .Background(token.ColorBgContainer).BorderRadius(token.BorderRadiusLG);
        css.Rule(".note").Height(40f).Padding(token.PaddingSM)
            .Color(token.ColorText).Background(token.ColorBgContainer)
            .BorderRadius(token.BorderRadiusLG);
    }
}
