namespace WowUI.Platform.Desktop.MacOs;

/// <summary>Routes events dequeued on the AppKit main thread to their owning WowUI window.</summary>
internal sealed class MacOsEventRouter
{
    private readonly Dictionary<nint, Action<nint>> _handlers = [];

    internal void Register(nint window, Action<nint> handler) => _handlers.Add(window, handler);

    internal void Unregister(nint window) => _handlers.Remove(window);

    internal void Dispatch(nint target, nint pollingWindow, nint nativeEvent)
    {
        // Preserve windowless events. Foreign windows are handled solely by NSApplication.
        if (_handlers.TryGetValue(target == 0 ? pollingWindow : target, out var handler))
        {
            handler(nativeEvent);
        }
    }
}
