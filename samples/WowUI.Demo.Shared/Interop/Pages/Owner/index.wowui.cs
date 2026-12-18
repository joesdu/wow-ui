using WowUI.Demo.Shared.Interop.Services;
using WowUI.Reactive;

namespace WowUI.Demo.Shared.Interop.Pages.Owner;

/// <summary>
/// C# code-behind state and async save logic for the C+D <c>mix-back</c> <see cref="OwnerPage"/> sample.
/// </summary>
public partial class OwnerPage
{
    /// <summary>Two-way bound plugin description draft text.</summary>
    public Signal<string> Txt { get; } = new("");

    /// <summary>Whether an asynchronous draft save is currently in flight.</summary>
    public Signal<bool> Saving { get; } = new(false);

    /// <summary>Optional per-instance save delegate override for deterministic testing without static globals.</summary>
    public Func<string, CancellationToken, Task>? SaveHandler { get; set; }

    /// <summary>Optional per-instance <see cref="IDraftSaver"/> override.</summary>
    public IDraftSaver? DraftSaver { get; set; }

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
}
