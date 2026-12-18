using WowUI.Controls;
using WowUI.Core;
using WowUI.Demo.Shared.Interop.Localization;
using WowUI.Demo.Shared.Interop.Services;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.Demo.Shared.Interop.Pages.Owner;

/// <summary>
/// Bidirectional <c>C# (MixedOwnerPage) -&gt; .wowui (EditorCard) -&gt; C# (SaveButton)</c>
/// interop page (Proposal §5).
/// </summary>
public sealed class MixedOwnerPage : DeclarativeComponent
{
    private static readonly ComponentStyleKey Key =
        ComponentStyleKey.Register("WowUI.Demo.Shared.Interop.Pages.Owner.MixedOwnerPage");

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

    /// <summary>Mounted <see cref="EditorCard"/> child component while mounted, or <see langword="null"/>.</summary>
    public EditorCard? EditorCardRef { get; private set; }

    /// <summary>Active subscriber count on the internal copy signal (diagnostics and leak verification).</summary>
    public int CopySubscriberCount => _copy.SubscriberCount;

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => Key;

    /// <summary>
    /// Applies <paramref name="theme"/> to both <see cref="EditorCard"/>'s scoped stylesheet
    /// and <see cref="MixedOwnerPage"/>'s own scoped stylesheet.
    /// </summary>
    public new void ApplyTheme(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache)
    {
        EditorCardRef?.ApplyTheme(arena, in theme, cache);
        base.ApplyTheme(arena, in theme, cache);
    }

    /// <inheritdoc />
    protected override UiNode Render() =>
        Ui.Component(() => new EditorCard
        {
            Copy = _copy,
            Saving = Saving,
            OnSave = SaveTxtAsync
        })
        .Ref(card => EditorCardRef = card)
        .Slot("title", Ui.Text(() => T.MyPlugins))
        .Children(Ui.Text(() => T.Description), Ui.Input(Txt).Class("note"));

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        EditorCardRef = null;
    }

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
        css.Rule(".note").Height(40f).Padding(token.PaddingSM)
            .Color(token.ColorText).Background(token.ColorBgContainer)
            .BorderRadius(token.BorderRadiusLG);
    }
}
