using System;
using System.Collections.Generic;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using WowUI.Compiler.Core;

namespace WowUI.Compiler;

/// <summary>
/// Roslyn Incremental Source Generator scanning types annotated with <c>[DesignToken]</c> and emitting
/// zero-reflection, Native AOT compatible <c>partial struct &lt;Name&gt;Patch</c> value types
/// (<c>Optional&lt;T&gt;</c> fields + <c>HasAnyOverride</c> + <c>ApplyTo</c> + <c>GetHash</c>).
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed class DesignTokenSourceGenerator : IIncrementalGenerator
{
    public const string ExtractionStepName = "DesignTokenExtraction";
    public const string EmitStepName = "DesignTokenEmit";

    private const string DesignTokenAttributeMetadataName = "WowUI.Style.DesignTokenAttribute";
    private const string DesignTokenIgnoreAttributeMetadataName = "WowUI.Style.DesignTokenIgnoreAttribute";

    private static readonly SymbolDisplayFormat FullTypeFormat = new(
        globalNamespaceStyle: SymbolDisplayGlobalNamespaceStyle.Included,
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces,
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters,
        miscellaneousOptions: SymbolDisplayMiscellaneousOptions.UseSpecialTypes |
                              SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var candidates = context.SyntaxProvider.ForAttributeWithMetadataName(
            fullyQualifiedMetadataName: DesignTokenAttributeMetadataName,
            predicate: static (_, _) => true,
            transform: static (ctx, _) => ExtractTarget(ctx))
            .WithTrackingName(ExtractionStepName);

        var emitted = candidates
            .Select(static (result, _) => EmitTarget(result))
            .WithTrackingName(EmitStepName);

        context.RegisterSourceOutput(emitted, static (spc, result) =>
        {
            if (result is null) return;

            if (result.ErrorTypeName is not null)
            {
                var descriptor = new DiagnosticDescriptor(
                    id: "WOW020",
                    title: "Unsupported [DesignToken] type shape",
                    messageFormat: "Type '{0}' annotated with [DesignToken] must be a non-generic top-level struct or class with a matched public constructor or parameterless constructor",
                    category: "WowUI.Compiler",
                    defaultSeverity: DiagnosticSeverity.Error,
                    isEnabledByDefault: true);
                spc.ReportDiagnostic(Diagnostic.Create(
                    descriptor,
                    Location.None,
                    result.ErrorTypeName));
                return;
            }

            if (result.HintName is null || result.GeneratedCode is null) return;

            spc.AddSource(result.HintName, SourceText.From(result.GeneratedCode, Encoding.UTF8));
        });
    }

    private static EmittedPatchResult? EmitTarget(ExtractionResult? extraction)
    {
        if (extraction is null) return null;
        if (extraction.ErrorTypeName is not null) return new EmittedPatchResult(extraction.ErrorTypeName);
        if (extraction.Spec is null) return null;
        return new EmittedPatchResult(extraction.Spec.HintName, DesignTokenPatchEmitter.EmitPatchCode(extraction.Spec));
    }

    private sealed class EmittedPatchResult : IEquatable<EmittedPatchResult>
    {
        public string? HintName { get; }
        public string? GeneratedCode { get; }
        public string? ErrorTypeName { get; }

        public EmittedPatchResult(string hintName, string generatedCode)
        {
            HintName = hintName;
            GeneratedCode = generatedCode;
        }

        public EmittedPatchResult(string errorTypeName)
        {
            ErrorTypeName = errorTypeName;
        }

        public bool Equals(EmittedPatchResult? other)
        {
            if (ReferenceEquals(this, other)) return true;
            if (other is null) return false;
            return string.Equals(HintName, other.HintName, StringComparison.Ordinal)
                && string.Equals(GeneratedCode, other.GeneratedCode, StringComparison.Ordinal)
                && string.Equals(ErrorTypeName, other.ErrorTypeName, StringComparison.Ordinal);
        }

        public override bool Equals(object? obj) => Equals(obj as EmittedPatchResult);

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = HintName is not null ? StringComparer.Ordinal.GetHashCode(HintName) : 0;
                hash = (hash * 397) ^ (GeneratedCode is not null ? StringComparer.Ordinal.GetHashCode(GeneratedCode) : 0);
                hash = (hash * 397) ^ (ErrorTypeName is not null ? StringComparer.Ordinal.GetHashCode(ErrorTypeName) : 0);
                return hash;
            }
        }
    }

    private sealed class ExtractionResult : IEquatable<ExtractionResult>
    {
        public DesignTokenSpec? Spec { get; }
        public string? ErrorTypeName { get; }

        public ExtractionResult(DesignTokenSpec spec)
        {
            Spec = spec;
        }

        public ExtractionResult(string errorTypeName)
        {
            ErrorTypeName = errorTypeName;
        }

        public bool Equals(ExtractionResult? other)
        {
            if (ReferenceEquals(this, other)) return true;
            if (other is null) return false;
            return string.Equals(ErrorTypeName, other.ErrorTypeName, StringComparison.Ordinal)
                && Equals(Spec, other.Spec);
        }

        public override bool Equals(object? obj) => Equals(obj as ExtractionResult);

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = Spec is not null ? Spec.GetHashCode() : 0;
                hash = hash * 31 + (ErrorTypeName is not null ? StringComparer.Ordinal.GetHashCode(ErrorTypeName) : 0);
                return hash;
            }
        }
    }

    private static ExtractionResult? ExtractTarget(GeneratorAttributeSyntaxContext ctx)
    {
        if (ctx.TargetSymbol is not INamedTypeSymbol symbol)
        {
            return null;
        }

        // Only top-level non-generic types are supported in v1
        if (symbol.IsGenericType || symbol.ContainingType is not null || symbol.IsAbstract || symbol.IsStatic)
        {
            return new ExtractionResult(symbol.ToDisplayString());
        }

        var ns = symbol.ContainingNamespace.IsGlobalNamespace
            ? string.Empty
            : symbol.ContainingNamespace.ToDisplayString();

        var accessibility = symbol.DeclaredAccessibility == Accessibility.Public ? "public" : "internal";
        var typeName = symbol.Name;
        var typeFullName = symbol.ToDisplayString(FullTypeFormat);
        var patchTypeName = typeName + "Patch";
        var isValueType = symbol.IsValueType;

        // Collect accessible readable instance properties across the inheritance hierarchy (derived overrides base)
        var isPublicToken = symbol.DeclaredAccessibility == Accessibility.Public;
        var readableProps = new Dictionary<string, IPropertySymbol>(StringComparer.OrdinalIgnoreCase);
        var orderedProperties = new List<IPropertySymbol>();
        var seenPropNames = new HashSet<string>(StringComparer.Ordinal);
        var hierarchy = new List<INamedTypeSymbol>();
        for (var current = symbol; current is not null && current.SpecialType != SpecialType.System_Object && current.SpecialType != SpecialType.System_ValueType; current = current.BaseType)
        {
            hierarchy.Add(current);
        }

        // Walk base-to-derived for deterministic member order while letting derived declarations shadow/override base ones
        for (var h = hierarchy.Count - 1; h >= 0; h--)
        {
            foreach (var member in hierarchy[h].GetMembers())
            {
                if (member is IPropertySymbol prop &&
                    !prop.IsStatic &&
                    !prop.IsIndexer &&
                    prop.GetMethod is not null &&
                    IsAccessibleFromPatch(prop.DeclaredAccessibility, isPublicToken) &&
                    IsAccessibleFromPatch(prop.GetMethod.DeclaredAccessibility, isPublicToken) &&
                    !IsSynthesizedRecordProperty(prop))
                {
                    readableProps[prop.Name] = prop;
                    if (seenPropNames.Add(prop.Name))
                    {
                        orderedProperties.Add(prop);
                    }
                    else
                    {
                        for (var idx = 0; idx < orderedProperties.Count; idx++)
                        {
                            if (string.Equals(orderedProperties[idx].Name, prop.Name, StringComparison.Ordinal))
                            {
                                orderedProperties[idx] = prop;
                                break;
                            }
                        }
                    }
                }
            }
        }

        // Prefer matching parameterized public constructor (e.g. positional record struct SeedToken/ButtonToken/CustomCardToken)
        var bestCtor = SelectPrimaryConstructor(symbol, readableProps);
        if (bestCtor is not null)
        {
            var members = new List<DesignTokenMemberSpec>(bestCtor.Parameters.Length);
            for (var i = 0; i < bestCtor.Parameters.Length; i++)
            {
                var param = bestCtor.Parameters[i];
                var prop = readableProps[param.Name];
                var excluded = HasIgnoreAttribute(param) || HasIgnoreAttribute(prop) || IsParentTierTokenType(param.Type);
                members.Add(new DesignTokenMemberSpec(
                    name: prop.Name,
                    typeFullName: prop.Type.ToDisplayString(FullTypeFormat),
                    isExcludedFromPatch: excluded,
                    parameterName: param.Name));
            }

            return new ExtractionResult(new DesignTokenSpec(
                ns, accessibility, typeName, typeFullName, patchTypeName,
                isValueType, DesignTokenConstructionKind.Constructor, members));
        }

        // Fallback: parameterless constructor + settable/init properties
        if (HasAccessibleParameterlessConstructor(symbol))
        {
            var members = new List<DesignTokenMemberSpec>();
            for (var i = 0; i < orderedProperties.Count; i++)
            {
                var prop = orderedProperties[i];
                if (prop.SetMethod is null || !IsAccessibleFromPatch(prop.SetMethod.DeclaredAccessibility, isPublicToken))
                {
                    continue;
                }
                var excluded = HasIgnoreAttribute(prop) || IsParentTierTokenType(prop.Type);
                members.Add(new DesignTokenMemberSpec(
                    name: prop.Name,
                    typeFullName: prop.Type.ToDisplayString(FullTypeFormat),
                    isExcludedFromPatch: excluded));
            }

            return new ExtractionResult(new DesignTokenSpec(
                ns, accessibility, typeName, typeFullName, patchTypeName,
                isValueType, DesignTokenConstructionKind.ObjectInitializer, members));
        }

        return new ExtractionResult(symbol.ToDisplayString());
    }

    private static bool IsAccessibleFromPatch(Accessibility accessibility, bool isPublicToken)
        => accessibility == Accessibility.Public ||
           accessibility == Accessibility.ProtectedOrInternal ||
           (!isPublicToken && accessibility == Accessibility.Internal);

    private static IMethodSymbol? SelectPrimaryConstructor(
        INamedTypeSymbol symbol,
        Dictionary<string, IPropertySymbol> readableProps)
    {
        IMethodSymbol? best = null;
        foreach (var ctor in symbol.InstanceConstructors)
        {
            if (ctor.IsImplicitlyDeclared && ctor.Parameters.Length == 0) continue;
            if (ctor.DeclaredAccessibility != Accessibility.Public &&
                ctor.DeclaredAccessibility != Accessibility.Internal)
            {
                continue;
            }
            if (ctor.Parameters.Length == 0) continue;

            // Skip synthesized record copy constructor: T(T original)
            if (ctor.Parameters.Length == 1 &&
                SymbolEqualityComparer.Default.Equals(ctor.Parameters[0].Type, symbol))
            {
                continue;
            }

            var allMatch = true;
            for (var i = 0; i < ctor.Parameters.Length; i++)
            {
                var p = ctor.Parameters[i];
                if (!readableProps.TryGetValue(p.Name, out var prop) ||
                    !SymbolEqualityComparer.Default.Equals(prop.Type, p.Type))
                {
                    allMatch = false;
                    break;
                }
            }

            if (allMatch && (best is null || ctor.Parameters.Length > best.Parameters.Length))
            {
                best = ctor;
            }
        }
        return best;
    }

    private static bool HasAccessibleParameterlessConstructor(INamedTypeSymbol symbol)
    {
        if (symbol.IsValueType) return true;
        foreach (var ctor in symbol.InstanceConstructors)
        {
            if (ctor.Parameters.Length == 0 &&
                (ctor.DeclaredAccessibility == Accessibility.Public ||
                 ctor.DeclaredAccessibility == Accessibility.Internal))
            {
                return true;
            }
        }
        return false;
    }

    private static bool IsSynthesizedRecordProperty(IPropertySymbol prop)
        => prop.IsImplicitlyDeclared && string.Equals(prop.Name, "EqualityContract", StringComparison.Ordinal);

    private static bool HasIgnoreAttribute(ISymbol symbol)
    {
        foreach (var attr in symbol.GetAttributes())
        {
            var cls = attr.AttributeClass;
            if (cls is not null &&
                string.Equals(cls.ToDisplayString(), DesignTokenIgnoreAttributeMetadataName, StringComparison.Ordinal))
            {
                return true;
            }
        }
        return false;
    }

    private static bool IsParentTierTokenType(ITypeSymbol type)
    {
        var full = type.ToDisplayString();
        return string.Equals(full, "WowUI.Style.AliasToken", StringComparison.Ordinal)
            || string.Equals(full, "WowUI.Style.MapToken", StringComparison.Ordinal)
            || string.Equals(full, "WowUI.Style.SeedToken", StringComparison.Ordinal);
    }
}
