namespace WowUI.Core;

/// <summary>
/// Declares a design-time preview scenario for a <see cref="WowComponent"/> class or a static factory method
/// returning a <see cref="WowComponent"/>. Consumed exclusively by the out-of-process IDE preview host
/// (<c>WowUI.PreviewHost</c>); carries zero runtime or Native AOT overhead in production builds.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true, Inherited = false)]
public sealed class WowPreviewAttribute : Attribute
{
    /// <summary>Creates a preview scenario descriptor with an optional human-readable display name.</summary>
    /// <param name="name">Optional scenario label shown in the IDE preview toolbar.</param>
    public WowPreviewAttribute(string? name = null)
    {
        Name = name;
    }

    /// <summary>Optional scenario display name shown in the IDE preview switcher.</summary>
    public string? Name { get; }

    /// <summary>Optional logical viewport width in DIPs (0 inherits the active IDE viewport).</summary>
    public int Width { get; set; }

    /// <summary>Optional logical viewport height in DIPs (0 inherits the active IDE viewport).</summary>
    public int Height { get; set; }

    /// <summary>Optional theme preset (<c>"light"</c>, <c>"dark"</c>, <c>"compact"</c>, or <c>"dark-compact"</c>).</summary>
    public string? Theme { get; set; }

    /// <summary>Optional hex primary accent color override (for example <c>"#1677FF"</c> or <c>"#722ED1"</c>).</summary>
    public string? PrimaryColor { get; set; }

    /// <summary>
    /// Optional target component type when a static preview factory method is declared on a companion helper class
    /// instead of on the component class itself.
    /// </summary>
    public Type? TargetComponent { get; set; }
}
