using System.Collections.Immutable;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using WowUI.Compiler.Core;

namespace WowUI.Compiler;

/// <summary>
/// Well-known incremental pipeline step names for <see cref="WowUiSourceGenerator"/>
/// (used by Roslyn <c>CSharpGeneratorDriver</c> incremental caching verification tests).
/// </summary>
public static class WowUiGeneratorSteps
{
    /// <summary>Raw <c>.wowui</c> additional-file text ingestion step.</summary>
    public const string SourceInput = "WowUiSourceInput";

    /// <summary>Lightweight per-component export header extraction step (excludes script/style bodies).</summary>
    public const string ExportHeader = "WowUiExportHeader";

    /// <summary>Raw external <c>.css</c>/<c>.less</c> additional-file text ingestion step.</summary>
    public const string StyleInput = "WowUiStyleInput";

    /// <summary>Raw external <c>.svg</c> vector asset additional-file text ingestion step.</summary>
    public const string SvgInput = "WowUiSvgInput";

    /// <summary>Syntax-only C# partial-class code-behind member extraction step.</summary>
    public const string CodeBehindInfo = "WowUiCodeBehindInfo";

    /// <summary>Per-component dependency slicing step isolating each component from unrelated project edits.</summary>
    public const string ScopedInput = "WowUiScopedInput";

    /// <summary>Final per-component parse, validation, and C# code emission step.</summary>
    public const string EmittedOutput = "WowUiEmittedOutput";

    /// <summary>Final per-SVG parse, <c>WOW031</c> diagnostic reporting, and C# component emission step.</summary>
    public const string SvgEmittedOutput = "WowUiSvgEmittedOutput";
}

/// <summary>
/// Roslyn Incremental Source Generator compiling <c>.wowui</c> single-file components
/// (both legacy three-section and C+D <c>@component</c> forms) into zero-reflection,
/// Native AOT compatible C# partial classes and Token CSS-in-C# factories.
/// Uses strict value-equatable pipeline models and per-component dependency slicing so edits
/// to unrelated <c>.cs</c> files, unrelated stylesheets, or another component's style/body
/// hit Roslyn's incremental cache (<c>IncrementalStepRunReason.Cached</c>).
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed class WowUiSourceGenerator : IIncrementalGenerator
{
    private const string GeneratedSvgNamespace = "WowUI.Generated.Svg";

    /// <inheritdoc />
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var buildOptions = context.AnalyzerConfigOptionsProvider
            .Select(static (provider, _) => ResolveBuildOptions(provider.GlobalOptions));

        var wowuiInputs = context.AdditionalTextsProvider
            .Where(static file => file.Path.EndsWith(".wowui", StringComparison.OrdinalIgnoreCase))
            .Select(static (file, ct) => new WowUiSourceInput(file.Path, file.GetText(ct)?.ToString() ?? string.Empty))
            .WithTrackingName(WowUiGeneratorSteps.SourceInput);

        var wowuiWithHeaders = wowuiInputs
            .Select(static (input, _) => new WowUiInputAndHeader(input, ExtractExportHeader(input)));

        var wowuiHeaders = wowuiWithHeaders
            .Select(static (pair, _) => pair.Header)
            .WithTrackingName(WowUiGeneratorSteps.ExportHeader);

        var headerIndex = wowuiHeaders
            .Collect()
            .Select(static (headers, _) => WowUiHeaderIndex.Create(headers));

        var styleInputs = context.AdditionalTextsProvider
            .Where(static file =>
                file.Path.EndsWith(".css", StringComparison.OrdinalIgnoreCase) ||
                file.Path.EndsWith(".less", StringComparison.OrdinalIgnoreCase))
            .Select(static (file, ct) => new WowUiStyleFileInput(
                file.Path,
                WowUiPathResolver.NormalizePath(file.Path),
                file.GetText(ct)?.ToString() ?? string.Empty))
            .WithTrackingName(WowUiGeneratorSteps.StyleInput);

        var styleIndex = styleInputs
            .Collect()
            .Select(static (styles, _) => WowUiStyleIndex.Create(styles));

        var svgInputs = context.AdditionalTextsProvider
            .Where(static file => file.Path.EndsWith(".svg", StringComparison.OrdinalIgnoreCase))
            .Select(static (file, ct) => new WowUiSvgFileInput(
                file.Path,
                WowUiPathResolver.NormalizePath(file.Path),
                file.GetText(ct)?.ToString() ?? string.Empty))
            .WithTrackingName(WowUiGeneratorSteps.SvgInput);

        // Path-only SVG index so editing the XML contents of any .svg file leaves svgIndex unchanged,
        // keeping importing .wowui components 100% cached while only the modified .svg re-emits.
        var svgIndex = svgInputs
            .Select(static (svg, _) => new WowUiSvgIndexEntry(svg.OriginalPath, svg.NormalizedPath))
            .Collect()
            .Select(static (entries, _) => WowUiSvgIndex.Create(entries));

        var codeBehindInfo = context.SyntaxProvider
            .CreateSyntaxProvider(
                predicate: static (node, _) => IsTopLevelPartialType(node),
                transform: static (ctx, ct) => ExtractCodeBehindEntry(ctx, ct))
            .Where(static entry => entry is not null)
            .Select(static (entry, _) => entry!)
            .WithTrackingName(WowUiGeneratorSteps.CodeBehindInfo);

        var codeBehindIndex = codeBehindInfo
            .Collect()
            .Select(static (entries, _) => WowUiCodeBehindIndex.Create(entries));

        var enumInfo = context.SyntaxProvider
            .CreateSyntaxProvider(
                predicate: static (node, _) => node is EnumDeclarationSyntax,
                transform: static (ctx, ct) => ExtractEnumEntry(ctx, ct))
            .Where(static entry => entry is not null)
            .Select(static (entry, _) => entry!);

        var enumIndex = enumInfo
            .Collect()
            .Select(static (entries, _) => WowUiEnumIndex.Create(entries));

        // Slice each component's matching code-behind entry O(1) before ScopedInput so edits to one .wowui.cs
        // file produce IncrementalStepRunReason.Unchanged for all other .wowui components and never broadcast
        // full-text BuildScopedCompileInput scans across the entire project.
        var wowuiWithCodeBehind = wowuiWithHeaders
            .Combine(codeBehindIndex)
            .Select(static (pair, _) => new WowUiComponentWithCodeBehind(
                pair.Left.Input,
                pair.Left.Header,
                pair.Right.Find(pair.Left.Header.Namespace, pair.Left.Header.ComponentName, pair.Left.Header.TypeParamCount)));

        var sharedContext = buildOptions
            .Combine(headerIndex)
            .Combine(styleIndex)
            .Combine(svgIndex)
            .Combine(enumIndex);

        var scopedInputs = wowuiWithCodeBehind
            .Combine(sharedContext)
            .Select(static (pair, _) =>
            {
                var item = pair.Left;
                var opts = pair.Right.Left.Left.Left.Left;
                var headers = pair.Right.Left.Left.Left.Right;
                var styles = pair.Right.Left.Left.Right;
                var svgs = pair.Right.Left.Right;
                var enums = pair.Right.Right;
                return BuildScopedCompileInput(item.Input, item.Header, opts, headers, styles, svgs, item.CodeBehind, enums);
            })
            .WithTrackingName(WowUiGeneratorSteps.ScopedInput);

        var emittedOutputs = scopedInputs
            .Select(static (scopedInput, _) => CompileScopedInput(scopedInput))
            .WithTrackingName(WowUiGeneratorSteps.EmittedOutput);

        context.RegisterSourceOutput(emittedOutputs, static (spc, output) => ReportDiagnosticsAndEmit(spc, output));

        // Emit only .svg files actively imported by at least one .wowui component.
        // Drop referencedSvgSet immediately after filtering so adding/removing an unrelated SVG import
        // leaves already-compiled .svg components cached.
        var referencedSvgSet = buildOptions
            .Combine(headerIndex)
            .Combine(svgIndex)
            .Select(static (triple, _) => BuildReferencedSvgSet(triple.Left.Left, triple.Left.Right, triple.Right));

        var compilationMode = buildOptions
            .Select(static (opts, _) => opts.ModeName);

        var svgEmittedOutputs = svgInputs
            .Combine(referencedSvgSet)
            .Where(static pair => pair.Right.Contains(pair.Left.OriginalPath))
            .Select(static (pair, _) => pair.Left)
            .Combine(compilationMode)
            .Select(static (pair, _) => CompileSvgInput(pair.Left, pair.Right))
            .WithTrackingName(WowUiGeneratorSteps.SvgEmittedOutput);

        context.RegisterSourceOutput(svgEmittedOutputs, static (spc, output) => ReportDiagnosticsAndEmit(spc, output));
    }

    private static void ReportDiagnosticsAndEmit(SourceProductionContext spc, WowUiEmittedOutput output)
    {
        var diagnostics = output.Diagnostics;
        for (var i = 0; i < diagnostics.Length; i++)
        {
            var diag = diagnostics[i];
            var severity = diag.Severity switch
            {
                WowDiagnosticSeverity.Error => DiagnosticSeverity.Error,
                WowDiagnosticSeverity.Warning => DiagnosticSeverity.Warning,
                _ => DiagnosticSeverity.Info
            };

            var descriptor = new DiagnosticDescriptor(
                diag.Code,
                "WowUI Compiler",
                "{0}",
                "WowUI.Compiler",
                severity,
                isEnabledByDefault: true);

            var textSpan = new TextSpan(diag.StartOffset, diag.Length);
            var startPos = new LinePosition(Math.Max(0, diag.Line - 1), Math.Max(0, diag.Column - 1));
            var endLine = Math.Max(startPos.Line, diag.EndLine - 1);
            var endCol = endLine == startPos.Line
                ? Math.Max(startPos.Character, diag.EndColumn - 1)
                : Math.Max(0, diag.EndColumn - 1);
            var lineSpan = new LinePositionSpan(startPos, new LinePosition(endLine, endCol));

            var diagPath = string.IsNullOrEmpty(diag.FilePath) ? output.FilePath : diag.FilePath;
            var location = Location.Create(diagPath, textSpan, lineSpan);
            spc.ReportDiagnostic(Diagnostic.Create(descriptor, location, diag.Message));
        }

        if (output.GeneratedCode is null)
        {
            return;
        }

        spc.AddSource(output.HintName, SourceText.From(output.GeneratedCode, Encoding.UTF8));
    }

    private static WowUiBuildOptions ResolveBuildOptions(AnalyzerConfigOptions globalOptions)
    {
        var modeName = ResolveModeName(globalOptions);
        var projectDir = ResolveProjectDir(globalOptions);
        return new WowUiBuildOptions(modeName, projectDir);
    }

    private static string ResolveModeName(AnalyzerConfigOptions globalOptions)
    {
        if (globalOptions.TryGetValue("build_property.WowUIResolvedCompilationMode", out var resolved)
            && !string.IsNullOrWhiteSpace(resolved))
        {
            return NormalizeModeName(resolved);
        }

        if (globalOptions.TryGetValue("build_property.WowUICompilationMode", out var configured)
            && !string.IsNullOrWhiteSpace(configured)
            && !configured.Trim().Equals("Auto", StringComparison.OrdinalIgnoreCase))
        {
            return NormalizeModeName(configured);
        }

        if (globalOptions.TryGetValue("build_property.PublishAot", out var pubAot)
            && pubAot.Trim().Equals("true", StringComparison.OrdinalIgnoreCase))
        {
            return "Aot";
        }

        if (globalOptions.TryGetValue("build_property.PublishTrimmed", out var pubTrim)
            && pubTrim.Trim().Equals("true", StringComparison.OrdinalIgnoreCase))
        {
            return "TrimmedJit";
        }

        return "Jit";
    }

    private static string ResolveProjectDir(AnalyzerConfigOptions globalOptions)
    {
        if (globalOptions.TryGetValue("build_property.ProjectDir", out var projectDir)
            && !string.IsNullOrWhiteSpace(projectDir))
        {
            return WowUiPathResolver.NormalizePath(projectDir);
        }

        if (globalOptions.TryGetValue("build_property.MSBuildProjectDirectory", out var msbuildDir)
            && !string.IsNullOrWhiteSpace(msbuildDir))
        {
            return WowUiPathResolver.NormalizePath(msbuildDir);
        }

        return string.Empty;
    }

    private static string NormalizeModeName(string raw)
    {
        var trimmed = raw.Trim();
        if (trimmed.Equals("Aot", StringComparison.OrdinalIgnoreCase))
        {
            return "Aot";
        }
        if (trimmed.Equals("TrimmedJit", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("Trimmed", StringComparison.OrdinalIgnoreCase))
        {
            return "TrimmedJit";
        }
        return "Jit";
    }

    private static WowUiExportEntry ExtractExportHeader(WowUiSourceInput input)
    {
        var summary = WowUiParser.ParseHeaderSummary(input.FilePath, input.SourceText);

        var declaredSlots = summary.DeclaredSlotNames.Count == 0
            ? EquatableArray<string>.Empty
            : CopySortedUniqueStrings(summary.DeclaredSlotNames);

        var pathImportsList = new List<WowUiPathImportRef>();
        for (var i = 0; i < summary.Imports.Count; i++)
        {
            var imp = summary.Imports[i];
            if (imp.Kind is WowImportKind.ComponentFile or WowImportKind.StyleFile or WowImportKind.SvgFile)
            {
                pathImportsList.Add(new WowUiPathImportRef(imp.Kind, imp.Target, imp.Alias));
            }
        }

        var paramsSig = BuildParamsSignature(summary.Params);

        List<string>? paramTypeNames = null;
        for (var i = 0; i < summary.Params.Count; i++)
        {
            var pt = summary.Params[i].TypeName;
            if (!string.IsNullOrWhiteSpace(pt))
            {
                paramTypeNames ??= [with(summary.Params.Count)];
                paramTypeNames.Add(pt.Trim());
            }
        }

        List<string>? usingNamespaces = null;
        for (var i = 0; i < summary.UsingDirectives.Count; i++)
        {
            var ud = summary.UsingDirectives[i];
            if (!ud.IsAlias && !ud.IsStatic && !string.IsNullOrWhiteSpace(ud.Target))
            {
                usingNamespaces ??= [with(summary.UsingDirectives.Count)];
                usingNamespaces.Add(ud.Target.Trim());
            }
        }
        for (var i = 0; i < summary.Imports.Count; i++)
        {
            var imp = summary.Imports[i];
            if (imp.Kind == WowImportKind.NamespaceOrType && !imp.IsAlias && !string.IsNullOrWhiteSpace(imp.Target))
            {
                usingNamespaces ??= [with(4)];
                usingNamespaces.Add(imp.Target.Trim());
            }
        }

        List<string>? typeParamNames = null;
        for (var i = 0; i < summary.TypeParams.Count; i++)
        {
            var tp = summary.TypeParams[i].Name;
            if (!string.IsNullOrWhiteSpace(tp))
            {
                typeParamNames ??= [with(summary.TypeParams.Count)];
                typeParamNames.Add(tp.Trim());
            }
        }

        return new WowUiExportEntry(
            originalPath: input.FilePath,
            normalizedPath: WowUiPathResolver.NormalizePath(input.FilePath),
            @namespace: summary.Namespace,
            componentName: summary.ComponentName,
            typeParamCount: summary.TypeParams.Count,
            hasExplicitComponentName: summary.HasExplicitComponentName,
            hasHeaderErrors: summary.HasHeaderErrors,
            hasBaseType: !string.IsNullOrWhiteSpace(summary.BaseType),
            declaredSlots: declaredSlots,
            hasDefaultSlot: summary.HasDefaultSlot,
            paramsSignature: paramsSig,
            pathImports: pathImportsList.Count == 0
                ? EquatableArray<WowUiPathImportRef>.Empty
                : new EquatableArray<WowUiPathImportRef>([.. pathImportsList]),
            paramTypeNames: paramTypeNames is null
                ? EquatableArray<string>.Empty
                : CopySortedUniqueStrings(paramTypeNames),
            usingNamespaces: usingNamespaces is null
                ? EquatableArray<string>.Empty
                : CopySortedUniqueStrings(usingNamespaces),
            typeParamNames: typeParamNames is null
                ? EquatableArray<string>.Empty
                : CopySortedUniqueStrings(typeParamNames));
    }

    private static string BuildParamsSignature(IReadOnlyList<WowParamDirective> parameters)
    {
        if (parameters.Count == 0)
        {
            return string.Empty;
        }

        var sb = new StringBuilder(parameters.Count * 24);
        for (var i = 0; i < parameters.Count; i++)
        {
            if (i > 0) sb.Append(';');
            var p = parameters[i];
            sb.Append(p.TypeName).Append(' ').Append(p.PropertyName);
            if (!string.IsNullOrEmpty(p.DefaultExpression))
            {
                sb.Append('=').Append(p.DefaultExpression);
            }
        }
        return sb.ToString();
    }

    private static bool IsTopLevelPartialType(SyntaxNode node)
    {
        if (node is not TypeDeclarationSyntax typeDecl)
        {
            return false;
        }

        // Only top-level partial types can pair with generated .wowui partial classes.
        if (typeDecl.Parent is TypeDeclarationSyntax)
        {
            return false;
        }

        var modifiers = typeDecl.Modifiers;
        for (var i = 0; i < modifiers.Count; i++)
        {
            if (modifiers[i].IsKind(SyntaxKind.PartialKeyword))
            {
                return true;
            }
        }

        return false;
    }

    private static WowUiCodeBehindEntry? ExtractCodeBehindEntry(GeneratorSyntaxContext ctx, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var typeDecl = (TypeDeclarationSyntax)ctx.Node;
        var typeName = typeDecl.Identifier.ValueText;
        if (string.IsNullOrEmpty(typeName))
        {
            return null;
        }

        var isStaticType = HasModifier(typeDecl.Modifiers, SyntaxKind.StaticKeyword);
        var treeFilePath = typeDecl.SyntaxTree.FilePath ?? string.Empty;

        List<string>? signalMembers = null;
        List<string>? nonSignalMembers = null;
        List<WowUiCodeBehindInspectableMember>? inspectableMembers = null;
        var inspectableOrdinal = 0;

        var members = typeDecl.Members;
        for (var i = 0; i < members.Count; i++)
        {
            var member = members[i];
            if (member is FieldDeclarationSyntax field)
            {
                if (HasModifier(field.Modifiers, SyntaxKind.ConstKeyword))
                {
                    continue;
                }

                var isSignal = IsSignalTypeSyntax(field.Declaration.Type);
                var rawFieldType = field.Declaration.Type.ToString().Trim();
                var trackNonSignal = !isSignal && !IsKnownNonInpcType(rawFieldType);

                var canInspectSignalField = !isStaticType &&
                    isSignal &&
                    IsPublicInstanceCodeBehindMember(field.Modifiers) &&
                    !HasObsoleteAttribute(field.AttributeLists);

                if (!isSignal && !trackNonSignal && !canInspectSignalField)
                {
                    continue;
                }

                var variables = field.Declaration.Variables;
                for (var v = 0; v < variables.Count; v++)
                {
                    var memberName = variables[v].Identifier.ValueText;
                    if (string.IsNullOrEmpty(memberName)) continue;

                    if (isSignal)
                    {
                        signalMembers ??= [with(4)];
                        signalMembers.Add(memberName);
                        if (canInspectSignalField)
                        {
                            inspectableMembers ??= [with(8)];
                            inspectableMembers.Add(new WowUiCodeBehindInspectableMember(
                                memberName,
                                rawFieldType,
                                isSignal: true,
                                sourceFile: treeFilePath,
                                declarationOrdinal: inspectableOrdinal++));
                        }
                    }
                    else if (trackNonSignal)
                    {
                        nonSignalMembers ??= [with(4)];
                        nonSignalMembers.Add(memberName);
                    }
                }
            }
            else if (member is PropertyDeclarationSyntax prop)
            {
                var memberName = prop.Identifier.ValueText;
                if (string.IsNullOrEmpty(memberName))
                {
                    continue;
                }

                var isSignal = IsSignalTypeSyntax(prop.Type);
                var rawPropType = prop.Type.ToString().Trim();
                if (isSignal)
                {
                    signalMembers ??= [with(4)];
                    signalMembers.Add(memberName);
                }
                else if (!IsKnownNonInpcType(rawPropType))
                {
                    nonSignalMembers ??= [with(4)];
                    nonSignalMembers.Add(memberName);
                }

                if (!isStaticType &&
                    prop.ExplicitInterfaceSpecifier is null &&
                    prop.Type is not RefTypeSyntax &&
                    IsPublicInstanceCodeBehindMember(prop.Modifiers) &&
                    !HasModifier(prop.Modifiers, SyntaxKind.PartialKeyword) &&
                    !HasObsoleteAttribute(prop.AttributeLists))
                {
                    if (isSignal && HasPublicPropertyGetter(prop))
                    {
                        inspectableMembers ??= [with(8)];
                        inspectableMembers.Add(new WowUiCodeBehindInspectableMember(
                            memberName,
                            rawPropType,
                            isSignal: true,
                            sourceFile: treeFilePath,
                            declarationOrdinal: inspectableOrdinal++));
                    }
                    else if (!isSignal && HasPublicGetAndPublicSet(prop))
                    {
                        inspectableMembers ??= [with(8)];
                        inspectableMembers.Add(new WowUiCodeBehindInspectableMember(
                            memberName,
                            rawPropType,
                            isSignal: false,
                            sourceFile: treeFilePath,
                            declarationOrdinal: inspectableOrdinal++));
                    }
                }
            }
        }

        if ((signalMembers is null || signalMembers.Count == 0) &&
            (nonSignalMembers is null || nonSignalMembers.Count == 0) &&
            (inspectableMembers is null || inspectableMembers.Count == 0))
        {
            return null;
        }

        var ns = ExtractNamespace(typeDecl.Parent);
        var typeParamCount = typeDecl.TypeParameterList?.Parameters.Count ?? 0;

        List<string>? usingNamespaces = null;
        List<string>? aliasNames = null;
        if (inspectableMembers is not null && inspectableMembers.Count > 0)
        {
            CollectEnclosingUsings(typeDecl, ref usingNamespaces, ref aliasNames);
        }

        return new WowUiCodeBehindEntry(
            ns,
            typeName,
            typeParamCount,
            signalMembers is null ? EquatableArray<string>.Empty : CopySortedUniqueStrings(signalMembers),
            nonSignalMembers is null ? EquatableArray<string>.Empty : CopySortedUniqueStrings(nonSignalMembers),
            inspectableMembers is null
                ? EquatableArray<WowUiCodeBehindInspectableMember>.Empty
                : new EquatableArray<WowUiCodeBehindInspectableMember>([.. inspectableMembers]),
            usingNamespaces is null ? EquatableArray<string>.Empty : CopySortedUniqueStrings(usingNamespaces),
            aliasNames is null ? EquatableArray<string>.Empty : CopySortedUniqueStrings(aliasNames));
    }

    private static bool IsPublicInstanceCodeBehindMember(SyntaxTokenList modifiers)
    {
        var hasPublic = false;
        for (var i = 0; i < modifiers.Count; i++)
        {
            var kind = modifiers[i].Kind();
            if (kind == SyntaxKind.PublicKeyword)
            {
                hasPublic = true;
            }
            else if (kind is SyntaxKind.PrivateKeyword or
                     SyntaxKind.ProtectedKeyword or
                     SyntaxKind.InternalKeyword or
                     SyntaxKind.FileKeyword or
                     SyntaxKind.StaticKeyword or
                     SyntaxKind.ConstKeyword or
                     SyntaxKind.AbstractKeyword or
                     SyntaxKind.OverrideKeyword or
                     SyntaxKind.ExternKeyword)
            {
                return false;
            }
        }
        return hasPublic;
    }

    private static bool HasPublicPropertyGetter(PropertyDeclarationSyntax prop)
    {
        if (prop.ExpressionBody is not null)
        {
            return true;
        }
        if (prop.AccessorList is null)
        {
            return false;
        }
        var accessors = prop.AccessorList.Accessors;
        for (var i = 0; i < accessors.Count; i++)
        {
            var acc = accessors[i];
            if (acc.IsKind(SyntaxKind.GetAccessorDeclaration) && acc.Modifiers.Count == 0)
            {
                return true;
            }
        }
        return false;
    }

    private static bool HasPublicGetAndPublicSet(PropertyDeclarationSyntax prop)
    {
        if (prop.AccessorList is null)
        {
            return false;
        }
        var hasPublicGet = false;
        var hasPublicSet = false;
        var accessors = prop.AccessorList.Accessors;
        for (var i = 0; i < accessors.Count; i++)
        {
            var acc = accessors[i];
            if (acc.IsKind(SyntaxKind.GetAccessorDeclaration) && acc.Modifiers.Count == 0)
            {
                hasPublicGet = true;
            }
            else if (acc.IsKind(SyntaxKind.SetAccessorDeclaration) && acc.Modifiers.Count == 0)
            {
                hasPublicSet = true;
            }
        }
        return hasPublicGet && hasPublicSet;
    }

    private static void CollectEnclosingUsings(
        SyntaxNode node,
        ref List<string>? usingNamespaces,
        ref List<string>? aliasNames)
    {
        for (SyntaxNode? current = node.Parent; current is not null; current = current.Parent)
        {
            SyntaxList<UsingDirectiveSyntax> usings;
            if (current is BaseNamespaceDeclarationSyntax nsDecl)
            {
                usings = nsDecl.Usings;
            }
            else if (current is CompilationUnitSyntax cu)
            {
                usings = cu.Usings;
            }
            else
            {
                continue;
            }

            for (var i = 0; i < usings.Count; i++)
            {
                var u = usings[i];
                if (u.Alias is not null)
                {
                    var alias = u.Alias.Name.Identifier.ValueText;
                    if (!string.IsNullOrEmpty(alias))
                    {
                        aliasNames ??= [with(4)];
                        aliasNames.Add(alias);
                    }
                    continue;
                }
                if (!u.StaticKeyword.IsKind(SyntaxKind.None) || u.Name is null)
                {
                    continue;
                }
                var sb = new StringBuilder();
                AppendNameSyntax(sb, u.Name);
                if (sb.Length > 0)
                {
                    usingNamespaces ??= [with(8)];
                    usingNamespaces.Add(sb.ToString());
                }
            }
        }
    }

    private static bool HasObsoleteAttribute(SyntaxList<AttributeListSyntax> attributeLists)
    {
        for (var i = 0; i < attributeLists.Count; i++)
        {
            var attrs = attributeLists[i].Attributes;
            for (var j = 0; j < attrs.Count; j++)
            {
                var name = attrs[j].Name;
                var simple = name switch
                {
                    QualifiedNameSyntax q => q.Right.Identifier.ValueText,
                    AliasQualifiedNameSyntax aq => aq.Name.Identifier.ValueText,
                    SimpleNameSyntax s => s.Identifier.ValueText,
                    _ => name.ToString()
                };
                if (string.Equals(simple, "Obsolete", StringComparison.Ordinal) ||
                    string.Equals(simple, "ObsoleteAttribute", StringComparison.Ordinal))
                {
                    return true;
                }
            }
        }
        return false;
    }

    private static WowUiEnumEntry? ExtractEnumEntry(GeneratorSyntaxContext ctx, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var enumDecl = (EnumDeclarationSyntax)ctx.Node;
        var simpleName = enumDecl.Identifier.ValueText;
        if (string.IsNullOrEmpty(simpleName) || HasObsoleteAttribute(enumDecl.AttributeLists))
        {
            return null;
        }

        if (!IsAccessibleInProject(enumDecl.Modifiers, enumDecl.Parent))
        {
            return null;
        }

        List<string>? enclosingTypes = null;
        SyntaxNode? current = enumDecl.Parent;
        while (current is TypeDeclarationSyntax parentType)
        {
            if (parentType.TypeParameterList is { Parameters.Count: > 0 } ||
                HasObsoleteAttribute(parentType.AttributeLists) ||
                !IsAccessibleInProject(parentType.Modifiers, parentType.Parent))
            {
                return null;
            }

            var parentName = parentType.Identifier.ValueText;
            if (string.IsNullOrEmpty(parentName))
            {
                return null;
            }

            enclosingTypes ??= [with(2)];
            enclosingTypes.Add(parentName);
            current = parentType.Parent;
        }

        var members = enumDecl.Members;
        if (members.Count == 0)
        {
            return null;
        }

        var memberNames = new List<string>(members.Count);
        for (var i = 0; i < members.Count; i++)
        {
            var m = members[i];
            if (HasObsoleteAttribute(m.AttributeLists))
            {
                continue;
            }
            var mName = m.Identifier.ValueText;
            if (!string.IsNullOrEmpty(mName))
            {
                memberNames.Add(mName);
            }
        }

        if (memberNames.Count == 0)
        {
            return null;
        }

        var ns = ExtractNamespace(current);
        string typePath;
        if (enclosingTypes is null || enclosingTypes.Count == 0)
        {
            typePath = simpleName;
        }
        else
        {
            enclosingTypes.Reverse();
            typePath = string.Join(".", enclosingTypes) + "." + simpleName;
        }

        var qualifiedName = string.IsNullOrEmpty(ns) ? typePath : ns + "." + typePath;

        return new WowUiEnumEntry(
            ns,
            simpleName,
            typePath,
            qualifiedName,
            new EquatableArray<string>([.. memberNames]));
    }

    private static bool IsAccessibleInProject(SyntaxTokenList modifiers, SyntaxNode? parent)
    {
        if (HasModifier(modifiers, SyntaxKind.PrivateKeyword) ||
            HasModifier(modifiers, SyntaxKind.FileKeyword))
        {
            return false;
        }

        if (HasModifier(modifiers, SyntaxKind.ProtectedKeyword) &&
            !HasModifier(modifiers, SyntaxKind.InternalKeyword))
        {
            return false;
        }

        if (parent is TypeDeclarationSyntax parentType)
        {
            if (parentType is InterfaceDeclarationSyntax)
            {
                return true;
            }

            // Nested types inside class/struct/record default to private unless explicitly public or internal.
            return HasModifier(modifiers, SyntaxKind.PublicKeyword) ||
                   HasModifier(modifiers, SyntaxKind.InternalKeyword);
        }

        return true;
    }

    private static bool HasModifier(SyntaxTokenList modifiers, SyntaxKind kind)
    {
        for (var i = 0; i < modifiers.Count; i++)
        {
            if (modifiers[i].IsKind(kind))
            {
                return true;
            }
        }
        return false;
    }

    private static string ExtractNamespace(SyntaxNode? parent)
    {
        if (parent is not BaseNamespaceDeclarationSyntax)
        {
            return string.Empty;
        }

        List<string>? parts = null;
        for (var current = parent; current is BaseNamespaceDeclarationSyntax nsDecl; current = current.Parent)
        {
            var sb = new StringBuilder();
            AppendNameSyntax(sb, nsDecl.Name);
            if (sb.Length > 0)
            {
                parts ??= [with(2)];
                parts.Add(sb.ToString());
            }
        }

        if (parts is null || parts.Count == 0)
        {
            return string.Empty;
        }

        if (parts.Count == 1)
        {
            return parts[0];
        }

        parts.Reverse();
        return string.Join(".", parts);
    }

    private static void AppendNameSyntax(StringBuilder sb, NameSyntax name)
    {
        if (name is QualifiedNameSyntax qualified)
        {
            AppendNameSyntax(sb, qualified.Left);
            if (sb.Length > 0) sb.Append('.');
            AppendNameSyntax(sb, qualified.Right);
        }
        else if (name is AliasQualifiedNameSyntax aliasQualified)
        {
            AppendNameSyntax(sb, aliasQualified.Name);
        }
        else if (name is SimpleNameSyntax simple)
        {
            sb.Append(simple.Identifier.ValueText);
        }
    }

    private static bool IsSignalTypeSyntax(TypeSyntax typeSyntax)
    {
        while (typeSyntax is NullableTypeSyntax nullable)
        {
            typeSyntax = nullable.ElementType;
        }

        if (typeSyntax is QualifiedNameSyntax qualified)
        {
            typeSyntax = qualified.Right;
        }
        else if (typeSyntax is AliasQualifiedNameSyntax aliasQualified)
        {
            typeSyntax = aliasQualified.Name;
        }

        return typeSyntax is GenericNameSyntax generic &&
               string.Equals(generic.Identifier.ValueText, "Signal", StringComparison.Ordinal) &&
               generic.TypeArgumentList.Arguments.Count == 1;
    }

    private static bool IsKnownNonInpcType(string rawType)
    {
        var t = rawType.Trim();
        while (t.Length > 0 && t[t.Length - 1] == '?')
        {
            t = t.Substring(0, t.Length - 1).TrimEnd();
        }

        if (t.StartsWith("global::", StringComparison.Ordinal)) t = t.Substring("global::".Length);
        if (t.StartsWith("System.Threading.Tasks.", StringComparison.Ordinal)) t = t.Substring("System.Threading.Tasks.".Length);
        if (t.StartsWith("System.Threading.", StringComparison.Ordinal)) t = t.Substring("System.Threading.".Length);
        if (t.StartsWith("System.", StringComparison.Ordinal)) t = t.Substring("System.".Length);
        if (t.StartsWith("WowUI.Reactive.", StringComparison.Ordinal)) t = t.Substring("WowUI.Reactive.".Length);
        if (t.StartsWith("WowUI.Core.", StringComparison.Ordinal)) t = t.Substring("WowUI.Core.".Length);
        if (t.StartsWith("WowUI.Style.", StringComparison.Ordinal)) t = t.Substring("WowUI.Style.".Length);

        if (t.StartsWith("Signal<", StringComparison.Ordinal) ||
            t.StartsWith("IReadOnlySignal<", StringComparison.Ordinal) ||
            t.StartsWith("Computed<", StringComparison.Ordinal) ||
            t.StartsWith("Action<", StringComparison.Ordinal) ||
            t.StartsWith("Func<", StringComparison.Ordinal) ||
            t.StartsWith("Task<", StringComparison.Ordinal) ||
            t.StartsWith("ValueTask<", StringComparison.Ordinal))
        {
            return true;
        }

        return t switch
        {
            "string" or "String" or "int" or "Int32" or "uint" or "UInt32" or
            "long" or "Int64" or "ulong" or "UInt64" or "short" or "Int16" or
            "ushort" or "UInt16" or "byte" or "Byte" or "sbyte" or "SByte" or
            "float" or "Single" or "double" or "Double" or "decimal" or "Decimal" or
            "bool" or "Boolean" or "char" or "Char" or "nint" or "nuint" or
            "IntPtr" or "UIntPtr" or "void" or "Guid" or "DateTime" or
            "DateTimeOffset" or "TimeSpan" or "Action" or "Task" or "ValueTask" or
            "CancellationToken" or "CancellationTokenSource" or
            "NodeId" or "ColorRgba" or "EdgeInsets" or "LayoutRect" or
            "CssLength" or "CssEdgeInsets" or "ElementTag" or "ElementStateFlags" or
            "DirtyFlags" or "VirtualKey" or "KeyModifiers" or "ComponentStyleKey" => true,
            _ => false
        };
    }

    private static WowUiScopedCompileInput BuildScopedCompileInput(
        WowUiSourceInput input,
        WowUiExportEntry selfHeader,
        WowUiBuildOptions buildOptions,
        WowUiHeaderIndex headerIndex,
        WowUiStyleIndex styleIndex,
        WowUiSvgIndex svgIndex,
        WowUiCodeBehindEntry? codeBehindMatch,
        WowUiEnumIndex enumIndex)
    {

        // 1. Check for duplicate exported (Namespace, ComponentName, TypeParamCount) across project .wowui files
        string? duplicateCollision = null;
        var isSecondaryDuplicate = false;
        if (!string.IsNullOrEmpty(selfHeader.ComponentName) && !selfHeader.HasHeaderErrors)
        {
            var entries = headerIndex.Entries;
            for (var i = 0; i < entries.Length; i++)
            {
                var other = entries[i];
                if (string.Equals(other.NormalizedPath, selfHeader.NormalizedPath, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (!other.HasHeaderErrors &&
                    other.TypeParamCount == selfHeader.TypeParamCount &&
                    string.Equals(other.Namespace, selfHeader.Namespace, StringComparison.Ordinal) &&
                    string.Equals(other.ComponentName, selfHeader.ComponentName, StringComparison.Ordinal))
                {
                    duplicateCollision ??= other.OriginalPath;
                    if (string.Compare(other.NormalizedPath, selfHeader.NormalizedPath, StringComparison.Ordinal) < 0)
                    {
                        isSecondaryDuplicate = true;
                    }
                }
            }
        }

        // 2. Slice ONLY path-imported components, stylesheets, and SVG assets declared in THIS file
        List<WowUiResolvedComponentImport>? compImports = null;
        List<WowUiResolvedStyleImport>? styleImports = null;
        List<WowUiResolvedSvgImport>? svgImports = null;
        HashSet<string>? seenCompTargets = null;
        HashSet<string>? seenStyleTargets = null;
        HashSet<string>? seenSvgTargets = null;

        var projectRoot = string.IsNullOrEmpty(buildOptions.ProjectDir) ? null : buildOptions.ProjectDir;
        var pathImports = selfHeader.PathImports;

        for (var i = 0; i < pathImports.Length; i++)
        {
            var imp = pathImports[i];
            if (imp.Kind == WowImportKind.ComponentFile)
            {
                seenCompTargets ??= [with(StringComparer.Ordinal)];
                if (!seenCompTargets.Add(imp.Target))
                {
                    continue;
                }

                var res = WowUiPathResolver.ResolveAgainstKnownFiles(
                    input.FilePath,
                    imp.Target,
                    projectRoot,
                    headerIndex.OriginalPaths);

                WowUiExportEntry? target = null;
                if (res.IsSuccess)
                {
                    target = headerIndex.FindByPath(res.ActualPath, res.NormalizedPath);
                }

                compImports ??= [with(4)];
                compImports.Add(new WowUiResolvedComponentImport(
                    importTarget: imp.Target,
                    status: res.Status,
                    normalizedPath: res.NormalizedPath,
                    actualPath: res.ActualPath,
                    errorMessage: res.ErrorMessage,
                    targetNamespace: target?.Namespace,
                    targetComponentName: target?.ComponentName,
                    targetTypeParamCount: target?.TypeParamCount ?? 0,
                    targetHasHeaderErrors: target?.HasHeaderErrors ?? false,
                    targetHasBaseType: target?.HasBaseType ?? false,
                    targetDeclaredSlots: target?.DeclaredSlots ?? EquatableArray<string>.Empty,
                    targetHasDefaultSlot: target?.HasDefaultSlot ?? false));
            }
            else if (imp.Kind == WowImportKind.StyleFile)
            {
                seenStyleTargets ??= [with(StringComparer.Ordinal)];
                if (!seenStyleTargets.Add(imp.Target))
                {
                    continue;
                }

                var res = WowUiPathResolver.ResolveAgainstKnownFiles(
                    input.FilePath,
                    imp.Target,
                    projectRoot,
                    styleIndex.OriginalPaths);

                WowUiStyleFileInput? styleFile = null;
                if (res.IsSuccess)
                {
                    styleFile = styleIndex.FindByPath(res.ActualPath, res.NormalizedPath);
                }

                styleImports ??= [with(4)];
                styleImports.Add(new WowUiResolvedStyleImport(
                    importTarget: imp.Target,
                    status: res.Status,
                    normalizedPath: res.NormalizedPath,
                    actualPath: res.ActualPath,
                    errorMessage: res.ErrorMessage,
                    sourceText: styleFile?.SourceText));
            }
            else if (imp.Kind == WowImportKind.SvgFile)
            {
                seenSvgTargets ??= [with(StringComparer.Ordinal)];
                if (!seenSvgTargets.Add(imp.Target))
                {
                    continue;
                }

                var res = WowUiPathResolver.ResolveAgainstKnownFiles(
                    input.FilePath,
                    imp.Target,
                    projectRoot,
                    svgIndex.OriginalPaths);

                string? exportName = null;
                string? generatedClassName = null;
                if (res.IsSuccess)
                {
                    var svgEntry = svgIndex.FindByPath(res.ActualPath, res.NormalizedPath);
                    var canonicalOriginal = svgEntry.HasValue
                        ? svgEntry.Value.OriginalPath
                        : (res.ActualPath ?? res.NormalizedPath);
                    var canonicalNormalized = svgEntry.HasValue
                        ? svgEntry.Value.NormalizedPath
                        : res.NormalizedPath;
                    exportName = SvgAssetParser.DeriveComponentNameFromFilePath(canonicalOriginal);
                    generatedClassName = BuildGeneratedSvgClassName(canonicalOriginal, canonicalNormalized);
                }

                svgImports ??= [with(4)];
                svgImports.Add(new WowUiResolvedSvgImport(
                    importTarget: imp.Target,
                    status: res.Status,
                    normalizedPath: res.NormalizedPath,
                    actualPath: res.ActualPath,
                    errorMessage: res.ErrorMessage,
                    exportName: exportName,
                    generatedClassName: generatedClassName));
            }
        }

        // 3. Use pre-sliced code-behind members matching THIS component's (Namespace, ComponentName, TypeParamCount)
        var codeBehindSignals = codeBehindMatch?.SignalMemberNames ?? EquatableArray<string>.Empty;
        var codeBehindValueRoots = codeBehindMatch?.NonSignalMemberNames ?? EquatableArray<string>.Empty;
        var codeBehindInspectable = codeBehindMatch?.InspectableMembers ?? EquatableArray<WowUiCodeBehindInspectableMember>.Empty;

        // 4. Slice ONLY enum definitions referenced by THIS component's @param / Signal<T> / code-behind inspectable types
        var scopedEnums = SliceEnumsForComponent(input.SourceText, selfHeader, codeBehindMatch, enumIndex);

        return new WowUiScopedCompileInput(
            filePath: input.FilePath,
            sourceText: input.SourceText,
            buildOptions: buildOptions,
            duplicateExportCollision: duplicateCollision,
            isSecondaryDuplicateExport: isSecondaryDuplicate,
            resolvedComponentImports: compImports is null
                ? EquatableArray<WowUiResolvedComponentImport>.Empty
                : new EquatableArray<WowUiResolvedComponentImport>([.. compImports]),
            importedStyles: styleImports is null
                ? EquatableArray<WowUiResolvedStyleImport>.Empty
                : new EquatableArray<WowUiResolvedStyleImport>([.. styleImports]),
            resolvedSvgImports: svgImports is null
                ? EquatableArray<WowUiResolvedSvgImport>.Empty
                : new EquatableArray<WowUiResolvedSvgImport>([.. svgImports]),
            codeBehindSignals: codeBehindSignals,
            codeBehindValueRoots: codeBehindValueRoots,
            codeBehindInspectableMembers: codeBehindInspectable,
            scopedEnums: scopedEnums);
    }

    private static EquatableArray<WowUiScopedEnumEntry> SliceEnumsForComponent(
        string sourceText,
        WowUiExportEntry selfHeader,
        WowUiCodeBehindEntry? codeBehindMatch,
        WowUiEnumIndex enumIndex)
    {
        if (enumIndex.Entries.Length == 0)
        {
            return EquatableArray<WowUiScopedEnumEntry>.Empty;
        }

        HashSet<string>? candidates = null;

        for (var i = 0; i < selfHeader.ParamTypeNames.Length; i++)
        {
            AddCandidateEnumBaseType(selfHeader.ParamTypeNames[i], isSignalWrapper: false, selfHeader.TypeParamNames, ref candidates);
        }

        if (!string.IsNullOrEmpty(sourceText) && sourceText.IndexOf("Signal<", StringComparison.Ordinal) >= 0)
        {
            CollectSignalInnerTypeCandidatesFromSource(sourceText, selfHeader.TypeParamNames, ref candidates);
        }

        if (codeBehindMatch is not null)
        {
            var extMembers = codeBehindMatch.InspectableMembers;
            for (var i = 0; i < extMembers.Length; i++)
            {
                var m = extMembers[i];
                AddCandidateEnumBaseType(m.TypeName, m.IsSignal, selfHeader.TypeParamNames, ref candidates);
            }
        }

        if (candidates is null || candidates.Count == 0)
        {
            return EquatableArray<WowUiScopedEnumEntry>.Empty;
        }

        Dictionary<string, WowUiScopedEnumEntry>? matchedByKey = null;
        foreach (var candidate in candidates)
        {
            var resolved = ResolveEnumCandidate(candidate, selfHeader, codeBehindMatch, enumIndex);
            if (resolved is null)
            {
                continue;
            }

            matchedByKey ??= [with(StringComparer.Ordinal)];
            var globalQual = "global::" + resolved.QualifiedName;
            matchedByKey[candidate] = new WowUiScopedEnumEntry(candidate, globalQual, resolved.Members);
            if (!matchedByKey.ContainsKey(resolved.QualifiedName))
            {
                matchedByKey[resolved.QualifiedName] = new WowUiScopedEnumEntry(resolved.QualifiedName, globalQual, resolved.Members);
            }
        }

        if (matchedByKey is null || matchedByKey.Count == 0)
        {
            return EquatableArray<WowUiScopedEnumEntry>.Empty;
        }

        var sorted = new WowUiScopedEnumEntry[matchedByKey.Count];
        var idx = 0;
        foreach (var kv in matchedByKey)
        {
            sorted[idx++] = kv.Value;
        }
        Array.Sort(sorted, static (a, b) => string.Compare(a.LookupKey, b.LookupKey, StringComparison.Ordinal));
        return new EquatableArray<WowUiScopedEnumEntry>(sorted);
    }

    private static void AddCandidateEnumBaseType(
        string rawType,
        bool isSignalWrapper,
        EquatableArray<string> typeParamNames,
        ref HashSet<string>? candidates)
    {
        var effectiveRaw = rawType;
        if (isSignalWrapper)
        {
            if (!WowUiCodeEmitter.TryExtractDevToolsSignalInnerType(rawType, out effectiveRaw))
            {
                return;
            }
        }

        var baseType = WowUiCodeEmitter.UnwrapNullableDevToolsType(effectiveRaw, out _);
        if (baseType.Length == 0)
        {
            return;
        }

        if (baseType.StartsWith("global::", StringComparison.Ordinal))
        {
            baseType = baseType.Substring("global::".Length).TrimStart();
        }

        if (baseType.Length == 0 ||
            baseType.IndexOf('<') >= 0 ||
            baseType.IndexOf('[') >= 0 ||
            baseType.IndexOf('(') >= 0 ||
            baseType.IndexOf('*') >= 0)
        {
            return;
        }

        if (IsBuiltInScalarOrCommonNonEnum(baseType))
        {
            return;
        }

        for (var i = 0; i < typeParamNames.Length; i++)
        {
            if (string.Equals(typeParamNames[i], baseType, StringComparison.Ordinal))
            {
                return;
            }
        }

        candidates ??= [with(StringComparer.Ordinal)];
        candidates.Add(baseType);
    }

    private static void CollectSignalInnerTypeCandidatesFromSource(
        string sourceText,
        EquatableArray<string> typeParamNames,
        ref HashSet<string>? candidates)
    {
        var pos = 0;
        var len = sourceText.Length;
        while (pos < len)
        {
            var idx = sourceText.IndexOf("Signal<", pos, StringComparison.Ordinal);
            if (idx < 0)
            {
                break;
            }

            if (idx > 0 && (char.IsLetterOrDigit(sourceText[idx - 1]) || sourceText[idx - 1] == '_'))
            {
                pos = idx + 7;
                continue;
            }

            var angleStart = idx + 6;
            var cursor = angleStart;
            var depth = 0;
            while (cursor < len)
            {
                var ch = sourceText[cursor];
                if (ch == '<') depth++;
                else if (ch == '>')
                {
                    depth--;
                    if (depth == 0)
                    {
                        var inner = sourceText.Substring(angleStart + 1, cursor - angleStart - 1).Trim();
                        if (inner.Length > 0)
                        {
                            AddCandidateEnumBaseType(inner, isSignalWrapper: false, typeParamNames, ref candidates);
                        }
                        cursor++;
                        break;
                    }
                }
                else if (ch is ';' or '{' or '}')
                {
                    break;
                }
                cursor++;
            }

            pos = cursor > idx ? cursor : idx + 7;
        }
    }

    private static bool IsBuiltInScalarOrCommonNonEnum(string typeName)
    {
        var s = typeName;
        if (s.StartsWith("System.", StringComparison.Ordinal)) s = s.Substring("System.".Length);
        else if (s.StartsWith("WowUI.Style.", StringComparison.Ordinal)) s = s.Substring("WowUI.Style.".Length);

        return s switch
        {
            "bool" or "Boolean" or "int" or "Int32" or "long" or "Int64" or
            "short" or "Int16" or "sbyte" or "SByte" or "byte" or "Byte" or
            "ushort" or "UInt16" or "uint" or "UInt32" or "ulong" or "UInt64" or
            "float" or "Single" or "double" or "Double" or "decimal" or "Decimal" or
            "string" or "String" or "object" or "Object" or "char" or "Char" or
            "ColorRgba" or "Action" or "WowSlot" or "ICommand" or "NodeId" => true,
            _ => false
        };
    }

    private static WowUiEnumEntry? ResolveEnumCandidate(
        string candidate,
        WowUiExportEntry selfHeader,
        WowUiCodeBehindEntry? codeBehindMatch,
        WowUiEnumIndex enumIndex)
    {
        // 0. Exact fully-qualified name match
        var exact = enumIndex.FindByQualifiedName(candidate);
        if (exact is not null)
        {
            return exact;
        }

        // 1. Nested enum inside THIS component's own partial class (e.g. MyComponent.LocalEnum referenced as LocalEnum)
        if (!string.IsNullOrEmpty(selfHeader.ComponentName))
        {
            var selfNestedPath = selfHeader.ComponentName + "." + candidate;
            var selfNestedQual = string.IsNullOrEmpty(selfHeader.Namespace)
                ? selfNestedPath
                : selfHeader.Namespace + "." + selfNestedPath;
            var selfNested = enumIndex.FindByQualifiedName(selfNestedQual);
            if (selfNested is not null)
            {
                return selfNested;
            }
        }

        // 2. Enclosing namespace hierarchy of THIS component (e.g. WowUI.AntDesign.Mobile -> WowUI.AntDesign -> WowUI -> global)
        var ns = selfHeader.Namespace;
        while (!string.IsNullOrEmpty(ns))
        {
            var nsMatch = enumIndex.FindByQualifiedName(ns + "." + candidate);
            if (nsMatch is not null)
            {
                return nsMatch;
            }
            var dot = ns.LastIndexOf('.');
            ns = dot > 0 ? ns.Substring(0, dot) : string.Empty;
        }

        var globalMatch = enumIndex.FindByQualifiedName(candidate);
        if (globalMatch is not null)
        {
            return globalMatch;
        }

        // 3. Explicit @using / code-behind using directives + built-in implicit emitted usings
        WowUiEnumEntry? importedMatch = null;
        var importedCount = 0;

        CheckImportedNamespace("System", candidate, enumIndex, ref importedMatch, ref importedCount);
        CheckImportedNamespace("WowUI.Core", candidate, enumIndex, ref importedMatch, ref importedCount);
        CheckImportedNamespace("WowUI.Reactive", candidate, enumIndex, ref importedMatch, ref importedCount);
        CheckImportedNamespace("WowUI.Style", candidate, enumIndex, ref importedMatch, ref importedCount);

        for (var i = 0; i < selfHeader.UsingNamespaces.Length; i++)
        {
            CheckImportedNamespace(selfHeader.UsingNamespaces[i], candidate, enumIndex, ref importedMatch, ref importedCount);
        }

        if (codeBehindMatch is not null)
        {
            for (var i = 0; i < codeBehindMatch.UsingNamespaces.Length; i++)
            {
                CheckImportedNamespace(codeBehindMatch.UsingNamespaces[i], candidate, enumIndex, ref importedMatch, ref importedCount);
            }
        }

        if (importedCount == 1 && importedMatch is not null)
        {
            return importedMatch;
        }
        if (importedCount > 1)
        {
            return null;
        }

        // 4. Fallback for project-level global usings when candidate is not an alias and uniquely matches a single enum TypePath in the project
        if (codeBehindMatch is not null)
        {
            for (var i = 0; i < codeBehindMatch.AliasNames.Length; i++)
            {
                if (string.Equals(codeBehindMatch.AliasNames[i], candidate, StringComparison.Ordinal))
                {
                    return null;
                }
            }
        }

        return enumIndex.FindUniqueByTypePath(candidate);
    }

    private static void CheckImportedNamespace(
        string ns,
        string candidate,
        WowUiEnumIndex enumIndex,
        ref WowUiEnumEntry? matched,
        ref int matchCount)
    {
        if (string.IsNullOrEmpty(ns))
        {
            return;
        }

        var found = enumIndex.FindByQualifiedName(ns + "." + candidate);
        if (found is null)
        {
            return;
        }

        if (matched is not null && string.Equals(matched.QualifiedName, found.QualifiedName, StringComparison.Ordinal))
        {
            return;
        }

        matched = found;
        matchCount++;
    }

    private static WowUiEmittedOutput CompileScopedInput(WowUiScopedCompileInput scopedInput)
    {
        var resolver = new ScopedExternalFileResolver(scopedInput);
        var doc = WowUiParser.Parse(scopedInput.FilePath, scopedInput.SourceText, resolver);

        // 1. Report duplicate export collision (WOW026) if another .wowui file exports the same (Namespace, ComponentName)
        if (!string.IsNullOrEmpty(scopedInput.DuplicateExportCollision))
        {
            var collisionSpan = !doc.ComponentNameSpan.IsEmpty
                ? doc.ComponentNameSpan
                : !doc.NamespaceSpan.IsEmpty
                    ? doc.NamespaceSpan
                    : new WowSourceSpan(0, Math.Min(1, doc.SourceLength), 1, 1, 1, 1 + Math.Min(1, doc.SourceLength));

            doc.Diagnostics.Add(new WowDiagnostic(
                "WOW026",
                $"Duplicate component export '{doc.Namespace}.{doc.ComponentName}' conflicts with '{scopedInput.DuplicateExportCollision}'.",
                WowDiagnosticSeverity.Error,
                collisionSpan));
        }

        // 2. Build resolved path-import alias map, detect collisions (WOW027), and gather static slot metadata (WOW030)
        Dictionary<string, string>? resolvedPathImportTypes = null;
        Dictionary<string, string>? resolvedPathImportExportNames = null;
        Dictionary<string, ImportedComponentSlotInfo>? slotInfoByTag = null;

        var explicitAliases = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < doc.UsingDirectives.Count; i++)
        {
            var ud = doc.UsingDirectives[i];
            if (ud.IsAlias && !string.IsNullOrEmpty(ud.Alias))
            {
                explicitAliases.Add(ud.Alias!);
            }
        }
        for (var i = 0; i < doc.Imports.Count; i++)
        {
            var imp = doc.Imports[i];
            if (imp.Kind == WowImportKind.NamespaceOrType && imp.IsAlias && !string.IsNullOrEmpty(imp.Alias))
            {
                explicitAliases.Add(imp.Alias!);
            }
        }

        Dictionary<string, string>? seenPathImportAliases = null;
        for (var i = 0; i < doc.Imports.Count; i++)
        {
            var imp = doc.Imports[i];
            if (imp.Kind is not WowImportKind.ComponentFile and not WowImportKind.SvgFile)
            {
                continue;
            }

            string exportName;
            string targetFullName;
            WowUiResolvedComponentImport? resolvedComponent = null;

            if (imp.Kind == WowImportKind.ComponentFile)
            {
                resolvedComponent = scopedInput.FindResolvedComponentImport(imp.Target);
                if (resolvedComponent is null || !resolvedComponent.IsSuccess || string.IsNullOrEmpty(resolvedComponent.TargetComponentName))
                {
                    // Resolution failure (WOW021/WOW022/WOW023) was already reported by WowUiParser.Parse;
                    // never fall back to a global same-named component.
                    continue;
                }

                exportName = resolvedComponent.TargetComponentName!;
                targetFullName = string.IsNullOrEmpty(resolvedComponent.TargetNamespace)
                    ? exportName
                    : $"{resolvedComponent.TargetNamespace}.{exportName}";
            }
            else
            {
                var resolvedSvg = scopedInput.FindResolvedSvgImport(imp.Target);
                if (resolvedSvg is null ||
                    !resolvedSvg.IsSuccess ||
                    string.IsNullOrEmpty(resolvedSvg.GeneratedClassName) ||
                    string.IsNullOrEmpty(resolvedSvg.ExportName))
                {
                    // Resolution failure (WOW021/WOW022/WOW023) was already reported by WowUiParser.Parse.
                    continue;
                }

                exportName = resolvedSvg.ExportName!;
                targetFullName = $"{GeneratedSvgNamespace}.{resolvedSvg.GeneratedClassName}";
            }

            var effectiveAlias = imp.IsAlias ? imp.Alias! : exportName;

            var collisionSpan = !imp.AliasSpan.IsEmpty
                ? imp.AliasSpan
                : !imp.TargetSpan.IsEmpty
                    ? imp.TargetSpan
                    : imp.Span;

            seenPathImportAliases ??= [with(StringComparer.Ordinal)];
            if (seenPathImportAliases.TryGetValue(effectiveAlias, out var existingTarget))
            {
                var dupLabel = imp.Kind == WowImportKind.SvgFile ? "SVG" : "component";
                var titleLabel = imp.Kind == WowImportKind.SvgFile ? "SVG" : "Component";
                var msg = string.Equals(existingTarget, imp.Target, StringComparison.Ordinal)
                    ? $"Duplicate {dupLabel} @import '{imp.Target}' exporting '{effectiveAlias}'."
                    : $"{titleLabel} import name '{effectiveAlias}' from '{imp.Target}' conflicts with '{existingTarget}'. Use an explicit alias such as '@import AliasName = \"{imp.Target}\";'.";
                doc.Diagnostics.Add(new WowDiagnostic(
                    "WOW027",
                    msg,
                    WowDiagnosticSeverity.Error,
                    collisionSpan));
                continue;
            }

            if (explicitAliases.Contains(effectiveAlias))
            {
                var titleLabel = imp.Kind == WowImportKind.SvgFile ? "SVG" : "Component";
                doc.Diagnostics.Add(new WowDiagnostic(
                    "WOW027",
                    $"{titleLabel} import alias '{effectiveAlias}' from '{imp.Target}' conflicts with an existing @using or @import alias in this file.",
                    WowDiagnosticSeverity.Error,
                    collisionSpan));
                continue;
            }

            seenPathImportAliases[effectiveAlias] = imp.Target;

            resolvedPathImportTypes ??= [with(StringComparer.Ordinal)];
            resolvedPathImportExportNames ??= [with(StringComparer.Ordinal)];
            resolvedPathImportTypes[imp.Target] = targetFullName;
            resolvedPathImportExportNames[imp.Target] = exportName;

            if (resolvedComponent is not null && !resolvedComponent.TargetHasHeaderErrors && !resolvedComponent.TargetHasBaseType)
            {
                slotInfoByTag ??= [with(StringComparer.Ordinal)];
                slotInfoByTag[effectiveAlias] = new ImportedComponentSlotInfo(
                    exportName,
                    resolvedComponent.TargetDeclaredSlots,
                    resolvedComponent.TargetHasDefaultSlot);
            }
        }

        // 3. Validate named slots passed to path-imported components with known static slot metadata (WOW030)
        if (slotInfoByTag is not null && doc.TemplateRootNodes.Count > 0)
        {
            ValidateNamedSlots(doc.TemplateRootNodes, slotInfoByTag, doc.Diagnostics);
        }

        // 4. Emit full component code or fault-tolerant design-time fallback skeleton
        Dictionary<string, string[]>? knownEnumTypes = null;
        Dictionary<string, string>? knownEnumQualifiedNames = null;
        if (scopedInput.ScopedEnums.Length > 0)
        {
            knownEnumTypes = new Dictionary<string, string[]>(scopedInput.ScopedEnums.Length, StringComparer.Ordinal);
            knownEnumQualifiedNames = new Dictionary<string, string>(scopedInput.ScopedEnums.Length, StringComparer.Ordinal);
            for (var i = 0; i < scopedInput.ScopedEnums.Length; i++)
            {
                var se = scopedInput.ScopedEnums[i];
                knownEnumTypes[se.LookupKey] = se.Members.AsArray();
                knownEnumQualifiedNames[se.LookupKey] = se.GlobalQualifiedTypeName;
            }
        }

        WowUiExternalInspectableMember[]? externalInspectableMembers = null;
        if (scopedInput.CodeBehindInspectableMembers.Length > 0)
        {
            externalInspectableMembers = new WowUiExternalInspectableMember[scopedInput.CodeBehindInspectableMembers.Length];
            for (var i = 0; i < scopedInput.CodeBehindInspectableMembers.Length; i++)
            {
                var m = scopedInput.CodeBehindInspectableMembers[i];
                externalInspectableMembers[i] = new WowUiExternalInspectableMember(
                    m.Name,
                    m.TypeName,
                    m.IsSignal,
                    string.IsNullOrEmpty(m.SourceFile) ? null : m.SourceFile,
                    sourceLine: 0);
            }
        }

        var emitOptions = new WowUiEmitOptions
        {
            CompilationMode = scopedInput.BuildOptions.ModeName,
            ResolvedPathImportTypes = resolvedPathImportTypes,
            ResolvedPathImportExportNames = resolvedPathImportExportNames,
            ExternalDeclaredSignals = scopedInput.CodeBehindSignals.Length == 0 ? null : scopedInput.CodeBehindSignals.AsArray(),
            ExternalValueRoots = scopedInput.CodeBehindValueRoots.Length == 0 ? null : scopedInput.CodeBehindValueRoots.AsArray(),
            EmitDevToolsMetadata = true,
            KnownEnumTypes = knownEnumTypes,
            KnownEnumQualifiedNames = knownEnumQualifiedNames,
            ExternalInspectableMembers = externalInspectableMembers
        };

        string? generatedCode = null;
        if (!scopedInput.IsSecondaryDuplicateExport && !doc.HasHeaderErrors)
        {
            var hasFatalTemplateError = HasFatalTemplateSyntaxError(doc);
            if (doc.TemplateRoot is not null && !hasFatalTemplateError)
            {
                generatedCode = WowUiCodeEmitter.EmitComponentCode(doc, emitOptions);
            }
            else if (doc.SyntaxKind == WowComponentSyntaxKind.ComponentDeclaration ||
                     doc.Params.Count > 0 ||
                     doc.TemplateRoot is not null)
            {
                generatedCode = WowUiCodeEmitter.EmitFallbackSkeleton(doc, emitOptions);
            }
        }

        // 5. Materialize value-equatable diagnostics preserving external stylesheet file paths and lengths
        Dictionary<string, int>? externalFileLengths = null;
        if (scopedInput.ImportedStyles.Length > 0)
        {
            externalFileLengths = [with(StringComparer.Ordinal)];
            for (var i = 0; i < scopedInput.ImportedStyles.Length; i++)
            {
                var st = scopedInput.ImportedStyles[i];
                if (st.SourceText is null) continue;
                if (!string.IsNullOrEmpty(st.ActualPath))
                {
                    externalFileLengths[st.ActualPath!] = st.SourceText.Length;
                }
                if (!string.IsNullOrEmpty(st.NormalizedPath))
                {
                    externalFileLengths[st.NormalizedPath] = st.SourceText.Length;
                }
            }
        }

        WowUiDiagnosticItem[] diagItems;
        if (doc.Diagnostics.Count == 0)
        {
            diagItems = [];
        }
        else
        {
            diagItems = new WowUiDiagnosticItem[doc.Diagnostics.Count];
            for (var i = 0; i < doc.Diagnostics.Count; i++)
            {
                var d = doc.Diagnostics[i];
                var diagFilePath = string.IsNullOrEmpty(d.FilePath) ? doc.FilePath : d.FilePath!;
                int maxLen;
                if (string.Equals(diagFilePath, doc.FilePath, StringComparison.Ordinal))
                {
                    maxLen = doc.SourceLength;
                }
                else
                {
                    maxLen = externalFileLengths is not null && externalFileLengths.TryGetValue(diagFilePath, out var extLen)
                        ? extLen
                        : Math.Max(0, d.StartOffset) + Math.Max(0, d.Length);
                }

                var clampedStart = Math.Max(0, Math.Min(d.StartOffset, maxLen));
                var clampedLength = Math.Max(0, Math.Min(d.Length, maxLen - clampedStart));
                diagItems[i] = new WowUiDiagnosticItem(
                    d.Code,
                    d.Message,
                    d.Severity,
                    diagFilePath,
                    clampedStart,
                    clampedLength,
                    d.Line,
                    d.Column,
                    d.EndLine,
                    d.EndColumn);
            }
        }

        return new WowUiEmittedOutput(
            doc.FilePath,
            BuildUniqueHintName(doc),
            generatedCode,
            new EquatableArray<WowUiDiagnosticItem>(diagItems));
    }

    private static bool HasFatalTemplateSyntaxError(WowUiDocument doc)
    {
        for (var i = 0; i < doc.Diagnostics.Count; i++)
        {
            var d = doc.Diagnostics[i];
            if (d.Severity != WowDiagnosticSeverity.Error)
            {
                continue;
            }

            if (!string.IsNullOrEmpty(d.FilePath) &&
                !string.Equals(d.FilePath, doc.FilePath, StringComparison.Ordinal))
            {
                continue;
            }

            if (string.Equals(d.Code, "WOW016", StringComparison.Ordinal) ||
                string.Equals(d.Code, "WOW028", StringComparison.Ordinal))
            {
                return true;
            }

            if (string.Equals(d.Code, "WOW004", StringComparison.Ordinal))
            {
                // CSS/LESS syntax errors inside inline <style> do not corrupt template C# emission.
                if (!doc.StyleSpan.IsEmpty &&
                    d.StartOffset >= doc.StyleSpan.StartOffset &&
                    d.StartOffset <= doc.StyleSpan.EndOffset)
                {
                    continue;
                }

                return true;
            }
        }

        return false;
    }

    private static void ValidateNamedSlots(
        List<WowTemplateNode> nodes,
        Dictionary<string, ImportedComponentSlotInfo> slotInfoByTag,
        List<WowDiagnostic> diagnostics)
    {
        for (var i = 0; i < nodes.Count; i++)
        {
            var node = nodes[i];
            if (node is WowTemplateElement elem)
            {
                if (elem.IsCustomComponent && slotInfoByTag.TryGetValue(elem.Tag, out var meta))
                {
                    for (var c = 0; c < elem.ChildNodes.Count; c++)
                    {
                        if (elem.ChildNodes[c] is not WowTemplateElement childElem)
                        {
                            continue;
                        }

                        for (var a = 0; a < childElem.AttributeNodes.Count; a++)
                        {
                            var attr = childElem.AttributeNodes[a];
                            if (attr.Kind != WowAttributeKind.SlotTarget || string.IsNullOrWhiteSpace(attr.Value))
                            {
                                continue;
                            }

                            var slotName = attr.Value.Trim();
                            if (!meta.ContainsSlot(slotName))
                            {
                                var message = meta.DeclaredSlots.Length > 0
                                    ? $"Unknown named slot '{slotName}' on component '<{elem.Tag}>' ({meta.ComponentName}). Declared named slots: {string.Join(", ", meta.DeclaredSlots.AsArray())}."
                                    : $"Unknown named slot '{slotName}' on component '<{elem.Tag}>' ({meta.ComponentName}). Component declares no named slots.";
                                diagnostics.Add(new WowDiagnostic(
                                    "WOW030",
                                    message,
                                    WowDiagnosticSeverity.Warning,
                                    attr.ValueSpan.IsEmpty ? attr.Span : attr.ValueSpan));
                            }
                            break;
                        }
                    }
                }

                if (elem.ChildNodes.Count > 0)
                {
                    ValidateNamedSlots(elem.ChildNodes, slotInfoByTag, diagnostics);
                }
            }
            else if (node is WowIfNode ifNode)
            {
                for (var b = 0; b < ifNode.Branches.Count; b++)
                {
                    ValidateNamedSlots(ifNode.Branches[b].Body, slotInfoByTag, diagnostics);
                }
            }
            else if (node is WowForNode forNode)
            {
                ValidateNamedSlots(forNode.Body, slotInfoByTag, diagnostics);
            }
            else if (node is WowSwitchNode switchNode)
            {
                for (var c = 0; c < switchNode.Cases.Count; c++)
                {
                    ValidateNamedSlots(switchNode.Cases[c].Body, slotInfoByTag, diagnostics);
                }
            }
            else if (node is WowSlotNode slotNode)
            {
                if (slotNode.FallbackChildren.Count > 0)
                {
                    ValidateNamedSlots(slotNode.FallbackChildren, slotInfoByTag, diagnostics);
                }
            }
        }
    }

    private static EquatableArray<string> CopySortedUniqueStrings(IReadOnlyList<string> source)
    {
        if (source.Count == 0)
        {
            return EquatableArray<string>.Empty;
        }

        var set = new HashSet<string>(StringComparer.Ordinal);
        var list = new List<string>(source.Count);
        for (var i = 0; i < source.Count; i++)
        {
            var s = source[i];
            if (!string.IsNullOrEmpty(s) && set.Add(s))
            {
                list.Add(s);
            }
        }

        if (list.Count == 0)
        {
            return EquatableArray<string>.Empty;
        }

        var arr = list.ToArray();
        Array.Sort(arr, StringComparer.Ordinal);
        return new EquatableArray<string>(arr);
    }

    private static string BuildUniqueHintName(WowUiDocument doc)
    {
        var nsPrefix = string.IsNullOrEmpty(doc.Namespace) ? string.Empty : doc.Namespace + ".";
        var hash = ComputePathHash(doc.FilePath);
        return $"{nsPrefix}{doc.ComponentName}_{hash:x8}.wowui.g.cs";
    }

    private static string BuildGeneratedSvgClassName(string originalPath, string normalizedPath)
    {
        var baseName = SvgAssetParser.DeriveComponentNameFromFilePath(
            string.IsNullOrEmpty(originalPath) ? normalizedPath : originalPath);
        var hashSource = string.IsNullOrEmpty(normalizedPath)
            ? WowUiPathResolver.NormalizePath(originalPath)
            : normalizedPath;
        var hash = ComputePathHash(hashSource);
        return $"{baseName}_{hash:x8}";
    }

    private static WowUiReferencedSvgSet BuildReferencedSvgSet(
        WowUiBuildOptions buildOptions,
        WowUiHeaderIndex headerIndex,
        WowUiSvgIndex svgIndex)
    {
        if (headerIndex.Entries.Length == 0 || svgIndex.Entries.Length == 0)
        {
            return WowUiReferencedSvgSet.Empty;
        }

        var projectRoot = string.IsNullOrEmpty(buildOptions.ProjectDir) ? null : buildOptions.ProjectDir;
        HashSet<string>? referencedOriginalPaths = null;

        var headers = headerIndex.Entries;
        for (var i = 0; i < headers.Length; i++)
        {
            var header = headers[i];
            var imports = header.PathImports;
            for (var j = 0; j < imports.Length; j++)
            {
                var imp = imports[j];
                if (imp.Kind != WowImportKind.SvgFile)
                {
                    continue;
                }

                var res = WowUiPathResolver.ResolveAgainstKnownFiles(
                    header.OriginalPath,
                    imp.Target,
                    projectRoot,
                    svgIndex.OriginalPaths);

                if (res.IsSuccess)
                {
                    var matched = svgIndex.FindByPath(res.ActualPath, res.NormalizedPath);
                    var key = matched.HasValue ? matched.Value.OriginalPath : res.ActualPath;
                    if (!string.IsNullOrEmpty(key))
                    {
                        referencedOriginalPaths ??= [with(StringComparer.Ordinal)];
                        referencedOriginalPaths.Add(key!);
                    }
                }
            }
        }

        if (referencedOriginalPaths is null || referencedOriginalPaths.Count == 0)
        {
            return WowUiReferencedSvgSet.Empty;
        }

        var sorted = new string[referencedOriginalPaths.Count];
        referencedOriginalPaths.CopyTo(sorted);
        Array.Sort(sorted, StringComparer.Ordinal);
        return new WowUiReferencedSvgSet(new EquatableArray<string>(sorted));
    }

    private static WowUiEmittedOutput CompileSvgInput(WowUiSvgFileInput svgInput, string compilationMode)
    {
        var svgDoc = SvgAssetParser.Parse(svgInput.OriginalPath, svgInput.SourceText);
        var generatedClassName = BuildGeneratedSvgClassName(svgInput.OriginalPath, svgInput.NormalizedPath);
        var hintName = $"{GeneratedSvgNamespace}.{generatedClassName}.svg.g.cs";

        string? generatedCode = null;
        if (!svgDoc.HasErrors && svgDoc.Layers.Count > 0)
        {
            generatedCode = WowUiCodeEmitter.EmitSvgComponentCode(
                svgDoc,
                GeneratedSvgNamespace,
                generatedClassName,
                compilationMode);
        }

        WowUiDiagnosticItem[] diagItems;
        if (svgDoc.Diagnostics.Count == 0)
        {
            diagItems = [];
        }
        else
        {
            diagItems = new WowUiDiagnosticItem[svgDoc.Diagnostics.Count];
            for (var i = 0; i < svgDoc.Diagnostics.Count; i++)
            {
                var d = svgDoc.Diagnostics[i];
                ComputeSvgDiagnosticSpan(
                    svgInput.SourceText,
                    d.Line,
                    d.Column,
                    out var startOffset,
                    out var length,
                    out var line,
                    out var col,
                    out var endLine,
                    out var endCol);

                diagItems[i] = new WowUiDiagnosticItem(
                    d.Code,
                    d.Message,
                    d.Severity,
                    svgInput.OriginalPath,
                    startOffset,
                    length,
                    line,
                    col,
                    endLine,
                    endCol);
            }
        }

        return new WowUiEmittedOutput(
            svgInput.OriginalPath,
            hintName,
            generatedCode,
            new EquatableArray<WowUiDiagnosticItem>(diagItems));
    }

    private static void ComputeSvgDiagnosticSpan(
        string sourceText,
        int line1Based,
        int col1Based,
        out int startOffset,
        out int length,
        out int line,
        out int col,
        out int endLine,
        out int endCol)
    {
        var text = sourceText ?? string.Empty;
        var textLen = text.Length;
        if (textLen == 0)
        {
            startOffset = 0;
            length = 0;
            line = 1;
            col = 1;
            endLine = 1;
            endCol = 1;
            return;
        }

        var targetLine = line1Based > 0 ? line1Based : 1;
        var targetCol = col1Based > 0 ? col1Based : 1;

        var currentLine = 1;
        var lineStart = 0;
        var pos = 0;

        while (currentLine < targetLine && pos < textLen)
        {
            var c = text[pos];
            if (c == '\r')
            {
                pos++;
                if (pos < textLen && text[pos] == '\n')
                {
                    pos++;
                }
                currentLine++;
                lineStart = pos;
            }
            else if (c == '\n')
            {
                pos++;
                currentLine++;
                lineStart = pos;
            }
            else
            {
                pos++;
            }
        }

        var lineEnd = lineStart;
        while (lineEnd < textLen && text[lineEnd] != '\r' && text[lineEnd] != '\n')
        {
            lineEnd++;
        }

        var lineLen = lineEnd - lineStart;
        var colOffset = Math.Min(targetCol - 1, lineLen);
        if (colOffset < 0)
        {
            colOffset = 0;
        }

        startOffset = lineStart + colOffset;
        line = currentLine;
        col = colOffset + 1;

        if (startOffset < lineEnd)
        {
            var tokenEnd = startOffset;
            while (tokenEnd < lineEnd)
            {
                var ch = text[tokenEnd];
                if (char.IsLetterOrDigit(ch) || ch == '-' || ch == '_' || ch == ':')
                {
                    tokenEnd++;
                }
                else
                {
                    break;
                }
            }

            length = tokenEnd > startOffset ? tokenEnd - startOffset : 1;
        }
        else
        {
            length = 0;
        }

        endLine = line;
        endCol = col + length;
    }

    private static uint ComputePathHash(string? filePath)
    {
        if (string.IsNullOrEmpty(filePath))
        {
            return 0u;
        }

        uint hash = 2166136261u;
        for (var i = 0; i < filePath!.Length; i++)
        {
            var c = filePath[i];
            if (c == '\\') c = '/';
            hash ^= char.ToLowerInvariant(c);
            hash *= 16777619u;
        }
        return hash;
    }

    private readonly struct ImportedComponentSlotInfo(string componentName, EquatableArray<string> declaredSlots, bool hasDefaultSlot)
    {
        public string ComponentName { get; } = componentName;
        public EquatableArray<string> DeclaredSlots { get; } = declaredSlots;
        public bool HasDefaultSlot { get; } = hasDefaultSlot;

        public bool ContainsSlot(string slotName)
        {
            for (var i = 0; i < DeclaredSlots.Length; i++)
            {
                if (string.Equals(DeclaredSlots[i], slotName, StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }
    }

    private sealed class ScopedExternalFileResolver(WowUiScopedCompileInput scopedInput) : IWowUiExternalFileResolver
    {
        public string? ProjectRoot
            => string.IsNullOrEmpty(scopedInput.BuildOptions.ProjectDir)
                ? null
                : scopedInput.BuildOptions.ProjectDir;

        public WowPathResolutionResult ResolvePath(string importingFilePath, string relativeImportPath)
        {
            var comp = scopedInput.FindResolvedComponentImport(relativeImportPath);
            if (comp is not null)
            {
                return new WowPathResolutionResult(comp.Status, comp.NormalizedPath, comp.ActualPath, comp.ErrorMessage);
            }

            var style = scopedInput.FindResolvedStyleImport(relativeImportPath);
            if (style is not null)
            {
                return new WowPathResolutionResult(style.Status, style.NormalizedPath, style.ActualPath, style.ErrorMessage);
            }

            var svg = scopedInput.FindResolvedSvgImport(relativeImportPath);
            return svg is not null
                ? new WowPathResolutionResult(svg.Status, svg.NormalizedPath, svg.ActualPath, svg.ErrorMessage)
                : new WowPathResolutionResult(
                WowPathResolutionStatus.NotFound,
                WowUiPathResolver.NormalizePath(relativeImportPath),
                errorMessage: $"Imported file '{relativeImportPath}' was not found or is not declared in project inputs.");
        }

        public bool TryGetFileText(string normalizedPath, out string text)
        {
            var styles = scopedInput.ImportedStyles;
            for (var i = 0; i < styles.Length; i++)
            {
                var st = styles[i];
                if (st.Status == WowPathResolutionStatus.Ok &&
                    st.SourceText is not null &&
                    string.Equals(st.NormalizedPath, normalizedPath, StringComparison.Ordinal))
                {
                    text = st.SourceText;
                    return true;
                }
            }

            text = string.Empty;
            return false;
        }
    }

    // =========================================================================
    // Value-Equatable Incremental Pipeline Models (netstandard2.0 safe)
    // =========================================================================

    private readonly struct EquatableArray<T>(T[]? items) : IEquatable<EquatableArray<T>>
        where T : IEquatable<T>
    {
        public static readonly EquatableArray<T> Empty = new([]);

        private readonly T[]? _items = items is null || items.Length == 0 ? [] : items;

        public int Length => _items?.Length ?? 0;

        public T this[int index] => (_items ?? [])[index];

        public T[] AsArray() => _items ?? [];

        public bool Equals(EquatableArray<T> other)
        {
            var a = _items ?? [];
            var b = other._items ?? [];
            if (ReferenceEquals(a, b)) return true;
            if (a.Length != b.Length) return false;
            for (var i = 0; i < a.Length; i++)
            {
                if (!a[i].Equals(b[i])) return false;
            }
            return true;
        }

        public override bool Equals(object? obj) => obj is EquatableArray<T> other && Equals(other);

        public override int GetHashCode()
        {
            var a = _items ?? [];
            unchecked
            {
                var hash = a.Length;
                for (var i = 0; i < a.Length; i++)
                {
                    hash = (hash * 397) ^ a[i].GetHashCode();
                }
                return hash;
            }
        }
    }

    private readonly struct WowUiBuildOptions(string modeName, string projectDir) : IEquatable<WowUiBuildOptions>
    {
        public string ModeName { get; } = modeName ?? "Jit";
        public string ProjectDir { get; } = projectDir ?? string.Empty;

        public bool Equals(WowUiBuildOptions other)
            => string.Equals(ModeName, other.ModeName, StringComparison.Ordinal)
            && string.Equals(ProjectDir, other.ProjectDir, StringComparison.Ordinal);

        public override bool Equals(object? obj) => obj is WowUiBuildOptions other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = StringComparer.Ordinal.GetHashCode(ModeName);
                hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(ProjectDir);
                return hash;
            }
        }
    }

    private readonly struct WowUiSourceInput(string filePath, string sourceText) : IEquatable<WowUiSourceInput>
    {
        public string FilePath { get; } = filePath ?? string.Empty;
        public string SourceText { get; } = sourceText ?? string.Empty;

        public bool Equals(WowUiSourceInput other)
            => string.Equals(FilePath, other.FilePath, StringComparison.Ordinal)
            && string.Equals(SourceText, other.SourceText, StringComparison.Ordinal);

        public override bool Equals(object? obj) => obj is WowUiSourceInput other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = StringComparer.Ordinal.GetHashCode(FilePath);
                hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(SourceText);
                return hash;
            }
        }
    }

    private readonly struct WowUiPathImportRef(WowImportKind kind, string target, string? alias) : IEquatable<WowUiPathImportRef>
    {
        public WowImportKind Kind { get; } = kind;
        public string Target { get; } = target ?? string.Empty;
        public string? Alias { get; } = alias;

        public bool Equals(WowUiPathImportRef other)
            => Kind == other.Kind
            && string.Equals(Target, other.Target, StringComparison.Ordinal)
            && string.Equals(Alias, other.Alias, StringComparison.Ordinal);

        public override bool Equals(object? obj) => obj is WowUiPathImportRef other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = (int)Kind;
                hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(Target);
                hash = (hash * 397) ^ (Alias is null ? 0 : StringComparer.Ordinal.GetHashCode(Alias));
                return hash;
            }
        }
    }

    private sealed class WowUiExportEntry(
        string originalPath,
        string normalizedPath,
        string @namespace,
        string componentName,
        int typeParamCount,
        bool hasExplicitComponentName,
        bool hasHeaderErrors,
        bool hasBaseType,
        EquatableArray<string> declaredSlots,
        bool hasDefaultSlot,
        string paramsSignature,
        EquatableArray<WowUiPathImportRef> pathImports,
        EquatableArray<string> paramTypeNames,
        EquatableArray<string> usingNamespaces,
        EquatableArray<string> typeParamNames) : IEquatable<WowUiExportEntry>
    {
        public string OriginalPath { get; } = originalPath ?? string.Empty;
        public string NormalizedPath { get; } = normalizedPath ?? string.Empty;
        public string Namespace { get; } = @namespace ?? string.Empty;
        public string ComponentName { get; } = componentName ?? string.Empty;
        public int TypeParamCount { get; } = typeParamCount;
        public bool HasExplicitComponentName { get; } = hasExplicitComponentName;
        public bool HasHeaderErrors { get; } = hasHeaderErrors;
        public bool HasBaseType { get; } = hasBaseType;
        public EquatableArray<string> DeclaredSlots { get; } = declaredSlots;
        public bool HasDefaultSlot { get; } = hasDefaultSlot;
        public string ParamsSignature { get; } = paramsSignature ?? string.Empty;
        public EquatableArray<WowUiPathImportRef> PathImports { get; } = pathImports;
        public EquatableArray<string> ParamTypeNames { get; } = paramTypeNames;
        public EquatableArray<string> UsingNamespaces { get; } = usingNamespaces;
        public EquatableArray<string> TypeParamNames { get; } = typeParamNames;

        public bool Equals(WowUiExportEntry? other)
        {
            if (ReferenceEquals(this, other)) return true;
            if (other is null) return false;
            return string.Equals(OriginalPath, other.OriginalPath, StringComparison.Ordinal)
                && string.Equals(NormalizedPath, other.NormalizedPath, StringComparison.Ordinal)
                && string.Equals(Namespace, other.Namespace, StringComparison.Ordinal)
                && string.Equals(ComponentName, other.ComponentName, StringComparison.Ordinal)
                && TypeParamCount == other.TypeParamCount
                && HasExplicitComponentName == other.HasExplicitComponentName
                && HasHeaderErrors == other.HasHeaderErrors
                && HasBaseType == other.HasBaseType
                && DeclaredSlots.Equals(other.DeclaredSlots)
                && HasDefaultSlot == other.HasDefaultSlot
                && string.Equals(ParamsSignature, other.ParamsSignature, StringComparison.Ordinal)
                && PathImports.Equals(other.PathImports)
                && ParamTypeNames.Equals(other.ParamTypeNames)
                && UsingNamespaces.Equals(other.UsingNamespaces)
                && TypeParamNames.Equals(other.TypeParamNames);
        }

        public override bool Equals(object? obj) => Equals(obj as WowUiExportEntry);

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = StringComparer.Ordinal.GetHashCode(OriginalPath);
                hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(NormalizedPath);
                hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(Namespace);
                hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(ComponentName);
                hash = (hash * 397) ^ TypeParamCount;
                hash = (hash * 397) ^ (HasExplicitComponentName ? 1 : 0);
                hash = (hash * 397) ^ (HasHeaderErrors ? 1 : 0);
                hash = (hash * 397) ^ (HasBaseType ? 1 : 0);
                hash = (hash * 397) ^ DeclaredSlots.GetHashCode();
                hash = (hash * 397) ^ (HasDefaultSlot ? 1 : 0);
                hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(ParamsSignature);
                hash = (hash * 397) ^ PathImports.GetHashCode();
                hash = (hash * 397) ^ ParamTypeNames.GetHashCode();
                hash = (hash * 397) ^ UsingNamespaces.GetHashCode();
                hash = (hash * 397) ^ TypeParamNames.GetHashCode();
                return hash;
            }
        }
    }

    private sealed class WowUiHeaderIndex : IEquatable<WowUiHeaderIndex>
    {
        public static readonly WowUiHeaderIndex Empty = new(EquatableArray<WowUiExportEntry>.Empty, []);

        public EquatableArray<WowUiExportEntry> Entries { get; }
        public string[] OriginalPaths { get; }

        private WowUiHeaderIndex(EquatableArray<WowUiExportEntry> entries, string[] originalPaths)
        {
            Entries = entries;
            OriginalPaths = originalPaths;
        }

        public static WowUiHeaderIndex Create(ImmutableArray<WowUiExportEntry> items)
        {
            if (items.IsDefaultOrEmpty)
            {
                return Empty;
            }

            var arr = new WowUiExportEntry[items.Length];
            for (var i = 0; i < items.Length; i++)
            {
                arr[i] = items[i];
            }

            Array.Sort(arr, static (a, b) =>
            {
                var cmp = string.Compare(a.NormalizedPath, b.NormalizedPath, StringComparison.Ordinal);
                return cmp != 0 ? cmp : string.Compare(a.OriginalPath, b.OriginalPath, StringComparison.Ordinal);
            });

            var paths = new string[arr.Length];
            for (var i = 0; i < arr.Length; i++)
            {
                paths[i] = arr[i].OriginalPath;
            }

            return new WowUiHeaderIndex(new EquatableArray<WowUiExportEntry>(arr), paths);
        }

        public WowUiExportEntry? FindByPath(string? originalPath, string normalizedPath)
        {
            for (var i = 0; i < Entries.Length; i++)
            {
                var e = Entries[i];
                if (!string.IsNullOrEmpty(originalPath) &&
                    string.Equals(e.OriginalPath, originalPath, StringComparison.Ordinal))
                {
                    return e;
                }
            }

            for (var i = 0; i < Entries.Length; i++)
            {
                var e = Entries[i];
                if (string.Equals(e.NormalizedPath, normalizedPath, StringComparison.Ordinal))
                {
                    return e;
                }
            }

            return null;
        }

        public bool Equals(WowUiHeaderIndex? other)
            => other is not null && Entries.Equals(other.Entries);

        public override bool Equals(object? obj) => Equals(obj as WowUiHeaderIndex);

        public override int GetHashCode() => Entries.GetHashCode();
    }

    private readonly struct WowUiStyleFileInput(string originalPath, string normalizedPath, string sourceText) : IEquatable<WowUiStyleFileInput>
    {
        public string OriginalPath { get; } = originalPath ?? string.Empty;
        public string NormalizedPath { get; } = normalizedPath ?? string.Empty;
        public string SourceText { get; } = sourceText ?? string.Empty;

        public bool Equals(WowUiStyleFileInput other)
            => string.Equals(OriginalPath, other.OriginalPath, StringComparison.Ordinal)
            && string.Equals(NormalizedPath, other.NormalizedPath, StringComparison.Ordinal)
            && string.Equals(SourceText, other.SourceText, StringComparison.Ordinal);

        public override bool Equals(object? obj) => obj is WowUiStyleFileInput other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = StringComparer.Ordinal.GetHashCode(OriginalPath);
                hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(NormalizedPath);
                hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(SourceText);
                return hash;
            }
        }
    }

    private sealed class WowUiStyleIndex : IEquatable<WowUiStyleIndex>
    {
        public static readonly WowUiStyleIndex Empty = new(EquatableArray<WowUiStyleFileInput>.Empty, []);

        public EquatableArray<WowUiStyleFileInput> Files { get; }
        public string[] OriginalPaths { get; }

        private WowUiStyleIndex(EquatableArray<WowUiStyleFileInput> files, string[] originalPaths)
        {
            Files = files;
            OriginalPaths = originalPaths;
        }

        public static WowUiStyleIndex Create(ImmutableArray<WowUiStyleFileInput> items)
        {
            if (items.IsDefaultOrEmpty)
            {
                return Empty;
            }

            var arr = new WowUiStyleFileInput[items.Length];
            for (var i = 0; i < items.Length; i++)
            {
                arr[i] = items[i];
            }

            Array.Sort(arr, static (a, b) =>
            {
                var cmp = string.Compare(a.NormalizedPath, b.NormalizedPath, StringComparison.Ordinal);
                return cmp != 0 ? cmp : string.Compare(a.OriginalPath, b.OriginalPath, StringComparison.Ordinal);
            });

            var paths = new string[arr.Length];
            for (var i = 0; i < arr.Length; i++)
            {
                paths[i] = arr[i].OriginalPath;
            }

            return new WowUiStyleIndex(new EquatableArray<WowUiStyleFileInput>(arr), paths);
        }

        public WowUiStyleFileInput? FindByPath(string? originalPath, string normalizedPath)
        {
            for (var i = 0; i < Files.Length; i++)
            {
                var f = Files[i];
                if (!string.IsNullOrEmpty(originalPath) &&
                    string.Equals(f.OriginalPath, originalPath, StringComparison.Ordinal))
                {
                    return f;
                }
            }

            for (var i = 0; i < Files.Length; i++)
            {
                var f = Files[i];
                if (string.Equals(f.NormalizedPath, normalizedPath, StringComparison.Ordinal))
                {
                    return f;
                }
            }

            return null;
        }

        public bool Equals(WowUiStyleIndex? other)
            => other is not null && Files.Equals(other.Files);

        public override bool Equals(object? obj) => Equals(obj as WowUiStyleIndex);

        public override int GetHashCode() => Files.GetHashCode();
    }

    private readonly struct WowUiSvgFileInput(string originalPath, string normalizedPath, string sourceText) : IEquatable<WowUiSvgFileInput>
    {
        public string OriginalPath { get; } = originalPath ?? string.Empty;
        public string NormalizedPath { get; } = normalizedPath ?? string.Empty;
        public string SourceText { get; } = sourceText ?? string.Empty;

        public bool Equals(WowUiSvgFileInput other)
            => string.Equals(OriginalPath, other.OriginalPath, StringComparison.Ordinal)
            && string.Equals(NormalizedPath, other.NormalizedPath, StringComparison.Ordinal)
            && string.Equals(SourceText, other.SourceText, StringComparison.Ordinal);

        public override bool Equals(object? obj) => obj is WowUiSvgFileInput other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = StringComparer.Ordinal.GetHashCode(OriginalPath);
                hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(NormalizedPath);
                hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(SourceText);
                return hash;
            }
        }
    }

    private readonly struct WowUiSvgIndexEntry(string originalPath, string normalizedPath) : IEquatable<WowUiSvgIndexEntry>
    {
        public string OriginalPath { get; } = originalPath ?? string.Empty;
        public string NormalizedPath { get; } = normalizedPath ?? string.Empty;

        public bool Equals(WowUiSvgIndexEntry other)
            => string.Equals(OriginalPath, other.OriginalPath, StringComparison.Ordinal)
            && string.Equals(NormalizedPath, other.NormalizedPath, StringComparison.Ordinal);

        public override bool Equals(object? obj) => obj is WowUiSvgIndexEntry other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = StringComparer.Ordinal.GetHashCode(OriginalPath);
                hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(NormalizedPath);
                return hash;
            }
        }
    }

    private sealed class WowUiSvgIndex : IEquatable<WowUiSvgIndex>
    {
        public static readonly WowUiSvgIndex Empty = new(EquatableArray<WowUiSvgIndexEntry>.Empty, []);

        public EquatableArray<WowUiSvgIndexEntry> Entries { get; }
        public string[] OriginalPaths { get; }

        private WowUiSvgIndex(EquatableArray<WowUiSvgIndexEntry> entries, string[] originalPaths)
        {
            Entries = entries;
            OriginalPaths = originalPaths;
        }

        public static WowUiSvgIndex Create(ImmutableArray<WowUiSvgIndexEntry> items)
        {
            if (items.IsDefaultOrEmpty)
            {
                return Empty;
            }

            var arr = new WowUiSvgIndexEntry[items.Length];
            for (var i = 0; i < items.Length; i++)
            {
                arr[i] = items[i];
            }

            Array.Sort(arr, static (a, b) =>
            {
                var cmp = string.Compare(a.NormalizedPath, b.NormalizedPath, StringComparison.Ordinal);
                return cmp != 0 ? cmp : string.Compare(a.OriginalPath, b.OriginalPath, StringComparison.Ordinal);
            });

            var paths = new string[arr.Length];
            for (var i = 0; i < arr.Length; i++)
            {
                paths[i] = arr[i].OriginalPath;
            }

            return new WowUiSvgIndex(new EquatableArray<WowUiSvgIndexEntry>(arr), paths);
        }

        public WowUiSvgIndexEntry? FindByPath(string? originalPath, string normalizedPath)
        {
            for (var i = 0; i < Entries.Length; i++)
            {
                var e = Entries[i];
                if (!string.IsNullOrEmpty(originalPath) &&
                    string.Equals(e.OriginalPath, originalPath, StringComparison.Ordinal))
                {
                    return e;
                }
            }

            for (var i = 0; i < Entries.Length; i++)
            {
                var e = Entries[i];
                if (string.Equals(e.NormalizedPath, normalizedPath, StringComparison.Ordinal))
                {
                    return e;
                }
            }

            return null;
        }

        public bool Equals(WowUiSvgIndex? other)
            => other is not null && Entries.Equals(other.Entries);

        public override bool Equals(object? obj) => Equals(obj as WowUiSvgIndex);

        public override int GetHashCode() => Entries.GetHashCode();
    }

    private sealed class WowUiReferencedSvgSet(EquatableArray<string> originalPaths) : IEquatable<WowUiReferencedSvgSet>
    {
        public static readonly WowUiReferencedSvgSet Empty = new(EquatableArray<string>.Empty);

        public EquatableArray<string> OriginalPaths { get; } = originalPaths;

        public bool Contains(string originalPath)
        {
            if (OriginalPaths.Length == 0 || string.IsNullOrEmpty(originalPath))
            {
                return false;
            }

            return Array.BinarySearch(OriginalPaths.AsArray(), originalPath, StringComparer.Ordinal) >= 0;
        }

        public bool Equals(WowUiReferencedSvgSet? other)
            => other is not null && OriginalPaths.Equals(other.OriginalPaths);

        public override bool Equals(object? obj) => Equals(obj as WowUiReferencedSvgSet);

        public override int GetHashCode() => OriginalPaths.GetHashCode();
    }

    private readonly struct WowUiInputAndHeader(
        WowUiSourceInput input,
        WowUiExportEntry header) : IEquatable<WowUiInputAndHeader>
    {
        public WowUiSourceInput Input { get; } = input;
        public WowUiExportEntry Header { get; } = header;

        public bool Equals(WowUiInputAndHeader other)
            => Input.Equals(other.Input) && Header.Equals(other.Header);

        public override bool Equals(object? obj) => obj is WowUiInputAndHeader other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                return (Input.GetHashCode() * 397) ^ Header.GetHashCode();
            }
        }
    }

    private readonly struct WowUiComponentWithCodeBehind(
        WowUiSourceInput input,
        WowUiExportEntry header,
        WowUiCodeBehindEntry? codeBehind) : IEquatable<WowUiComponentWithCodeBehind>
    {
        public WowUiSourceInput Input { get; } = input;
        public WowUiExportEntry Header { get; } = header;
        public WowUiCodeBehindEntry? CodeBehind { get; } = codeBehind;

        public bool Equals(WowUiComponentWithCodeBehind other)
            => Input.Equals(other.Input)
            && Header.Equals(other.Header)
            && (ReferenceEquals(CodeBehind, other.CodeBehind) || (CodeBehind is not null && CodeBehind.Equals(other.CodeBehind)));

        public override bool Equals(object? obj) => obj is WowUiComponentWithCodeBehind other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = Input.GetHashCode();
                hash = (hash * 397) ^ Header.GetHashCode();
                hash = (hash * 397) ^ (CodeBehind is null ? 0 : CodeBehind.GetHashCode());
                return hash;
            }
        }
    }

    private readonly struct WowUiCodeBehindInspectableMember(
        string name,
        string typeName,
        bool isSignal,
        string sourceFile,
        int declarationOrdinal) : IEquatable<WowUiCodeBehindInspectableMember>
    {
        public string Name { get; } = name ?? string.Empty;
        public string TypeName { get; } = typeName ?? string.Empty;
        public bool IsSignal { get; } = isSignal;
        public string SourceFile { get; } = sourceFile ?? string.Empty;
        public int DeclarationOrdinal { get; } = declarationOrdinal;

        public bool Equals(WowUiCodeBehindInspectableMember other)
            => string.Equals(Name, other.Name, StringComparison.Ordinal)
            && string.Equals(TypeName, other.TypeName, StringComparison.Ordinal)
            && IsSignal == other.IsSignal
            && string.Equals(SourceFile, other.SourceFile, StringComparison.Ordinal)
            && DeclarationOrdinal == other.DeclarationOrdinal;

        public override bool Equals(object? obj) => obj is WowUiCodeBehindInspectableMember other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = StringComparer.Ordinal.GetHashCode(Name);
                hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(TypeName);
                hash = (hash * 397) ^ (IsSignal ? 1 : 0);
                hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(SourceFile);
                hash = (hash * 397) ^ DeclarationOrdinal;
                return hash;
            }
        }
    }

    private sealed class WowUiCodeBehindEntry(
        string @namespace,
        string typeName,
        int typeParamCount,
        EquatableArray<string> signalMemberNames,
        EquatableArray<string> nonSignalMemberNames,
        EquatableArray<WowUiCodeBehindInspectableMember> inspectableMembers,
        EquatableArray<string> usingNamespaces,
        EquatableArray<string> aliasNames) : IEquatable<WowUiCodeBehindEntry>
    {
        public string Namespace { get; } = @namespace ?? string.Empty;
        public string TypeName { get; } = typeName ?? string.Empty;
        public int TypeParamCount { get; } = typeParamCount;
        public EquatableArray<string> SignalMemberNames { get; } = signalMemberNames;
        public EquatableArray<string> NonSignalMemberNames { get; } = nonSignalMemberNames;
        public EquatableArray<WowUiCodeBehindInspectableMember> InspectableMembers { get; } = inspectableMembers;
        public EquatableArray<string> UsingNamespaces { get; } = usingNamespaces;
        public EquatableArray<string> AliasNames { get; } = aliasNames;

        public bool Equals(WowUiCodeBehindEntry? other)
        {
            if (ReferenceEquals(this, other)) return true;
            if (other is null) return false;
            return string.Equals(Namespace, other.Namespace, StringComparison.Ordinal)
                && string.Equals(TypeName, other.TypeName, StringComparison.Ordinal)
                && TypeParamCount == other.TypeParamCount
                && SignalMemberNames.Equals(other.SignalMemberNames)
                && NonSignalMemberNames.Equals(other.NonSignalMemberNames)
                && InspectableMembers.Equals(other.InspectableMembers)
                && UsingNamespaces.Equals(other.UsingNamespaces)
                && AliasNames.Equals(other.AliasNames);
        }

        public override bool Equals(object? obj) => Equals(obj as WowUiCodeBehindEntry);

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = StringComparer.Ordinal.GetHashCode(Namespace);
                hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(TypeName);
                hash = (hash * 397) ^ TypeParamCount;
                hash = (hash * 397) ^ SignalMemberNames.GetHashCode();
                hash = (hash * 397) ^ NonSignalMemberNames.GetHashCode();
                hash = (hash * 397) ^ InspectableMembers.GetHashCode();
                hash = (hash * 397) ^ UsingNamespaces.GetHashCode();
                hash = (hash * 397) ^ AliasNames.GetHashCode();
                return hash;
            }
        }
    }

    private sealed class WowUiCodeBehindIndex : IEquatable<WowUiCodeBehindIndex>
    {
        public static readonly WowUiCodeBehindIndex Empty = new(EquatableArray<WowUiCodeBehindEntry>.Empty, null);

        private readonly Dictionary<(string Namespace, string TypeName, int TypeParamCount), WowUiCodeBehindEntry>? _lookup;

        public EquatableArray<WowUiCodeBehindEntry> Entries { get; }

        private WowUiCodeBehindIndex(
            EquatableArray<WowUiCodeBehindEntry> entries,
            Dictionary<(string Namespace, string TypeName, int TypeParamCount), WowUiCodeBehindEntry>? lookup)
        {
            Entries = entries;
            _lookup = lookup;
        }

        public static WowUiCodeBehindIndex Create(ImmutableArray<WowUiCodeBehindEntry> items)
        {
            if (items.IsDefaultOrEmpty)
            {
                return Empty;
            }

            var grouped = new Dictionary<
                (string Namespace, string TypeName, int TypeParamCount),
                (HashSet<string> Signals,
                 HashSet<string> NonSignals,
                 List<WowUiCodeBehindInspectableMember> Inspectables,
                 HashSet<string> SeenInspectables,
                 HashSet<string> Usings,
                 HashSet<string> Aliases)>();

            for (var i = 0; i < items.Length; i++)
            {
                var item = items[i];
                var key = (item.Namespace, item.TypeName, item.TypeParamCount);
                if (!grouped.TryGetValue(key, out var bucket))
                {
                    bucket = (
                        new HashSet<string>(StringComparer.Ordinal),
                        new HashSet<string>(StringComparer.Ordinal),
                        new List<WowUiCodeBehindInspectableMember>(),
                        new HashSet<string>(StringComparer.Ordinal),
                        new HashSet<string>(StringComparer.Ordinal),
                        new HashSet<string>(StringComparer.Ordinal));
                    grouped[key] = bucket;
                }

                for (var s = 0; s < item.SignalMemberNames.Length; s++)
                {
                    bucket.Signals.Add(item.SignalMemberNames[s]);
                }
                for (var n = 0; n < item.NonSignalMemberNames.Length; n++)
                {
                    bucket.NonSignals.Add(item.NonSignalMemberNames[n]);
                }
                for (var m = 0; m < item.InspectableMembers.Length; m++)
                {
                    var insp = item.InspectableMembers[m];
                    if (bucket.SeenInspectables.Add(insp.Name))
                    {
                        bucket.Inspectables.Add(insp);
                    }
                }
                for (var u = 0; u < item.UsingNamespaces.Length; u++)
                {
                    bucket.Usings.Add(item.UsingNamespaces[u]);
                }
                for (var a = 0; a < item.AliasNames.Length; a++)
                {
                    bucket.Aliases.Add(item.AliasNames[a]);
                }
            }

            var merged = new WowUiCodeBehindEntry[grouped.Count];
            var idx = 0;
            foreach (var kv in grouped)
            {
                var sigs = ToSortedArray(kv.Value.Signals);
                kv.Value.NonSignals.ExceptWith(kv.Value.Signals);
                var nonSigs = ToSortedArray(kv.Value.NonSignals);

                var inspArr = kv.Value.Inspectables.Count == 0
                    ? []
                    : kv.Value.Inspectables.ToArray();
                if (inspArr.Length > 1)
                {
                    Array.Sort(inspArr, static (a, b) =>
                    {
                        var cmp = string.Compare(a.SourceFile, b.SourceFile, StringComparison.Ordinal);
                        if (cmp != 0) return cmp;
                        cmp = a.DeclarationOrdinal.CompareTo(b.DeclarationOrdinal);
                        return cmp != 0 ? cmp : string.Compare(a.Name, b.Name, StringComparison.Ordinal);
                    });
                }

                merged[idx++] = new WowUiCodeBehindEntry(
                    kv.Key.Namespace,
                    kv.Key.TypeName,
                    kv.Key.TypeParamCount,
                    new EquatableArray<string>(sigs),
                    new EquatableArray<string>(nonSigs),
                    new EquatableArray<WowUiCodeBehindInspectableMember>(inspArr),
                    new EquatableArray<string>(ToSortedArray(kv.Value.Usings)),
                    new EquatableArray<string>(ToSortedArray(kv.Value.Aliases)));
            }

            Array.Sort(merged, static (a, b) =>
            {
                var cmp = string.Compare(a.Namespace, b.Namespace, StringComparison.Ordinal);
                if (cmp != 0) return cmp;
                cmp = string.Compare(a.TypeName, b.TypeName, StringComparison.Ordinal);
                return cmp != 0 ? cmp : a.TypeParamCount.CompareTo(b.TypeParamCount);
            });

            var lookup = new Dictionary<(string Namespace, string TypeName, int TypeParamCount), WowUiCodeBehindEntry>(merged.Length);
            for (var i = 0; i < merged.Length; i++)
            {
                var e = merged[i];
                lookup[(e.Namespace, e.TypeName, e.TypeParamCount)] = e;
            }

            return new WowUiCodeBehindIndex(new EquatableArray<WowUiCodeBehindEntry>(merged), lookup);
        }

        public WowUiCodeBehindEntry? Find(string ns, string typeName, int typeParamCount)
            => _lookup is not null && _lookup.TryGetValue((ns ?? string.Empty, typeName ?? string.Empty, typeParamCount), out var found)
                ? found
                : null;

        private static string[] ToSortedArray(HashSet<string> set)
        {
            if (set.Count == 0)
            {
                return [];
            }
            var arr = new string[set.Count];
            set.CopyTo(arr);
            Array.Sort(arr, StringComparer.Ordinal);
            return arr;
        }

        public bool Equals(WowUiCodeBehindIndex? other)
            => other is not null && Entries.Equals(other.Entries);

        public override bool Equals(object? obj) => Equals(obj as WowUiCodeBehindIndex);

        public override int GetHashCode() => Entries.GetHashCode();
    }

    private sealed class WowUiEnumEntry(
        string @namespace,
        string simpleName,
        string typePath,
        string qualifiedName,
        EquatableArray<string> members) : IEquatable<WowUiEnumEntry>
    {
        public string Namespace { get; } = @namespace ?? string.Empty;
        public string SimpleName { get; } = simpleName ?? string.Empty;
        public string TypePath { get; } = typePath ?? string.Empty;
        public string QualifiedName { get; } = qualifiedName ?? string.Empty;
        public EquatableArray<string> Members { get; } = members;

        public bool Equals(WowUiEnumEntry? other)
        {
            if (ReferenceEquals(this, other)) return true;
            if (other is null) return false;
            return string.Equals(Namespace, other.Namespace, StringComparison.Ordinal)
                && string.Equals(SimpleName, other.SimpleName, StringComparison.Ordinal)
                && string.Equals(TypePath, other.TypePath, StringComparison.Ordinal)
                && string.Equals(QualifiedName, other.QualifiedName, StringComparison.Ordinal)
                && Members.Equals(other.Members);
        }

        public override bool Equals(object? obj) => Equals(obj as WowUiEnumEntry);

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = StringComparer.Ordinal.GetHashCode(Namespace);
                hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(SimpleName);
                hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(TypePath);
                hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(QualifiedName);
                hash = (hash * 397) ^ Members.GetHashCode();
                return hash;
            }
        }
    }

    private sealed class WowUiEnumIndex : IEquatable<WowUiEnumIndex>
    {
        public static readonly WowUiEnumIndex Empty = new(
            EquatableArray<WowUiEnumEntry>.Empty,
            [with(StringComparer.Ordinal)],
            [with(StringComparer.Ordinal)]);

        public EquatableArray<WowUiEnumEntry> Entries { get; }
        private readonly Dictionary<string, WowUiEnumEntry> _byQualifiedName;
        private readonly Dictionary<string, WowUiEnumEntry?> _uniqueByTypePath;

        private WowUiEnumIndex(
            EquatableArray<WowUiEnumEntry> entries,
            Dictionary<string, WowUiEnumEntry> byQualifiedName,
            Dictionary<string, WowUiEnumEntry?> uniqueByTypePath)
        {
            Entries = entries;
            _byQualifiedName = byQualifiedName;
            _uniqueByTypePath = uniqueByTypePath;
        }

        public static WowUiEnumIndex Create(ImmutableArray<WowUiEnumEntry> items)
        {
            if (items.IsDefaultOrEmpty)
            {
                return Empty;
            }

            var byQual = new Dictionary<string, WowUiEnumEntry>(items.Length, StringComparer.Ordinal);
            var ambiguousQual = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < items.Length; i++)
            {
                var entry = items[i];
                if (ambiguousQual.Contains(entry.QualifiedName))
                {
                    continue;
                }
                if (byQual.TryGetValue(entry.QualifiedName, out var existing))
                {
                    if (!existing.Members.Equals(entry.Members))
                    {
                        byQual.Remove(entry.QualifiedName);
                        ambiguousQual.Add(entry.QualifiedName);
                    }
                    continue;
                }
                byQual[entry.QualifiedName] = entry;
            }

            if (byQual.Count == 0)
            {
                return Empty;
            }

            var arr = new WowUiEnumEntry[byQual.Count];
            var idx = 0;
            foreach (var kv in byQual)
            {
                arr[idx++] = kv.Value;
            }
            Array.Sort(arr, static (a, b) => string.Compare(a.QualifiedName, b.QualifiedName, StringComparison.Ordinal));

            var byTypePath = new Dictionary<string, WowUiEnumEntry?>(arr.Length, StringComparer.Ordinal);
            for (var i = 0; i < arr.Length; i++)
            {
                var e = arr[i];
                if (byTypePath.ContainsKey(e.TypePath))
                {
                    byTypePath[e.TypePath] = null; // Ambiguous across multiple namespaces
                }
                else
                {
                    byTypePath[e.TypePath] = e;
                }
            }

            return new WowUiEnumIndex(new EquatableArray<WowUiEnumEntry>(arr), byQual, byTypePath);
        }

        public WowUiEnumEntry? FindByQualifiedName(string qualifiedName)
            => _byQualifiedName.TryGetValue(qualifiedName, out var entry) ? entry : null;

        public WowUiEnumEntry? FindUniqueByTypePath(string typePath)
            => _uniqueByTypePath.TryGetValue(typePath, out var entry) ? entry : null;

        public bool Equals(WowUiEnumIndex? other)
            => other is not null && Entries.Equals(other.Entries);

        public override bool Equals(object? obj) => Equals(obj as WowUiEnumIndex);

        public override int GetHashCode() => Entries.GetHashCode();
    }

    private readonly struct WowUiScopedEnumEntry(string lookupKey, string globalQualifiedTypeName, EquatableArray<string> members) : IEquatable<WowUiScopedEnumEntry>
    {
        public string LookupKey { get; } = lookupKey ?? string.Empty;
        public string GlobalQualifiedTypeName { get; } = globalQualifiedTypeName ?? string.Empty;
        public EquatableArray<string> Members { get; } = members;

        public bool Equals(WowUiScopedEnumEntry other)
            => string.Equals(LookupKey, other.LookupKey, StringComparison.Ordinal)
            && string.Equals(GlobalQualifiedTypeName, other.GlobalQualifiedTypeName, StringComparison.Ordinal)
            && Members.Equals(other.Members);

        public override bool Equals(object? obj) => obj is WowUiScopedEnumEntry other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = StringComparer.Ordinal.GetHashCode(LookupKey);
                hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(GlobalQualifiedTypeName);
                hash = (hash * 397) ^ Members.GetHashCode();
                return hash;
            }
        }
    }

    private sealed class WowUiResolvedComponentImport(
        string importTarget,
        WowPathResolutionStatus status,
        string normalizedPath,
        string? actualPath,
        string? errorMessage,
        string? targetNamespace,
        string? targetComponentName,
        int targetTypeParamCount,
        bool targetHasHeaderErrors,
        bool targetHasBaseType,
        EquatableArray<string> targetDeclaredSlots,
        bool targetHasDefaultSlot) : IEquatable<WowUiResolvedComponentImport>
    {
        public string ImportTarget { get; } = importTarget ?? string.Empty;
        public WowPathResolutionStatus Status { get; } = status;
        public string NormalizedPath { get; } = normalizedPath ?? string.Empty;
        public string? ActualPath { get; } = actualPath;
        public string? ErrorMessage { get; } = errorMessage;
        public string? TargetNamespace { get; } = targetNamespace;
        public string? TargetComponentName { get; } = targetComponentName;
        public int TargetTypeParamCount { get; } = targetTypeParamCount;
        public bool TargetHasHeaderErrors { get; } = targetHasHeaderErrors;
        public bool TargetHasBaseType { get; } = targetHasBaseType;
        public EquatableArray<string> TargetDeclaredSlots { get; } = targetDeclaredSlots;
        public bool TargetHasDefaultSlot { get; } = targetHasDefaultSlot;

        public bool IsSuccess => Status == WowPathResolutionStatus.Ok;

        public bool Equals(WowUiResolvedComponentImport? other)
        {
            if (ReferenceEquals(this, other)) return true;
            if (other is null) return false;
            return string.Equals(ImportTarget, other.ImportTarget, StringComparison.Ordinal)
                && Status == other.Status
                && string.Equals(NormalizedPath, other.NormalizedPath, StringComparison.Ordinal)
                && string.Equals(ActualPath, other.ActualPath, StringComparison.Ordinal)
                && string.Equals(ErrorMessage, other.ErrorMessage, StringComparison.Ordinal)
                && string.Equals(TargetNamespace, other.TargetNamespace, StringComparison.Ordinal)
                && string.Equals(TargetComponentName, other.TargetComponentName, StringComparison.Ordinal)
                && TargetTypeParamCount == other.TargetTypeParamCount
                && TargetHasHeaderErrors == other.TargetHasHeaderErrors
                && TargetHasBaseType == other.TargetHasBaseType
                && TargetDeclaredSlots.Equals(other.TargetDeclaredSlots)
                && TargetHasDefaultSlot == other.TargetHasDefaultSlot;
        }

        public override bool Equals(object? obj) => Equals(obj as WowUiResolvedComponentImport);

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = StringComparer.Ordinal.GetHashCode(ImportTarget);
                hash = (hash * 397) ^ (int)Status;
                hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(NormalizedPath);
                hash = (hash * 397) ^ (ActualPath is null ? 0 : StringComparer.Ordinal.GetHashCode(ActualPath));
                hash = (hash * 397) ^ (ErrorMessage is null ? 0 : StringComparer.Ordinal.GetHashCode(ErrorMessage));
                hash = (hash * 397) ^ (TargetNamespace is null ? 0 : StringComparer.Ordinal.GetHashCode(TargetNamespace));
                hash = (hash * 397) ^ (TargetComponentName is null ? 0 : StringComparer.Ordinal.GetHashCode(TargetComponentName));
                hash = (hash * 397) ^ TargetTypeParamCount;
                hash = (hash * 397) ^ (TargetHasHeaderErrors ? 1 : 0);
                hash = (hash * 397) ^ (TargetHasBaseType ? 1 : 0);
                hash = (hash * 397) ^ TargetDeclaredSlots.GetHashCode();
                hash = (hash * 397) ^ (TargetHasDefaultSlot ? 1 : 0);
                return hash;
            }
        }
    }

    private sealed class WowUiResolvedStyleImport(
        string importTarget,
        WowPathResolutionStatus status,
        string normalizedPath,
        string? actualPath,
        string? errorMessage,
        string? sourceText) : IEquatable<WowUiResolvedStyleImport>
    {
        public string ImportTarget { get; } = importTarget ?? string.Empty;
        public WowPathResolutionStatus Status { get; } = status;
        public string NormalizedPath { get; } = normalizedPath ?? string.Empty;
        public string? ActualPath { get; } = actualPath;
        public string? ErrorMessage { get; } = errorMessage;
        public string? SourceText { get; } = sourceText;

        public bool Equals(WowUiResolvedStyleImport? other)
        {
            if (ReferenceEquals(this, other)) return true;
            if (other is null) return false;
            return string.Equals(ImportTarget, other.ImportTarget, StringComparison.Ordinal)
                && Status == other.Status
                && string.Equals(NormalizedPath, other.NormalizedPath, StringComparison.Ordinal)
                && string.Equals(ActualPath, other.ActualPath, StringComparison.Ordinal)
                && string.Equals(ErrorMessage, other.ErrorMessage, StringComparison.Ordinal)
                && string.Equals(SourceText, other.SourceText, StringComparison.Ordinal);
        }

        public override bool Equals(object? obj) => Equals(obj as WowUiResolvedStyleImport);

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = StringComparer.Ordinal.GetHashCode(ImportTarget);
                hash = (hash * 397) ^ (int)Status;
                hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(NormalizedPath);
                hash = (hash * 397) ^ (ActualPath is null ? 0 : StringComparer.Ordinal.GetHashCode(ActualPath));
                hash = (hash * 397) ^ (ErrorMessage is null ? 0 : StringComparer.Ordinal.GetHashCode(ErrorMessage));
                hash = (hash * 397) ^ (SourceText is null ? 0 : StringComparer.Ordinal.GetHashCode(SourceText));
                return hash;
            }
        }
    }

    private sealed class WowUiResolvedSvgImport(
        string importTarget,
        WowPathResolutionStatus status,
        string normalizedPath,
        string? actualPath,
        string? errorMessage,
        string? exportName,
        string? generatedClassName) : IEquatable<WowUiResolvedSvgImport>
    {
        public string ImportTarget { get; } = importTarget ?? string.Empty;
        public WowPathResolutionStatus Status { get; } = status;
        public string NormalizedPath { get; } = normalizedPath ?? string.Empty;
        public string? ActualPath { get; } = actualPath;
        public string? ErrorMessage { get; } = errorMessage;
        public string? ExportName { get; } = exportName;
        public string? GeneratedClassName { get; } = generatedClassName;

        public bool IsSuccess => Status == WowPathResolutionStatus.Ok;

        public bool Equals(WowUiResolvedSvgImport? other)
        {
            if (ReferenceEquals(this, other)) return true;
            if (other is null) return false;
            return string.Equals(ImportTarget, other.ImportTarget, StringComparison.Ordinal)
                && Status == other.Status
                && string.Equals(NormalizedPath, other.NormalizedPath, StringComparison.Ordinal)
                && string.Equals(ActualPath, other.ActualPath, StringComparison.Ordinal)
                && string.Equals(ErrorMessage, other.ErrorMessage, StringComparison.Ordinal)
                && string.Equals(ExportName, other.ExportName, StringComparison.Ordinal)
                && string.Equals(GeneratedClassName, other.GeneratedClassName, StringComparison.Ordinal);
        }

        public override bool Equals(object? obj) => Equals(obj as WowUiResolvedSvgImport);

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = StringComparer.Ordinal.GetHashCode(ImportTarget);
                hash = (hash * 397) ^ (int)Status;
                hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(NormalizedPath);
                hash = (hash * 397) ^ (ActualPath is null ? 0 : StringComparer.Ordinal.GetHashCode(ActualPath));
                hash = (hash * 397) ^ (ErrorMessage is null ? 0 : StringComparer.Ordinal.GetHashCode(ErrorMessage));
                hash = (hash * 397) ^ (ExportName is null ? 0 : StringComparer.Ordinal.GetHashCode(ExportName));
                hash = (hash * 397) ^ (GeneratedClassName is null ? 0 : StringComparer.Ordinal.GetHashCode(GeneratedClassName));
                return hash;
            }
        }
    }

    private sealed class WowUiScopedCompileInput(
        string filePath,
        string sourceText,
        WowUiBuildOptions buildOptions,
        string? duplicateExportCollision,
        bool isSecondaryDuplicateExport,
        EquatableArray<WowUiResolvedComponentImport> resolvedComponentImports,
        EquatableArray<WowUiResolvedStyleImport> importedStyles,
        EquatableArray<WowUiResolvedSvgImport> resolvedSvgImports,
        EquatableArray<string> codeBehindSignals,
        EquatableArray<string> codeBehindValueRoots,
        EquatableArray<WowUiCodeBehindInspectableMember> codeBehindInspectableMembers,
        EquatableArray<WowUiScopedEnumEntry> scopedEnums) : IEquatable<WowUiScopedCompileInput>
    {
        public string FilePath { get; } = filePath ?? string.Empty;
        public string SourceText { get; } = sourceText ?? string.Empty;
        public WowUiBuildOptions BuildOptions { get; } = buildOptions;
        public string? DuplicateExportCollision { get; } = duplicateExportCollision;
        public bool IsSecondaryDuplicateExport { get; } = isSecondaryDuplicateExport;
        public EquatableArray<WowUiResolvedComponentImport> ResolvedComponentImports { get; } = resolvedComponentImports;
        public EquatableArray<WowUiResolvedStyleImport> ImportedStyles { get; } = importedStyles;
        public EquatableArray<WowUiResolvedSvgImport> ResolvedSvgImports { get; } = resolvedSvgImports;
        public EquatableArray<string> CodeBehindSignals { get; } = codeBehindSignals;
        public EquatableArray<string> CodeBehindValueRoots { get; } = codeBehindValueRoots;
        public EquatableArray<WowUiCodeBehindInspectableMember> CodeBehindInspectableMembers { get; } = codeBehindInspectableMembers;
        public EquatableArray<WowUiScopedEnumEntry> ScopedEnums { get; } = scopedEnums;

        public WowUiResolvedComponentImport? FindResolvedComponentImport(string importTarget)
        {
            for (var i = 0; i < ResolvedComponentImports.Length; i++)
            {
                var item = ResolvedComponentImports[i];
                if (string.Equals(item.ImportTarget, importTarget, StringComparison.Ordinal))
                {
                    return item;
                }
            }
            return null;
        }

        public WowUiResolvedStyleImport? FindResolvedStyleImport(string importTarget)
        {
            for (var i = 0; i < ImportedStyles.Length; i++)
            {
                var item = ImportedStyles[i];
                if (string.Equals(item.ImportTarget, importTarget, StringComparison.Ordinal))
                {
                    return item;
                }
            }
            return null;
        }

        public WowUiResolvedSvgImport? FindResolvedSvgImport(string importTarget)
        {
            for (var i = 0; i < ResolvedSvgImports.Length; i++)
            {
                var item = ResolvedSvgImports[i];
                if (string.Equals(item.ImportTarget, importTarget, StringComparison.Ordinal))
                {
                    return item;
                }
            }
            return null;
        }

        public bool Equals(WowUiScopedCompileInput? other)
        {
            if (ReferenceEquals(this, other)) return true;
            if (other is null) return false;
            return string.Equals(FilePath, other.FilePath, StringComparison.Ordinal)
                && string.Equals(SourceText, other.SourceText, StringComparison.Ordinal)
                && BuildOptions.Equals(other.BuildOptions)
                && string.Equals(DuplicateExportCollision, other.DuplicateExportCollision, StringComparison.Ordinal)
                && IsSecondaryDuplicateExport == other.IsSecondaryDuplicateExport
                && ResolvedComponentImports.Equals(other.ResolvedComponentImports)
                && ImportedStyles.Equals(other.ImportedStyles)
                && ResolvedSvgImports.Equals(other.ResolvedSvgImports)
                && CodeBehindSignals.Equals(other.CodeBehindSignals)
                && CodeBehindValueRoots.Equals(other.CodeBehindValueRoots)
                && CodeBehindInspectableMembers.Equals(other.CodeBehindInspectableMembers)
                && ScopedEnums.Equals(other.ScopedEnums);
        }

        public override bool Equals(object? obj) => Equals(obj as WowUiScopedCompileInput);

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = StringComparer.Ordinal.GetHashCode(FilePath);
                hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(SourceText);
                hash = (hash * 397) ^ BuildOptions.GetHashCode();
                hash = (hash * 397) ^ (DuplicateExportCollision is null ? 0 : StringComparer.Ordinal.GetHashCode(DuplicateExportCollision));
                hash = (hash * 397) ^ (IsSecondaryDuplicateExport ? 1 : 0);
                hash = (hash * 397) ^ ResolvedComponentImports.GetHashCode();
                hash = (hash * 397) ^ ImportedStyles.GetHashCode();
                hash = (hash * 397) ^ ResolvedSvgImports.GetHashCode();
                hash = (hash * 397) ^ CodeBehindSignals.GetHashCode();
                hash = (hash * 397) ^ CodeBehindValueRoots.GetHashCode();
                hash = (hash * 397) ^ CodeBehindInspectableMembers.GetHashCode();
                hash = (hash * 397) ^ ScopedEnums.GetHashCode();
                return hash;
            }
        }
    }

    private readonly struct WowUiDiagnosticItem(
        string code,
        string message,
        WowDiagnosticSeverity severity,
        string filePath,
        int startOffset,
        int length,
        int line,
        int column,
        int endLine,
        int endColumn) : IEquatable<WowUiDiagnosticItem>
    {
        public string Code { get; } = code ?? string.Empty;
        public string Message { get; } = message ?? string.Empty;
        public WowDiagnosticSeverity Severity { get; } = severity;
        public string FilePath { get; } = filePath ?? string.Empty;
        public int StartOffset { get; } = startOffset;
        public int Length { get; } = length;
        public int Line { get; } = line;
        public int Column { get; } = column;
        public int EndLine { get; } = endLine;
        public int EndColumn { get; } = endColumn;

        public bool Equals(WowUiDiagnosticItem other)
            => string.Equals(Code, other.Code, StringComparison.Ordinal)
            && string.Equals(Message, other.Message, StringComparison.Ordinal)
            && Severity == other.Severity
            && string.Equals(FilePath, other.FilePath, StringComparison.Ordinal)
            && StartOffset == other.StartOffset
            && Length == other.Length
            && Line == other.Line
            && Column == other.Column
            && EndLine == other.EndLine
            && EndColumn == other.EndColumn;

        public override bool Equals(object? obj) => obj is WowUiDiagnosticItem other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = StringComparer.Ordinal.GetHashCode(Code);
                hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(Message);
                hash = (hash * 397) ^ (int)Severity;
                hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(FilePath);
                hash = (hash * 397) ^ StartOffset;
                hash = (hash * 397) ^ Length;
                hash = (hash * 397) ^ Line;
                hash = (hash * 397) ^ Column;
                hash = (hash * 397) ^ EndLine;
                hash = (hash * 397) ^ EndColumn;
                return hash;
            }
        }
    }

    private sealed class WowUiEmittedOutput(
        string filePath,
        string hintName,
        string? generatedCode,
        EquatableArray<WowUiDiagnosticItem> diagnostics) : IEquatable<WowUiEmittedOutput>
    {
        public string FilePath { get; } = filePath;
        public string HintName { get; } = hintName;
        public string? GeneratedCode { get; } = generatedCode;
        public EquatableArray<WowUiDiagnosticItem> Diagnostics { get; } = diagnostics;

        public bool Equals(WowUiEmittedOutput? other)
        {
            if (ReferenceEquals(this, other)) return true;
            if (other is null) return false;
            return string.Equals(FilePath, other.FilePath, StringComparison.Ordinal)
                && string.Equals(HintName, other.HintName, StringComparison.Ordinal)
                && string.Equals(GeneratedCode, other.GeneratedCode, StringComparison.Ordinal)
                && Diagnostics.Equals(other.Diagnostics);
        }

        public override bool Equals(object? obj) => Equals(obj as WowUiEmittedOutput);

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = StringComparer.Ordinal.GetHashCode(FilePath);
                hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(HintName);
                hash = (hash * 397) ^ (GeneratedCode is not null ? StringComparer.Ordinal.GetHashCode(GeneratedCode) : 0);
                hash = (hash * 397) ^ Diagnostics.GetHashCode();
                return hash;
            }
        }
    }
}
