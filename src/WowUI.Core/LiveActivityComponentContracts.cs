namespace WowUI.Core;

/// <summary>
/// Zero-reflection, Native AOT safe field writer populated by source-generated <c>@liveActivity</c> <c>.wowui</c> components.
/// </summary>
public interface IWowLiveActivityStateSink
{
    /// <summary>Writes a UTF-16 string state parameter.</summary>
    void WriteString(string name, string? value);

    /// <summary>Writes a floating-point state parameter.</summary>
    void WriteDouble(string name, double value);

    /// <summary>Writes a 64-bit integer state parameter.</summary>
    void WriteInt64(string name, long value);

    /// <summary>Writes a boolean state parameter.</summary>
    void WriteBoolean(string name, bool value);
}

/// <summary>
/// Implemented automatically by <c>.wowui</c> components annotated with <c>@liveActivity</c>.
/// Bridges the component's strongly-typed <c>@param</c> state and compiler-transpiled SwiftUI <c>ActivityConfiguration</c>
/// to iOS Dynamic Island (<c>ActivityKit</c>), Android Live Updates, and in-app <c>AdmDynamicIsland</c> previews with zero reflection.
/// </summary>
public interface IWowLiveActivityComponent
{
    /// <summary>Stable logical identifier of this Live Activity type (for example <c>"DeliveryIsland"</c>).</summary>
    string LiveActivityTypeId { get; }

    /// <summary>Optional Apple App Group identifier (for example <c>"group.dev.wowui.mobile"</c>) used for offscreen raster snapshot sharing.</summary>
    string? LiveActivityAppGroup { get; }

    /// <summary>Compiler-transpiled Swift 5.9+ <c>ActivityKit</c> + <c>WidgetKit</c> + <c>SwiftUI</c> + <c>@_cdecl</c> C-ABI source code.</summary>
    string GeneratedSwiftActivitySource { get; }

    /// <summary>Writes all serializable <c>@param</c> values of this component instance into <paramref name="sink"/> without reflection.</summary>
    void WriteLiveActivityState(IWowLiveActivityStateSink sink);
}
