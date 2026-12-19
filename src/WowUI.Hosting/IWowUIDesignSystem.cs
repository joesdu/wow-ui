using WowUI.Core;
using WowUI.Platform.Abstractions;

namespace WowUI.Hosting;

/// <summary>
/// Pluggable UI library integration (Ant Design, Arc Design, ...) driven by a WowUI application host.
/// </summary>
/// <remarks>
/// Call order per window: <see cref="Attach"/> (before the root component mounts) → <see cref="ApplyTheme"/> (after mount,
/// and again whenever <see cref="WowUIContext.InvalidateTheme"/> is called) → dispose the handle returned by
/// <see cref="Attach"/> when the window closes.
/// </remarks>
public interface IWowUIDesignSystem
{
    /// <summary>Display name used in diagnostics.</summary>
    string Name { get; }

    /// <summary>
    /// Installs ambient configuration for <paramref name="context"/> before the root component is mounted and subscribes
    /// to theme changes (calling <see cref="WowUIContext.InvalidateTheme"/>). Returns a handle released on window close.
    /// </summary>
    IDisposable? Attach(WowUIContext context);

    /// <summary>
    /// Registers the library's stylesheets, themes <paramref name="rootComponent"/> and sets
    /// <see cref="WowUIContext.ClearColorRgba"/> / <see cref="WowUIContext.Background"/> / <see cref="WowUIContext.Foreground"/>.
    /// </summary>
    void ApplyTheme(WowUIContext context, WowComponent? rootComponent);

    /// <summary>Optional library-specific pointer cursor for <paramref name="node"/>; <see langword="null"/> defers to the host.</summary>
    CursorKind? ResolveCursor(NodeArena arena, NodeId node) => null;
}
