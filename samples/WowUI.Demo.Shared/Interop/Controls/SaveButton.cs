using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;

namespace WowUI.Demo.Shared.Interop.Controls;

/// <summary>
/// Pure C# <see cref="DeclarativeComponent"/> save button invoked from <c>EditorCard.wowui</c>
/// in the bidirectional <c>C# -&gt; .wowui -&gt; C#</c> interop sample.
/// </summary>
public sealed class SaveButton : DeclarativeComponent
{
    private readonly Signal<bool> _busy = new(false);

    /// <summary>Whether a save operation is currently in flight (disables the button and blocks clicks).</summary>
    public bool Busy
    {
        get => _busy.Value;
        set => _busy.Value = value;
    }

    /// <summary>Asynchronous save callback invoked on click when <see cref="Busy"/> is <see langword="false"/>.</summary>
    public Func<Task>? OnSave { get; set; }

    /// <summary>Active subscriber count on the internal busy signal (diagnostics and leak verification).</summary>
    public int BusySubscriberCount => _busy.SubscriberCount;

    /// <inheritdoc />
    protected override UiNode Render() =>
        Ui.Button(Ui.Slot())
            .StateWhen(ElementStateFlags.Disabled, () => Busy)
            .OnClick(Click);

    private void Click()
    {
        if (!Busy && OnSave is { } save)
        {
            UiAsyncRuntime.RunFireAndForget(save);
        }
    }
}
