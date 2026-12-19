namespace WowUI.Core;

/// <summary>
/// Declares the static default and named slots supported by a <see cref="WowComponent"/>.
/// Automatically emitted onto generated <c>.wowui</c> component classes by <c>WowUI.Compiler</c> (and optionally
/// applied to pure-C# or portal-backed components) so IDE language servers and cross-assembly analyzers can
/// inspect exact slot metadata directly from compiled PE assemblies without source access.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = true)]
public sealed class WowDeclaredSlotsAttribute : Attribute
{
    /// <summary>Creates a slot metadata descriptor for a component class.</summary>
    /// <param name="hasDefaultSlot">True when the component accepts unnamed default slot children (<c>&lt;slot /&gt;</c>).</param>
    /// <param name="hasDynamicSlots">True when the component dynamically resolves arbitrary named slots at runtime.</param>
    /// <param name="namedSlots">Static named slot identifiers declared by the component (e.g. <c>"leading"</c>, <c>"actions"</c>).</param>
    public WowDeclaredSlotsAttribute(bool hasDefaultSlot, bool hasDynamicSlots, params string[] namedSlots)
    {
        HasDefaultSlot = hasDefaultSlot;
        HasDynamicSlots = hasDynamicSlots;
        NamedSlots = namedSlots ?? Array.Empty<string>();
    }

    /// <summary>True when the component accepts default unnamed slot children.</summary>
    public bool HasDefaultSlot { get; }

    /// <summary>True when the component dynamically resolves arbitrary named slots at runtime.</summary>
    public bool HasDynamicSlots { get; }

    /// <summary>Static named slot identifiers declared by the component.</summary>
    public string[] NamedSlots { get; }
}
