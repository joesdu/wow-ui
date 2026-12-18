using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Text;
using System.Threading;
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

        var wowuiHeaders = wowuiInputs
            .Select(static (input, _) => ExtractExportHeader(input))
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

        var sharedContext = buildOptions
            .Combine(headerIndex)
            .Combine(styleIndex)
            .Combine(svgIndex)
            .Combine(codeBehindIndex);

        var scopedInputs = wowuiInputs
            .Combine(sharedContext)
            .Select(static (pair, _) =>
            {
                var input = pair.Left;
                var opts = pair.Right.Left.Left.Left.Left;
                var headers = pair.Right.Left.Left.Left.Right;
                var styles = pair.Right.Left.Left.Right;
                var svgs = pair.Right.Left.Right;
                var codeBehind = pair.Right.Right;
                return BuildScopedCompileInput(input, opts, headers, styles, svgs, codeBehind);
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
            if (imp.Kind == WowImportKind.ComponentFile ||
                imp.Kind == WowImportKind.StyleFile ||
                imp.Kind == WowImportKind.SvgFile)
            {
                pathImportsList.Add(new WowUiPathImportRef(imp.Kind, imp.Target, imp.Alias));
            }
        }

        var paramsSig = BuildParamsSignature(summary.Params);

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
                : new EquatableArray<WowUiPathImportRef>(pathImportsList.ToArray()));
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

        List<string>? signalMembers = null;
        List<string>? nonSignalMembers = null;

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
                var trackNonSignal = !isSignal && !IsKnownNonInpcType(field.Declaration.Type.ToString());
                if (!isSignal && !trackNonSignal)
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
                        signalMembers ??= new List<string>(4);
                        signalMembers.Add(memberName);
                    }
                    else
                    {
                        nonSignalMembers ??= new List<string>(4);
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

                if (IsSignalTypeSyntax(prop.Type))
                {
                    signalMembers ??= new List<string>(4);
                    signalMembers.Add(memberName);
                }
                else if (!IsKnownNonInpcType(prop.Type.ToString()))
                {
                    nonSignalMembers ??= new List<string>(4);
                    nonSignalMembers.Add(memberName);
                }
            }
        }

        if ((signalMembers is null || signalMembers.Count == 0) &&
            (nonSignalMembers is null || nonSignalMembers.Count == 0))
        {
            return null;
        }

        var ns = ExtractNamespace(typeDecl.Parent);
        var typeParamCount = typeDecl.TypeParameterList?.Parameters.Count ?? 0;

        return new WowUiCodeBehindEntry(
            ns,
            typeName,
            typeParamCount,
            signalMembers is null ? EquatableArray<string>.Empty : CopySortedUniqueStrings(signalMembers),
            nonSignalMembers is null ? EquatableArray<string>.Empty : CopySortedUniqueStrings(nonSignalMembers));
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
                parts ??= new List<string>(2);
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
        WowUiBuildOptions buildOptions,
        WowUiHeaderIndex headerIndex,
        WowUiStyleIndex styleIndex,
        WowUiSvgIndex svgIndex,
        WowUiCodeBehindIndex codeBehindIndex)
    {
        var selfNormalized = WowUiPathResolver.NormalizePath(input.FilePath);
        var selfHeader = headerIndex.FindByPath(input.FilePath, selfNormalized) ?? ExtractExportHeader(input);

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
                seenCompTargets ??= new HashSet<string>(StringComparer.Ordinal);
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

                compImports ??= new List<WowUiResolvedComponentImport>(4);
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
                seenStyleTargets ??= new HashSet<string>(StringComparer.Ordinal);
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

                styleImports ??= new List<WowUiResolvedStyleImport>(4);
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
                seenSvgTargets ??= new HashSet<string>(StringComparer.Ordinal);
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

                svgImports ??= new List<WowUiResolvedSvgImport>(4);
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

        // 3. Slice ONLY code-behind members matching THIS component's (Namespace, ComponentName, TypeParamCount)
        var codeBehindMatch = codeBehindIndex.Find(selfHeader.Namespace, selfHeader.ComponentName, selfHeader.TypeParamCount);
        var codeBehindSignals = codeBehindMatch?.SignalMemberNames ?? EquatableArray<string>.Empty;
        var codeBehindValueRoots = codeBehindMatch?.NonSignalMemberNames ?? EquatableArray<string>.Empty;

        return new WowUiScopedCompileInput(
            filePath: input.FilePath,
            sourceText: input.SourceText,
            buildOptions: buildOptions,
            duplicateExportCollision: duplicateCollision,
            isSecondaryDuplicateExport: isSecondaryDuplicate,
            resolvedComponentImports: compImports is null
                ? EquatableArray<WowUiResolvedComponentImport>.Empty
                : new EquatableArray<WowUiResolvedComponentImport>(compImports.ToArray()),
            importedStyles: styleImports is null
                ? EquatableArray<WowUiResolvedStyleImport>.Empty
                : new EquatableArray<WowUiResolvedStyleImport>(styleImports.ToArray()),
            resolvedSvgImports: svgImports is null
                ? EquatableArray<WowUiResolvedSvgImport>.Empty
                : new EquatableArray<WowUiResolvedSvgImport>(svgImports.ToArray()),
            codeBehindSignals: codeBehindSignals,
            codeBehindValueRoots: codeBehindValueRoots);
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
            if (imp.Kind != WowImportKind.ComponentFile && imp.Kind != WowImportKind.SvgFile)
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

            seenPathImportAliases ??= new Dictionary<string, string>(StringComparer.Ordinal);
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

            resolvedPathImportTypes ??= new Dictionary<string, string>(StringComparer.Ordinal);
            resolvedPathImportExportNames ??= new Dictionary<string, string>(StringComparer.Ordinal);
            resolvedPathImportTypes[imp.Target] = targetFullName;
            resolvedPathImportExportNames[imp.Target] = exportName;

            if (resolvedComponent is not null && !resolvedComponent.TargetHasHeaderErrors && !resolvedComponent.TargetHasBaseType)
            {
                slotInfoByTag ??= new Dictionary<string, ImportedComponentSlotInfo>(StringComparer.Ordinal);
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
        var emitOptions = new WowUiEmitOptions
        {
            CompilationMode = scopedInput.BuildOptions.ModeName,
            ResolvedPathImportTypes = resolvedPathImportTypes,
            ResolvedPathImportExportNames = resolvedPathImportExportNames,
            ExternalDeclaredSignals = scopedInput.CodeBehindSignals.Length == 0 ? null : scopedInput.CodeBehindSignals.AsArray(),
            ExternalValueRoots = scopedInput.CodeBehindValueRoots.Length == 0 ? null : scopedInput.CodeBehindValueRoots.AsArray()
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
            externalFileLengths = new Dictionary<string, int>(StringComparer.Ordinal);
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
            diagItems = Array.Empty<WowUiDiagnosticItem>();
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
                else if (externalFileLengths is not null && externalFileLengths.TryGetValue(diagFilePath, out var extLen))
                {
                    maxLen = extLen;
                }
                else
                {
                    maxLen = Math.Max(0, d.StartOffset) + Math.Max(0, d.Length);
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
                        referencedOriginalPaths ??= new HashSet<string>(StringComparer.Ordinal);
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
            diagItems = Array.Empty<WowUiDiagnosticItem>();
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

    private readonly struct ImportedComponentSlotInfo
    {
        public string ComponentName { get; }
        public EquatableArray<string> DeclaredSlots { get; }
        public bool HasDefaultSlot { get; }

        public ImportedComponentSlotInfo(string componentName, EquatableArray<string> declaredSlots, bool hasDefaultSlot)
        {
            ComponentName = componentName;
            DeclaredSlots = declaredSlots;
            HasDefaultSlot = hasDefaultSlot;
        }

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

    private sealed class ScopedExternalFileResolver : IWowUiExternalFileResolver
    {
        private readonly WowUiScopedCompileInput _scopedInput;

        public ScopedExternalFileResolver(WowUiScopedCompileInput scopedInput)
        {
            _scopedInput = scopedInput;
        }

        public string? ProjectRoot
            => string.IsNullOrEmpty(_scopedInput.BuildOptions.ProjectDir)
                ? null
                : _scopedInput.BuildOptions.ProjectDir;

        public WowPathResolutionResult ResolvePath(string importingFilePath, string relativeImportPath)
        {
            var comp = _scopedInput.FindResolvedComponentImport(relativeImportPath);
            if (comp is not null)
            {
                return new WowPathResolutionResult(comp.Status, comp.NormalizedPath, comp.ActualPath, comp.ErrorMessage);
            }

            var style = _scopedInput.FindResolvedStyleImport(relativeImportPath);
            if (style is not null)
            {
                return new WowPathResolutionResult(style.Status, style.NormalizedPath, style.ActualPath, style.ErrorMessage);
            }

            var svg = _scopedInput.FindResolvedSvgImport(relativeImportPath);
            if (svg is not null)
            {
                return new WowPathResolutionResult(svg.Status, svg.NormalizedPath, svg.ActualPath, svg.ErrorMessage);
            }

            return new WowPathResolutionResult(
                WowPathResolutionStatus.NotFound,
                WowUiPathResolver.NormalizePath(relativeImportPath),
                errorMessage: $"Imported file '{relativeImportPath}' was not found or is not declared in project inputs.");
        }

        public bool TryGetFileText(string normalizedPath, out string text)
        {
            var styles = _scopedInput.ImportedStyles;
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

    private readonly struct EquatableArray<T> : IEquatable<EquatableArray<T>>
        where T : IEquatable<T>
    {
        public static readonly EquatableArray<T> Empty = new EquatableArray<T>(Array.Empty<T>());

        private readonly T[]? _items;

        public EquatableArray(T[]? items)
        {
            _items = items is null || items.Length == 0 ? Array.Empty<T>() : items;
        }

        public int Length => _items?.Length ?? 0;

        public T this[int index] => (_items ?? Array.Empty<T>())[index];

        public T[] AsArray() => _items ?? Array.Empty<T>();

        public bool Equals(EquatableArray<T> other)
        {
            var a = _items ?? Array.Empty<T>();
            var b = other._items ?? Array.Empty<T>();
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
            var a = _items ?? Array.Empty<T>();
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

    private readonly struct WowUiBuildOptions : IEquatable<WowUiBuildOptions>
    {
        public string ModeName { get; }
        public string ProjectDir { get; }

        public WowUiBuildOptions(string modeName, string projectDir)
        {
            ModeName = modeName ?? "Jit";
            ProjectDir = projectDir ?? string.Empty;
        }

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

    private readonly struct WowUiSourceInput : IEquatable<WowUiSourceInput>
    {
        public string FilePath { get; }
        public string SourceText { get; }

        public WowUiSourceInput(string filePath, string sourceText)
        {
            FilePath = filePath ?? string.Empty;
            SourceText = sourceText ?? string.Empty;
        }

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

    private readonly struct WowUiPathImportRef : IEquatable<WowUiPathImportRef>
    {
        public WowImportKind Kind { get; }
        public string Target { get; }
        public string? Alias { get; }

        public WowUiPathImportRef(WowImportKind kind, string target, string? alias)
        {
            Kind = kind;
            Target = target ?? string.Empty;
            Alias = alias;
        }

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

    private sealed class WowUiExportEntry : IEquatable<WowUiExportEntry>
    {
        public string OriginalPath { get; }
        public string NormalizedPath { get; }
        public string Namespace { get; }
        public string ComponentName { get; }
        public int TypeParamCount { get; }
        public bool HasExplicitComponentName { get; }
        public bool HasHeaderErrors { get; }
        public bool HasBaseType { get; }
        public EquatableArray<string> DeclaredSlots { get; }
        public bool HasDefaultSlot { get; }
        public string ParamsSignature { get; }
        public EquatableArray<WowUiPathImportRef> PathImports { get; }

        public WowUiExportEntry(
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
            EquatableArray<WowUiPathImportRef> pathImports)
        {
            OriginalPath = originalPath ?? string.Empty;
            NormalizedPath = normalizedPath ?? string.Empty;
            Namespace = @namespace ?? string.Empty;
            ComponentName = componentName ?? string.Empty;
            TypeParamCount = typeParamCount;
            HasExplicitComponentName = hasExplicitComponentName;
            HasHeaderErrors = hasHeaderErrors;
            HasBaseType = hasBaseType;
            DeclaredSlots = declaredSlots;
            HasDefaultSlot = hasDefaultSlot;
            ParamsSignature = paramsSignature ?? string.Empty;
            PathImports = pathImports;
        }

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
                && PathImports.Equals(other.PathImports);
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
                return hash;
            }
        }
    }

    private sealed class WowUiHeaderIndex : IEquatable<WowUiHeaderIndex>
    {
        public static readonly WowUiHeaderIndex Empty = new WowUiHeaderIndex(EquatableArray<WowUiExportEntry>.Empty, Array.Empty<string>());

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

    private readonly struct WowUiStyleFileInput : IEquatable<WowUiStyleFileInput>
    {
        public string OriginalPath { get; }
        public string NormalizedPath { get; }
        public string SourceText { get; }

        public WowUiStyleFileInput(string originalPath, string normalizedPath, string sourceText)
        {
            OriginalPath = originalPath ?? string.Empty;
            NormalizedPath = normalizedPath ?? string.Empty;
            SourceText = sourceText ?? string.Empty;
        }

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
        public static readonly WowUiStyleIndex Empty = new WowUiStyleIndex(EquatableArray<WowUiStyleFileInput>.Empty, Array.Empty<string>());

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

    private readonly struct WowUiSvgFileInput : IEquatable<WowUiSvgFileInput>
    {
        public string OriginalPath { get; }
        public string NormalizedPath { get; }
        public string SourceText { get; }

        public WowUiSvgFileInput(string originalPath, string normalizedPath, string sourceText)
        {
            OriginalPath = originalPath ?? string.Empty;
            NormalizedPath = normalizedPath ?? string.Empty;
            SourceText = sourceText ?? string.Empty;
        }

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

    private readonly struct WowUiSvgIndexEntry : IEquatable<WowUiSvgIndexEntry>
    {
        public string OriginalPath { get; }
        public string NormalizedPath { get; }

        public WowUiSvgIndexEntry(string originalPath, string normalizedPath)
        {
            OriginalPath = originalPath ?? string.Empty;
            NormalizedPath = normalizedPath ?? string.Empty;
        }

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
        public static readonly WowUiSvgIndex Empty = new WowUiSvgIndex(EquatableArray<WowUiSvgIndexEntry>.Empty, Array.Empty<string>());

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

    private sealed class WowUiReferencedSvgSet : IEquatable<WowUiReferencedSvgSet>
    {
        public static readonly WowUiReferencedSvgSet Empty = new WowUiReferencedSvgSet(EquatableArray<string>.Empty);

        public EquatableArray<string> OriginalPaths { get; }

        public WowUiReferencedSvgSet(EquatableArray<string> originalPaths)
        {
            OriginalPaths = originalPaths;
        }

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

    private sealed class WowUiCodeBehindEntry : IEquatable<WowUiCodeBehindEntry>
    {
        public string Namespace { get; }
        public string TypeName { get; }
        public int TypeParamCount { get; }
        public EquatableArray<string> SignalMemberNames { get; }
        public EquatableArray<string> NonSignalMemberNames { get; }

        public WowUiCodeBehindEntry(
            string @namespace,
            string typeName,
            int typeParamCount,
            EquatableArray<string> signalMemberNames,
            EquatableArray<string> nonSignalMemberNames)
        {
            Namespace = @namespace ?? string.Empty;
            TypeName = typeName ?? string.Empty;
            TypeParamCount = typeParamCount;
            SignalMemberNames = signalMemberNames;
            NonSignalMemberNames = nonSignalMemberNames;
        }

        public bool Equals(WowUiCodeBehindEntry? other)
        {
            if (ReferenceEquals(this, other)) return true;
            if (other is null) return false;
            return string.Equals(Namespace, other.Namespace, StringComparison.Ordinal)
                && string.Equals(TypeName, other.TypeName, StringComparison.Ordinal)
                && TypeParamCount == other.TypeParamCount
                && SignalMemberNames.Equals(other.SignalMemberNames)
                && NonSignalMemberNames.Equals(other.NonSignalMemberNames);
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
                return hash;
            }
        }
    }

    private sealed class WowUiCodeBehindIndex : IEquatable<WowUiCodeBehindIndex>
    {
        public static readonly WowUiCodeBehindIndex Empty = new WowUiCodeBehindIndex(EquatableArray<WowUiCodeBehindEntry>.Empty);

        public EquatableArray<WowUiCodeBehindEntry> Entries { get; }

        private WowUiCodeBehindIndex(EquatableArray<WowUiCodeBehindEntry> entries)
        {
            Entries = entries;
        }

        public static WowUiCodeBehindIndex Create(ImmutableArray<WowUiCodeBehindEntry> items)
        {
            if (items.IsDefaultOrEmpty)
            {
                return Empty;
            }

            var grouped = new Dictionary<(string Namespace, string TypeName, int TypeParamCount), (HashSet<string> Signals, HashSet<string> NonSignals)>();
            for (var i = 0; i < items.Length; i++)
            {
                var item = items[i];
                var key = (item.Namespace, item.TypeName, item.TypeParamCount);
                if (!grouped.TryGetValue(key, out var bucket))
                {
                    bucket = (new HashSet<string>(StringComparer.Ordinal), new HashSet<string>(StringComparer.Ordinal));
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
            }

            var merged = new WowUiCodeBehindEntry[grouped.Count];
            var idx = 0;
            foreach (var kv in grouped)
            {
                var sigs = ToSortedArray(kv.Value.Signals);
                kv.Value.NonSignals.ExceptWith(kv.Value.Signals);
                var nonSigs = ToSortedArray(kv.Value.NonSignals);
                merged[idx++] = new WowUiCodeBehindEntry(
                    kv.Key.Namespace,
                    kv.Key.TypeName,
                    kv.Key.TypeParamCount,
                    new EquatableArray<string>(sigs),
                    new EquatableArray<string>(nonSigs));
            }

            Array.Sort(merged, static (a, b) =>
            {
                var cmp = string.Compare(a.Namespace, b.Namespace, StringComparison.Ordinal);
                if (cmp != 0) return cmp;
                cmp = string.Compare(a.TypeName, b.TypeName, StringComparison.Ordinal);
                return cmp != 0 ? cmp : a.TypeParamCount.CompareTo(b.TypeParamCount);
            });

            return new WowUiCodeBehindIndex(new EquatableArray<WowUiCodeBehindEntry>(merged));
        }

        public WowUiCodeBehindEntry? Find(string ns, string typeName, int typeParamCount)
        {
            for (var i = 0; i < Entries.Length; i++)
            {
                var e = Entries[i];
                if (e.TypeParamCount == typeParamCount &&
                    string.Equals(e.TypeName, typeName, StringComparison.Ordinal) &&
                    string.Equals(e.Namespace, ns, StringComparison.Ordinal))
                {
                    return e;
                }
            }
            return null;
        }

        private static string[] ToSortedArray(HashSet<string> set)
        {
            if (set.Count == 0)
            {
                return Array.Empty<string>();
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

    private sealed class WowUiResolvedComponentImport : IEquatable<WowUiResolvedComponentImport>
    {
        public string ImportTarget { get; }
        public WowPathResolutionStatus Status { get; }
        public string NormalizedPath { get; }
        public string? ActualPath { get; }
        public string? ErrorMessage { get; }
        public string? TargetNamespace { get; }
        public string? TargetComponentName { get; }
        public int TargetTypeParamCount { get; }
        public bool TargetHasHeaderErrors { get; }
        public bool TargetHasBaseType { get; }
        public EquatableArray<string> TargetDeclaredSlots { get; }
        public bool TargetHasDefaultSlot { get; }

        public bool IsSuccess => Status == WowPathResolutionStatus.Ok;

        public WowUiResolvedComponentImport(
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
            bool targetHasDefaultSlot)
        {
            ImportTarget = importTarget ?? string.Empty;
            Status = status;
            NormalizedPath = normalizedPath ?? string.Empty;
            ActualPath = actualPath;
            ErrorMessage = errorMessage;
            TargetNamespace = targetNamespace;
            TargetComponentName = targetComponentName;
            TargetTypeParamCount = targetTypeParamCount;
            TargetHasHeaderErrors = targetHasHeaderErrors;
            TargetHasBaseType = targetHasBaseType;
            TargetDeclaredSlots = targetDeclaredSlots;
            TargetHasDefaultSlot = targetHasDefaultSlot;
        }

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

    private sealed class WowUiResolvedStyleImport : IEquatable<WowUiResolvedStyleImport>
    {
        public string ImportTarget { get; }
        public WowPathResolutionStatus Status { get; }
        public string NormalizedPath { get; }
        public string? ActualPath { get; }
        public string? ErrorMessage { get; }
        public string? SourceText { get; }

        public WowUiResolvedStyleImport(
            string importTarget,
            WowPathResolutionStatus status,
            string normalizedPath,
            string? actualPath,
            string? errorMessage,
            string? sourceText)
        {
            ImportTarget = importTarget ?? string.Empty;
            Status = status;
            NormalizedPath = normalizedPath ?? string.Empty;
            ActualPath = actualPath;
            ErrorMessage = errorMessage;
            SourceText = sourceText;
        }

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

    private sealed class WowUiResolvedSvgImport : IEquatable<WowUiResolvedSvgImport>
    {
        public string ImportTarget { get; }
        public WowPathResolutionStatus Status { get; }
        public string NormalizedPath { get; }
        public string? ActualPath { get; }
        public string? ErrorMessage { get; }
        public string? ExportName { get; }
        public string? GeneratedClassName { get; }

        public bool IsSuccess => Status == WowPathResolutionStatus.Ok;

        public WowUiResolvedSvgImport(
            string importTarget,
            WowPathResolutionStatus status,
            string normalizedPath,
            string? actualPath,
            string? errorMessage,
            string? exportName,
            string? generatedClassName)
        {
            ImportTarget = importTarget ?? string.Empty;
            Status = status;
            NormalizedPath = normalizedPath ?? string.Empty;
            ActualPath = actualPath;
            ErrorMessage = errorMessage;
            ExportName = exportName;
            GeneratedClassName = generatedClassName;
        }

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

    private sealed class WowUiScopedCompileInput : IEquatable<WowUiScopedCompileInput>
    {
        public string FilePath { get; }
        public string SourceText { get; }
        public WowUiBuildOptions BuildOptions { get; }
        public string? DuplicateExportCollision { get; }
        public bool IsSecondaryDuplicateExport { get; }
        public EquatableArray<WowUiResolvedComponentImport> ResolvedComponentImports { get; }
        public EquatableArray<WowUiResolvedStyleImport> ImportedStyles { get; }
        public EquatableArray<WowUiResolvedSvgImport> ResolvedSvgImports { get; }
        public EquatableArray<string> CodeBehindSignals { get; }
        public EquatableArray<string> CodeBehindValueRoots { get; }

        public WowUiScopedCompileInput(
            string filePath,
            string sourceText,
            WowUiBuildOptions buildOptions,
            string? duplicateExportCollision,
            bool isSecondaryDuplicateExport,
            EquatableArray<WowUiResolvedComponentImport> resolvedComponentImports,
            EquatableArray<WowUiResolvedStyleImport> importedStyles,
            EquatableArray<WowUiResolvedSvgImport> resolvedSvgImports,
            EquatableArray<string> codeBehindSignals,
            EquatableArray<string> codeBehindValueRoots)
        {
            FilePath = filePath ?? string.Empty;
            SourceText = sourceText ?? string.Empty;
            BuildOptions = buildOptions;
            DuplicateExportCollision = duplicateExportCollision;
            IsSecondaryDuplicateExport = isSecondaryDuplicateExport;
            ResolvedComponentImports = resolvedComponentImports;
            ImportedStyles = importedStyles;
            ResolvedSvgImports = resolvedSvgImports;
            CodeBehindSignals = codeBehindSignals;
            CodeBehindValueRoots = codeBehindValueRoots;
        }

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
                && CodeBehindValueRoots.Equals(other.CodeBehindValueRoots);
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
                return hash;
            }
        }
    }

    private readonly struct WowUiDiagnosticItem : IEquatable<WowUiDiagnosticItem>
    {
        public string Code { get; }
        public string Message { get; }
        public WowDiagnosticSeverity Severity { get; }
        public string FilePath { get; }
        public int StartOffset { get; }
        public int Length { get; }
        public int Line { get; }
        public int Column { get; }
        public int EndLine { get; }
        public int EndColumn { get; }

        public WowUiDiagnosticItem(
            string code,
            string message,
            WowDiagnosticSeverity severity,
            string filePath,
            int startOffset,
            int length,
            int line,
            int column,
            int endLine,
            int endColumn)
        {
            Code = code ?? string.Empty;
            Message = message ?? string.Empty;
            Severity = severity;
            FilePath = filePath ?? string.Empty;
            StartOffset = startOffset;
            Length = length;
            Line = line;
            Column = column;
            EndLine = endLine;
            EndColumn = endColumn;
        }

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

    private sealed class WowUiEmittedOutput : IEquatable<WowUiEmittedOutput>
    {
        public string FilePath { get; }
        public string HintName { get; }
        public string? GeneratedCode { get; }
        public EquatableArray<WowUiDiagnosticItem> Diagnostics { get; }

        public WowUiEmittedOutput(
            string filePath,
            string hintName,
            string? generatedCode,
            EquatableArray<WowUiDiagnosticItem> diagnostics)
        {
            FilePath = filePath;
            HintName = hintName;
            GeneratedCode = generatedCode;
            Diagnostics = diagnostics;
        }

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
