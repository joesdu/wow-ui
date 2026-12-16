using System;
using System.Collections.Generic;
using System.Text;

namespace WowUI.Compiler.Core;

/// <summary>
/// Describes how a <c>[DesignToken]</c> type is instantiated inside the generated <c>ApplyTo</c> method.
/// </summary>
public enum DesignTokenConstructionKind : byte
{
    /// <summary>Construct via a matched constructor using named arguments (e.g. positional <c>record struct</c>).</summary>
    Constructor = 0,
    /// <summary>Construct via parameterless constructor and object initializer.</summary>
    ObjectInitializer = 1
}

/// <summary>
/// Pure value-equatable description of one member/parameter on a <c>[DesignToken]</c> type (netstandard2.0 compatible).
/// </summary>
public sealed class DesignTokenMemberSpec : IEquatable<DesignTokenMemberSpec>
{
    public DesignTokenMemberSpec(
        string name,
        string typeFullName,
        bool isExcludedFromPatch = false,
        string? parameterName = null)
    {
        Name = name ?? throw new ArgumentNullException(nameof(name));
        TypeFullName = typeFullName ?? throw new ArgumentNullException(nameof(typeFullName));
        IsExcludedFromPatch = isExcludedFromPatch;
        ParameterName = string.IsNullOrEmpty(parameterName) ? name : parameterName!;
    }

    /// <summary>Property/field name on the token type (and field name on the generated patch struct).</summary>
    public string Name { get; }

    /// <summary>Constructor parameter name (when using <see cref="DesignTokenConstructionKind.Constructor"/>).</summary>
    public string ParameterName { get; }

    /// <summary>Fully qualified C# type name (e.g. <c>global::WowUI.Style.ColorRgba</c> or <c>float</c>).</summary>
    public string TypeFullName { get; }

    /// <summary>
    /// True when this member should be preserved verbatim from <c>baseToken</c> rather than exposed as an
    /// <c>Optional&lt;T&gt;</c> override field (e.g. parent-tier <c>AliasToken</c> or <c>[DesignTokenIgnore]</c>).
    /// </summary>
    public bool IsExcludedFromPatch { get; }

    public bool Equals(DesignTokenMemberSpec? other)
    {
        if (ReferenceEquals(this, other)) return true;
        if (other is null) return false;
        return string.Equals(Name, other.Name, StringComparison.Ordinal)
            && string.Equals(ParameterName, other.ParameterName, StringComparison.Ordinal)
            && string.Equals(TypeFullName, other.TypeFullName, StringComparison.Ordinal)
            && IsExcludedFromPatch == other.IsExcludedFromPatch;
    }

    public override bool Equals(object? obj) => Equals(obj as DesignTokenMemberSpec);

    public override int GetHashCode()
    {
        unchecked
        {
            var hash = 17;
            hash = hash * 31 + StringComparer.Ordinal.GetHashCode(Name);
            hash = hash * 31 + StringComparer.Ordinal.GetHashCode(ParameterName);
            hash = hash * 31 + StringComparer.Ordinal.GetHashCode(TypeFullName);
            hash = hash * 31 + (IsExcludedFromPatch ? 1 : 0);
            return hash;
        }
    }
}

/// <summary>
/// Pure value-equatable model extracted by <c>DesignTokenSourceGenerator</c> so Roslyn incremental caching skips
/// regeneration whenever unrelated syntax trees change.
/// </summary>
public sealed class DesignTokenSpec : IEquatable<DesignTokenSpec>
{
    private readonly DesignTokenMemberSpec[] _members;

    public DesignTokenSpec(
        string ns,
        string accessibility,
        string typeName,
        string typeFullName,
        string patchTypeName,
        bool isValueType,
        DesignTokenConstructionKind constructionKind,
        IReadOnlyList<DesignTokenMemberSpec> members)
    {
        Namespace = ns ?? string.Empty;
        Accessibility = string.IsNullOrWhiteSpace(accessibility) ? "public" : accessibility;
        TypeName = typeName ?? throw new ArgumentNullException(nameof(typeName));
        TypeFullName = typeFullName ?? throw new ArgumentNullException(nameof(typeFullName));
        PatchTypeName = string.IsNullOrWhiteSpace(patchTypeName) ? typeName + "Patch" : patchTypeName;
        IsValueType = isValueType;
        ConstructionKind = constructionKind;

        if (members is null || members.Count == 0)
        {
            _members = Array.Empty<DesignTokenMemberSpec>();
        }
        else
        {
            _members = new DesignTokenMemberSpec[members.Count];
            for (var i = 0; i < members.Count; i++)
            {
                _members[i] = members[i];
            }
        }
    }

    public string Namespace { get; }
    public string Accessibility { get; }
    public string TypeName { get; }
    public string TypeFullName { get; }
    public string PatchTypeName { get; }
    public bool IsValueType { get; }
    public DesignTokenConstructionKind ConstructionKind { get; }
    public IReadOnlyList<DesignTokenMemberSpec> Members => _members;

    /// <summary>Deterministic unique hint name for Roslyn <c>AddSource</c>.</summary>
    public string HintName => string.IsNullOrEmpty(Namespace)
        ? $"{PatchTypeName}.g.cs"
        : $"{Namespace}.{PatchTypeName}.g.cs";

    public bool Equals(DesignTokenSpec? other)
    {
        if (ReferenceEquals(this, other)) return true;
        if (other is null) return false;
        if (!string.Equals(Namespace, other.Namespace, StringComparison.Ordinal) ||
            !string.Equals(Accessibility, other.Accessibility, StringComparison.Ordinal) ||
            !string.Equals(TypeName, other.TypeName, StringComparison.Ordinal) ||
            !string.Equals(TypeFullName, other.TypeFullName, StringComparison.Ordinal) ||
            !string.Equals(PatchTypeName, other.PatchTypeName, StringComparison.Ordinal) ||
            IsValueType != other.IsValueType ||
            ConstructionKind != other.ConstructionKind ||
            _members.Length != other._members.Length)
        {
            return false;
        }

        for (var i = 0; i < _members.Length; i++)
        {
            if (!_members[i].Equals(other._members[i])) return false;
        }
        return true;
    }

    public override bool Equals(object? obj) => Equals(obj as DesignTokenSpec);

    public override int GetHashCode()
    {
        unchecked
        {
            var hash = 17;
            hash = hash * 31 + StringComparer.Ordinal.GetHashCode(Namespace);
            hash = hash * 31 + StringComparer.Ordinal.GetHashCode(Accessibility);
            hash = hash * 31 + StringComparer.Ordinal.GetHashCode(TypeName);
            hash = hash * 31 + StringComparer.Ordinal.GetHashCode(TypeFullName);
            hash = hash * 31 + StringComparer.Ordinal.GetHashCode(PatchTypeName);
            hash = hash * 31 + (IsValueType ? 1 : 0);
            hash = hash * 31 + (int)ConstructionKind;
            for (var i = 0; i < _members.Length; i++)
            {
                hash = hash * 31 + _members[i].GetHashCode();
            }
            return hash;
        }
    }
}

/// <summary>
/// Deterministic, zero-reflection C# emitter generating <c>partial struct &lt;Name&gt;Patch</c> types
/// (<c>Optional&lt;T&gt;</c> fields + <c>HasAnyOverride</c> + <c>ApplyTo</c> + <c>GetHash</c>) with LF line endings.
/// Shared by <c>WowUI.Compiler</c> (Roslyn incremental generator) and snapshot tests.
/// </summary>
public static class DesignTokenPatchEmitter
{
    public static string EmitPatchCode(DesignTokenSpec spec)
    {
#if NET6_0_OR_GREATER
        ArgumentNullException.ThrowIfNull(spec);
#else
        if (spec is null) throw new ArgumentNullException(nameof(spec));
#endif

        var patchMembers = new List<DesignTokenMemberSpec>(spec.Members.Count);
        for (var i = 0; i < spec.Members.Count; i++)
        {
            if (!spec.Members[i].IsExcludedFromPatch)
            {
                patchMembers.Add(spec.Members[i]);
            }
        }

        var sb = new StringBuilder(1024);
        AppendLf(sb, "// <auto-generated />");
        AppendLf(sb, "#nullable enable");
        sb.Append('\n');

        if (!string.IsNullOrEmpty(spec.Namespace))
        {
            sb.Append("namespace ").Append(spec.Namespace).Append(";\n\n");
        }

        sb.Append("/// <summary>\n");
        sb.Append("/// Auto-generated zero-reflection partial override patch for <see cref=\"").Append(spec.TypeFullName).Append("\"/>.\n");
        sb.Append("/// </summary>\n");
        sb.Append(spec.Accessibility).Append(" partial struct ").Append(spec.PatchTypeName).Append('\n');
        AppendLf(sb, "{");

        // Optional<T> override fields
        for (var i = 0; i < patchMembers.Count; i++)
        {
            var m = patchMembers[i];
            sb.Append("    public global::WowUI.Style.Optional<").Append(m.TypeFullName).Append("> ").Append(m.Name).Append(";\n");
        }

        if (patchMembers.Count > 0)
        {
            sb.Append('\n');
        }

        // HasAnyOverride helper
        AppendLf(sb, "    /// <summary>Returns <see langword=\"true\"/> when at least one token field carries an explicit override.</summary>");
        if (patchMembers.Count == 0)
        {
            AppendLf(sb, "    public readonly bool HasAnyOverride => false;");
        }
        else
        {
            AppendLf(sb, "    public readonly bool HasAnyOverride =>");
            for (var i = 0; i < patchMembers.Count; i++)
            {
                var suffix = i == patchMembers.Count - 1 ? ";" : " ||";
                sb.Append("        ").Append(patchMembers[i].Name).Append(".HasValue").Append(suffix).Append('\n');
            }
        }
        sb.Append('\n');

        // ApplyTo method
        AppendLf(sb, "    /// <summary>Applies all configured overrides onto <paramref name=\"baseToken\"/> without reflection.</summary>");
        var paramModifier = spec.IsValueType ? "in " : string.Empty;
        sb.Append("    public readonly ").Append(spec.TypeFullName).Append(" ApplyTo(")
          .Append(paramModifier).Append(spec.TypeFullName).Append(" baseToken) => new ")
          .Append(spec.TypeFullName);

        if (spec.ConstructionKind == DesignTokenConstructionKind.Constructor)
        {
            if (spec.Members.Count == 0)
            {
                AppendLf(sb, "();");
            }
            else
            {
                AppendLf(sb, "(");
                for (var i = 0; i < spec.Members.Count; i++)
                {
                    var m = spec.Members[i];
                    var comma = i == spec.Members.Count - 1 ? ");" : ",";
                    sb.Append("        ").Append(m.ParameterName).Append(": ");
                    if (m.IsExcludedFromPatch)
                    {
                        sb.Append("baseToken.").Append(m.Name);
                    }
                    else
                    {
                        sb.Append(m.Name).Append(".OrElse(baseToken.").Append(m.Name).Append(')');
                    }
                    sb.Append(comma).Append('\n');
                }
            }
        }
        else
        {
            if (spec.Members.Count == 0)
            {
                AppendLf(sb, "();");
            }
            else
            {
                sb.Append('\n');
                AppendLf(sb, "    {");
                for (var i = 0; i < spec.Members.Count; i++)
                {
                    var m = spec.Members[i];
                    sb.Append("        ").Append(m.Name).Append(" = ");
                    if (m.IsExcludedFromPatch)
                    {
                        sb.Append("baseToken.").Append(m.Name);
                    }
                    else
                    {
                        sb.Append(m.Name).Append(".OrElse(baseToken.").Append(m.Name).Append(')');
                    }
                    sb.Append(",\n");
                }
                AppendLf(sb, "    };");
            }
        }

        sb.Append('\n');

        // GetHash method
        AppendLf(sb, "    /// <summary>Computes a deterministic hash over all patch fields for stylesheet caching.</summary>");
        AppendLf(sb, "    public readonly uint GetHash()");
        AppendLf(sb, "    {");
        if (patchMembers.Count == 0)
        {
            AppendLf(sb, "        return 0u;");
        }
        else
        {
            AppendLf(sb, "        var hc = new global::System.HashCode();");
            for (var i = 0; i < patchMembers.Count; i++)
            {
                sb.Append("        hc.Add(").Append(patchMembers[i].Name).Append(");\n");
            }
            AppendLf(sb, "        return unchecked((uint)hc.ToHashCode());");
        }
        AppendLf(sb, "    }");
        AppendLf(sb, "}");

        return sb.ToString();
    }

    private static void AppendLf(StringBuilder sb, string line) => sb.Append(line).Append('\n');
}
