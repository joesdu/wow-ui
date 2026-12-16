using System;
using System.Collections.Generic;

namespace WowUI.Compiler.Core;

/// <summary>
/// Architectural tier of a WowUI Design Token (Ant Design v5 three-tier + component token hierarchy).
/// </summary>
public enum DesignTokenTier
{
    /// <summary>Tier 1: Atomic design DNA (<c>SeedToken</c>).</summary>
    Seed = 1,

    /// <summary>Tier 2: Algorithm-derived map tokens (<c>MapToken</c>).</summary>
    Map = 2,

    /// <summary>Tier 3: Semantic shortcut tokens (<c>AliasToken</c>).</summary>
    Alias = 3,

    /// <summary>Tier 4: Component-scoped tokens (<c>ButtonToken</c>, <c>TableToken</c>, etc.).</summary>
    Component = 4
}

/// <summary>
/// Semantic value category of a Design Token member used by tooling and LSP completion/hover formatting.
/// </summary>
public enum DesignTokenValueKind
{
    /// <summary>RGBA color (<c>ColorRgba</c>).</summary>
    Color = 0,

    /// <summary>Dimension or spacing in logical pixels (<c>float</c>).</summary>
    Length = 1,

    /// <summary>Unitless floating-point ratio, opacity, or line-height multiplier (<c>float</c>).</summary>
    Number = 2,

    /// <summary>Integer font-weight or z-index (<c>int</c>).</summary>
    Integral = 3,

    /// <summary>Boolean theme flag (<c>bool</c>).</summary>
    Boolean = 4,

    /// <summary>Multi-layer elevation shadow (<c>BoxShadowToken</c>).</summary>
    Shadow = 5,

    /// <summary>Animation duration in milliseconds (<c>int</c> or <c>float</c>).</summary>
    DurationMs = 6,

    /// <summary>Nested token or semantic color palette struct.</summary>
    Composite = 7
}

/// <summary>
/// Immutable compile-time metadata describing a single property on a WowUI Design Token type.
/// </summary>
public sealed class DesignTokenMemberMetadata
{
    /// <summary>C# property name (e.g. <c>ColorPrimary</c>).</summary>
    public string Name { get; }

    /// <summary>C# type name (e.g. <c>ColorRgba</c>, <c>float</c>, <c>BoxShadowToken</c>).</summary>
    public string TypeName { get; }

    /// <summary>Design Token tier owning this property.</summary>
    public DesignTokenTier Tier { get; }

    /// <summary>Semantic value classification used for completion icons and docs.</summary>
    public DesignTokenValueKind ValueKind { get; }

    /// <summary>Simple type name of the owning token struct (e.g. <c>AliasToken</c>, <c>ButtonToken</c>).</summary>
    public string OwnerTypeName { get; }

    /// <summary>Human-readable documentation summary for LSP completion details and hover cards.</summary>
    public string Description { get; }

    /// <summary>Initializes a new <see cref="DesignTokenMemberMetadata"/> entry.</summary>
    public DesignTokenMemberMetadata(
        string name,
        string typeName,
        DesignTokenTier tier,
        DesignTokenValueKind valueKind,
        string ownerTypeName,
        string description)
    {
        Name = name;
        TypeName = typeName;
        Tier = tier;
        ValueKind = valueKind;
        OwnerTypeName = ownerTypeName;
        Description = description;
    }
}

/// <summary>
/// Immutable compile-time metadata describing a WowUI Design Token struct and all of its accessible members.
/// </summary>
public sealed class DesignTokenTypeMetadata
{
    private readonly Dictionary<string, DesignTokenMemberMetadata> _memberLookup;

    /// <summary>Simple C# struct name (e.g. <c>AliasToken</c>, <c>ButtonToken</c>).</summary>
    public string TypeName { get; }

    /// <summary>Namespace-qualified C# type name (e.g. <c>WowUI.AntDesign.ButtonToken</c>).</summary>
    public string FullTypeName { get; }

    /// <summary>Design Token tier of this struct.</summary>
    public DesignTokenTier Tier { get; }

    /// <summary>Human-readable summary of what this token struct styles.</summary>
    public string Summary { get; }

    /// <summary>Nested parent token property name if present (e.g. <c>Alias</c>, <c>Map</c>, or <c>Seed</c>).</summary>
    public string? ParentPropertyName { get; }

    /// <summary>Simple type name of the nested parent token if present.</summary>
    public string? ParentTypeName { get; }

    /// <summary>All public properties exposed by this token struct in declaration order.</summary>
    public IReadOnlyList<DesignTokenMemberMetadata> Members { get; }

    /// <summary>Initializes a new <see cref="DesignTokenTypeMetadata"/> descriptor.</summary>
    public DesignTokenTypeMetadata(
        string typeName,
        string fullTypeName,
        DesignTokenTier tier,
        string summary,
        string? parentPropertyName,
        string? parentTypeName,
        IReadOnlyList<DesignTokenMemberMetadata> members)
    {
        TypeName = typeName;
        FullTypeName = fullTypeName;
        Tier = tier;
        Summary = summary;
        ParentPropertyName = parentPropertyName;
        ParentTypeName = parentTypeName;
        Members = members;

        _memberLookup = new Dictionary<string, DesignTokenMemberMetadata>(members.Count, StringComparer.Ordinal);
        for (var i = 0; i < members.Count; i++)
        {
            _memberLookup[members[i].Name] = members[i];
        }
    }

    /// <summary>Looks up a member by exact C# property name.</summary>
    public bool TryGetMember(string? memberName, out DesignTokenMemberMetadata? member)
    {
        if (string.IsNullOrEmpty(memberName))
        {
            member = null;
            return false;
        }
        return _memberLookup.TryGetValue(memberName!, out member);
    }
}

/// <summary>
/// Zero-reflection, Native AOT compatible compile-time catalog of ALL WowUI Design Token types:
/// <c>SeedToken</c>, <c>MapToken</c>, <c>AliasToken</c>, and all 22 Ant Design v5 <c>ComponentToken</c> structs.
/// Shared by <c>WowUI.Compiler</c> (<c>netstandard2.0</c>) and <c>WowUI.LanguageServer</c> (<c>net11.0</c>).
/// </summary>
public static class DesignTokenCatalog
{
    private static readonly DesignTokenTypeMetadata SeedTokenType = BuildSeedToken();
    private static readonly DesignTokenTypeMetadata MapTokenType = BuildMapToken();
    private static readonly DesignTokenTypeMetadata AliasTokenType = BuildAliasToken();
    private static readonly DesignTokenTypeMetadata SemanticPaletteType = BuildSemanticColorPalette();
    private static readonly DesignTokenTypeMetadata[] ComponentTypesArray = BuildComponentTokenTypes();
    private static readonly DesignTokenTypeMetadata[] AllTokenTypesArray = BuildAllTokenTypes();
    private static readonly Dictionary<string, DesignTokenTypeMetadata> LookupByName = BuildLookup();

    /// <summary>Metadata for Tier 1 <c>WowUI.Style.SeedToken</c>.</summary>
    public static DesignTokenTypeMetadata SeedToken => SeedTokenType;

    /// <summary>Metadata for Tier 2 <c>WowUI.Style.MapToken</c>.</summary>
    public static DesignTokenTypeMetadata MapToken => MapTokenType;

    /// <summary>Metadata for Tier 3 <c>WowUI.Style.AliasToken</c>.</summary>
    public static DesignTokenTypeMetadata AliasToken => AliasTokenType;

    /// <summary>Metadata for all 22 Ant Design v5 component token structs.</summary>
    public static IReadOnlyList<DesignTokenTypeMetadata> ComponentTokenTypes => ComponentTypesArray;

    /// <summary>Metadata for all 25 cataloged Design Token structs (<c>SeedToken</c>, <c>MapToken</c>, <c>AliasToken</c>, and 22 component tokens).</summary>
    public static IReadOnlyList<DesignTokenTypeMetadata> AllTokenTypes => AllTokenTypesArray;

    /// <summary>
    /// Resolves a token type by simple name (e.g. <c>ButtonToken</c>) or namespace-qualified name
    /// (e.g. <c>WowUI.AntDesign.ButtonToken</c> or <c>global::WowUI.Style.AliasToken</c>).
    /// </summary>
    public static bool TryGetTokenType(string? tokenTypeName, out DesignTokenTypeMetadata? metadata)
    {
        if (string.IsNullOrWhiteSpace(tokenTypeName))
        {
            metadata = AliasTokenType;
            return true;
        }

        var normalized = NormalizeTypeName(tokenTypeName!);
        if (LookupByName.TryGetValue(normalized, out metadata))
        {
            return true;
        }

        var lastDot = normalized.LastIndexOf('.');
        if (lastDot >= 0 && lastDot + 1 < normalized.Length)
        {
            var simple = normalized.Substring(lastDot + 1);
            if (LookupByName.TryGetValue(simple, out metadata))
            {
                return true;
            }
        }

        metadata = null;
        return false;
    }

    /// <summary>
    /// Resolves a dotted member path relative to <paramref name="rootTokenTypeName"/>
    /// (for example <c>ColorPrimary</c> on <c>AliasToken</c>, <c>Alias.ColorPrimary</c> on <c>ButtonToken</c>,
    /// or <c>Map.Seed.FontSize</c> on <c>AliasToken</c>).
    /// </summary>
    public static bool TryResolveMemberPath(
        string? rootTokenTypeName,
        string? memberPath,
        out DesignTokenMemberMetadata? member,
        out DesignTokenTypeMetadata? ownerType)
    {
        member = null;
        ownerType = null;
        if (string.IsNullOrWhiteSpace(memberPath))
        {
            return false;
        }

        if (!TryGetTokenType(rootTokenTypeName, out var current) || current is null)
        {
            current = AliasTokenType;
        }

        var segments = memberPath!.Trim().Split('.');
        for (var i = 0; i < segments.Length; i++)
        {
            var seg = segments[i].Trim();
            if (seg.Length == 0)
            {
                return false;
            }

            if (!current.TryGetMember(seg, out var found) || found is null)
            {
                return false;
            }

            if (i == segments.Length - 1)
            {
                member = found;
                ownerType = current;
                return true;
            }

            if (!TryGetNestedType(found.TypeName, out var nextType) || nextType is null)
            {
                return false;
            }

            current = nextType;
        }

        return false;
    }

    /// <summary>
    /// Returns all candidate members accessible after traversing <paramref name="prefixPath"/>
    /// from <paramref name="rootTokenTypeName"/> (for example <c>prefixPath = "Alias"</c> on <c>ButtonToken</c>
    /// yields all <c>AliasToken</c> members).
    /// </summary>
    public static IReadOnlyList<DesignTokenMemberMetadata> GetMembersAtPath(
        string? rootTokenTypeName,
        string? prefixPath,
        out DesignTokenTypeMetadata? targetType)
    {
        if (!TryGetTokenType(rootTokenTypeName, out var current) || current is null)
        {
            current = AliasTokenType;
        }

        if (string.IsNullOrWhiteSpace(prefixPath))
        {
            targetType = current;
            return current.Members;
        }

        var segments = prefixPath!.Trim().Split('.');
        for (var i = 0; i < segments.Length; i++)
        {
            var seg = segments[i].Trim();
            if (seg.Length == 0) continue;

            if (!current.TryGetMember(seg, out var member) || member is null)
            {
                targetType = null;
                return Array.Empty<DesignTokenMemberMetadata>();
            }

            if (!TryGetNestedType(member.TypeName, out var nextType) || nextType is null)
            {
                targetType = null;
                return Array.Empty<DesignTokenMemberMetadata>();
            }

            current = nextType;
        }

        targetType = current;
        return current.Members;
    }

    private static bool TryGetNestedType(string typeName, out DesignTokenTypeMetadata? nested)
    {
        if (string.Equals(typeName, "SemanticColorPalette", StringComparison.Ordinal))
        {
            nested = SemanticPaletteType;
            return true;
        }
        return LookupByName.TryGetValue(typeName, out nested);
    }

    private static string NormalizeTypeName(string raw)
    {
        var trimmed = raw.Trim();
        if (trimmed.StartsWith("global::", StringComparison.Ordinal))
        {
            trimmed = trimmed.Substring("global::".Length);
        }
        return trimmed;
    }

    private static DesignTokenTypeMetadata[] BuildAllTokenTypes()
    {
        var all = new DesignTokenTypeMetadata[3 + ComponentTypesArray.Length];
        all[0] = SeedTokenType;
        all[1] = MapTokenType;
        all[2] = AliasTokenType;
        Array.Copy(ComponentTypesArray, 0, all, 3, ComponentTypesArray.Length);
        return all;
    }

    private static Dictionary<string, DesignTokenTypeMetadata> BuildLookup()
    {
        var map = new Dictionary<string, DesignTokenTypeMetadata>(AllTokenTypesArray.Length * 2 + 2, StringComparer.Ordinal);
        for (var i = 0; i < AllTokenTypesArray.Length; i++)
        {
            var item = AllTokenTypesArray[i];
            map[item.TypeName] = item;
            map[item.FullTypeName] = item;
        }
        map[SemanticPaletteType.TypeName] = SemanticPaletteType;
        map[SemanticPaletteType.FullTypeName] = SemanticPaletteType;
        return map;
    }

    private static DesignTokenMemberMetadata M(
        string owner,
        DesignTokenTier tier,
        string name,
        string typeName,
        DesignTokenValueKind kind,
        string description)
        => new DesignTokenMemberMetadata(name, typeName, tier, kind, owner, description);

    private static void AddSemanticRamp(
        List<DesignTokenMemberMetadata> list,
        string owner,
        DesignTokenTier tier,
        string prefix,
        string label)
    {
        list.Add(M(owner, tier, "Color" + prefix, "ColorRgba", DesignTokenValueKind.Color, label + " base semantic color (palette step 6)"));
        list.Add(M(owner, tier, "Color" + prefix + "Bg", "ColorRgba", DesignTokenValueKind.Color, label + " subtle background color (palette step 1)"));
        list.Add(M(owner, tier, "Color" + prefix + "BgHover", "ColorRgba", DesignTokenValueKind.Color, label + " subtle hover background color (palette step 2)"));
        list.Add(M(owner, tier, "Color" + prefix + "Border", "ColorRgba", DesignTokenValueKind.Color, label + " border color (palette step 3)"));
        list.Add(M(owner, tier, "Color" + prefix + "BorderHover", "ColorRgba", DesignTokenValueKind.Color, label + " hover border color (palette step 4)"));
        list.Add(M(owner, tier, "Color" + prefix + "Hover", "ColorRgba", DesignTokenValueKind.Color, label + " interactive hover color"));
        list.Add(M(owner, tier, "Color" + prefix + "Active", "ColorRgba", DesignTokenValueKind.Color, label + " interactive active/pressed color"));
        list.Add(M(owner, tier, "Color" + prefix + "TextHover", "ColorRgba", DesignTokenValueKind.Color, label + " text hover color"));
        list.Add(M(owner, tier, "Color" + prefix + "Text", "ColorRgba", DesignTokenValueKind.Color, label + " text color"));
        list.Add(M(owner, tier, "Color" + prefix + "TextActive", "ColorRgba", DesignTokenValueKind.Color, label + " text active color"));
    }

    private static DesignTokenTypeMetadata BuildSemanticColorPalette()
    {
        const string owner = "SemanticColorPalette";
        const DesignTokenTier tier = DesignTokenTier.Map;
        var members = new DesignTokenMemberMetadata[]
        {
            M(owner, tier, "Bg", "ColorRgba", DesignTokenValueKind.Color, "10-step palette step 1 (light background)"),
            M(owner, tier, "BgHover", "ColorRgba", DesignTokenValueKind.Color, "10-step palette step 2 (hover background)"),
            M(owner, tier, "Border", "ColorRgba", DesignTokenValueKind.Color, "10-step palette step 3 (border)"),
            M(owner, tier, "BorderHover", "ColorRgba", DesignTokenValueKind.Color, "10-step palette step 4 (hover border)"),
            M(owner, tier, "Hover", "ColorRgba", DesignTokenValueKind.Color, "Interactive hover step"),
            M(owner, tier, "Base", "ColorRgba", DesignTokenValueKind.Color, "10-step palette step 6 (base color)"),
            M(owner, tier, "Active", "ColorRgba", DesignTokenValueKind.Color, "Interactive active step"),
            M(owner, tier, "TextHover", "ColorRgba", DesignTokenValueKind.Color, "Text hover step"),
            M(owner, tier, "Text", "ColorRgba", DesignTokenValueKind.Color, "Text base step"),
            M(owner, tier, "TextActive", "ColorRgba", DesignTokenValueKind.Color, "Text active step")
        };
        return new DesignTokenTypeMetadata(
            owner,
            "WowUI.Style.SemanticColorPalette",
            tier,
            "Ant Design v5 10-step HSV semantic color ramp.",
            parentPropertyName: null,
            parentTypeName: null,
            members);
    }

    private static DesignTokenTypeMetadata BuildSeedToken()
    {
        const string owner = "SeedToken";
        const DesignTokenTier tier = DesignTokenTier.Seed;
        var members = new DesignTokenMemberMetadata[]
        {
            M(owner, tier, "ColorPrimary", "ColorRgba", DesignTokenValueKind.Color, "Brand primary seed color (default #1677FF)"),
            M(owner, tier, "ColorSuccess", "ColorRgba", DesignTokenValueKind.Color, "Success semantic seed color (default #52C41A)"),
            M(owner, tier, "ColorWarning", "ColorRgba", DesignTokenValueKind.Color, "Warning semantic seed color (default #FAAD14)"),
            M(owner, tier, "ColorError", "ColorRgba", DesignTokenValueKind.Color, "Error/danger semantic seed color (default #FF4D4F)"),
            M(owner, tier, "ColorInfo", "ColorRgba", DesignTokenValueKind.Color, "Informational semantic seed color (default #1677FF)"),
            M(owner, tier, "ColorLink", "ColorRgba", DesignTokenValueKind.Color, "Hyperlink seed color (defaults to ColorPrimary when transparent)"),
            M(owner, tier, "ColorBgBase", "ColorRgba", DesignTokenValueKind.Color, "Base background seed color (light #FFFFFF / dark #000000)"),
            M(owner, tier, "ColorTextBase", "ColorRgba", DesignTokenValueKind.Color, "Base foreground text seed color (light #000000 / dark #FFFFFF)"),
            M(owner, tier, "FontSize", "float", DesignTokenValueKind.Length, "Base font size in logical pixels (default 14px)"),
            M(owner, tier, "BorderRadius", "float", DesignTokenValueKind.Length, "Base border radius in logical pixels (default 6px)"),
            M(owner, tier, "ControlHeight", "float", DesignTokenValueKind.Length, "Base interactive control height in logical pixels (default 32px)"),
            M(owner, tier, "SizeUnit", "float", DesignTokenValueKind.Length, "Base spacing grid unit in logical pixels (default 4px)"),
            M(owner, tier, "SizeStep", "float", DesignTokenValueKind.Number, "Base spacing multiplier step (default 4)"),
            M(owner, tier, "LineWidth", "float", DesignTokenValueKind.Length, "Base hairline border width in logical pixels (default 1px)"),
            M(owner, tier, "MotionUnit", "float", DesignTokenValueKind.Number, "Motion duration unit multiplier in seconds (default 0.1)"),
            M(owner, tier, "Motion", "bool", DesignTokenValueKind.Boolean, "Global motion switch (false snaps transitions/animations immediately)"),
            M(owner, tier, "Wireframe", "bool", DesignTokenValueKind.Boolean, "Wireframe mode toggle"),
            M(owner, tier, "OpacityImage", "float", DesignTokenValueKind.Number, "Default image opacity (default 1.0)"),
            M(owner, tier, "ZIndexBase", "int", DesignTokenValueKind.Integral, "Base z-index offset (default 0)"),
            M(owner, tier, "ZIndexPopupBase", "int", DesignTokenValueKind.Integral, "Base z-index for popups, modals, and overlays (default 1000)")
        };
        return new DesignTokenTypeMetadata(
            owner,
            "WowUI.Style.SeedToken",
            tier,
            "Tier 1: Atomic design DNA (Ant Design v5 SeedToken).",
            parentPropertyName: null,
            parentTypeName: null,
            members);
    }

    private static DesignTokenTypeMetadata BuildMapToken()
    {
        const string owner = "MapToken";
        const DesignTokenTier tier = DesignTokenTier.Map;
        var list = new List<DesignTokenMemberMetadata>(132)
        {
            M(owner, tier, "Seed", "SeedToken", DesignTokenValueKind.Composite, "Underlying Tier 1 SeedToken"),
            M(owner, tier, "IsDark", "bool", DesignTokenValueKind.Boolean, "True when DarkThemeAlgorithm was applied"),
            M(owner, tier, "IsCompact", "bool", DesignTokenValueKind.Boolean, "True when CompactThemeAlgorithm was applied"),
            M(owner, tier, "PrimaryPalette", "SemanticColorPalette", DesignTokenValueKind.Composite, "10-step HSV primary color palette"),
            M(owner, tier, "SuccessPalette", "SemanticColorPalette", DesignTokenValueKind.Composite, "10-step HSV success color palette"),
            M(owner, tier, "WarningPalette", "SemanticColorPalette", DesignTokenValueKind.Composite, "10-step HSV warning color palette"),
            M(owner, tier, "ErrorPalette", "SemanticColorPalette", DesignTokenValueKind.Composite, "10-step HSV error color palette"),
            M(owner, tier, "InfoPalette", "SemanticColorPalette", DesignTokenValueKind.Composite, "10-step HSV info color palette"),

            M(owner, tier, "ColorBgBase", "ColorRgba", DesignTokenValueKind.Color, "Resolved base background color"),
            M(owner, tier, "ColorBgContainer", "ColorRgba", DesignTokenValueKind.Color, "Component container background color"),
            M(owner, tier, "ColorBgElevated", "ColorRgba", DesignTokenValueKind.Color, "Elevated surface background (modal, popover, dropdown)"),
            M(owner, tier, "ColorBgLayout", "ColorRgba", DesignTokenValueKind.Color, "Page/layout canvas background color"),
            M(owner, tier, "ColorBgSpotlight", "ColorRgba", DesignTokenValueKind.Color, "High-contrast spotlight surface (tooltip background)"),
            M(owner, tier, "ColorBgMask", "ColorRgba", DesignTokenValueKind.Color, "Modal/drawer backdrop mask color"),
            M(owner, tier, "ColorBgContainerDisabled", "ColorRgba", DesignTokenValueKind.Color, "Disabled control container background"),
            M(owner, tier, "ColorText", "ColorRgba", DesignTokenValueKind.Color, "Primary text color"),
            M(owner, tier, "ColorTextSecondary", "ColorRgba", DesignTokenValueKind.Color, "Secondary text color"),
            M(owner, tier, "ColorTextTertiary", "ColorRgba", DesignTokenValueKind.Color, "Tertiary/muted text color"),
            M(owner, tier, "ColorTextQuaternary", "ColorRgba", DesignTokenValueKind.Color, "Quaternary/disabled text color"),
            M(owner, tier, "ColorTextDisabled", "ColorRgba", DesignTokenValueKind.Color, "Disabled text color alias (ColorTextQuaternary)"),
            M(owner, tier, "ColorFill", "ColorRgba", DesignTokenValueKind.Color, "Level 1 neutral fill color"),
            M(owner, tier, "ColorFillSecondary", "ColorRgba", DesignTokenValueKind.Color, "Level 2 neutral fill color"),
            M(owner, tier, "ColorFillTertiary", "ColorRgba", DesignTokenValueKind.Color, "Level 3 neutral fill color"),
            M(owner, tier, "ColorFillQuaternary", "ColorRgba", DesignTokenValueKind.Color, "Level 4 subtle neutral fill color"),
            M(owner, tier, "ColorBorder", "ColorRgba", DesignTokenValueKind.Color, "Default border color"),
            M(owner, tier, "ColorBorderSecondary", "ColorRgba", DesignTokenValueKind.Color, "Subtle divider/card border color"),
            M(owner, tier, "ColorWhite", "ColorRgba", DesignTokenValueKind.Color, "Pure white (#FFFFFF)")
        };

        AddSemanticRamp(list, owner, tier, "Primary", "Brand primary");
        AddSemanticRamp(list, owner, tier, "Success", "Success");
        AddSemanticRamp(list, owner, tier, "Warning", "Warning");
        AddSemanticRamp(list, owner, tier, "Error", "Error");
        AddSemanticRamp(list, owner, tier, "Info", "Info");

        list.Add(M(owner, tier, "FontSizeSM", "float", DesignTokenValueKind.Length, "Small font size (default 12px)"));
        list.Add(M(owner, tier, "FontSizeLG", "float", DesignTokenValueKind.Length, "Large font size (default 16px)"));
        list.Add(M(owner, tier, "FontSizeXL", "float", DesignTokenValueKind.Length, "Extra-large font size (default 20px)"));
        list.Add(M(owner, tier, "FontSizeHeading1", "float", DesignTokenValueKind.Length, "H1 heading font size (default 38px)"));
        list.Add(M(owner, tier, "FontSizeHeading2", "float", DesignTokenValueKind.Length, "H2 heading font size (default 30px)"));
        list.Add(M(owner, tier, "FontSizeHeading3", "float", DesignTokenValueKind.Length, "H3 heading font size (default 24px)"));
        list.Add(M(owner, tier, "FontSizeHeading4", "float", DesignTokenValueKind.Length, "H4 heading font size (default 20px)"));
        list.Add(M(owner, tier, "FontSizeHeading5", "float", DesignTokenValueKind.Length, "H5 heading font size (default 16px)"));

        list.Add(M(owner, tier, "LineHeight", "float", DesignTokenValueKind.Number, "Base line-height multiplier"));
        list.Add(M(owner, tier, "LineHeightSM", "float", DesignTokenValueKind.Number, "Small line-height multiplier"));
        list.Add(M(owner, tier, "LineHeightLG", "float", DesignTokenValueKind.Number, "Large line-height multiplier"));
        list.Add(M(owner, tier, "LineHeightHeading1", "float", DesignTokenValueKind.Number, "H1 heading line-height multiplier"));
        list.Add(M(owner, tier, "LineHeightHeading2", "float", DesignTokenValueKind.Number, "H2 heading line-height multiplier"));
        list.Add(M(owner, tier, "LineHeightHeading3", "float", DesignTokenValueKind.Number, "H3 heading line-height multiplier"));
        list.Add(M(owner, tier, "LineHeightHeading4", "float", DesignTokenValueKind.Number, "H4 heading line-height multiplier"));
        list.Add(M(owner, tier, "LineHeightHeading5", "float", DesignTokenValueKind.Number, "H5 heading line-height multiplier"));

        list.Add(M(owner, tier, "BorderRadiusXS", "float", DesignTokenValueKind.Length, "Extra-small border radius (default 2px)"));
        list.Add(M(owner, tier, "BorderRadiusSM", "float", DesignTokenValueKind.Length, "Small border radius (default 4px)"));
        list.Add(M(owner, tier, "BorderRadiusLG", "float", DesignTokenValueKind.Length, "Large border radius (default 8px)"));
        list.Add(M(owner, tier, "BorderRadiusOuter", "float", DesignTokenValueKind.Length, "Outer container border radius (default 4px)"));
        list.Add(M(owner, tier, "LineWidthBold", "float", DesignTokenValueKind.Length, "Bold border/accent line width (default 2px)"));

        list.Add(M(owner, tier, "ControlHeightXS", "float", DesignTokenValueKind.Length, "Extra-small control height (default 16px)"));
        list.Add(M(owner, tier, "ControlHeightSM", "float", DesignTokenValueKind.Length, "Small control height (default 24px / compact 20px)"));
        list.Add(M(owner, tier, "ControlHeight", "float", DesignTokenValueKind.Length, "Default control height (default 32px / compact 28px)"));
        list.Add(M(owner, tier, "ControlHeightLG", "float", DesignTokenValueKind.Length, "Large control height (default 40px / compact 36px)"));

        list.Add(M(owner, tier, "SizeXXS", "float", DesignTokenValueKind.Length, "XXS spacing size (default 4px)"));
        list.Add(M(owner, tier, "SizeXS", "float", DesignTokenValueKind.Length, "XS spacing size (default 8px / compact 4px)"));
        list.Add(M(owner, tier, "SizeSM", "float", DesignTokenValueKind.Length, "SM spacing size (default 12px / compact 8px)"));
        list.Add(M(owner, tier, "Size", "float", DesignTokenValueKind.Length, "Base spacing size (default 16px / compact 12px)"));
        list.Add(M(owner, tier, "SizeMS", "float", DesignTokenValueKind.Length, "Medium-small spacing size (default 16px / compact 12px)"));
        list.Add(M(owner, tier, "SizeMD", "float", DesignTokenValueKind.Length, "MD spacing size (default 20px / compact 16px)"));
        list.Add(M(owner, tier, "SizeLG", "float", DesignTokenValueKind.Length, "LG spacing size (default 24px / compact 20px)"));
        list.Add(M(owner, tier, "SizeXL", "float", DesignTokenValueKind.Length, "XL spacing size (default 32px)"));
        list.Add(M(owner, tier, "SizeXXL", "float", DesignTokenValueKind.Length, "XXL spacing size (default 48px)"));

        list.Add(M(owner, tier, "PaddingXXS", "float", DesignTokenValueKind.Length, "XXS padding (default 4px)"));
        list.Add(M(owner, tier, "PaddingXS", "float", DesignTokenValueKind.Length, "XS padding (default 8px / compact 4px)"));
        list.Add(M(owner, tier, "PaddingSM", "float", DesignTokenValueKind.Length, "SM padding (default 12px / compact 8px)"));
        list.Add(M(owner, tier, "Padding", "float", DesignTokenValueKind.Length, "Default padding (default 16px / compact 12px)"));
        list.Add(M(owner, tier, "PaddingMD", "float", DesignTokenValueKind.Length, "Medium padding (default 16px / compact 12px)"));
        list.Add(M(owner, tier, "PaddingLG", "float", DesignTokenValueKind.Length, "Large padding (default 24px / compact 16px)"));
        list.Add(M(owner, tier, "PaddingXL", "float", DesignTokenValueKind.Length, "XL padding (default 32px / compact 24px)"));

        list.Add(M(owner, tier, "MarginXXS", "float", DesignTokenValueKind.Length, "XXS margin (default 4px / compact 2px)"));
        list.Add(M(owner, tier, "MarginXS", "float", DesignTokenValueKind.Length, "XS margin (default 8px / compact 4px)"));
        list.Add(M(owner, tier, "MarginSM", "float", DesignTokenValueKind.Length, "SM margin (default 12px / compact 8px)"));
        list.Add(M(owner, tier, "Margin", "float", DesignTokenValueKind.Length, "Default margin (default 16px / compact 12px)"));
        list.Add(M(owner, tier, "MarginMD", "float", DesignTokenValueKind.Length, "Medium margin (default 20px / compact 12px)"));
        list.Add(M(owner, tier, "MarginLG", "float", DesignTokenValueKind.Length, "Large margin (default 24px / compact 16px)"));
        list.Add(M(owner, tier, "MarginXL", "float", DesignTokenValueKind.Length, "XL margin (default 32px / compact 24px)"));
        list.Add(M(owner, tier, "MarginXXL", "float", DesignTokenValueKind.Length, "XXL margin (default 48px / compact 32px)"));

        list.Add(M(owner, tier, "MotionDurationFastMs", "int", DesignTokenValueKind.DurationMs, "Fast motion duration in ms (default 100ms)"));
        list.Add(M(owner, tier, "MotionDurationMidMs", "int", DesignTokenValueKind.DurationMs, "Medium motion duration in ms (default 200ms)"));
        list.Add(M(owner, tier, "MotionDurationSlowMs", "int", DesignTokenValueKind.DurationMs, "Slow motion duration in ms (default 300ms)"));

        return new DesignTokenTypeMetadata(
            owner,
            "WowUI.Style.MapToken",
            tier,
            "Tier 2: Algorithm-derived gradient map tokens (Ant Design v5 MapToken).",
            parentPropertyName: "Seed",
            parentTypeName: "SeedToken",
            list);
    }

    private static DesignTokenTypeMetadata BuildAliasToken()
    {
        const string owner = "AliasToken";
        const DesignTokenTier tier = DesignTokenTier.Alias;
        var list = new List<DesignTokenMemberMetadata>(170)
        {
            M(owner, tier, "Map", "MapToken", DesignTokenValueKind.Composite, "Underlying Tier 2 MapToken"),
            M(owner, tier, "ColorLink", "ColorRgba", DesignTokenValueKind.Color, "Hyperlink text color"),
            M(owner, tier, "ColorLinkHover", "ColorRgba", DesignTokenValueKind.Color, "Hyperlink hover color"),
            M(owner, tier, "ColorLinkActive", "ColorRgba", DesignTokenValueKind.Color, "Hyperlink active color"),
            M(owner, tier, "ColorSplit", "ColorRgba", DesignTokenValueKind.Color, "Translucent divider/split line color"),
            M(owner, tier, "ControlOutline", "ColorRgba", DesignTokenValueKind.Color, "Default focus ring outline color"),
            M(owner, tier, "ColorErrorOutline", "ColorRgba", DesignTokenValueKind.Color, "Error status focus ring outline color"),
            M(owner, tier, "ColorWarningOutline", "ColorRgba", DesignTokenValueKind.Color, "Warning status focus ring outline color"),
            M(owner, tier, "ControlOutlineWidth", "float", DesignTokenValueKind.Length, "Control focus outline spread width (default 2px)"),
            M(owner, tier, "LineWidthFocus", "float", DesignTokenValueKind.Length, "Focus-visible ring width (default 3px)"),
            M(owner, tier, "PaddingContentHorizontal", "float", DesignTokenValueKind.Length, "Default content horizontal padding"),
            M(owner, tier, "PaddingContentHorizontalLG", "float", DesignTokenValueKind.Length, "Large content horizontal padding"),
            M(owner, tier, "PaddingContentHorizontalSM", "float", DesignTokenValueKind.Length, "Small content horizontal padding"),
            M(owner, tier, "PaddingContentVertical", "float", DesignTokenValueKind.Length, "Default content vertical padding"),
            M(owner, tier, "PaddingContentVerticalLG", "float", DesignTokenValueKind.Length, "Large content vertical padding"),
            M(owner, tier, "PaddingContentVerticalSM", "float", DesignTokenValueKind.Length, "Small content vertical padding"),
            M(owner, tier, "FontWeightStrong", "int", DesignTokenValueKind.Integral, "Strong/semibold heading font weight (default 600)"),
            M(owner, tier, "OpacityLoading", "float", DesignTokenValueKind.Number, "Loading state opacity (default 0.65)"),
            M(owner, tier, "BoxShadow", "BoxShadowToken", DesignTokenValueKind.Shadow, "Primary 3-layer elevation shadow (modals/notifications)"),
            M(owner, tier, "BoxShadowSecondary", "BoxShadowToken", DesignTokenValueKind.Shadow, "Secondary 3-layer elevation shadow (dropdowns/popovers)"),
            M(owner, tier, "BoxShadowTertiary", "BoxShadowToken", DesignTokenValueKind.Shadow, "Tertiary subtle elevation shadow (hoverable cards)")
        };

        AddSemanticRamp(list, owner, tier, "Primary", "Brand primary");
        AddSemanticRamp(list, owner, tier, "Success", "Success");
        AddSemanticRamp(list, owner, tier, "Warning", "Warning");
        AddSemanticRamp(list, owner, tier, "Error", "Error");
        AddSemanticRamp(list, owner, tier, "Info", "Info");

        // Neutral backgrounds, text, fill, border, icon, and control shortcuts
        list.Add(M(owner, tier, "ColorWhite", "ColorRgba", DesignTokenValueKind.Color, "Pure white (#FFFFFF)"));
        list.Add(M(owner, tier, "ColorBgBase", "ColorRgba", DesignTokenValueKind.Color, "Resolved base background color"));
        list.Add(M(owner, tier, "ColorBgContainer", "ColorRgba", DesignTokenValueKind.Color, "Component container background color"));
        list.Add(M(owner, tier, "ColorBgElevated", "ColorRgba", DesignTokenValueKind.Color, "Elevated surface background color"));
        list.Add(M(owner, tier, "ColorBgLayout", "ColorRgba", DesignTokenValueKind.Color, "Page layout background color"));
        list.Add(M(owner, tier, "ColorBgSpotlight", "ColorRgba", DesignTokenValueKind.Color, "Tooltip/spotlight background color"));
        list.Add(M(owner, tier, "ColorBgMask", "ColorRgba", DesignTokenValueKind.Color, "Overlay backdrop mask color"));
        list.Add(M(owner, tier, "ColorBgContainerDisabled", "ColorRgba", DesignTokenValueKind.Color, "Disabled container background color"));
        list.Add(M(owner, tier, "ColorBgTextHover", "ColorRgba", DesignTokenValueKind.Color, "Text-button hover background color"));
        list.Add(M(owner, tier, "ColorBgTextActive", "ColorRgba", DesignTokenValueKind.Color, "Text-button active background color"));

        list.Add(M(owner, tier, "ColorText", "ColorRgba", DesignTokenValueKind.Color, "Primary foreground text color"));
        list.Add(M(owner, tier, "ColorTextSecondary", "ColorRgba", DesignTokenValueKind.Color, "Secondary text color"));
        list.Add(M(owner, tier, "ColorTextTertiary", "ColorRgba", DesignTokenValueKind.Color, "Tertiary/muted text color"));
        list.Add(M(owner, tier, "ColorTextQuaternary", "ColorRgba", DesignTokenValueKind.Color, "Quaternary text color"));
        list.Add(M(owner, tier, "ColorTextDisabled", "ColorRgba", DesignTokenValueKind.Color, "Disabled text color"));
        list.Add(M(owner, tier, "ColorTextPlaceholder", "ColorRgba", DesignTokenValueKind.Color, "Input placeholder text color"));
        list.Add(M(owner, tier, "ColorTextHeading", "ColorRgba", DesignTokenValueKind.Color, "Heading and label text color"));
        list.Add(M(owner, tier, "ColorTextLabel", "ColorRgba", DesignTokenValueKind.Color, "Form/field label text color"));
        list.Add(M(owner, tier, "ColorTextDescription", "ColorRgba", DesignTokenValueKind.Color, "Secondary description text color"));
        list.Add(M(owner, tier, "ColorTextLightSolid", "ColorRgba", DesignTokenValueKind.Color, "Light text on solid colored backgrounds"));
        list.Add(M(owner, tier, "ColorIcon", "ColorRgba", DesignTokenValueKind.Color, "Default icon color"));
        list.Add(M(owner, tier, "ColorIconHover", "ColorRgba", DesignTokenValueKind.Color, "Hovered icon color"));

        list.Add(M(owner, tier, "ColorFill", "ColorRgba", DesignTokenValueKind.Color, "Level 1 neutral fill color"));
        list.Add(M(owner, tier, "ColorFillSecondary", "ColorRgba", DesignTokenValueKind.Color, "Level 2 neutral fill color"));
        list.Add(M(owner, tier, "ColorFillTertiary", "ColorRgba", DesignTokenValueKind.Color, "Level 3 neutral fill color"));
        list.Add(M(owner, tier, "ColorFillQuaternary", "ColorRgba", DesignTokenValueKind.Color, "Level 4 subtle neutral fill color"));
        list.Add(M(owner, tier, "ColorFillAlter", "ColorRgba", DesignTokenValueKind.Color, "Alternative subtle surface fill (table header, card tabs)"));
        list.Add(M(owner, tier, "ColorFillContent", "ColorRgba", DesignTokenValueKind.Color, "Content area fill color"));
        list.Add(M(owner, tier, "ColorFillContentHover", "ColorRgba", DesignTokenValueKind.Color, "Content area hover fill color"));

        list.Add(M(owner, tier, "ColorBorder", "ColorRgba", DesignTokenValueKind.Color, "Default border color"));
        list.Add(M(owner, tier, "ColorBorderSecondary", "ColorRgba", DesignTokenValueKind.Color, "Subtle divider/card border color"));
        list.Add(M(owner, tier, "ColorBorderBg", "ColorRgba", DesignTokenValueKind.Color, "Background-matching border color"));

        list.Add(M(owner, tier, "ControlItemBgHover", "ColorRgba", DesignTokenValueKind.Color, "Interactive option hover background"));
        list.Add(M(owner, tier, "ControlItemBgActive", "ColorRgba", DesignTokenValueKind.Color, "Interactive option selected/active background"));
        list.Add(M(owner, tier, "ControlItemBgActiveHover", "ColorRgba", DesignTokenValueKind.Color, "Interactive selected option hover background"));
        list.Add(M(owner, tier, "ControlItemBgActiveDisabled", "ColorRgba", DesignTokenValueKind.Color, "Disabled active option background"));
        list.Add(M(owner, tier, "ControlTmpOutline", "ColorRgba", DesignTokenValueKind.Color, "Temporary control outline fill"));
        list.Add(M(owner, tier, "ControlInteractiveSize", "float", DesignTokenValueKind.Length, "Checkbox/Radio interactive indicator size (ControlHeight / 2)"));

        // Typography & LineHeight scale
        list.Add(M(owner, tier, "FontSize", "float", DesignTokenValueKind.Length, "Base font size (default 14px)"));
        list.Add(M(owner, tier, "FontSizeSM", "float", DesignTokenValueKind.Length, "Small font size (default 12px)"));
        list.Add(M(owner, tier, "FontSizeLG", "float", DesignTokenValueKind.Length, "Large font size (default 16px)"));
        list.Add(M(owner, tier, "FontSizeXL", "float", DesignTokenValueKind.Length, "XL font size (default 20px)"));
        list.Add(M(owner, tier, "FontSizeIcon", "float", DesignTokenValueKind.Length, "Icon font size (FontSizeSM)"));
        list.Add(M(owner, tier, "FontSizeHeading1", "float", DesignTokenValueKind.Length, "H1 heading font size"));
        list.Add(M(owner, tier, "FontSizeHeading2", "float", DesignTokenValueKind.Length, "H2 heading font size"));
        list.Add(M(owner, tier, "FontSizeHeading3", "float", DesignTokenValueKind.Length, "H3 heading font size"));
        list.Add(M(owner, tier, "FontSizeHeading4", "float", DesignTokenValueKind.Length, "H4 heading font size"));
        list.Add(M(owner, tier, "FontSizeHeading5", "float", DesignTokenValueKind.Length, "H5 heading font size"));

        list.Add(M(owner, tier, "LineHeight", "float", DesignTokenValueKind.Number, "Base line-height multiplier"));
        list.Add(M(owner, tier, "LineHeightSM", "float", DesignTokenValueKind.Number, "Small line-height multiplier"));
        list.Add(M(owner, tier, "LineHeightLG", "float", DesignTokenValueKind.Number, "Large line-height multiplier"));
        list.Add(M(owner, tier, "LineHeightHeading1", "float", DesignTokenValueKind.Number, "H1 line-height multiplier"));
        list.Add(M(owner, tier, "LineHeightHeading2", "float", DesignTokenValueKind.Number, "H2 line-height multiplier"));
        list.Add(M(owner, tier, "LineHeightHeading3", "float", DesignTokenValueKind.Number, "H3 line-height multiplier"));
        list.Add(M(owner, tier, "LineHeightHeading4", "float", DesignTokenValueKind.Number, "H4 line-height multiplier"));
        list.Add(M(owner, tier, "LineHeightHeading5", "float", DesignTokenValueKind.Number, "H5 line-height multiplier"));

        // Radius, LineWidth, ControlHeight, Spacing, Motion, ZIndex
        list.Add(M(owner, tier, "BorderRadius", "float", DesignTokenValueKind.Length, "Base border radius (default 6px)"));
        list.Add(M(owner, tier, "BorderRadiusXS", "float", DesignTokenValueKind.Length, "XS border radius (default 2px)"));
        list.Add(M(owner, tier, "BorderRadiusSM", "float", DesignTokenValueKind.Length, "SM border radius (default 4px)"));
        list.Add(M(owner, tier, "BorderRadiusLG", "float", DesignTokenValueKind.Length, "LG border radius (default 8px)"));
        list.Add(M(owner, tier, "BorderRadiusOuter", "float", DesignTokenValueKind.Length, "Outer border radius (default 4px)"));

        list.Add(M(owner, tier, "LineWidth", "float", DesignTokenValueKind.Length, "Base border width (default 1px)"));
        list.Add(M(owner, tier, "LineWidthBold", "float", DesignTokenValueKind.Length, "Bold border width (default 2px)"));

        list.Add(M(owner, tier, "ControlHeightXS", "float", DesignTokenValueKind.Length, "XS control height (default 16px)"));
        list.Add(M(owner, tier, "ControlHeightSM", "float", DesignTokenValueKind.Length, "SM control height (default 24px / compact 20px)"));
        list.Add(M(owner, tier, "ControlHeight", "float", DesignTokenValueKind.Length, "Default control height (default 32px / compact 28px)"));
        list.Add(M(owner, tier, "ControlHeightLG", "float", DesignTokenValueKind.Length, "LG control height (default 40px / compact 36px)"));

        list.Add(M(owner, tier, "SizeXXS", "float", DesignTokenValueKind.Length, "XXS spacing size (default 4px)"));
        list.Add(M(owner, tier, "SizeXS", "float", DesignTokenValueKind.Length, "XS spacing size (default 8px / compact 4px)"));
        list.Add(M(owner, tier, "SizeSM", "float", DesignTokenValueKind.Length, "SM spacing size (default 12px / compact 8px)"));
        list.Add(M(owner, tier, "Size", "float", DesignTokenValueKind.Length, "Base spacing size (default 16px / compact 12px)"));
        list.Add(M(owner, tier, "SizeMS", "float", DesignTokenValueKind.Length, "Medium-small spacing size"));
        list.Add(M(owner, tier, "SizeMD", "float", DesignTokenValueKind.Length, "MD spacing size"));
        list.Add(M(owner, tier, "SizeLG", "float", DesignTokenValueKind.Length, "LG spacing size"));
        list.Add(M(owner, tier, "SizeXL", "float", DesignTokenValueKind.Length, "XL spacing size"));
        list.Add(M(owner, tier, "SizeXXL", "float", DesignTokenValueKind.Length, "XXL spacing size"));

        list.Add(M(owner, tier, "PaddingXXS", "float", DesignTokenValueKind.Length, "XXS padding (default 4px)"));
        list.Add(M(owner, tier, "PaddingXS", "float", DesignTokenValueKind.Length, "XS padding (default 8px / compact 4px)"));
        list.Add(M(owner, tier, "PaddingSM", "float", DesignTokenValueKind.Length, "SM padding (default 12px / compact 8px)"));
        list.Add(M(owner, tier, "Padding", "float", DesignTokenValueKind.Length, "Default padding (default 16px / compact 12px)"));
        list.Add(M(owner, tier, "PaddingMD", "float", DesignTokenValueKind.Length, "Medium padding (default 16px / compact 12px)"));
        list.Add(M(owner, tier, "PaddingLG", "float", DesignTokenValueKind.Length, "Large padding (default 24px / compact 16px)"));
        list.Add(M(owner, tier, "PaddingXL", "float", DesignTokenValueKind.Length, "XL padding (default 32px / compact 24px)"));

        list.Add(M(owner, tier, "MarginXXS", "float", DesignTokenValueKind.Length, "XXS margin (default 4px / compact 2px)"));
        list.Add(M(owner, tier, "MarginXS", "float", DesignTokenValueKind.Length, "XS margin (default 8px / compact 4px)"));
        list.Add(M(owner, tier, "MarginSM", "float", DesignTokenValueKind.Length, "SM margin (default 12px / compact 8px)"));
        list.Add(M(owner, tier, "Margin", "float", DesignTokenValueKind.Length, "Default margin (default 16px / compact 12px)"));
        list.Add(M(owner, tier, "MarginMD", "float", DesignTokenValueKind.Length, "Medium margin (default 20px / compact 12px)"));
        list.Add(M(owner, tier, "MarginLG", "float", DesignTokenValueKind.Length, "Large margin (default 24px / compact 16px)"));
        list.Add(M(owner, tier, "MarginXL", "float", DesignTokenValueKind.Length, "XL margin (default 32px / compact 24px)"));
        list.Add(M(owner, tier, "MarginXXL", "float", DesignTokenValueKind.Length, "XXL margin (default 48px / compact 32px)"));

        list.Add(M(owner, tier, "MotionDurationFastMs", "int", DesignTokenValueKind.DurationMs, "Fast motion duration in ms (default 100ms)"));
        list.Add(M(owner, tier, "MotionDurationMidMs", "int", DesignTokenValueKind.DurationMs, "Medium motion duration in ms (default 200ms)"));
        list.Add(M(owner, tier, "MotionDurationSlowMs", "int", DesignTokenValueKind.DurationMs, "Slow motion duration in ms (default 300ms)"));
        list.Add(M(owner, tier, "OpacityImage", "float", DesignTokenValueKind.Number, "Default image opacity"));
        list.Add(M(owner, tier, "ZIndexBase", "int", DesignTokenValueKind.Integral, "Base z-index offset"));
        list.Add(M(owner, tier, "ZIndexPopupBase", "int", DesignTokenValueKind.Integral, "Base z-index for overlays and popups"));

        return new DesignTokenTypeMetadata(
            owner,
            "WowUI.Style.AliasToken",
            tier,
            "Tier 3: Semantic shortcut tokens consumed by WowUI components (Ant Design v5 AliasToken).",
            parentPropertyName: "Map",
            parentTypeName: "MapToken",
            list);
    }

    private static DesignTokenTypeMetadata BuildComponentToken(
        string typeName,
        string summary,
        params (string Name, string TypeName, DesignTokenValueKind Kind, string Description)[] specs)
    {
        var members = new DesignTokenMemberMetadata[specs.Length + 1];
        members[0] = M(typeName, DesignTokenTier.Component, "Alias", "AliasToken", DesignTokenValueKind.Composite, "Parent Tier 3 AliasToken");
        for (var i = 0; i < specs.Length; i++)
        {
            var s = specs[i];
            members[i + 1] = M(typeName, DesignTokenTier.Component, s.Name, s.TypeName, s.Kind, s.Description);
        }
        return new DesignTokenTypeMetadata(
            typeName,
            "WowUI.AntDesign." + typeName,
            DesignTokenTier.Component,
            summary,
            parentPropertyName: "Alias",
            parentTypeName: "AliasToken",
            members);
    }

    private static DesignTokenTypeMetadata[] BuildComponentTokenTypes()
    {
        return new DesignTokenTypeMetadata[]
        {
            // Basic (4): Button, Typography, Divider, Space
            BuildComponentToken(
                "ButtonToken",
                "Ant Design v5 Component Token for AntButton.",
                ("PrimaryColor", "ColorRgba", DesignTokenValueKind.Color, "Primary button text color (#FFFFFF)"),
                ("ContentFontSize", "float", DesignTokenValueKind.Length, "Default button content font size"),
                ("PaddingInline", "float", DesignTokenValueKind.Length, "Default horizontal button padding"),
                ("BorderRadius", "float", DesignTokenValueKind.Length, "Default button border radius"),
                ("ControlHeight", "float", DesignTokenValueKind.Length, "Default button height"),
                ("ContentFontSizeSM", "float", DesignTokenValueKind.Length, "Small button content font size"),
                ("ContentFontSizeLG", "float", DesignTokenValueKind.Length, "Large button content font size"),
                ("ContentLineHeight", "float", DesignTokenValueKind.Number, "Button content line-height multiplier"),
                ("PaddingInlineSM", "float", DesignTokenValueKind.Length, "Small button horizontal padding"),
                ("PaddingInlineLG", "float", DesignTokenValueKind.Length, "Large button horizontal padding"),
                ("ControlHeightSM", "float", DesignTokenValueKind.Length, "Small button height"),
                ("ControlHeightLG", "float", DesignTokenValueKind.Length, "Large button height"),
                ("BorderRadiusSM", "float", DesignTokenValueKind.Length, "Small button border radius"),
                ("BorderRadiusLG", "float", DesignTokenValueKind.Length, "Large button border radius"),
                ("FontWeight", "int", DesignTokenValueKind.Integral, "Button text font weight (default 400)"),
                ("DefaultBg", "ColorRgba", DesignTokenValueKind.Color, "Default button background color"),
                ("DefaultColor", "ColorRgba", DesignTokenValueKind.Color, "Default button text color"),
                ("DefaultBorderColor", "ColorRgba", DesignTokenValueKind.Color, "Default button border color"),
                ("DefaultHoverBg", "ColorRgba", DesignTokenValueKind.Color, "Default button hover background"),
                ("DefaultHoverColor", "ColorRgba", DesignTokenValueKind.Color, "Default button hover text color"),
                ("DefaultHoverBorderColor", "ColorRgba", DesignTokenValueKind.Color, "Default button hover border color"),
                ("DefaultActiveBg", "ColorRgba", DesignTokenValueKind.Color, "Default button active background"),
                ("DefaultActiveColor", "ColorRgba", DesignTokenValueKind.Color, "Default button active text color"),
                ("DefaultActiveBorderColor", "ColorRgba", DesignTokenValueKind.Color, "Default button active border color"),
                ("DefaultGhostColor", "ColorRgba", DesignTokenValueKind.Color, "Ghost button text color"),
                ("DefaultGhostBorderColor", "ColorRgba", DesignTokenValueKind.Color, "Ghost button border color"),
                ("DangerColor", "ColorRgba", DesignTokenValueKind.Color, "Danger primary button foreground color"),
                ("TextHoverBg", "ColorRgba", DesignTokenValueKind.Color, "Text button hover background"),
                ("TextActiveBg", "ColorRgba", DesignTokenValueKind.Color, "Text button active background"),
                ("LinkHoverBg", "ColorRgba", DesignTokenValueKind.Color, "Link button hover background"),
                ("BorderColorDisabled", "ColorRgba", DesignTokenValueKind.Color, "Disabled button border color"),
                ("PrimaryShadowColor", "ColorRgba", DesignTokenValueKind.Color, "Primary button drop-shadow color"),
                ("DefaultShadowColor", "ColorRgba", DesignTokenValueKind.Color, "Default button drop-shadow color"),
                ("DangerShadowColor", "ColorRgba", DesignTokenValueKind.Color, "Danger button drop-shadow color"),
                ("OpacityLoading", "float", DesignTokenValueKind.Number, "Loading button opacity")),

            BuildComponentToken(
                "TypographyToken",
                "Ant Design v5 Component Token for AntTitle, AntText, and AntParagraph.",
                ("TitleMarginTopEm", "float", DesignTokenValueKind.Number, "Heading top margin in em (default 1.2)"),
                ("TitleMarginBottomEm", "float", DesignTokenValueKind.Number, "Heading bottom margin in em (default 0.5)"),
                ("TitleFontWeight", "int", DesignTokenValueKind.Integral, "Heading font weight (FontWeightStrong)"),
                ("TitleColor", "ColorRgba", DesignTokenValueKind.Color, "Heading text color"),
                ("TextColor", "ColorRgba", DesignTokenValueKind.Color, "Default body text color"),
                ("SecondaryColor", "ColorRgba", DesignTokenValueKind.Color, "Secondary typography text color"),
                ("SuccessColor", "ColorRgba", DesignTokenValueKind.Color, "Success typography text color"),
                ("WarningColor", "ColorRgba", DesignTokenValueKind.Color, "Warning typography text color"),
                ("DangerColor", "ColorRgba", DesignTokenValueKind.Color, "Danger typography text color"),
                ("DisabledColor", "ColorRgba", DesignTokenValueKind.Color, "Disabled typography text color"),
                ("CodeBg", "ColorRgba", DesignTokenValueKind.Color, "Inline code background color"),
                ("CodeBorderColor", "ColorRgba", DesignTokenValueKind.Color, "Inline code border color"),
                ("CodeBorderRadius", "float", DesignTokenValueKind.Length, "Inline code border radius"),
                ("ParagraphMarginBottom", "float", DesignTokenValueKind.Length, "Paragraph bottom margin")),

            BuildComponentToken(
                "DividerToken",
                "Ant Design v5 Component Token for AntDivider.",
                ("TextPaddingInlineEm", "float", DesignTokenValueKind.Number, "Horizontal text padding inside titled divider (em)"),
                ("OrientationMarginPercent", "float", DesignTokenValueKind.Number, "Title offset ratio for left/right oriented divider"),
                ("VerticalMarginInline", "float", DesignTokenValueKind.Length, "Vertical divider inline margin"),
                ("HorizontalMarginBlock", "float", DesignTokenValueKind.Length, "Horizontal divider vertical margin"),
                ("HorizontalWithTextMarginBlock", "float", DesignTokenValueKind.Length, "Titled horizontal divider vertical margin"),
                ("LineWidth", "float", DesignTokenValueKind.Length, "Divider rule thickness"),
                ("ColorSplit", "ColorRgba", DesignTokenValueKind.Color, "Divider line color"),
                ("TextColor", "ColorRgba", DesignTokenValueKind.Color, "Divider title text color"),
                ("FontSize", "float", DesignTokenValueKind.Length, "Divider title font size"),
                ("FontWeight", "int", DesignTokenValueKind.Integral, "Divider title font weight")),

            BuildComponentToken(
                "SpaceToken",
                "Ant Design v5 Component Token for AntSpace and AntFlex gap presets.",
                ("GapSmall", "float", DesignTokenValueKind.Length, "Small gap preset (default 8px)"),
                ("GapMiddle", "float", DesignTokenValueKind.Length, "Middle gap preset (default 16px)"),
                ("GapLarge", "float", DesignTokenValueKind.Length, "Large gap preset (default 24px)")),

            // Form (6): Input, Checkbox, Radio, Switch, Select, Form
            BuildComponentToken(
                "InputToken",
                "Ant Design v5 Component Token for AntInput and AntInputNumber.",
                ("ControlHeight", "float", DesignTokenValueKind.Length, "Default input control height"),
                ("ControlHeightSM", "float", DesignTokenValueKind.Length, "Small input control height"),
                ("ControlHeightLG", "float", DesignTokenValueKind.Length, "Large input control height"),
                ("PaddingBlock", "float", DesignTokenValueKind.Length, "Default vertical input padding"),
                ("PaddingBlockSM", "float", DesignTokenValueKind.Length, "Small vertical input padding"),
                ("PaddingBlockLG", "float", DesignTokenValueKind.Length, "Large vertical input padding"),
                ("PaddingInline", "float", DesignTokenValueKind.Length, "Default horizontal input padding"),
                ("PaddingInlineSM", "float", DesignTokenValueKind.Length, "Small horizontal input padding"),
                ("PaddingInlineLG", "float", DesignTokenValueKind.Length, "Large horizontal input padding"),
                ("InputFontSize", "float", DesignTokenValueKind.Length, "Default input font size"),
                ("InputFontSizeSM", "float", DesignTokenValueKind.Length, "Small input font size"),
                ("InputFontSizeLG", "float", DesignTokenValueKind.Length, "Large input font size"),
                ("BorderRadius", "float", DesignTokenValueKind.Length, "Default input border radius"),
                ("BorderRadiusSM", "float", DesignTokenValueKind.Length, "Small input border radius"),
                ("BorderRadiusLG", "float", DesignTokenValueKind.Length, "Large input border radius"),
                ("AddonBg", "ColorRgba", DesignTokenValueKind.Color, "Prefix/suffix addon background color"),
                ("ActiveBorderColor", "ColorRgba", DesignTokenValueKind.Color, "Focused input border color"),
                ("HoverBorderColor", "ColorRgba", DesignTokenValueKind.Color, "Hovered input border color"),
                ("ActiveBg", "ColorRgba", DesignTokenValueKind.Color, "Focused input background color"),
                ("HoverBg", "ColorRgba", DesignTokenValueKind.Color, "Hovered input background color"),
                ("Bg", "ColorRgba", DesignTokenValueKind.Color, "Default input background color"),
                ("BorderColor", "ColorRgba", DesignTokenValueKind.Color, "Default input border color"),
                ("TextColor", "ColorRgba", DesignTokenValueKind.Color, "Input text color"),
                ("PlaceholderColor", "ColorRgba", DesignTokenValueKind.Color, "Input placeholder text color"),
                ("DisabledBg", "ColorRgba", DesignTokenValueKind.Color, "Disabled input background color"),
                ("DisabledTextColor", "ColorRgba", DesignTokenValueKind.Color, "Disabled input text color"),
                ("ActiveShadowColor", "ColorRgba", DesignTokenValueKind.Color, "Focused input ring shadow color"),
                ("ErrorActiveShadowColor", "ColorRgba", DesignTokenValueKind.Color, "Error-status focus ring color"),
                ("WarningActiveShadowColor", "ColorRgba", DesignTokenValueKind.Color, "Warning-status focus ring color"),
                ("ActiveShadowSpread", "float", DesignTokenValueKind.Length, "Focus ring spread width")),

            BuildComponentToken(
                "CheckboxToken",
                "Ant Design v5 Component Token for AntCheckbox and AntCheckboxGroup.",
                ("CheckboxSize", "float", DesignTokenValueKind.Length, "Checkbox box width and height"),
                ("BorderRadius", "float", DesignTokenValueKind.Length, "Checkbox corner radius"),
                ("LineWidth", "float", DesignTokenValueKind.Length, "Checkbox border thickness"),
                ("LabelPaddingInline", "float", DesignTokenValueKind.Length, "Horizontal padding beside checkbox label"),
                ("CheckedBg", "ColorRgba", DesignTokenValueKind.Color, "Checked checkbox fill color"),
                ("CheckedHoverBg", "ColorRgba", DesignTokenValueKind.Color, "Checked checkbox hover fill color"),
                ("UncheckedBg", "ColorRgba", DesignTokenValueKind.Color, "Unchecked checkbox background color"),
                ("BorderColor", "ColorRgba", DesignTokenValueKind.Color, "Unchecked checkbox border color"),
                ("HoverBorderColor", "ColorRgba", DesignTokenValueKind.Color, "Hovered checkbox border color"),
                ("CheckmarkColor", "ColorRgba", DesignTokenValueKind.Color, "Checkmark glyph color"),
                ("DisabledBg", "ColorRgba", DesignTokenValueKind.Color, "Disabled checkbox background color"),
                ("DisabledBorderColor", "ColorRgba", DesignTokenValueKind.Color, "Disabled checkbox border color"),
                ("DisabledColor", "ColorRgba", DesignTokenValueKind.Color, "Disabled checkbox label/mark color")),

            BuildComponentToken(
                "RadioToken",
                "Ant Design v5 Component Token for AntRadio and AntRadioGroup.",
                ("RadioSize", "float", DesignTokenValueKind.Length, "Radio outer circle diameter"),
                ("DotSize", "float", DesignTokenValueKind.Length, "Radio inner active dot diameter"),
                ("DotColorDisabled", "ColorRgba", DesignTokenValueKind.Color, "Disabled radio inner dot color"),
                ("RadioBg", "ColorRgba", DesignTokenValueKind.Color, "Unchecked radio background color"),
                ("RadioColor", "ColorRgba", DesignTokenValueKind.Color, "Checked radio dot color"),
                ("BorderColor", "ColorRgba", DesignTokenValueKind.Color, "Unchecked radio border color"),
                ("CheckedBg", "ColorRgba", DesignTokenValueKind.Color, "Checked radio fill color"),
                ("CheckedBorderColor", "ColorRgba", DesignTokenValueKind.Color, "Checked radio border color"),
                ("ButtonBg", "ColorRgba", DesignTokenValueKind.Color, "Radio button style background"),
                ("ButtonCheckedBg", "ColorRgba", DesignTokenValueKind.Color, "Radio button checked background"),
                ("ButtonColor", "ColorRgba", DesignTokenValueKind.Color, "Radio button text color"),
                ("ButtonSolidCheckedColor", "ColorRgba", DesignTokenValueKind.Color, "Solid radio button checked text color"),
                ("ButtonSolidCheckedBg", "ColorRgba", DesignTokenValueKind.Color, "Solid radio button checked background"),
                ("ButtonSolidCheckedHoverBg", "ColorRgba", DesignTokenValueKind.Color, "Solid radio button checked hover background"),
                ("ButtonSolidCheckedActiveBg", "ColorRgba", DesignTokenValueKind.Color, "Solid radio button checked active background"),
                ("ButtonPaddingInline", "float", DesignTokenValueKind.Length, "Radio button horizontal padding"),
                ("WrapperMarginInlineEnd", "float", DesignTokenValueKind.Length, "Horizontal spacing after radio wrapper")),

            BuildComponentToken(
                "SwitchToken",
                "Ant Design v5 Component Token for AntSwitch.",
                ("TrackHeight", "float", DesignTokenValueKind.Length, "Default switch track height"),
                ("TrackHeightSM", "float", DesignTokenValueKind.Length, "Small switch track height"),
                ("TrackMinWidth", "float", DesignTokenValueKind.Length, "Default switch minimum track width"),
                ("TrackMinWidthSM", "float", DesignTokenValueKind.Length, "Small switch minimum track width"),
                ("TrackPadding", "float", DesignTokenValueKind.Length, "Inner padding between track and handle"),
                ("HandleSize", "float", DesignTokenValueKind.Length, "Default switch thumb diameter"),
                ("HandleSizeSM", "float", DesignTokenValueKind.Length, "Small switch thumb diameter"),
                ("HandleBg", "ColorRgba", DesignTokenValueKind.Color, "Switch thumb fill color"),
                ("HandleShadowColor", "ColorRgba", DesignTokenValueKind.Color, "Switch thumb shadow color"),
                ("CheckedBg", "ColorRgba", DesignTokenValueKind.Color, "Checked switch track background"),
                ("CheckedHoverBg", "ColorRgba", DesignTokenValueKind.Color, "Checked switch hover background"),
                ("UncheckedBg", "ColorRgba", DesignTokenValueKind.Color, "Unchecked switch track background"),
                ("UncheckedHoverBg", "ColorRgba", DesignTokenValueKind.Color, "Unchecked switch hover background"),
                ("InnerMinMargin", "float", DesignTokenValueKind.Length, "Minimum inner text margin near edge"),
                ("InnerMaxMargin", "float", DesignTokenValueKind.Length, "Maximum inner text margin clearing thumb"),
                ("MotionDurationMs", "int", DesignTokenValueKind.DurationMs, "Switch thumb slide duration in ms")),

            BuildComponentToken(
                "SelectToken",
                "Ant Design v5 Component Token for AntSelect.",
                ("ControlHeight", "float", DesignTokenValueKind.Length, "Default select trigger height"),
                ("ControlHeightSM", "float", DesignTokenValueKind.Length, "Small select trigger height"),
                ("ControlHeightLG", "float", DesignTokenValueKind.Length, "Large select trigger height"),
                ("OptionHeight", "float", DesignTokenValueKind.Length, "Dropdown option row height"),
                ("OptionFontSize", "float", DesignTokenValueKind.Length, "Dropdown option font size"),
                ("OptionLineHeight", "float", DesignTokenValueKind.Number, "Dropdown option line-height multiplier"),
                ("OptionPaddingVertical", "float", DesignTokenValueKind.Length, "Dropdown option vertical padding"),
                ("OptionPaddingHorizontal", "float", DesignTokenValueKind.Length, "Dropdown option horizontal padding"),
                ("OptionActiveBg", "ColorRgba", DesignTokenValueKind.Color, "Hovered/keyboard-active option background"),
                ("OptionSelectedBg", "ColorRgba", DesignTokenValueKind.Color, "Selected option background"),
                ("OptionSelectedColor", "ColorRgba", DesignTokenValueKind.Color, "Selected option text color"),
                ("OptionSelectedFontWeight", "int", DesignTokenValueKind.Integral, "Selected option font weight"),
                ("SelectorBg", "ColorRgba", DesignTokenValueKind.Color, "Select trigger background color"),
                ("ClearBg", "ColorRgba", DesignTokenValueKind.Color, "Clear icon background color"),
                ("DropdownBg", "ColorRgba", DesignTokenValueKind.Color, "Dropdown popup surface background"),
                ("BorderRadius", "float", DesignTokenValueKind.Length, "Select trigger border radius"),
                ("DropdownBorderRadius", "float", DesignTokenValueKind.Length, "Dropdown popup border radius"),
                ("DropdownMaxHeight", "float", DesignTokenValueKind.Length, "Maximum scrollable dropdown height"),
                ("ZIndexPopup", "int", DesignTokenValueKind.Integral, "Dropdown overlay z-index"),
                ("DropdownShadow", "BoxShadowToken", DesignTokenValueKind.Shadow, "Dropdown elevation shadow")),

            BuildComponentToken(
                "FormToken",
                "Ant Design v5 Component Token for AntForm and AntFormItem.",
                ("LabelColor", "ColorRgba", DesignTokenValueKind.Color, "Form item label color"),
                ("LabelRequiredMarkColor", "ColorRgba", DesignTokenValueKind.Color, "Required asterisk marker color"),
                ("LabelFontSize", "float", DesignTokenValueKind.Length, "Form item label font size"),
                ("LabelHeight", "float", DesignTokenValueKind.Length, "Horizontal form label height"),
                ("LabelColonMarginInlineStart", "float", DesignTokenValueKind.Length, "Margin before label colon"),
                ("LabelColonMarginInlineEnd", "float", DesignTokenValueKind.Length, "Margin after label colon"),
                ("ItemMarginBottom", "float", DesignTokenValueKind.Length, "Bottom spacing between form items"),
                ("VerticalLabelPaddingBottom", "float", DesignTokenValueKind.Length, "Vertical layout label bottom padding"),
                ("ErrorColor", "ColorRgba", DesignTokenValueKind.Color, "Validation error message color"),
                ("WarningColor", "ColorRgba", DesignTokenValueKind.Color, "Validation warning message color"),
                ("SuccessColor", "ColorRgba", DesignTokenValueKind.Color, "Validation success accent color"),
                ("ExplainFontSize", "float", DesignTokenValueKind.Length, "Validation feedback font size"),
                ("ExplainMinHeight", "float", DesignTokenValueKind.Length, "Validation feedback reserved minimum height")),

            // Data Display (6): Card, Tag, Badge, Tabs, List, Table
            BuildComponentToken(
                "CardToken",
                "Ant Design v5 Component Token for AntCard.",
                ("HeaderBg", "ColorRgba", DesignTokenValueKind.Color, "Card header background color"),
                ("HeaderFontSize", "float", DesignTokenValueKind.Length, "Default card header font size"),
                ("HeaderFontSizeSM", "float", DesignTokenValueKind.Length, "Small card header font size"),
                ("HeaderHeight", "float", DesignTokenValueKind.Length, "Default card header height"),
                ("HeaderHeightSM", "float", DesignTokenValueKind.Length, "Small card header height"),
                ("HeaderPadding", "float", DesignTokenValueKind.Length, "Default card header horizontal padding"),
                ("HeaderPaddingSM", "float", DesignTokenValueKind.Length, "Small card header horizontal padding"),
                ("BodyPadding", "float", DesignTokenValueKind.Length, "Default card body padding"),
                ("BodyPaddingSM", "float", DesignTokenValueKind.Length, "Small card body padding"),
                ("ActionsBg", "ColorRgba", DesignTokenValueKind.Color, "Card footer actions bar background"),
                ("ExtraColor", "ColorRgba", DesignTokenValueKind.Color, "Card header extra slot text color"),
                ("BorderRadiusLG", "float", DesignTokenValueKind.Length, "Card outer border radius"),
                ("HoverShadow", "BoxShadowToken", DesignTokenValueKind.Shadow, "Hoverable card elevation shadow")),

            BuildComponentToken(
                "TagToken",
                "Ant Design v5 Component Token for AntTag and AntCheckableTag.",
                ("DefaultBg", "ColorRgba", DesignTokenValueKind.Color, "Default neutral tag background"),
                ("DefaultColor", "ColorRgba", DesignTokenValueKind.Color, "Default neutral tag text color"),
                ("FontSize", "float", DesignTokenValueKind.Length, "Tag label font size"),
                ("LineHeight", "float", DesignTokenValueKind.Number, "Tag label line-height multiplier"),
                ("PaddingInline", "float", DesignTokenValueKind.Length, "Tag horizontal padding"),
                ("BorderRadius", "float", DesignTokenValueKind.Length, "Tag corner radius"),
                ("CloseIconMarginInlineStart", "float", DesignTokenValueKind.Length, "Margin before tag close icon")),

            BuildComponentToken(
                "BadgeToken",
                "Ant Design v5 Component Token for AntBadge.",
                ("IndicatorHeight", "float", DesignTokenValueKind.Length, "Default badge pill height"),
                ("IndicatorHeightSM", "float", DesignTokenValueKind.Length, "Small badge pill height"),
                ("DotSize", "float", DesignTokenValueKind.Length, "Badge dot indicator diameter"),
                ("TextFontSize", "float", DesignTokenValueKind.Length, "Default badge count font size"),
                ("TextFontSizeSM", "float", DesignTokenValueKind.Length, "Small badge count font size"),
                ("TextFontWeight", "int", DesignTokenValueKind.Integral, "Badge count font weight"),
                ("StatusSize", "float", DesignTokenValueKind.Length, "Standalone status dot diameter"),
                ("IndicatorBg", "ColorRgba", DesignTokenValueKind.Color, "Default badge pill background color"),
                ("TextColor", "ColorRgba", DesignTokenValueKind.Color, "Badge count foreground text color"),
                ("IndicatorZIndex", "int", DesignTokenValueKind.Integral, "Badge anchor overlay z-index")),

            BuildComponentToken(
                "TabsToken",
                "Ant Design v5 Component Token for AntTabs.",
                ("InkBarColor", "ColorRgba", DesignTokenValueKind.Color, "Active tab underline indicator color"),
                ("ItemColor", "ColorRgba", DesignTokenValueKind.Color, "Default tab item text color"),
                ("ItemHoverColor", "ColorRgba", DesignTokenValueKind.Color, "Hovered tab item text color"),
                ("ItemSelectedColor", "ColorRgba", DesignTokenValueKind.Color, "Selected tab item text color"),
                ("ItemActiveColor", "ColorRgba", DesignTokenValueKind.Color, "Pressed/active tab item text color"),
                ("CardBg", "ColorRgba", DesignTokenValueKind.Color, "Card-mode inactive tab background"),
                ("CardHeight", "float", DesignTokenValueKind.Length, "Card-mode tab header height"),
                ("CardGutter", "float", DesignTokenValueKind.Length, "Gap between card-mode tabs"),
                ("CardPaddingVertical", "float", DesignTokenValueKind.Length, "Card-mode tab vertical padding"),
                ("CardPaddingHorizontal", "float", DesignTokenValueKind.Length, "Card-mode tab horizontal padding"),
                ("HorizontalItemGutter", "float", DesignTokenValueKind.Length, "Horizontal gap between line-mode tabs"),
                ("HorizontalItemPaddingVertical", "float", DesignTokenValueKind.Length, "Line-mode tab vertical padding"),
                ("HorizontalMarginBottom", "float", DesignTokenValueKind.Length, "Bottom margin below tab bar"),
                ("TitleFontSize", "float", DesignTokenValueKind.Length, "Default tab title font size"),
                ("TitleFontSizeLG", "float", DesignTokenValueKind.Length, "Large tab title font size"),
                ("TitleFontSizeSM", "float", DesignTokenValueKind.Length, "Small tab title font size"),
                ("InkBarThickness", "float", DesignTokenValueKind.Length, "Active tab ink-bar thickness")),

            BuildComponentToken(
                "ListToken",
                "Ant Design v5 Component Token for AntList.",
                ("ContentWidth", "float", DesignTokenValueKind.Length, "Default list content column width"),
                ("ItemPaddingVertical", "float", DesignTokenValueKind.Length, "Default list item vertical padding"),
                ("ItemPaddingHorizontal", "float", DesignTokenValueKind.Length, "Default list item horizontal padding"),
                ("ItemPaddingSMVertical", "float", DesignTokenValueKind.Length, "Small list item vertical padding"),
                ("ItemPaddingSMHorizontal", "float", DesignTokenValueKind.Length, "Small list item horizontal padding"),
                ("ItemPaddingLGVertical", "float", DesignTokenValueKind.Length, "Large list item vertical padding"),
                ("ItemPaddingLGHorizontal", "float", DesignTokenValueKind.Length, "Large list item horizontal padding"),
                ("HeaderBg", "ColorRgba", DesignTokenValueKind.Color, "List header background color"),
                ("FooterBg", "ColorRgba", DesignTokenValueKind.Color, "List footer background color"),
                ("EmptyTextColor", "ColorRgba", DesignTokenValueKind.Color, "Empty list placeholder text color"),
                ("TitleMarginBottom", "float", DesignTokenValueKind.Length, "List item title bottom margin"),
                ("BorderRadiusLG", "float", DesignTokenValueKind.Length, "Bordered list outer radius")),

            BuildComponentToken(
                "TableToken",
                "Ant Design v5 Component Token for virtualized AntTable.",
                ("HeaderBg", "ColorRgba", DesignTokenValueKind.Color, "Table header background color"),
                ("HeaderColor", "ColorRgba", DesignTokenValueKind.Color, "Table header text color"),
                ("HeaderSortActiveBg", "ColorRgba", DesignTokenValueKind.Color, "Active sorted column header background"),
                ("HeaderSortHoverBg", "ColorRgba", DesignTokenValueKind.Color, "Hovered sortable column header background"),
                ("HeaderSplitColor", "ColorRgba", DesignTokenValueKind.Color, "Vertical header column split color"),
                ("BodyBg", "ColorRgba", DesignTokenValueKind.Color, "Table body surface background"),
                ("RowHoverBg", "ColorRgba", DesignTokenValueKind.Color, "Hovered table row background"),
                ("RowZebraBg", "ColorRgba", DesignTokenValueKind.Color, "Alternating striped row background"),
                ("RowSelectedBg", "ColorRgba", DesignTokenValueKind.Color, "Selected table row background"),
                ("RowSelectedHoverBg", "ColorRgba", DesignTokenValueKind.Color, "Hovered selected row background"),
                ("BorderColor", "ColorRgba", DesignTokenValueKind.Color, "Table cell and outer border color"),
                ("FooterBg", "ColorRgba", DesignTokenValueKind.Color, "Table footer background color"),
                ("FooterColor", "ColorRgba", DesignTokenValueKind.Color, "Table footer text color"),
                ("CellPaddingBlock", "float", DesignTokenValueKind.Length, "Default cell vertical padding"),
                ("CellPaddingInline", "float", DesignTokenValueKind.Length, "Default cell horizontal padding"),
                ("CellPaddingBlockMD", "float", DesignTokenValueKind.Length, "Middle-size cell vertical padding"),
                ("CellPaddingInlineMD", "float", DesignTokenValueKind.Length, "Middle-size cell horizontal padding"),
                ("CellPaddingBlockSM", "float", DesignTokenValueKind.Length, "Small-size cell vertical padding"),
                ("CellPaddingInlineSM", "float", DesignTokenValueKind.Length, "Small-size cell horizontal padding"),
                ("HeaderBorderRadius", "float", DesignTokenValueKind.Length, "Top header corner border radius"),
                ("CellFontSize", "float", DesignTokenValueKind.Length, "Default table cell font size"),
                ("CellFontSizeMD", "float", DesignTokenValueKind.Length, "Middle-size table cell font size"),
                ("CellFontSizeSM", "float", DesignTokenValueKind.Length, "Small-size table cell font size"),
                ("RowHeight", "float", DesignTokenValueKind.Length, "Virtualized table row height")),

            // Feedback (6): Modal, Message, Notification, Tooltip, Popover, Spin
            BuildComponentToken(
                "ModalToken",
                "Ant Design v5 Component Token for AntModal.",
                ("ContentBg", "ColorRgba", DesignTokenValueKind.Color, "Modal dialog body surface background"),
                ("HeaderBg", "ColorRgba", DesignTokenValueKind.Color, "Modal header background color"),
                ("FooterBg", "ColorRgba", DesignTokenValueKind.Color, "Modal footer background color"),
                ("TitleColor", "ColorRgba", DesignTokenValueKind.Color, "Modal title text color"),
                ("TitleFontSize", "float", DesignTokenValueKind.Length, "Modal title font size"),
                ("TitleLineHeight", "float", DesignTokenValueKind.Number, "Modal title line-height multiplier"),
                ("HeaderPaddingVertical", "float", DesignTokenValueKind.Length, "Modal header vertical padding"),
                ("HeaderPaddingHorizontal", "float", DesignTokenValueKind.Length, "Modal header horizontal padding"),
                ("BodyPaddingVertical", "float", DesignTokenValueKind.Length, "Modal body vertical padding"),
                ("BodyPaddingHorizontal", "float", DesignTokenValueKind.Length, "Modal body horizontal padding"),
                ("FooterMarginTop", "float", DesignTokenValueKind.Length, "Top margin above modal footer"),
                ("BorderRadiusLG", "float", DesignTokenValueKind.Length, "Modal dialog border radius"),
                ("MaskBg", "ColorRgba", DesignTokenValueKind.Color, "Modal backdrop scrim color"),
                ("ContentShadow", "BoxShadowToken", DesignTokenValueKind.Shadow, "Modal elevation shadow"),
                ("DefaultWidth", "float", DesignTokenValueKind.Length, "Default modal dialog width (520px)")),

            BuildComponentToken(
                "MessageToken",
                "Ant Design v5 Component Token for AntMessageHost / AntMessage.",
                ("ContentBg", "ColorRgba", DesignTokenValueKind.Color, "Toast pill background color"),
                ("ContentPaddingVertical", "float", DesignTokenValueKind.Length, "Toast pill vertical padding"),
                ("ContentPaddingHorizontal", "float", DesignTokenValueKind.Length, "Toast pill horizontal padding"),
                ("BorderRadiusLG", "float", DesignTokenValueKind.Length, "Toast pill border radius"),
                ("ContentShadow", "BoxShadowToken", DesignTokenValueKind.Shadow, "Toast pill elevation shadow"),
                ("TopOffset", "float", DesignTokenValueKind.Length, "Top viewport offset for toast queue"),
                ("ZIndexPopup", "int", DesignTokenValueKind.Integral, "Toast overlay z-index")),

            BuildComponentToken(
                "NotificationToken",
                "Ant Design v5 Component Token for AntNotificationHost / AntNotification.",
                ("Width", "float", DesignTokenValueKind.Length, "Notification card width (384px)"),
                ("Bg", "ColorRgba", DesignTokenValueKind.Color, "Notification card background"),
                ("PaddingVertical", "float", DesignTokenValueKind.Length, "Notification card vertical padding"),
                ("PaddingHorizontal", "float", DesignTokenValueKind.Length, "Notification card horizontal padding"),
                ("MarginBottom", "float", DesignTokenValueKind.Length, "Vertical spacing between stacked notifications"),
                ("EdgeMargin", "float", DesignTokenValueKind.Length, "Inset distance from viewport corners"),
                ("BorderRadiusLG", "float", DesignTokenValueKind.Length, "Notification card border radius"),
                ("CardShadow", "BoxShadowToken", DesignTokenValueKind.Shadow, "Notification card elevation shadow"),
                ("ZIndexPopup", "int", DesignTokenValueKind.Integral, "Notification stack z-index")),

            BuildComponentToken(
                "TooltipToken",
                "Ant Design v5 Component Token for AntTooltip.",
                ("Bg", "ColorRgba", DesignTokenValueKind.Color, "Tooltip surface background color"),
                ("TextColor", "ColorRgba", DesignTokenValueKind.Color, "Tooltip text foreground color"),
                ("MaxWidth", "float", DesignTokenValueKind.Length, "Maximum tooltip bubble width (250px)"),
                ("PaddingVertical", "float", DesignTokenValueKind.Length, "Tooltip vertical padding"),
                ("PaddingHorizontal", "float", DesignTokenValueKind.Length, "Tooltip horizontal padding"),
                ("BorderRadius", "float", DesignTokenValueKind.Length, "Tooltip corner radius"),
                ("ArrowOffset", "float", DesignTokenValueKind.Length, "Offset gap between trigger and tooltip"),
                ("Shadow", "BoxShadowToken", DesignTokenValueKind.Shadow, "Tooltip elevation shadow"),
                ("ZIndexPopup", "int", DesignTokenValueKind.Integral, "Tooltip overlay z-index")),

            BuildComponentToken(
                "PopoverToken",
                "Ant Design v5 Component Token for AntPopover.",
                ("Bg", "ColorRgba", DesignTokenValueKind.Color, "Popover card background color"),
                ("TitleColor", "ColorRgba", DesignTokenValueKind.Color, "Popover title text color"),
                ("TextColor", "ColorRgba", DesignTokenValueKind.Color, "Popover content text color"),
                ("TitleMinWidth", "float", DesignTokenValueKind.Length, "Minimum popover title width (177px)"),
                ("InnerPadding", "float", DesignTokenValueKind.Length, "Popover inner content padding"),
                ("BorderRadiusLG", "float", DesignTokenValueKind.Length, "Popover card border radius"),
                ("Shadow", "BoxShadowToken", DesignTokenValueKind.Shadow, "Popover elevation shadow"),
                ("ZIndexPopup", "int", DesignTokenValueKind.Integral, "Popover overlay z-index")),

            BuildComponentToken(
                "SpinToken",
                "Ant Design v5 Component Token for AntSpin.",
                ("DotSizeSM", "float", DesignTokenValueKind.Length, "Small spinner size (14px)"),
                ("DotSize", "float", DesignTokenValueKind.Length, "Default spinner size (20px)"),
                ("DotSizeLG", "float", DesignTokenValueKind.Length, "Large spinner size (32px)"),
                ("ContentHeight", "float", DesignTokenValueKind.Length, "Maximum masked spin container height (400px)"),
                ("IndicatorColor", "ColorRgba", DesignTokenValueKind.Color, "Spinner dot accent color"),
                ("TipColor", "ColorRgba", DesignTokenValueKind.Color, "Spinner tip label color"),
                ("MaskBg", "ColorRgba", DesignTokenValueKind.Color, "Spinning container translucent mask color"),
                ("SpinDurationMs", "float", DesignTokenValueKind.DurationMs, "Full 360-degree spin cycle duration in ms (1200ms)"))
        };
    }
}
