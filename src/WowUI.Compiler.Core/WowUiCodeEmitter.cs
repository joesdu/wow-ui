using System.Globalization;
using System.Text;

namespace WowUI.Compiler.Core;

/// <summary>
/// Optional compilation context supplied by <c>WowUI.Compiler</c> or <c>WowUI.LanguageServer</c>
/// when emitting C# code for a <see cref="WowUiDocument"/>.
/// </summary>
public sealed class WowUiEmitOptions
{
    private bool? _emitDeclarationLineDirectives;

    /// <summary>Optional compilation mode comment (<c>Jit</c>, <c>TrimmedJit</c>, or <c>Aot</c>).</summary>
    public string? CompilationMode { get; set; }

    /// <summary>
    /// Maps quoted component <c>@import</c> target paths (e.g. <c>./components/PageShell.wowui</c>)
    /// to their resolved fully qualified C# type name (e.g. <c>Market.Pages.Owner.Components.PageShell</c>).
    /// </summary>
    public IReadOnlyDictionary<string, string>? ResolvedPathImportTypes { get; set; }

    /// <summary>
    /// Maps quoted component <c>@import</c> target paths to the imported component's exported simple type name
    /// (e.g. <c>PageShell</c>).
    /// </summary>
    public IReadOnlyDictionary<string, string>? ResolvedPathImportExportNames { get; set; }

    /// <summary>Writable <c>Signal&lt;T&gt;</c> field or property names declared in partial C# code-behind files (<c>.wowui.cs</c>).</summary>
    public IReadOnlyCollection<string>? ExternalDeclaredSignals { get; set; }

    /// <summary>Non-Signal ViewModel/object member names declared in partial C# code-behind files for INPC observation.</summary>
    public IReadOnlyCollection<string>? ExternalValueRoots { get; set; }

    /// <summary>
    /// When true, emits <c>.FromSource(file, line)</c> origin metadata on every CSS rule even for single-inline components.
    /// Components with external stylesheet sources always emit <c>.FromSource(file, line)</c>.
    /// </summary>
    public bool EmitStyleOrigins { get; set; }

    /// <summary>
    /// Controls whether enhanced <c>#line</c> directives are emitted for the component class and parameter declarations.
    /// When not explicitly assigned, defaults to <c>true</c> for <see cref="WowComponentSyntaxKind.ComponentDeclaration"/>
    /// and <c>false</c> for <see cref="WowComponentSyntaxKind.LegacyThreeSection"/>.
    /// </summary>
    public bool EmitDeclarationLineDirectives
    {
        get => _emitDeclarationLineDirectives ?? false;
        set => _emitDeclarationLineDirectives = value;
    }

    /// <summary>
    /// When <see langword="true"/>, implements <c>WowUI.Core.IDevToolsInspectableComponent</c> on the generated component
    /// partial class for zero-reflection F12 DevTools property inspection and live editing. Defaults to <see langword="false"/>.
    /// </summary>
    public bool EmitDevToolsMetadata { get; set; }

    /// <summary>
    /// Optional lookup mapping simple enum names (e.g. <c>"AntButtonType"</c>) and namespace-qualified enum names
    /// (e.g. <c>"WowUI.AntDesign.AntButtonType"</c>) to their ordered enum member names.
    /// </summary>
    public IReadOnlyDictionary<string, string[]>? KnownEnumTypes { get; set; }

    /// <summary>
    /// Optional lookup mapping enum keys in <see cref="KnownEnumTypes"/> to a <c>global::</c>-qualified C# enum type expression.
    /// </summary>
    public IReadOnlyDictionary<string, string>? KnownEnumQualifiedNames { get; set; }

    /// <summary>
    /// Optional public properties and <c>Signal&lt;T&gt;</c> members extracted from partial C# code-behind files (<c>.wowui.cs</c>)
    /// to expose when <see cref="EmitDevToolsMetadata"/> is <see langword="true"/>.
    /// </summary>
    public IReadOnlyList<WowUiExternalInspectableMember>? ExternalInspectableMembers { get; set; }

    internal bool ShouldEmitDeclarationLineDirectives(WowUiDocument doc)
        => _emitDeclarationLineDirectives ?? (doc.SyntaxKind == WowComponentSyntaxKind.ComponentDeclaration);
}

/// <summary>
/// Describes an inspectable public property or <c>Signal&lt;T&gt;</c> member declared in a partial C# code-behind file (<c>.wowui.cs</c>).
/// </summary>
/// <remarks>Initializes a new <see cref="WowUiExternalInspectableMember"/> descriptor.</remarks>
public sealed class WowUiExternalInspectableMember(
    string name,
    string typeName,
    bool isSignal = false,
    string? sourceFile = null,
    int sourceLine = 0)
{
    /// <summary>Member identifier name.</summary>
    public string Name { get; } = name ?? string.Empty;

    /// <summary>Declared C# type syntax text.</summary>
    public string TypeName { get; } = typeName ?? string.Empty;

    /// <summary>True when the member is a <c>Signal&lt;T&gt;</c> field or property rather than a direct value property.</summary>
    public bool IsSignal { get; } = isSignal;

    /// <summary>Optional originating C# file path.</summary>
    public string? SourceFile { get; } = sourceFile;

    /// <summary>1-based line number in <see cref="SourceFile"/>, or <c>0</c> when unknown.</summary>
    public int SourceLine { get; } = sourceLine;
}

/// <summary>
/// Deterministic C# partial-class code emitter shared by <c>WowUI.Compiler</c> (Roslyn source generator)
/// and snapshot tests. Emits 100% reflection-free, Native AOT compatible C# with LF line endings.
/// </summary>
public static class WowUiCodeEmitter
{
    private static readonly char[] SpaceSeparator = { ' ' };

    public static string EmitComponentCode(WowUiDocument doc)
        => EmitComponentCode(doc, (WowUiEmitOptions?)null);

    public static string EmitComponentCode(WowUiDocument doc, string? compilationMode)
        => EmitComponentCode(
            doc,
            compilationMode is null ? null : new WowUiEmitOptions { CompilationMode = compilationMode });

    /// <summary>
    /// Emits complete deterministic C# partial-class source code for <paramref name="doc"/> using optional
    /// cross-file import resolutions, code-behind signal metadata, and source-origin settings.
    /// </summary>
    public static string EmitComponentCode(WowUiDocument doc, WowUiEmitOptions? options)
    {
#if NET6_0_OR_GREATER
        ArgumentNullException.ThrowIfNull(doc);
#else
        if (doc is null) throw new ArgumentNullException(nameof(doc));
#endif
        if (doc.TemplateRoot is null) throw new InvalidOperationException("Cannot emit component code without a parsed <template> root.");

        var sb = new StringBuilder(2048);
        var compilationMode = options?.CompilationMode;
        var emitDeclLines = options != null
            ? options.ShouldEmitDeclarationLineDirectives(doc)
            : doc.SyntaxKind == WowComponentSyntaxKind.ComponentDeclaration;
        var emitStyleOrigins = HasExternalStyleSource(doc) || (options?.EmitStyleOrigins == true);

        EmitHeaderAndUsings(sb, doc, options, compilationMode);

        var hasBaseType = !string.IsNullOrWhiteSpace(doc.BaseType);
        var hasTypeParams = doc.TypeParams.Count > 0;
        var emitHooks = hasBaseType || hasTypeParams || doc.CodeBehindHooks;
        var baseTypeName = hasBaseType ? doc.BaseType!.Trim() : "WowComponent";
        var tokenType = string.IsNullOrWhiteSpace(doc.StyleTokenType) ? "AliasToken" : doc.StyleTokenType!.Trim();
        var styleKeyExpr = hasTypeParams ? $"{doc.ComponentName}Styles.StyleKey" : "StyleKey";
        var genStylesExpr = hasTypeParams ? $"{doc.ComponentName}Styles.GenerateStyles" : "GenerateStyles";
        var builderScopeExpr = doc.StyleScoped ? $"{styleKeyExpr}.ScopeId" : "(ushort)0";
        var extendedLayoutRules = CssPropertyCatalog.RequiresExtendedLayout(doc.CssRules)
            ? CollectExtendedLayoutRules(doc)
            : null;
        var hasExtendedLayout = extendedLayoutRules != null && extendedLayoutRules.Count > 0;
        var hasDynamicExtendedLayout = HasDynamicExtendedLayoutRules(extendedLayoutRules);
        var extSelectorInfo = AnalyzeExtendedLayoutSelectors(extendedLayoutRules);
        var hasInlineExtLayout = HasInlineExtLayoutBindings(doc.TemplateRootNodes);
        var extLayoutRefreshMethod = hasInlineExtLayout ? "__RefreshExtendedLayout" : "ApplyExtendedLayoutTree";

        var styleKeyName = !string.IsNullOrWhiteSpace(doc.StyleKeyName)
            ? doc.StyleKeyName!.Trim()
            : $"{doc.Namespace}.{doc.ComponentName}";

        if (hasTypeParams)
        {
            sb.Append("public static partial class ").Append(doc.ComponentName).Append("Styles\n");
            sb.Append("{\n");
            sb.Append("    public static readonly ComponentStyleKey StyleKey = ComponentStyleKey.Register(\"")
              .Append(EscapeString(styleKeyName)).Append("\");\n\n");
            sb.Append("    public static ResolvedStyleSheet GenerateStyles(in ").Append(tokenType).Append(" token)\n");
            sb.Append("    {\n");
            sb.Append("        var css = new StyleSheetBuilder(").Append(doc.StyleScoped ? "StyleKey.ScopeId" : "(ushort)0").Append(");\n");
            foreach (var kf in doc.Keyframes)
            {
                EmitKeyframeRegistration(sb, kf);
            }
            foreach (var rule in doc.CssRules)
            {
                if (rule.Declarations.Count == 0) continue;
                EmitCssRule(sb, doc.FilePath, rule, emitStyleOrigins);
            }
            AppendLf(sb, "        return css.Build();");
            AppendLf(sb, "    }");
            AppendLf(sb, "}");
            sb.Append('\n');
        }

        // Components owning the built-in ApplyTheme(arena, theme, cache) overload expose it through IThemeableComponent
        // so application hosts can theme any root component without reflection.
        var baseListName = !hasBaseType && GetBuiltInThemeTokenExpr(tokenType) != null
            ? baseTypeName + ", global::WowUI.Style.IThemeableComponent"
            : baseTypeName;
        if (options?.EmitDevToolsMetadata == true)
        {
            baseListName += ", global::WowUI.Core.IDevToolsInspectableComponent";
        }
        if (doc.LiveActivity != null && !hasTypeParams)
        {
            baseListName += ", global::WowUI.Core.IWowLiveActivityComponent";
        }
        EmitClassDeclarationHeader(sb, doc, baseListName, hasTypeParams, emitDeclLines, emitSlotMetadata: true);
        sb.Append("{\n");
        if (!hasTypeParams)
        {
            sb.Append("    public static readonly ComponentStyleKey StyleKey = ComponentStyleKey.Register(\"")
              .Append(EscapeString(styleKeyName)).Append("\");\n");
        }

        // Emit @param / @component parameters backed by lazy mount-scoped Signal<T> so reactive parent prop updates automatically update child UI
        EmitParameterProperties(sb, doc, emitDeclLines);
        sb.Append('\n');

        // Emit <script> / @component C# member block with #line mapping back to .wowui file
        if (!string.IsNullOrWhiteSpace(doc.ScriptCode))
        {
            sb.Append("    #line ").Append(doc.ScriptStartLine).Append(" \"").Append(EscapePath(doc.FilePath)).Append("\"\n");
            sb.Append(NormalizeLf(doc.ScriptCode)).Append('\n');
            AppendLf(sb, "    #line default");
            sb.Append('\n');
        }

        // Emit compiled Token-CSS StyleSheet factory honouring <style token="X"> (external + inline sources)
        if (!hasTypeParams)
        {
            sb.Append("    public static ResolvedStyleSheet GenerateStyles(in ").Append(tokenType).Append(" token)\n");
            sb.Append("    {\n");
            sb.Append("        var css = new StyleSheetBuilder(").Append(builderScopeExpr).Append(");\n");
            foreach (var kf in doc.Keyframes)
            {
                EmitKeyframeRegistration(sb, kf);
            }
            foreach (var rule in doc.CssRules)
            {
                if (rule.Declarations.Count == 0) continue;
                EmitCssRule(sb, doc.FilePath, rule, emitStyleOrigins);
            }
            AppendLf(sb, "        return css.Build();");
            AppendLf(sb, "    }");
            sb.Append('\n');
        }

        if (hasExtendedLayout)
        {
            EmitExtendedLayoutSupport(sb, doc, tokenType, extendedLayoutRules!, styleKeyExpr, hasInlineExtLayout);
        }

        if (hasBaseType)
        {
            sb.Append("    private ResolvedStyleSheet? RegisterGeneratedStyleSheet(NodeArena arena, in ResolvedTheme theme, in ")
              .Append(tokenType).Append(" token, StyleSheetCache cache, uint componentTokenHash = 0u)\n");
            AppendLf(sb, "    {");
            sb.Append("        var handle = cache.GetOrCreate(theme, ").Append(styleKeyExpr)
              .Append(", in token, componentTokenHash, ").Append(genStylesExpr).Append(");\n");
            AppendLf(sb, "        if (cache.TryGetSheet(handle, out var sheet) && sheet is not null)");
            AppendLf(sb, "        {");
            if (doc.StyleScoped)
            {
                AppendLf(sb, "            StyleResolver.RegisterScopedStyleSheet(arena, sheet);");
            }
            else
            {
                AppendLf(sb, "            ApplySheetRecursive(arena, RootNode, sheet);");
            }
            if (hasExtendedLayout)
            {
                AppendLf(sb, "            __lastExtToken = token;");
                AppendLf(sb, "            __hasExtToken = true;");
                sb.Append("            ").Append(extLayoutRefreshMethod).Append("(arena, RootNode, in token);\n");
            }
            AppendLf(sb, "            return sheet;");
            AppendLf(sb, "        }");
            AppendLf(sb, "        return null;");
            AppendLf(sb, "    }");
            sb.Append('\n');
        }
        else
        {
            // Emit ActiveStyleSheet and strongly-typed ApplyTheme overloads
            AppendLf(sb, "    public ResolvedStyleSheet? ActiveStyleSheet { get; private set; }");
            sb.Append('\n');

            var builtInThemeExpr = GetBuiltInThemeTokenExpr(tokenType);
            if (builtInThemeExpr != null)
            {
                AppendLf(sb, "    public void ApplyTheme(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache)");
                AppendLf(sb, "    {");
                sb.Append("        var token = ").Append(builtInThemeExpr).Append(";\n");
                AppendLf(sb, "        ApplyTheme(arena, in theme, in token, cache, 0u);");
                AppendLf(sb, "        global::WowUI.Style.ThemeAmbient.CascadeChildren(this, arena, in theme, cache);");
                AppendLf(sb, "    }");
                sb.Append('\n');
            }

            sb.Append("    public void ApplyTheme(NodeArena arena, in ResolvedTheme theme, in ")
              .Append(tokenType).Append(" token, StyleSheetCache cache, uint componentTokenHash = 0u)\n");
            AppendLf(sb, "    {");
            sb.Append("        var handle = cache.GetOrCreate(theme, ").Append(styleKeyExpr)
              .Append(", in token, componentTokenHash, ").Append(genStylesExpr).Append(");\n");
            AppendLf(sb, "        if (cache.TryGetSheet(handle, out var sheet) && sheet is not null)");
            AppendLf(sb, "        {");
            AppendLf(sb, "            ActiveStyleSheet = sheet;");
            if (doc.StyleScoped)
            {
                AppendLf(sb, "            StyleResolver.RegisterScopedStyleSheet(arena, sheet);");
                AppendLf(sb, "            StyleResolver.ResolveTree(arena, RootNode);");
            }
            else
            {
                AppendLf(sb, "            ApplySheetRecursive(arena, RootNode, sheet);");
            }
            if (hasExtendedLayout)
            {
                AppendLf(sb, "            __lastExtToken = token;");
                AppendLf(sb, "            __hasExtToken = true;");
                sb.Append("            ").Append(extLayoutRefreshMethod).Append("(arena, RootNode, in token);\n");
            }
            AppendLf(sb, "        }");
            AppendLf(sb, "    }");
            sb.Append('\n');
        }

        AppendLf(sb, "    private static void ApplySheetRecursive(NodeArena arena, NodeId node, ResolvedStyleSheet sheet)");
        AppendLf(sb, "    {");
        AppendLf(sb, "        StyleResolver.ApplyStyleTree(arena, node, sheet);");
        AppendLf(sb, "    }");
        sb.Append('\n');

        if (emitHooks)
        {
            AppendLf(sb, "    partial void OnBuilding(ref ComponentMountContext ctx, ref global::WowUI.Core.DisposableBag disposables);");
            AppendLf(sb, "    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref global::WowUI.Core.DisposableBag disposables);");
            sb.Append('\n');
        }

        AppendLf(sb, "    protected override NodeId Build(ref ComponentMountContext ctx, ref global::WowUI.Core.DisposableBag disposables)");
        AppendLf(sb, "    {");
        foreach (var p in doc.Params)
        {
            var backingField = $"__p_{p.PropertyName}";
            var sigField = $"__sig_{p.PropertyName}";
            sb.Append("        ").Append(sigField).Append(" = new Signal<").Append(p.TypeName).Append(">(").Append(backingField).Append(");\n");
            sb.Append("        disposables.Add(new ActionDisposable(() => ").Append(sigField).Append(" = null));\n");
        }
        var declaredSignals = CollectDeclaredSignalNames(doc);
        if (options?.ExternalDeclaredSignals is not null)
        {
            foreach (var sig in options.ExternalDeclaredSignals)
            {
                if (!string.IsNullOrWhiteSpace(sig))
                {
                    declaredSignals.Add(sig.Trim());
                }
            }
        }
        var declaredValueRoots = CollectDeclaredValueRoots(doc, declaredSignals);
        if (options?.ExternalValueRoots is not null)
        {
            foreach (var root in options.ExternalValueRoots)
            {
                if (!string.IsNullOrWhiteSpace(root))
                {
                    var trimmed = root.Trim();
                    if (!declaredSignals.Contains(trimmed))
                    {
                        declaredValueRoots.Add(trimmed);
                    }
                }
            }
        }
        var emitCtx = new EmitContext(doc.FilePath, declaredSignals, declaredValueRoots, hasExtendedLayout, hasInlineExtLayout, extSelectorInfo, styleKeyExpr);
        if (hasExtendedLayout)
        {
            if (hasInlineExtLayout)
            {
                AppendLf(sb, "        disposables.Add(new ActionDisposable(() => { __hasExtToken = false; __lastExtToken = default!; __inlineExt?.Clear(); }));");
            }
            else
            {
                AppendLf(sb, "        disposables.Add(new ActionDisposable(() => { __hasExtToken = false; __lastExtToken = default!; }));");
            }
            if (hasDynamicExtendedLayout)
            {
                sb.Append("        { var __respArena = ctx.Arena; disposables.Add(StyleResolver.RegisterResponsiveLayoutCallback(__respArena, () => { if (__hasExtToken && !RootNode.IsNone && __respArena.IsAlive(RootNode)) ").Append(extLayoutRefreshMethod).Append("(__respArena, RootNode, in __lastExtToken); })); }\n");
            }
        }
        else if (hasInlineExtLayout)
        {
            AppendLf(sb, "        disposables.Add(new ActionDisposable(() => { __inlineExt?.Clear(); }));");
        }
        if (emitHooks)
        {
            AppendLf(sb, "        OnBuilding(ref ctx, ref disposables);");
        }
        var rootScope = new EmitScope("ctx", "disposables", parentVar: null, insertBeforeVar: null, isDirectSlotChild: false, inDynamicScope: false, indent: "        ");
        var rootVar = EmitTemplateElement(sb, emitCtx, rootScope, doc.TemplateRoot);
        if (emitHooks)
        {
            sb.Append("        OnBuilt(ref ctx, ").Append(rootVar).Append(", ref disposables);\n");
        }
        sb.Append("        return ").Append(rootVar).Append(";\n");
        AppendLf(sb, "    }");

        EmitRuntimeHelpers(sb, emitCtx);

        if (options?.EmitDevToolsMetadata == true)
        {
            EmitDevToolsInspectionMembers(sb, doc, options);
        }
        if (doc.LiveActivity != null && !hasTypeParams)
        {
            WowUiLiveActivitySwiftEmitter.EmitCSharpLiveActivityMembers(sb, doc);
        }

        AppendLf(sb, "}");

        return sb.ToString();
    }

    /// <summary>
    /// Emits a design-time fallback partial-class skeleton with the exact same public type, generic signature,
    /// <c>@inherits</c> base type, resolved imports, parameter properties, and script members as
    /// <see cref="EmitComponentCode(WowUiDocument, WowUiEmitOptions?)"/> when the view body is incomplete.
    /// </summary>
    public static string EmitFallbackSkeleton(WowUiDocument doc, WowUiEmitOptions? options = null)
    {
#if NET6_0_OR_GREATER
        ArgumentNullException.ThrowIfNull(doc);
#else
        if (doc is null) throw new ArgumentNullException(nameof(doc));
#endif

        var sb = new StringBuilder(1024);
        var compilationMode = options?.CompilationMode;
        var emitDeclLines = options != null
            ? options.ShouldEmitDeclarationLineDirectives(doc)
            : doc.SyntaxKind == WowComponentSyntaxKind.ComponentDeclaration;

        EmitHeaderAndUsings(sb, doc, options, compilationMode);

        var hasBaseType = !string.IsNullOrWhiteSpace(doc.BaseType);
        var hasTypeParams = doc.TypeParams.Count > 0;
        var emitHooks = hasBaseType || hasTypeParams || doc.CodeBehindHooks;
        var baseTypeName = hasBaseType ? doc.BaseType!.Trim() : "WowComponent";
        var tokenType = string.IsNullOrWhiteSpace(doc.StyleTokenType) ? "AliasToken" : doc.StyleTokenType!.Trim();
        var styleKeyName = !string.IsNullOrWhiteSpace(doc.StyleKeyName)
            ? doc.StyleKeyName!.Trim()
            : $"{doc.Namespace}.{doc.ComponentName}";

        if (hasTypeParams)
        {
            sb.Append("public static partial class ").Append(doc.ComponentName).Append("Styles\n");
            sb.Append("{\n");
            sb.Append("    public static readonly ComponentStyleKey StyleKey = ComponentStyleKey.Register(\"")
              .Append(EscapeString(styleKeyName)).Append("\");\n\n");
            sb.Append("    public static ResolvedStyleSheet GenerateStyles(in ").Append(tokenType)
              .Append(" token) => new StyleSheetBuilder(").Append(doc.StyleScoped ? "StyleKey.ScopeId" : "(ushort)0")
              .Append(").Build();\n");
            AppendLf(sb, "}");
            sb.Append('\n');
        }

        var fallbackBaseListName = options?.EmitDevToolsMetadata == true
            ? baseTypeName + ", global::WowUI.Core.IDevToolsInspectableComponent"
            : baseTypeName;
        if (doc.LiveActivity != null && !hasTypeParams)
        {
            fallbackBaseListName += ", global::WowUI.Core.IWowLiveActivityComponent";
        }
        EmitClassDeclarationHeader(sb, doc, fallbackBaseListName, hasTypeParams, emitDeclLines, emitSlotMetadata: false);
        sb.Append("{\n");
        if (!hasTypeParams)
        {
            sb.Append("    public static readonly ComponentStyleKey StyleKey = ComponentStyleKey.Register(\"")
              .Append(EscapeString(styleKeyName)).Append("\");\n");
        }

        EmitParameterProperties(sb, doc, emitDeclLines);
        sb.Append('\n');

        if (!string.IsNullOrWhiteSpace(doc.ScriptCode))
        {
            sb.Append("    #line ").Append(doc.ScriptStartLine).Append(" \"").Append(EscapePath(doc.FilePath)).Append("\"\n");
            sb.Append(NormalizeLf(doc.ScriptCode)).Append('\n');
            AppendLf(sb, "    #line default");
            sb.Append('\n');
        }

        if (emitHooks)
        {
            AppendLf(sb, "    partial void OnBuilding(ref ComponentMountContext ctx, ref global::WowUI.Core.DisposableBag disposables);");
            AppendLf(sb, "    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref global::WowUI.Core.DisposableBag disposables);");
            sb.Append('\n');
        }

        AppendLf(sb, "    protected override NodeId Build(ref ComponentMountContext ctx, ref global::WowUI.Core.DisposableBag disposables) => NodeId.None;");
        if (options?.EmitDevToolsMetadata == true)
        {
            EmitDevToolsInspectionMembers(sb, doc, options);
        }
        if (doc.LiveActivity != null && !hasTypeParams)
        {
            WowUiLiveActivitySwiftEmitter.EmitCSharpLiveActivityMembers(sb, doc);
        }
        AppendLf(sb, "}");

        return sb.ToString();
    }

    /// <summary>
    /// Emits a zero-reflection, zero-<c>System.Xml</c>, Native AOT compatible <c>WowComponent</c>
    /// for a compile-time parsed <see cref="SvgAssetDocument"/>.
    /// Pre-builds a static shared <c>NodeVectorPathSpec</c> once per application lifetime and exposes
    /// reactive <c>Size</c>, <c>Width</c>, <c>Height</c>, <c>Color</c>, <c>Rotate</c>, <c>ClassName</c>,
    /// and <c>OnClick</c> parameters matching the <c>.wowui</c> component interop contract.
    /// </summary>
    public static string EmitSvgComponentCode(
        SvgAssetDocument svg,
        string @namespace,
        string className,
        string? compilationMode = null)
    {
#if NET6_0_OR_GREATER
        ArgumentNullException.ThrowIfNull(svg);
#else
        if (svg is null) throw new ArgumentNullException(nameof(svg));
#endif

        var effectiveNs = string.IsNullOrWhiteSpace(@namespace) ? "WowUI.Generated" : @namespace.Trim();
        var effectiveClass = string.IsNullOrWhiteSpace(className)
            ? SvgAssetParser.DeriveComponentNameFromFilePath(svg.FilePath)
            : className.Trim();

        var vx = !float.IsNaN(svg.ViewBoxX) && !float.IsInfinity(svg.ViewBoxX) ? svg.ViewBoxX : 0f;
        var vy = !float.IsNaN(svg.ViewBoxY) && !float.IsInfinity(svg.ViewBoxY) ? svg.ViewBoxY : 0f;
        var vw = svg.ViewBoxWidth > 0f && !float.IsNaN(svg.ViewBoxWidth) && !float.IsInfinity(svg.ViewBoxWidth)
            ? svg.ViewBoxWidth
            : 24f;
        var vh = svg.ViewBoxHeight > 0f && !float.IsNaN(svg.ViewBoxHeight) && !float.IsInfinity(svg.ViewBoxHeight)
            ? svg.ViewBoxHeight
            : 24f;

        float defaultSize;
        if (svg.ExplicitWidth.HasValue && svg.ExplicitWidth.Value > 0f
            && svg.ExplicitHeight.HasValue && svg.ExplicitHeight.Value > 0f)
        {
            defaultSize = Math.Max(svg.ExplicitWidth.Value, svg.ExplicitHeight.Value);
        }
        else if (svg.ExplicitWidth.HasValue && svg.ExplicitWidth.Value > 0f)
        {
            defaultSize = svg.ExplicitWidth.Value;
        }
        else if (svg.ExplicitHeight.HasValue && svg.ExplicitHeight.Value > 0f)
        {
            defaultSize = svg.ExplicitHeight.Value;
        }
        else
        {
            defaultSize = Math.Max(vw, vh);
        }

        var sb = new StringBuilder(2048);
        AppendLf(sb, "// <auto-generated />");
        if (!string.IsNullOrEmpty(compilationMode))
        {
            sb.Append("// WowUI Compilation Mode: ").Append(compilationMode).Append('\n');
        }
        AppendLf(sb, "#nullable enable");
        AppendLf(sb, "using System;");
        AppendLf(sb, "using WowUI.Core;");
        AppendLf(sb, "using WowUI.Reactive;");
        AppendLf(sb, "using WowUI.Style;");
        sb.Append('\n');
        sb.Append("namespace ").Append(effectiveNs).Append(";\n\n");

        sb.Append("public sealed partial class ").Append(effectiveClass).Append(" : WowComponent\n");
        AppendLf(sb, "{");
        sb.Append("    public const float IntrinsicWidth = ").Append(FormatFloat(vw)).Append(";\n");
        sb.Append("    public const float IntrinsicHeight = ").Append(FormatFloat(vh)).Append(";\n\n");
        AppendLf(sb, "    public static readonly NodeVectorPathSpec SharedSpec = CreateSpec();");
        sb.Append('\n');
        AppendLf(sb, "    private static NodeVectorPathSpec CreateSpec()");
        AppendLf(sb, "    {");
        if (svg.Layers.Count == 0)
        {
            AppendLf(sb, "        return new NodeVectorPathSpec(Array.Empty<VectorPathLayer>());");
        }
        else
        {
            AppendLf(sb, "        return new NodeVectorPathSpec(");
            for (var i = 0; i < svg.Layers.Count; i++)
            {
                var layer = svg.Layers[i];
                var fillRule = string.Equals(layer.FillRule, "EvenOdd", StringComparison.OrdinalIgnoreCase)
                    ? "EvenOdd"
                    : "NonZero";
                var strokeCap = string.Equals(layer.StrokeCap, "Round", StringComparison.OrdinalIgnoreCase)
                    ? "Round"
                    : string.Equals(layer.StrokeCap, "Square", StringComparison.OrdinalIgnoreCase)
                        ? "Square"
                        : "Butt";
                var strokeJoin = string.Equals(layer.StrokeJoin, "Round", StringComparison.OrdinalIgnoreCase)
                    ? "Round"
                    : string.Equals(layer.StrokeJoin, "Bevel", StringComparison.OrdinalIgnoreCase)
                        ? "Bevel"
                        : "Miter";
                var strokeWidth = !float.IsNaN(layer.StrokeWidth) && !float.IsInfinity(layer.StrokeWidth) && layer.StrokeWidth >= 0f
                    ? layer.StrokeWidth
                    : 0f;
                var opacity = !float.IsNaN(layer.Opacity) && !float.IsInfinity(layer.Opacity)
                    ? (layer.Opacity < 0f ? 0f : (layer.Opacity > 1f ? 1f : layer.Opacity))
                    : 1f;

                AppendLf(sb, "            new VectorPathLayer(");
                sb.Append("                VectorPath.ParseSvg(\"").Append(EscapeString(layer.PathData)).Append("\"),\n");
                sb.Append("                ViewBoxWidth: ").Append(FormatFloat(vw)).Append(",\n");
                sb.Append("                ViewBoxHeight: ").Append(FormatFloat(vh)).Append(",\n");
                sb.Append("                FillRgba: 0x").Append(layer.FillRgba.ToString("X8", CultureInfo.InvariantCulture)).Append("u,\n");
                sb.Append("                UseCurrentColorForFill: ").Append(layer.UseCurrentColorForFill ? "true" : "false").Append(",\n");
                sb.Append("                StrokeRgba: 0x").Append(layer.StrokeRgba.ToString("X8", CultureInfo.InvariantCulture)).Append("u,\n");
                sb.Append("                UseCurrentColorForStroke: ").Append(layer.UseCurrentColorForStroke ? "true" : "false").Append(",\n");
                sb.Append("                StrokeWidth: ").Append(FormatFloat(strokeWidth)).Append(",\n");
                sb.Append("                FillRule: VectorFillRule.").Append(fillRule).Append(",\n");
                sb.Append("                StrokeCap: VectorStrokeCap.").Append(strokeCap).Append(",\n");
                sb.Append("                StrokeJoin: VectorStrokeJoin.").Append(strokeJoin).Append(",\n");
                sb.Append("                Opacity: ").Append(FormatFloat(opacity)).Append(",\n");
                sb.Append("                ViewBoxX: ").Append(FormatFloat(vx)).Append(",\n");
                sb.Append("                ViewBoxY: ").Append(FormatFloat(vy)).Append(')');
                sb.Append(i + 1 < svg.Layers.Count ? ",\n" : ");\n");
            }
        }
        AppendLf(sb, "    }");
        sb.Append('\n');

        EmitSvgParamProperty(sb, "float", "Size", FormatFloat(defaultSize));
        EmitSvgParamProperty(sb, "float?", "Width", defaultExpr: null);
        EmitSvgParamProperty(sb, "float?", "Height", defaultExpr: null);
        EmitSvgParamProperty(sb, "ColorRgba?", "Color", defaultExpr: null);
        EmitSvgParamProperty(sb, "float", "Rotate", defaultExpr: null);
        EmitSvgParamProperty(sb, "string?", "ClassName", defaultExpr: null);
        EmitSvgParamProperty(sb, "Action?", "OnClick", defaultExpr: null);
        sb.Append('\n');

        AppendLf(sb, "    protected override NodeId Build(ref ComponentMountContext ctx, ref global::WowUI.Core.DisposableBag disposables)");
        AppendLf(sb, "    {");
        EmitSvgParamSignalInit(sb, "float", "Size");
        EmitSvgParamSignalInit(sb, "float?", "Width");
        EmitSvgParamSignalInit(sb, "float?", "Height");
        EmitSvgParamSignalInit(sb, "ColorRgba?", "Color");
        EmitSvgParamSignalInit(sb, "float", "Rotate");
        EmitSvgParamSignalInit(sb, "string?", "ClassName");
        EmitSvgParamSignalInit(sb, "Action?", "OnClick");
        sb.Append('\n');

        AppendLf(sb, "        var __arena = ctx.Arena;");
        sb.Append("        var __n0 = ctx.CreateElement(ElementTag.Path, \"").Append(EscapeString(effectiveClass)).Append("\");\n");
        AppendLf(sb, "        if (SharedSpec.Layers.Length > 0)");
        AppendLf(sb, "        {");
        AppendLf(sb, "            VectorPathTable.For(__arena).Set(__arena, __n0, SharedSpec);");
        AppendLf(sb, "            disposables.Add(new ActionDisposable(() =>");
        AppendLf(sb, "            {");
        AppendLf(sb, "                if (__arena.IsAlive(__n0))");
        AppendLf(sb, "                {");
        AppendLf(sb, "                    VectorPathTable.TryGetFor(__arena)?.Clear(__arena, __n0);");
        AppendLf(sb, "                }");
        AppendLf(sb, "            }));");
        AppendLf(sb, "        }");
        sb.Append('\n');

        AppendLf(sb, "        var __st = new StyleDeclaration();");
        AppendLf(sb, "        disposables.Add(new ReactiveEffect(() =>");
        AppendLf(sb, "        {");
        AppendLf(sb, "            if (!__arena.IsAlive(__n0)) return;");
        AppendLf(sb, "            var __w = Width;");
        AppendLf(sb, "            var __h = Height;");
        AppendLf(sb, "            float __resolvedW;");
        AppendLf(sb, "            float __resolvedH;");
        AppendLf(sb, "            if (__w.HasValue && __h.HasValue)");
        AppendLf(sb, "            {");
        AppendLf(sb, "                __resolvedW = __w.Value;");
        AppendLf(sb, "                __resolvedH = __h.Value;");
        AppendLf(sb, "            }");
        AppendLf(sb, "            else if (__w.HasValue)");
        AppendLf(sb, "            {");
        AppendLf(sb, "                __resolvedW = __w.Value;");
        if (vw == vh)
        {
            AppendLf(sb, "                __resolvedH = __w.Value;");
        }
        else
        {
            AppendLf(sb, "                __resolvedH = __w.Value * (IntrinsicHeight / IntrinsicWidth);");
        }
        AppendLf(sb, "            }");
        AppendLf(sb, "            else if (__h.HasValue)");
        AppendLf(sb, "            {");
        AppendLf(sb, "                __resolvedH = __h.Value;");
        if (vw == vh)
        {
            AppendLf(sb, "                __resolvedW = __h.Value;");
        }
        else
        {
            AppendLf(sb, "                __resolvedW = __h.Value * (IntrinsicWidth / IntrinsicHeight);");
        }
        AppendLf(sb, "            }");
        AppendLf(sb, "            else");
        AppendLf(sb, "            {");
        AppendLf(sb, "                var __sz = Size;");
        if (vw == vh)
        {
            AppendLf(sb, "                __resolvedW = __sz;");
            AppendLf(sb, "                __resolvedH = __sz;");
        }
        else if (vw > vh)
        {
            AppendLf(sb, "                __resolvedW = __sz;");
            AppendLf(sb, "                __resolvedH = __sz * (IntrinsicHeight / IntrinsicWidth);");
        }
        else
        {
            AppendLf(sb, "                __resolvedH = __sz;");
            AppendLf(sb, "                __resolvedW = __sz * (IntrinsicWidth / IntrinsicHeight);");
        }
        AppendLf(sb, "            }");
        AppendLf(sb, "            __st.Width = __resolvedW;");
        AppendLf(sb, "            __st.WidthLength = Optional<CssLength>.None;");
        AppendLf(sb, "            __st.Height = __resolvedH;");
        AppendLf(sb, "            __st.HeightLength = Optional<CssLength>.None;");
        AppendLf(sb, "            var __color = Color;");
        AppendLf(sb, "            __st.Color = __color.HasValue ? (Optional<ColorRgba>)__color.Value : Optional<ColorRgba>.None;");
        AppendLf(sb, "            var __rotate = Rotate;");
        AppendLf(sb, "            __st.RotationDeg = __rotate != 0f ? (Optional<float>)__rotate : Optional<float>.None;");
        AppendLf(sb, "            StyleResolver.SetInlineStyle(__arena, __n0, __st);");
        AppendLf(sb, "        }));");
        sb.Append('\n');

        AppendLf(sb, "        ushort[]? __prevClasses = null;");
        AppendLf(sb, "        disposables.Add(new ReactiveEffect(() =>");
        AppendLf(sb, "        {");
        AppendLf(sb, "            if (!__arena.IsAlive(__n0)) return;");
        AppendLf(sb, "            if (__prevClasses is not null)");
        AppendLf(sb, "            {");
        AppendLf(sb, "                for (var __i = 0; __i < __prevClasses.Length; __i++)");
        AppendLf(sb, "                {");
        AppendLf(sb, "                    __arena.ToggleClass(__n0, __prevClasses[__i], false);");
        AppendLf(sb, "                }");
        AppendLf(sb, "                __prevClasses = null;");
        AppendLf(sb, "            }");
        AppendLf(sb, "            var __cls = ClassName;");
        AppendLf(sb, "            if (!string.IsNullOrWhiteSpace(__cls))");
        AppendLf(sb, "            {");
        AppendLf(sb, "                var __parts = __cls.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);");
        AppendLf(sb, "                if (__parts.Length > 0)");
        AppendLf(sb, "                {");
        AppendLf(sb, "                    __prevClasses = new ushort[__parts.Length];");
        AppendLf(sb, "                    for (var __i = 0; __i < __parts.Length; __i++)");
        AppendLf(sb, "                    {");
        AppendLf(sb, "                        var __atom = CssAtomRegistry.Intern(__parts[__i]);");
        AppendLf(sb, "                        __prevClasses[__i] = __atom;");
        AppendLf(sb, "                        __arena.ToggleClass(__n0, __atom, true);");
        AppendLf(sb, "                    }");
        AppendLf(sb, "                }");
        AppendLf(sb, "            }");
        AppendLf(sb, "        }));");
        sb.Append('\n');

        AppendLf(sb, "        Action<RoutedEvent> __clickWrapper = _ => __p_OnClick?.Invoke();");
        AppendLf(sb, "        var __clickAttached = false;");
        AppendLf(sb, "        disposables.Add(new ReactiveEffect(() =>");
        AppendLf(sb, "        {");
        AppendLf(sb, "            if (!__arena.IsAlive(__n0)) return;");
        AppendLf(sb, "            var __hasClick = OnClick is not null;");
        AppendLf(sb, "            if (__hasClick && !__clickAttached)");
        AppendLf(sb, "            {");
        AppendLf(sb, "                __arena.AddEventListener(__n0, EventKind.Click, __clickWrapper);");
        AppendLf(sb, "                __clickAttached = true;");
        AppendLf(sb, "            }");
        AppendLf(sb, "            else if (!__hasClick && __clickAttached)");
        AppendLf(sb, "            {");
        AppendLf(sb, "                __arena.RemoveEventListener(__n0, EventKind.Click, __clickWrapper);");
        AppendLf(sb, "                __clickAttached = false;");
        AppendLf(sb, "            }");
        AppendLf(sb, "        }));");
        AppendLf(sb, "        disposables.Add(new ActionDisposable(() =>");
        AppendLf(sb, "        {");
        AppendLf(sb, "            if (__clickAttached && __arena.IsAlive(__n0))");
        AppendLf(sb, "            {");
        AppendLf(sb, "                __arena.RemoveEventListener(__n0, EventKind.Click, __clickWrapper);");
        AppendLf(sb, "                __clickAttached = false;");
        AppendLf(sb, "            }");
        AppendLf(sb, "        }));");
        sb.Append('\n');

        AppendLf(sb, "        return __n0;");
        AppendLf(sb, "    }");
        AppendLf(sb, "}");

        return sb.ToString();
    }

    private static void EmitSvgParamProperty(StringBuilder sb, string typeName, string name, string? defaultExpr)
    {
        var backingField = $"__p_{name}";
        var sigField = $"__sig_{name}";
        sb.Append("    private ").Append(typeName).Append(' ').Append(backingField);
        if (!string.IsNullOrEmpty(defaultExpr))
        {
            sb.Append(" = ").Append(defaultExpr);
        }
        sb.Append(";\n");
        sb.Append("    private Signal<").Append(typeName).Append(">? ").Append(sigField).Append(";\n");
        sb.Append("    public ").Append(typeName).Append(' ').Append(name).Append('\n');
        sb.Append("    {\n");
        sb.Append("        get => ").Append(sigField).Append(" is not null ? ").Append(sigField).Append(".Value : ").Append(backingField).Append(";\n");
        sb.Append("        set { if (").Append(sigField).Append(" is not null) ").Append(sigField).Append(".Value = value; ").Append(backingField).Append(" = value; }\n");
        sb.Append("    }\n");
    }

    private static void EmitSvgParamSignalInit(StringBuilder sb, string typeName, string name)
    {
        var backingField = $"__p_{name}";
        var sigField = $"__sig_{name}";
        sb.Append("        ").Append(sigField).Append(" = new Signal<").Append(typeName).Append(">(").Append(backingField).Append(");\n");
        sb.Append("        disposables.Add(new ActionDisposable(() => ").Append(sigField).Append(" = null));\n");
    }

    private static void EmitHeaderAndUsings(
        StringBuilder sb,
        WowUiDocument doc,
        WowUiEmitOptions? options,
        string? compilationMode)
    {
        AppendLf(sb, "// <auto-generated />");
        if (!string.IsNullOrEmpty(compilationMode))
        {
            sb.Append("// WowUI Compilation Mode: ").Append(compilationMode).Append('\n');
        }
        AppendLf(sb, "#nullable enable");

        var emittedUsings = new HashSet<string>(StringComparer.Ordinal)
        {
            "System", "WowUI.Core", "WowUI.Reactive", "WowUI.Style"
        };
        var emittedAliases = new HashSet<string>(StringComparer.Ordinal);

        AppendLf(sb, "using System;");
        AppendLf(sb, "using WowUI.Core;");
        AppendLf(sb, "using WowUI.Reactive;");
        AppendLf(sb, "using WowUI.Style;");

        foreach (var u in doc.Usings)
        {
            if (emittedUsings.Add(u))
            {
                sb.Append("using ").Append(u).Append(";\n");
            }
        }
        for (var i = 0; i < doc.UsingDirectives.Count; i++)
        {
            var ud = doc.UsingDirectives[i];
            if (ud.IsAlias && !string.IsNullOrEmpty(ud.Alias))
            {
                emittedAliases.Add(ud.Alias!);
            }
        }

        foreach (var imp in doc.Imports)
        {
            if (imp.Kind is WowImportKind.StyleFile or WowImportKind.UnsupportedFile)
            {
                continue;
            }

            if (imp.Kind is WowImportKind.ComponentFile or WowImportKind.SvgFile)
            {
                if (options?.ResolvedPathImportTypes is not null &&
                    options.ResolvedPathImportTypes.TryGetValue(imp.Target, out var fqType) &&
                    !string.IsNullOrWhiteSpace(fqType))
                {
                    string? aliasName = imp.IsAlias ? imp.Alias : null;
                    if (string.IsNullOrEmpty(aliasName))
                    {
                        if (options.ResolvedPathImportExportNames is not null &&
                            options.ResolvedPathImportExportNames.TryGetValue(imp.Target, out var exportName) &&
                            !string.IsNullOrWhiteSpace(exportName))
                        {
                            aliasName = exportName.Trim();
                        }
                        else
                        {
                            aliasName = ExtractSimpleTypeName(fqType);
                        }
                    }

                    if (!string.IsNullOrEmpty(aliasName) && emittedAliases.Add(aliasName!))
                    {
                        var qualifiedTarget = EnsureGlobalQualified(fqType.Trim());
                        var usingSpec = $"{aliasName} = {qualifiedTarget}";
                        if (emittedUsings.Add(usingSpec))
                        {
                            sb.Append("using ").Append(usingSpec).Append(";\n");
                        }
                    }
                }
                continue;
            }

            var legacySpec = imp.IsAlias ? $"{imp.Alias} = {imp.Target}" : imp.Target;
            if (imp.IsAlias && !string.IsNullOrEmpty(imp.Alias))
            {
                emittedAliases.Add(imp.Alias!);
            }
            if (emittedUsings.Add(legacySpec))
            {
                sb.Append("using ").Append(legacySpec).Append(";\n");
            }
        }

        sb.Append('\n');
        sb.Append("namespace ").Append(doc.Namespace).Append(";\n\n");
    }

    private static void EmitDeclaredSlotsAttribute(StringBuilder sb, WowUiDocument doc)
    {
        if (doc.TemplateRootNodes.Count == 0)
        {
            return;
        }

        var hasDefaultSlot = false;
        var namedSlots = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        CollectTemplateSlots(doc.TemplateRootNodes, namedSlots, seen, ref hasDefaultSlot);

        if (!hasDefaultSlot && namedSlots.Count == 0)
        {
            return;
        }

        sb.Append("[global::WowUI.Core.WowDeclaredSlots(")
          .Append(hasDefaultSlot ? "true" : "false")
          .Append(", false");
        for (var i = 0; i < namedSlots.Count; i++)
        {
            sb.Append(", \"").Append(EscapeString(namedSlots[i])).Append('"');
        }
        sb.Append(")]\n");
    }

    private static void CollectTemplateSlots(
        List<WowTemplateNode> nodes,
        List<string> namedSlots,
        HashSet<string> seen,
        ref bool hasDefaultSlot)
    {
        for (var i = 0; i < nodes.Count; i++)
        {
            var node = nodes[i];
            if (node is WowSlotNode slot)
            {
                if (string.IsNullOrWhiteSpace(slot.Name))
                {
                    hasDefaultSlot = true;
                }
                else
                {
                    var name = slot.Name!.Trim();
                    if (seen.Add(name))
                    {
                        namedSlots.Add(name);
                    }
                }

                if (slot.FallbackChildren.Count > 0)
                {
                    CollectTemplateSlots(slot.FallbackChildren, namedSlots, seen, ref hasDefaultSlot);
                }
            }
            else if (node is WowTemplateElement elem && elem.ChildNodes.Count > 0)
            {
                CollectTemplateSlots(elem.ChildNodes, namedSlots, seen, ref hasDefaultSlot);
            }
            else if (node is WowIfNode ifNode)
            {
                for (var b = 0; b < ifNode.Branches.Count; b++)
                {
                    if (ifNode.Branches[b].Body.Count > 0)
                    {
                        CollectTemplateSlots(ifNode.Branches[b].Body, namedSlots, seen, ref hasDefaultSlot);
                    }
                }
            }
            else if (node is WowForNode forNode && forNode.Body.Count > 0)
            {
                CollectTemplateSlots(forNode.Body, namedSlots, seen, ref hasDefaultSlot);
            }
            else if (node is WowSwitchNode switchNode)
            {
                for (var c = 0; c < switchNode.Cases.Count; c++)
                {
                    if (switchNode.Cases[c].Body.Count > 0)
                    {
                        CollectTemplateSlots(switchNode.Cases[c].Body, namedSlots, seen, ref hasDefaultSlot);
                    }
                }
            }
        }
    }

    private static void EmitClassDeclarationHeader(
        StringBuilder sb,
        WowUiDocument doc,
        string baseTypeName,
        bool hasTypeParams,
        bool emitDeclLines,
        bool emitSlotMetadata)
    {
        if (emitSlotMetadata)
        {
            EmitDeclaredSlotsAttribute(sb, doc);
        }

        if (emitDeclLines && !doc.ComponentNameSpan.IsEmpty && !string.IsNullOrEmpty(doc.FilePath))
        {
            var sp = doc.ComponentNameSpan;
            sb.Append("#line (")
              .Append(sp.StartLine).Append(", ").Append(sp.StartColumn)
              .Append(") - (")
              .Append(sp.EndLine).Append(", ").Append(sp.EndColumn)
              .Append(") 21 \"")
              .Append(EscapePath(doc.FilePath))
              .Append("\"\n");
            sb.Append("public partial class ").Append(doc.ComponentName).Append('\n');
            AppendLf(sb, "#line default");
            sb.Append("    ");
            if (hasTypeParams)
            {
                sb.Append('<');
                for (var i = 0; i < doc.TypeParams.Count; i++)
                {
                    if (i > 0) sb.Append(", ");
                    sb.Append(doc.TypeParams[i].Name);
                }
                sb.Append("> ");
            }
            sb.Append(": ").Append(baseTypeName).Append('\n');
        }
        else
        {
            sb.Append("public partial class ").Append(doc.ComponentName);
            if (hasTypeParams)
            {
                sb.Append('<');
                for (var i = 0; i < doc.TypeParams.Count; i++)
                {
                    if (i > 0) sb.Append(", ");
                    sb.Append(doc.TypeParams[i].Name);
                }
                sb.Append('>');
            }
            sb.Append(" : ").Append(baseTypeName).Append('\n');
        }

        if (hasTypeParams)
        {
            for (var i = 0; i < doc.TypeParams.Count; i++)
            {
                var constraint = doc.TypeParams[i].ConstraintClause;
                if (!string.IsNullOrWhiteSpace(constraint))
                {
                    sb.Append("    ").Append(constraint!.Trim()).Append('\n');
                }
            }
        }
    }

    private static void EmitParameterProperties(StringBuilder sb, WowUiDocument doc, bool emitDeclLines)
    {
        foreach (var p in doc.Params)
        {
            var backingField = $"__p_{p.PropertyName}";
            var sigField = $"__sig_{p.PropertyName}";
            var emittedType = CollapseNewlines(p.TypeName);
            sb.Append("    private ").Append(emittedType).Append(' ').Append(backingField);
            if (!string.IsNullOrEmpty(p.DefaultExpression))
            {
                sb.Append(" =");
                AppendMappedExpression(sb, doc.FilePath, p.DefaultExpression!, p.DefaultExpressionSpan, indentSpaces: 8, spaceIfUnmapped: true);
                sb.Append(';');
            }
            else
            {
                sb.Append(" = default!;");
            }
            sb.Append('\n');
            sb.Append("    private Signal<").Append(emittedType).Append(">? ").Append(sigField).Append(";\n");

            if (emitDeclLines && !string.IsNullOrEmpty(doc.FilePath) && (!p.NameSpan.IsEmpty || !p.Span.IsEmpty))
            {
                var useNameSpan = !p.NameSpan.IsEmpty;
                var declSpan = useNameSpan ? p.NameSpan : p.Span;
                // Line is "    public <emittedType> <PropertyName>" -> "    public " is 11 chars
                var charOffset = useNameSpan ? 11 + emittedType.Length + 1 : 11;
                sb.Append("#line (")
                  .Append(declSpan.StartLine).Append(", ").Append(declSpan.StartColumn)
                  .Append(") - (")
                  .Append(declSpan.EndLine).Append(", ").Append(declSpan.EndColumn)
                  .Append(") ")
                  .Append(charOffset)
                  .Append(" \"")
                  .Append(EscapePath(doc.FilePath))
                  .Append("\"\n");
                sb.Append("    public ").Append(emittedType).Append(' ').Append(p.PropertyName).Append('\n');
                AppendLf(sb, "#line default");
            }
            else
            {
                sb.Append("    public ").Append(emittedType).Append(' ').Append(p.PropertyName).Append('\n');
            }

            sb.Append("    {\n");
            sb.Append("        get => ").Append(sigField).Append(" is not null ? ").Append(sigField).Append(".Value : ").Append(backingField).Append(";\n");
            sb.Append("        set { if (").Append(sigField).Append(" is not null) ").Append(sigField).Append(".Value = value; ").Append(backingField).Append(" = value; }\n");
            sb.Append("    }\n");
        }
    }

    private static bool HasExternalStyleSource(WowUiDocument doc)
    {
        for (var i = 0; i < doc.StyleSources.Count; i++)
        {
            if (doc.StyleSources[i].Kind == WowStyleSourceKind.External)
            {
                return true;
            }
        }

        for (var i = 0; i < doc.CssRules.Count; i++)
        {
            var src = doc.CssRules[i].SourceFilePath;
            if (!string.IsNullOrEmpty(src) && !string.Equals(src, doc.FilePath, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static string EnsureGlobalQualified(string typeName)
        => typeName.StartsWith("global::", StringComparison.Ordinal) ? typeName : "global::" + typeName;

    private static string ExtractSimpleTypeName(string fqType)
    {
        var t = fqType.Trim();
        var angle = t.IndexOf('<');
        if (angle >= 0) t = t[..angle];
        var lastDot = t.LastIndexOf('.');
        if (lastDot >= 0) return t[(lastDot + 1)..].Trim();
        var lastColon = t.LastIndexOf("::", StringComparison.Ordinal);
        return lastColon >= 0 ? t[(lastColon + 2)..].Trim() : t;
    }

    private static string CollapseNewlines(string text)
        => text.IndexOf('\n') < 0 && text.IndexOf('\r') < 0
            ? text
            : text.Replace("\r\n", " ").Replace("\r", " ").Replace("\n", " ");

    private readonly struct LoopBinding(string varName, string signalVarName, bool isIndex = false)
    {
        public string VarName { get; } = varName;
        public string SignalVarName { get; } = signalVarName;
        public bool IsIndex { get; } = isIndex;
    }

    private sealed class ExtLayoutSelectorAnalysis
    {
        public bool HasCombinators { get; set; }
        public bool MatchesAnyClass { get; set; }
        public bool HasIdSelectors { get; set; }
        public bool HasPseudoSelectors { get; set; }
        public HashSet<string> Classes { get; } = new(StringComparer.Ordinal);
        public HashSet<string> Attributes { get; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private sealed class EmitContext(
        string filePath,
        HashSet<string> declaredSignalNames,
        HashSet<string> declaredValueRoots,
        bool hasExtendedLayout,
        bool hasInlineExtLayout,
        ExtLayoutSelectorAnalysis extSelectorInfo,
        string styleKeyExpr = "StyleKey")
    {
        public string FilePath { get; } = filePath;
        public HashSet<string> DeclaredSignalNames { get; } = declaredSignalNames;
        public HashSet<string> DeclaredValueRoots { get; } = declaredValueRoots;
        public bool HasExtendedLayout { get; } = hasExtendedLayout;
        public bool HasInlineExtLayout { get; } = hasInlineExtLayout;
        public ExtLayoutSelectorAnalysis ExtSelectorInfo { get; } = extSelectorInfo;
        public string ExtLayoutRefreshMethod => HasInlineExtLayout ? "__RefreshExtendedLayout" : "ApplyExtendedLayoutTree";
        public bool NeedsExtLayoutNodeRefresh { get; set; }
        public bool NeedsExtLayoutScheduledRefresh { get; set; }
        public string StyleKeyExpr { get; } = styleKeyExpr;

        public bool NeedsExtLayoutForClass(string cls)
            => HasExtendedLayout && (ExtSelectorInfo.MatchesAnyClass || ExtSelectorInfo.Classes.Contains(cls));

        public bool NeedsExtLayoutForState()
            => HasExtendedLayout && ExtSelectorInfo.HasPseudoSelectors;

        public bool NeedsExtLayoutForId()
            => HasExtendedLayout && ExtSelectorInfo.HasIdSelectors;

        public bool NeedsExtLayoutForAttribute(string attrName)
            => HasExtendedLayout && ExtSelectorInfo.Attributes.Contains(attrName);

        public void AppendDynamicExtLayoutRefresh(StringBuilder sb, string varName)
        {
            if (ExtSelectorInfo.HasCombinators)
            {
                NeedsExtLayoutScheduledRefresh = true;
                sb.Append(" __ScheduleExtLayoutRefresh(__arena);");
            }
            else
            {
                NeedsExtLayoutNodeRefresh = true;
                sb.Append(" __RefreshExtLayoutNode(__arena, ").Append(varName).Append(");");
            }
        }
        public int NodeCounter { get; set; }
        public int ComponentCounter { get; set; }
        public int SlotCounter { get; set; }
        public int LoopCounter { get; set; }
        public int LambdaCounter { get; set; }
        public int StyleDeclCounter { get; set; }
        public int InpcCounter { get; set; }
        public bool NeedsForHelper { get; set; }
        public bool NeedsSwitchHelper { get; set; }
        public bool NeedsEventHelper { get; set; }
        public bool NeedsLoopEventHelper { get; set; }
        public bool NeedsBindValueHelper { get; set; }
        public bool NeedsStyleHelper { get; set; }
        public bool NeedsFlexGrowStyleHelper { get; set; }
        public bool NeedsExtLayoutStyleHelper { get; set; }
        public bool NeedsFontFamilyStyleHelper { get; set; }
        public bool NeedsDirectionStyleHelper { get; set; }
        public bool NeedsBackdropFilterStyleHelper { get; set; }
        public bool NeedsUntrackedHelper { get; set; }
        public bool NeedsInpcHelper { get; set; }
        public List<LoopBinding> LoopScopes { get; } = [];

        public string FormatLoopLocals(bool peek, string? excludeVarName = null)
        {
            if (LoopScopes.Count == 0) return string.Empty;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            if (!string.IsNullOrEmpty(excludeVarName))
            {
                seen.Add(excludeVarName!);
            }
            var active = new List<LoopBinding>(LoopScopes.Count);
            for (var i = LoopScopes.Count - 1; i >= 0; i--)
            {
                if (seen.Add(LoopScopes[i].VarName))
                {
                    active.Add(LoopScopes[i]);
                }
            }
            active.Reverse();

            var sb = new StringBuilder();
            var accessor = peek ? ".Peek()" : ".Value";
            for (var i = 0; i < active.Count; i++)
            {
                sb.Append("var ").Append(active[i].VarName).Append(" = ").Append(active[i].SignalVarName).Append(accessor).Append("; ");
            }
            return sb.ToString();
        }
    }

    private readonly struct EmitScope(string ctxVar, string dispVar, string? parentVar, string? insertBeforeVar, bool isDirectSlotChild, bool inDynamicScope, string indent)
    {
        public string CtxVar { get; } = ctxVar;
        public string DispVar { get; } = dispVar;
        public string? ParentVar { get; } = parentVar;
        public string? InsertBeforeVar { get; } = insertBeforeVar;
        public bool IsDirectSlotChild { get; } = isDirectSlotChild;
        public bool InDynamicScope { get; } = inDynamicScope;
        public string Indent { get; } = indent;
    }

    private static void EmitRuntimeHelpers(StringBuilder sb, EmitContext emitCtx)
    {
        if (emitCtx.NeedsForHelper)
        {
            sb.Append('\n');
            AppendLf(sb, "    private delegate void __ForBody<TItem>(Signal<TItem> item, Signal<int> index, ref ComponentMountContext ctx, NodeId parent, NodeId insertBefore, ref global::WowUI.Core.DisposableBag disposables);");
            sb.Append('\n');
            AppendLf(sb, "    private static KeyedListReconciler<TItem, TKey> __BindFor<TItem, TKey>(");
            AppendLf(sb, "        NodeArena arena,");
            AppendLf(sb, "        NodeId parent,");
            AppendLf(sb, "        ref global::WowUI.Core.DisposableBag disposables,");
            AppendLf(sb, "        Func<global::System.Collections.Generic.IEnumerable<TItem>?> itemsGetter,");
            AppendLf(sb, "        Func<TItem, TKey> keySelector,");
            AppendLf(sb, "        __ForBody<TItem> mountBody,");
            AppendLf(sb, "        SlotAnchor trailingAnchor = default)");
            AppendLf(sb, "        where TKey : notnull");
            AppendLf(sb, "    {");
            AppendLf(sb, "        var itemSignals = new global::System.Collections.Generic.Dictionary<TKey, (Signal<TItem> Item, Signal<int> Index)>();");
            AppendLf(sb, "        return global::WowUI.Controls.ReactiveSlotBindings.BindKeyedList(");
            AppendLf(sb, "            arena,");
            AppendLf(sb, "            parent,");
            AppendLf(sb, "            ref disposables,");
            AppendLf(sb, "            itemsGetter,");
            AppendLf(sb, "            keySelector,");
            AppendLf(sb, "            (TItem initialItem, int initialIndex, ref ComponentMountContext ctx, NodeId p, NodeId before, ref global::WowUI.Core.DisposableBag d) =>");
            AppendLf(sb, "            {");
            AppendLf(sb, "                var key = keySelector(initialItem);");
            AppendLf(sb, "                var itemSig = new Signal<TItem>(initialItem);");
            AppendLf(sb, "                var idxSig = new Signal<int>(initialIndex);");
            AppendLf(sb, "                itemSignals[key] = (itemSig, idxSig);");
            AppendLf(sb, "                d.Add(new ActionDisposable(() => itemSignals.Remove(key)));");
            AppendLf(sb, "                mountBody(itemSig, idxSig, ref ctx, p, before, ref d);");
            AppendLf(sb, "            },");
            AppendLf(sb, "            (TItem updatedItem, int updatedIndex, ReadOnlySpan<NodeId> _) =>");
            AppendLf(sb, "            {");
            AppendLf(sb, "                var key = keySelector(updatedItem);");
            AppendLf(sb, "                if (itemSignals.TryGetValue(key, out var pair))");
            AppendLf(sb, "                {");
            AppendLf(sb, "                    pair.Item.Value = updatedItem;");
            AppendLf(sb, "                    pair.Index.Value = updatedIndex;");
            AppendLf(sb, "                }");
            AppendLf(sb, "            },");
            AppendLf(sb, "            trailingAnchor: trailingAnchor);");
            AppendLf(sb, "    }");
        }

        if (emitCtx.NeedsSwitchHelper)
        {
            sb.Append('\n');
            AppendLf(sb, "    private static bool __SwitchEquals<T>(T left, T right)");
            AppendLf(sb, "        => global::System.Collections.Generic.EqualityComparer<T>.Default.Equals(left, right);");
        }

        if (emitCtx.NeedsEventHelper)
        {
            sb.Append('\n');
            AppendLf(sb, "    [global::System.Runtime.CompilerServices.OverloadResolutionPriority(2)]");
            AppendLf(sb, "    private static void __BindEvent(NodeArena arena, NodeId node, EventKind kind, ref global::WowUI.Core.DisposableBag disposables, Func<global::System.Threading.Tasks.Task>? handler)");
            AppendLf(sb, "    {");
            AppendLf(sb, "        if (handler is null) return;");
            AppendLf(sb, "        Action<RoutedEvent> wrapper = _ => global::WowUI.Core.UiAsyncRuntime.RunFireAndForget(handler);");
            AppendLf(sb, "        arena.AddEventListener(node, kind, wrapper);");
            AppendLf(sb, "        disposables.Add(new ActionDisposable(() => { if (arena.IsAlive(node)) arena.RemoveEventListener(node, kind, wrapper); }));");
            AppendLf(sb, "    }");
            sb.Append('\n');
            AppendLf(sb, "    [global::System.Runtime.CompilerServices.OverloadResolutionPriority(2)]");
            AppendLf(sb, "    private static void __BindEvent(NodeArena arena, NodeId node, EventKind kind, ref global::WowUI.Core.DisposableBag disposables, Func<RoutedEvent, global::System.Threading.Tasks.Task>? handler)");
            AppendLf(sb, "    {");
            AppendLf(sb, "        if (handler is null) return;");
            AppendLf(sb, "        Action<RoutedEvent> wrapper = e => global::WowUI.Core.UiAsyncRuntime.RunFireAndForget(() => handler(e));");
            AppendLf(sb, "        arena.AddEventListener(node, kind, wrapper);");
            AppendLf(sb, "        disposables.Add(new ActionDisposable(() => { if (arena.IsAlive(node)) arena.RemoveEventListener(node, kind, wrapper); }));");
            AppendLf(sb, "    }");
            sb.Append('\n');
            AppendLf(sb, "    [global::System.Runtime.CompilerServices.OverloadResolutionPriority(1)]");
            AppendLf(sb, "    private static void __BindEvent(NodeArena arena, NodeId node, EventKind kind, ref global::WowUI.Core.DisposableBag disposables, Func<global::System.Threading.Tasks.ValueTask>? handler)");
            AppendLf(sb, "    {");
            AppendLf(sb, "        if (handler is null) return;");
            AppendLf(sb, "        Action<RoutedEvent> wrapper = _ => global::WowUI.Core.UiAsyncRuntime.RunFireAndForget(handler);");
            AppendLf(sb, "        arena.AddEventListener(node, kind, wrapper);");
            AppendLf(sb, "        disposables.Add(new ActionDisposable(() => { if (arena.IsAlive(node)) arena.RemoveEventListener(node, kind, wrapper); }));");
            AppendLf(sb, "    }");
            sb.Append('\n');
            AppendLf(sb, "    [global::System.Runtime.CompilerServices.OverloadResolutionPriority(1)]");
            AppendLf(sb, "    private static void __BindEvent(NodeArena arena, NodeId node, EventKind kind, ref global::WowUI.Core.DisposableBag disposables, Func<RoutedEvent, global::System.Threading.Tasks.ValueTask>? handler)");
            AppendLf(sb, "    {");
            AppendLf(sb, "        if (handler is null) return;");
            AppendLf(sb, "        Action<RoutedEvent> wrapper = e => global::WowUI.Core.UiAsyncRuntime.RunFireAndForget(() => handler(e));");
            AppendLf(sb, "        arena.AddEventListener(node, kind, wrapper);");
            AppendLf(sb, "        disposables.Add(new ActionDisposable(() => { if (arena.IsAlive(node)) arena.RemoveEventListener(node, kind, wrapper); }));");
            AppendLf(sb, "    }");
            sb.Append('\n');
            AppendLf(sb, "    private static void __BindEvent(NodeArena arena, NodeId node, EventKind kind, ref global::WowUI.Core.DisposableBag disposables, Action? handler)");
            AppendLf(sb, "    {");
            AppendLf(sb, "        if (handler is null) return;");
            AppendLf(sb, "        Action<RoutedEvent> wrapper = _ => handler();");
            AppendLf(sb, "        arena.AddEventListener(node, kind, wrapper);");
            AppendLf(sb, "        disposables.Add(new ActionDisposable(() => { if (arena.IsAlive(node)) arena.RemoveEventListener(node, kind, wrapper); }));");
            AppendLf(sb, "    }");
            sb.Append('\n');
            AppendLf(sb, "    private static void __BindEvent(NodeArena arena, NodeId node, EventKind kind, ref global::WowUI.Core.DisposableBag disposables, Action<RoutedEvent>? handler)");
            AppendLf(sb, "    {");
            AppendLf(sb, "        if (handler is null) return;");
            AppendLf(sb, "        arena.AddEventListener(node, kind, handler);");
            AppendLf(sb, "        disposables.Add(new ActionDisposable(() => { if (arena.IsAlive(node)) arena.RemoveEventListener(node, kind, handler); }));");
            AppendLf(sb, "    }");
        }

        if (emitCtx.NeedsLoopEventHelper)
        {
            sb.Append('\n');
            AppendLf(sb, "    [global::System.Runtime.CompilerServices.OverloadResolutionPriority(2)]");
            AppendLf(sb, "    private static void __BindLoopEvent(NodeArena arena, NodeId node, EventKind kind, ref global::WowUI.Core.DisposableBag disposables, Func<Func<global::System.Threading.Tasks.Task>?> handlerFactory)");
            AppendLf(sb, "    {");
            AppendLf(sb, "        Action<RoutedEvent> wrapper = _ => { var h = handlerFactory(); if (h is not null) global::WowUI.Core.UiAsyncRuntime.RunFireAndForget(h); };");
            AppendLf(sb, "        arena.AddEventListener(node, kind, wrapper);");
            AppendLf(sb, "        disposables.Add(new ActionDisposable(() => { if (arena.IsAlive(node)) arena.RemoveEventListener(node, kind, wrapper); }));");
            AppendLf(sb, "    }");
            sb.Append('\n');
            AppendLf(sb, "    [global::System.Runtime.CompilerServices.OverloadResolutionPriority(2)]");
            AppendLf(sb, "    private static void __BindLoopEvent(NodeArena arena, NodeId node, EventKind kind, ref global::WowUI.Core.DisposableBag disposables, Func<Func<RoutedEvent, global::System.Threading.Tasks.Task>?> handlerFactory)");
            AppendLf(sb, "    {");
            AppendLf(sb, "        Action<RoutedEvent> wrapper = e => { var h = handlerFactory(); if (h is not null) global::WowUI.Core.UiAsyncRuntime.RunFireAndForget(() => h(e)); };");
            AppendLf(sb, "        arena.AddEventListener(node, kind, wrapper);");
            AppendLf(sb, "        disposables.Add(new ActionDisposable(() => { if (arena.IsAlive(node)) arena.RemoveEventListener(node, kind, wrapper); }));");
            AppendLf(sb, "    }");
            sb.Append('\n');
            AppendLf(sb, "    [global::System.Runtime.CompilerServices.OverloadResolutionPriority(1)]");
            AppendLf(sb, "    private static void __BindLoopEvent(NodeArena arena, NodeId node, EventKind kind, ref global::WowUI.Core.DisposableBag disposables, Func<Func<global::System.Threading.Tasks.ValueTask>?> handlerFactory)");
            AppendLf(sb, "    {");
            AppendLf(sb, "        Action<RoutedEvent> wrapper = _ => { var h = handlerFactory(); if (h is not null) global::WowUI.Core.UiAsyncRuntime.RunFireAndForget(h); };");
            AppendLf(sb, "        arena.AddEventListener(node, kind, wrapper);");
            AppendLf(sb, "        disposables.Add(new ActionDisposable(() => { if (arena.IsAlive(node)) arena.RemoveEventListener(node, kind, wrapper); }));");
            AppendLf(sb, "    }");
            sb.Append('\n');
            AppendLf(sb, "    [global::System.Runtime.CompilerServices.OverloadResolutionPriority(1)]");
            AppendLf(sb, "    private static void __BindLoopEvent(NodeArena arena, NodeId node, EventKind kind, ref global::WowUI.Core.DisposableBag disposables, Func<Func<RoutedEvent, global::System.Threading.Tasks.ValueTask>?> handlerFactory)");
            AppendLf(sb, "    {");
            AppendLf(sb, "        Action<RoutedEvent> wrapper = e => { var h = handlerFactory(); if (h is not null) global::WowUI.Core.UiAsyncRuntime.RunFireAndForget(() => h(e)); };");
            AppendLf(sb, "        arena.AddEventListener(node, kind, wrapper);");
            AppendLf(sb, "        disposables.Add(new ActionDisposable(() => { if (arena.IsAlive(node)) arena.RemoveEventListener(node, kind, wrapper); }));");
            AppendLf(sb, "    }");
            sb.Append('\n');
            AppendLf(sb, "    private static void __BindLoopEvent(NodeArena arena, NodeId node, EventKind kind, ref global::WowUI.Core.DisposableBag disposables, Func<Action?> handlerFactory)");
            AppendLf(sb, "    {");
            AppendLf(sb, "        Action<RoutedEvent> wrapper = _ => handlerFactory()?.Invoke();");
            AppendLf(sb, "        arena.AddEventListener(node, kind, wrapper);");
            AppendLf(sb, "        disposables.Add(new ActionDisposable(() => { if (arena.IsAlive(node)) arena.RemoveEventListener(node, kind, wrapper); }));");
            AppendLf(sb, "    }");
            sb.Append('\n');
            AppendLf(sb, "    private static void __BindLoopEvent(NodeArena arena, NodeId node, EventKind kind, ref global::WowUI.Core.DisposableBag disposables, Func<Action<RoutedEvent>?> handlerFactory)");
            AppendLf(sb, "    {");
            AppendLf(sb, "        Action<RoutedEvent> wrapper = e => handlerFactory()?.Invoke(e);");
            AppendLf(sb, "        arena.AddEventListener(node, kind, wrapper);");
            AppendLf(sb, "        disposables.Add(new ActionDisposable(() => { if (arena.IsAlive(node)) arena.RemoveEventListener(node, kind, wrapper); }));");
            AppendLf(sb, "    }");
        }

        if (emitCtx.NeedsBindValueHelper)
        {
            emitCtx.NeedsInpcHelper = true;
            emitCtx.NeedsUntrackedHelper = true;
            sb.Append('\n');
            AppendLf(sb, "    private static void __BindTwoWayCore(NodeArena arena, NodeId node, ref global::WowUI.Core.DisposableBag disposables, Func<string> readText, Action<string> writeText, Action<__InpcObserver>? watchInpc)");
            AppendLf(sb, "    {");
            AppendLf(sb, "        var scheduler = ReactiveScheduler.Current;");
            AppendLf(sb, "        var disposed = false;");
            AppendLf(sb, "        var updatingFromInput = false;");
            AppendLf(sb, "        var syncing = false;");
            AppendLf(sb, "        __InpcObserver? inpc = null;");
            AppendLf(sb, "        void PushToNode()");
            AppendLf(sb, "        {");
            AppendLf(sb, "            if (disposed || updatingFromInput || !arena.IsAlive(node)) return;");
            AppendLf(sb, "            var text = readText() ?? string.Empty;");
            AppendLf(sb, "            if (!string.Equals(arena.GetText(node), text, StringComparison.Ordinal)) arena.SetText(node, text);");
            AppendLf(sb, "        }");
            AppendLf(sb, "        void SyncAndPush()");
            AppendLf(sb, "        {");
            AppendLf(sb, "            if (disposed || syncing) return;");
            AppendLf(sb, "            syncing = true;");
            AppendLf(sb, "            try");
            AppendLf(sb, "            {");
            AppendLf(sb, "                if (inpc is not null && watchInpc is not null)");
            AppendLf(sb, "                {");
            AppendLf(sb, "                    inpc.Begin();");
            AppendLf(sb, "                    try { watchInpc(inpc); } finally { inpc.End(); }");
            AppendLf(sb, "                }");
            AppendLf(sb, "                PushToNode();");
            AppendLf(sb, "            }");
            AppendLf(sb, "            finally");
            AppendLf(sb, "            {");
            AppendLf(sb, "                syncing = false;");
            AppendLf(sb, "            }");
            AppendLf(sb, "        }");
            AppendLf(sb, "        void OnInpcChanged()");
            AppendLf(sb, "        {");
            AppendLf(sb, "            if (disposed || updatingFromInput || syncing) return;");
            AppendLf(sb, "            __RunUntracked(scheduler, SyncAndPush);");
            AppendLf(sb, "        }");
            AppendLf(sb, "        if (watchInpc is not null) inpc = new __InpcObserver(scheduler, OnInpcChanged);");
            AppendLf(sb, "        void OnTextInput(RoutedEvent evt)");
            AppendLf(sb, "        {");
            AppendLf(sb, "            if (disposed || !arena.IsAlive(node)) return;");
            AppendLf(sb, "            var incoming = evt.Text ?? string.Empty;");
            AppendLf(sb, "            string nextValue;");
            AppendLf(sb, "            if (evt.IsIncrementalTextInput)");
            AppendLf(sb, "            {");
            AppendLf(sb, "                if (incoming.Length == 0) return;");
            AppendLf(sb, "                var current = arena.GetText(node) ?? readText() ?? string.Empty;");
            AppendLf(sb, "                nextValue = string.Concat(current, incoming);");
            AppendLf(sb, "            }");
            AppendLf(sb, "            else");
            AppendLf(sb, "            {");
            AppendLf(sb, "                nextValue = incoming;");
            AppendLf(sb, "            }");
            AppendLf(sb, "            if (!string.Equals(arena.GetText(node), nextValue, StringComparison.Ordinal)) arena.SetText(node, nextValue);");
            AppendLf(sb, "            global::WowUI.Core.TextInputStateTable.For(arena).NotifyCaretActivity(arena, node);");
            AppendLf(sb, "            updatingFromInput = true;");
            AppendLf(sb, "            try { writeText(nextValue); } finally { updatingFromInput = false; }");
            AppendLf(sb, "        }");
            AppendLf(sb, "        void OnKeyDown(RoutedEvent evt)");
            AppendLf(sb, "        {");
            AppendLf(sb, "            if (disposed || !arena.IsAlive(node)) return;");
            AppendLf(sb, "            if (evt.KeyCode == (ushort)global::WowUI.Core.VirtualKey.Backspace)");
            AppendLf(sb, "            {");
            AppendLf(sb, "                var current = arena.GetText(node) ?? readText() ?? string.Empty;");
            AppendLf(sb, "                if (current.Length == 0) return;");
            AppendLf(sb, "                var removeLen = current.Length >= 2 && char.IsLowSurrogate(current[^1]) && char.IsHighSurrogate(current[^2]) ? 2 : 1;");
            AppendLf(sb, "                var nextValue = current[..^removeLen];");
            AppendLf(sb, "                arena.SetText(node, nextValue);");
            AppendLf(sb, "                global::WowUI.Core.TextInputStateTable.For(arena).NotifyCaretActivity(arena, node);");
            AppendLf(sb, "                updatingFromInput = true;");
            AppendLf(sb, "                try { writeText(nextValue); } finally { updatingFromInput = false; }");
            AppendLf(sb, "                evt.StopPropagation();");
            AppendLf(sb, "            }");
            AppendLf(sb, "        }");
            AppendLf(sb, "        arena.AddEventListener(node, EventKind.TextInput, OnTextInput);");
            AppendLf(sb, "        arena.AddEventListener(node, EventKind.KeyDown, OnKeyDown);");
            AppendLf(sb, "        ReactiveEffect? effect = null;");
            AppendLf(sb, "        var initialized = false;");
            AppendLf(sb, "        try");
            AppendLf(sb, "        {");
            AppendLf(sb, "            effect = new ReactiveEffect(SyncAndPush, scheduler);");
            AppendLf(sb, "            initialized = true;");
            AppendLf(sb, "        }");
            AppendLf(sb, "        finally");
            AppendLf(sb, "        {");
            AppendLf(sb, "            if (!initialized)");
            AppendLf(sb, "            {");
            AppendLf(sb, "                disposed = true;");
            AppendLf(sb, "                effect?.Dispose();");
            AppendLf(sb, "                inpc?.Dispose();");
            AppendLf(sb, "                if (arena.IsAlive(node))");
            AppendLf(sb, "                {");
            AppendLf(sb, "                    arena.RemoveEventListener(node, EventKind.TextInput, OnTextInput);");
            AppendLf(sb, "                    arena.RemoveEventListener(node, EventKind.KeyDown, OnKeyDown);");
            AppendLf(sb, "                }");
            AppendLf(sb, "            }");
            AppendLf(sb, "        }");
            AppendLf(sb, "        disposables.Add(new ActionDisposable(() =>");
            AppendLf(sb, "        {");
            AppendLf(sb, "            disposed = true;");
            AppendLf(sb, "            inpc?.Dispose();");
            AppendLf(sb, "            if (arena.IsAlive(node))");
            AppendLf(sb, "            {");
            AppendLf(sb, "                arena.RemoveEventListener(node, EventKind.TextInput, OnTextInput);");
            AppendLf(sb, "                arena.RemoveEventListener(node, EventKind.KeyDown, OnKeyDown);");
            AppendLf(sb, "            }");
            AppendLf(sb, "        }));");
            AppendLf(sb, "        disposables.Add(effect);");
            AppendLf(sb, "    }");
            sb.Append('\n');
            AppendLf(sb, "    private static void __BindValue(NodeArena arena, NodeId node, ref global::WowUI.Core.DisposableBag disposables, Func<string?> getter, Action<string> setter, Action<__InpcObserver>? watchInpc = null)");
            AppendLf(sb, "        => __BindTwoWayCore(arena, node, ref disposables, () => getter() ?? string.Empty, setter, watchInpc);");
            AppendLf(sb, "    private static void __BindValue(NodeArena arena, NodeId node, ref global::WowUI.Core.DisposableBag disposables, Func<int> getter, Action<int> setter, Action<__InpcObserver>? watchInpc = null)");
            AppendLf(sb, "        => __BindTwoWayCore(arena, node, ref disposables, () => getter().ToString(global::System.Globalization.CultureInfo.InvariantCulture), s => { if (int.TryParse(s, global::System.Globalization.NumberStyles.Integer, global::System.Globalization.CultureInfo.InvariantCulture, out var v)) setter(v); }, watchInpc);");
            AppendLf(sb, "    private static void __BindValue(NodeArena arena, NodeId node, ref global::WowUI.Core.DisposableBag disposables, Func<float> getter, Action<float> setter, Action<__InpcObserver>? watchInpc = null)");
            AppendLf(sb, "        => __BindTwoWayCore(arena, node, ref disposables, () => getter().ToString(global::System.Globalization.CultureInfo.InvariantCulture), s => { if (float.TryParse(s, global::System.Globalization.NumberStyles.Float, global::System.Globalization.CultureInfo.InvariantCulture, out var v)) setter(v); }, watchInpc);");
            AppendLf(sb, "    private static void __BindValue(NodeArena arena, NodeId node, ref global::WowUI.Core.DisposableBag disposables, Func<double> getter, Action<double> setter, Action<__InpcObserver>? watchInpc = null)");
            AppendLf(sb, "        => __BindTwoWayCore(arena, node, ref disposables, () => getter().ToString(global::System.Globalization.CultureInfo.InvariantCulture), s => { if (double.TryParse(s, global::System.Globalization.NumberStyles.Float, global::System.Globalization.CultureInfo.InvariantCulture, out var v)) setter(v); }, watchInpc);");
            AppendLf(sb, "    private static void __BindValue(NodeArena arena, NodeId node, ref global::WowUI.Core.DisposableBag disposables, Func<decimal> getter, Action<decimal> setter, Action<__InpcObserver>? watchInpc = null)");
            AppendLf(sb, "        => __BindTwoWayCore(arena, node, ref disposables, () => getter().ToString(global::System.Globalization.CultureInfo.InvariantCulture), s => { if (decimal.TryParse(s, global::System.Globalization.NumberStyles.Number, global::System.Globalization.CultureInfo.InvariantCulture, out var v)) setter(v); }, watchInpc);");
            AppendLf(sb, "    private static void __BindValue(NodeArena arena, NodeId node, ref global::WowUI.Core.DisposableBag disposables, Func<bool> getter, Action<bool> setter, Action<__InpcObserver>? watchInpc = null)");
            AppendLf(sb, "        => __BindTwoWayCore(arena, node, ref disposables, () => getter() ? \"true\" : \"false\", s => { if (bool.TryParse(s, out var v)) setter(v); }, watchInpc);");
            AppendLf(sb, "    private static void __BindValue(NodeArena arena, NodeId node, ref global::WowUI.Core.DisposableBag disposables, Func<(bool HasValue, string? Value)> getter, Action<string> setter, Action<__InpcObserver>? watchInpc = null)");
            AppendLf(sb, "        => __BindTwoWayCore(arena, node, ref disposables, () => { var r = getter(); return r.HasValue ? r.Value ?? string.Empty : string.Empty; }, setter, watchInpc);");
            AppendLf(sb, "    private static void __BindValue(NodeArena arena, NodeId node, ref global::WowUI.Core.DisposableBag disposables, Func<(bool HasValue, int Value)> getter, Action<int> setter, Action<__InpcObserver>? watchInpc = null)");
            AppendLf(sb, "        => __BindTwoWayCore(arena, node, ref disposables, () => { var r = getter(); return r.HasValue ? r.Value.ToString(global::System.Globalization.CultureInfo.InvariantCulture) : string.Empty; }, s => { if (int.TryParse(s, global::System.Globalization.NumberStyles.Integer, global::System.Globalization.CultureInfo.InvariantCulture, out var v)) setter(v); }, watchInpc);");
            AppendLf(sb, "    private static void __BindValue(NodeArena arena, NodeId node, ref global::WowUI.Core.DisposableBag disposables, Func<(bool HasValue, float Value)> getter, Action<float> setter, Action<__InpcObserver>? watchInpc = null)");
            AppendLf(sb, "        => __BindTwoWayCore(arena, node, ref disposables, () => { var r = getter(); return r.HasValue ? r.Value.ToString(global::System.Globalization.CultureInfo.InvariantCulture) : string.Empty; }, s => { if (float.TryParse(s, global::System.Globalization.NumberStyles.Float, global::System.Globalization.CultureInfo.InvariantCulture, out var v)) setter(v); }, watchInpc);");
            AppendLf(sb, "    private static void __BindValue(NodeArena arena, NodeId node, ref global::WowUI.Core.DisposableBag disposables, Func<(bool HasValue, double Value)> getter, Action<double> setter, Action<__InpcObserver>? watchInpc = null)");
            AppendLf(sb, "        => __BindTwoWayCore(arena, node, ref disposables, () => { var r = getter(); return r.HasValue ? r.Value.ToString(global::System.Globalization.CultureInfo.InvariantCulture) : string.Empty; }, s => { if (double.TryParse(s, global::System.Globalization.NumberStyles.Float, global::System.Globalization.CultureInfo.InvariantCulture, out var v)) setter(v); }, watchInpc);");
            AppendLf(sb, "    private static void __BindValue(NodeArena arena, NodeId node, ref global::WowUI.Core.DisposableBag disposables, Func<(bool HasValue, decimal Value)> getter, Action<decimal> setter, Action<__InpcObserver>? watchInpc = null)");
            AppendLf(sb, "        => __BindTwoWayCore(arena, node, ref disposables, () => { var r = getter(); return r.HasValue ? r.Value.ToString(global::System.Globalization.CultureInfo.InvariantCulture) : string.Empty; }, s => { if (decimal.TryParse(s, global::System.Globalization.NumberStyles.Number, global::System.Globalization.CultureInfo.InvariantCulture, out var v)) setter(v); }, watchInpc);");
            AppendLf(sb, "    private static void __BindValue(NodeArena arena, NodeId node, ref global::WowUI.Core.DisposableBag disposables, Func<(bool HasValue, bool Value)> getter, Action<bool> setter, Action<__InpcObserver>? watchInpc = null)");
            AppendLf(sb, "        => __BindTwoWayCore(arena, node, ref disposables, () => { var r = getter(); return r.HasValue ? (r.Value ? \"true\" : \"false\") : string.Empty; }, s => { if (bool.TryParse(s, out var v)) setter(v); }, watchInpc);");
        }

        if (emitCtx.NeedsInpcHelper)
        {
            sb.Append('\n');
            AppendLf(sb, "    private sealed class __InpcObserver : IDisposable");
            AppendLf(sb, "    {");
            AppendLf(sb, "        private static readonly (global::System.ComponentModel.INotifyPropertyChanged Source, string PropName)[] EmptyEntries = global::System.Array.Empty<(global::System.ComponentModel.INotifyPropertyChanged, string)>();");
            AppendLf(sb, "        private readonly ReactiveScheduler _scheduler;");
            AppendLf(sb, "        private readonly Signal<int>? _rev;");
            AppendLf(sb, "        private readonly Action? _onChanged;");
            AppendLf(sb, "        private readonly Action _dispatchAction;");
            AppendLf(sb, "        private readonly global::System.Collections.Generic.List<(global::System.ComponentModel.INotifyPropertyChanged Source, string PropName)> _next = new(2);");
            AppendLf(sb, "        private (global::System.ComponentModel.INotifyPropertyChanged Source, string PropName)[] _active = EmptyEntries;");
            AppendLf(sb, "        private int _queued;");
            AppendLf(sb, "        private int _disposed;");
            AppendLf(sb, "        public __InpcObserver(ReactiveScheduler scheduler, Action? onChanged = null)");
            AppendLf(sb, "        {");
            AppendLf(sb, "            _scheduler = scheduler;");
            AppendLf(sb, "            _onChanged = onChanged;");
            AppendLf(sb, "            _rev = onChanged is null ? new Signal<int>(0, scheduler) : null;");
            AppendLf(sb, "            _dispatchAction = DispatchOnUiThread;");
            AppendLf(sb, "        }");
            AppendLf(sb, "        public void Begin()");
            AppendLf(sb, "        {");
            AppendLf(sb, "            if (_rev is not null) _ = _rev.Value;");
            AppendLf(sb, "            _next.Clear();");
            AppendLf(sb, "        }");
            AppendLf(sb, "        public void Watch<T>(T target, string propertyName)");
            AppendLf(sb, "        {");
            AppendLf(sb, "            if (target is not global::System.ComponentModel.INotifyPropertyChanged npc) return;");
            AppendLf(sb, "            for (var i = 0; i < _next.Count; i++)");
            AppendLf(sb, "            {");
            AppendLf(sb, "                if (ReferenceEquals(_next[i].Source, npc) && string.Equals(_next[i].PropName, propertyName, StringComparison.Ordinal)) return;");
            AppendLf(sb, "            }");
            AppendLf(sb, "            _next.Add((npc, propertyName));");
            AppendLf(sb, "        }");
            AppendLf(sb, "        public void End()");
            AppendLf(sb, "        {");
            AppendLf(sb, "            if (global::System.Threading.Volatile.Read(ref _disposed) != 0) { _next.Clear(); return; }");
            AppendLf(sb, "            var prev = _active;");
            AppendLf(sb, "            if (prev.Length == _next.Count)");
            AppendLf(sb, "            {");
            AppendLf(sb, "                var same = true;");
            AppendLf(sb, "                for (var i = 0; i < prev.Length; i++)");
            AppendLf(sb, "                {");
            AppendLf(sb, "                    if (!ReferenceEquals(prev[i].Source, _next[i].Source) || !string.Equals(prev[i].PropName, _next[i].PropName, StringComparison.Ordinal)) { same = false; break; }");
            AppendLf(sb, "                }");
            AppendLf(sb, "                if (same) { _next.Clear(); return; }");
            AppendLf(sb, "            }");
            AppendLf(sb, "            var nextArr = _next.Count == 0 ? EmptyEntries : _next.ToArray();");
            AppendLf(sb, "            _next.Clear();");
            AppendLf(sb, "            global::System.Threading.Volatile.Write(ref _active, nextArr);");
            AppendLf(sb, "            for (var i = 0; i < prev.Length; i++)");
            AppendLf(sb, "            {");
            AppendLf(sb, "                var src = prev[i].Source;");
            AppendLf(sb, "                if (!ContainsSource(nextArr, src) && !ContainsSourceBefore(prev, i, src)) src.PropertyChanged -= OnPropertyChanged;");
            AppendLf(sb, "            }");
            AppendLf(sb, "            for (var i = 0; i < nextArr.Length; i++)");
            AppendLf(sb, "            {");
            AppendLf(sb, "                var src = nextArr[i].Source;");
            AppendLf(sb, "                if (!ContainsSource(prev, src) && !ContainsSourceBefore(nextArr, i, src)) src.PropertyChanged += OnPropertyChanged;");
            AppendLf(sb, "            }");
            AppendLf(sb, "            if (global::System.Threading.Volatile.Read(ref _disposed) != 0) DetachAll();");
            AppendLf(sb, "        }");
            AppendLf(sb, "        private void OnPropertyChanged(object? sender, global::System.ComponentModel.PropertyChangedEventArgs e)");
            AppendLf(sb, "        {");
            AppendLf(sb, "            if (global::System.Threading.Volatile.Read(ref _disposed) != 0 || sender is null) return;");
            AppendLf(sb, "            var snap = global::System.Threading.Volatile.Read(ref _active);");
            AppendLf(sb, "            var matched = false;");
            AppendLf(sb, "            for (var i = 0; i < snap.Length; i++)");
            AppendLf(sb, "            {");
            AppendLf(sb, "                if (ReferenceEquals(snap[i].Source, sender) && (string.IsNullOrEmpty(e.PropertyName) || string.Equals(e.PropertyName, snap[i].PropName, StringComparison.Ordinal))) { matched = true; break; }");
            AppendLf(sb, "            }");
            AppendLf(sb, "            if (!matched) return;");
            AppendLf(sb, "            if (_onChanged is not null)");
            AppendLf(sb, "            {");
            AppendLf(sb, "                if (_scheduler.CheckAccess()) _onChanged();");
            AppendLf(sb, "                else if (global::System.Threading.Interlocked.Exchange(ref _queued, 1) == 0) _scheduler.PostToFrame(_dispatchAction);");
            AppendLf(sb, "                return;");
            AppendLf(sb, "            }");
            AppendLf(sb, "            if (_scheduler.CheckAccess() && _scheduler.IsFlushing) { _rev!.Value = _rev.Peek() + 1; return; }");
            AppendLf(sb, "            if (global::System.Threading.Interlocked.Exchange(ref _queued, 1) == 0) _scheduler.PostToFrame(_dispatchAction);");
            AppendLf(sb, "        }");
            AppendLf(sb, "        private void DispatchOnUiThread()");
            AppendLf(sb, "        {");
            AppendLf(sb, "            global::System.Threading.Interlocked.Exchange(ref _queued, 0);");
            AppendLf(sb, "            if (global::System.Threading.Volatile.Read(ref _disposed) != 0) return;");
            AppendLf(sb, "            if (_onChanged is not null) _onChanged();");
            AppendLf(sb, "            else _rev!.Value = _rev.Peek() + 1;");
            AppendLf(sb, "        }");
            AppendLf(sb, "        public void Dispose()");
            AppendLf(sb, "        {");
            AppendLf(sb, "            if (global::System.Threading.Interlocked.Exchange(ref _disposed, 1) != 0) return;");
            AppendLf(sb, "            DetachAll();");
            AppendLf(sb, "        }");
            AppendLf(sb, "        private void DetachAll()");
            AppendLf(sb, "        {");
            AppendLf(sb, "            var old = global::System.Threading.Interlocked.Exchange(ref _active, EmptyEntries);");
            AppendLf(sb, "            for (var i = 0; i < old.Length; i++)");
            AppendLf(sb, "            {");
            AppendLf(sb, "                var src = old[i].Source;");
            AppendLf(sb, "                if (!ContainsSourceBefore(old, i, src)) src.PropertyChanged -= OnPropertyChanged;");
            AppendLf(sb, "            }");
            AppendLf(sb, "        }");
            AppendLf(sb, "        private static bool ContainsSource((global::System.ComponentModel.INotifyPropertyChanged Source, string PropName)[] arr, global::System.ComponentModel.INotifyPropertyChanged src)");
            AppendLf(sb, "        {");
            AppendLf(sb, "            for (var i = 0; i < arr.Length; i++) if (ReferenceEquals(arr[i].Source, src)) return true;");
            AppendLf(sb, "            return false;");
            AppendLf(sb, "        }");
            AppendLf(sb, "        private static bool ContainsSourceBefore((global::System.ComponentModel.INotifyPropertyChanged Source, string PropName)[] arr, int endExclusive, global::System.ComponentModel.INotifyPropertyChanged src)");
            AppendLf(sb, "        {");
            AppendLf(sb, "            for (var i = 0; i < endExclusive; i++) if (ReferenceEquals(arr[i].Source, src)) return true;");
            AppendLf(sb, "            return false;");
            AppendLf(sb, "        }");
            AppendLf(sb, "    }");
        }

        if (emitCtx.NeedsStyleHelper)
        {
            sb.Append('\n');
            AppendLf(sb, "    private static void __SetStyleWidth(StyleDeclaration d, float px) { d.Width = px; d.WidthLength = Optional<CssLength>.None; }");
            AppendLf(sb, "    private static void __SetStyleWidth(StyleDeclaration d, CssLength len) { d.WidthLength = len; d.Width = Optional<float>.None; }");
            AppendLf(sb, "    private static void __SetStyleHeight(StyleDeclaration d, float px) { d.Height = px; d.HeightLength = Optional<CssLength>.None; }");
            AppendLf(sb, "    private static void __SetStyleHeight(StyleDeclaration d, CssLength len) { d.HeightLength = len; d.Height = Optional<float>.None; }");
            AppendLf(sb, "    private static void __SetStyleBorderRadius(StyleDeclaration d, float px) { d.BorderRadius = px; d.BorderRadiusLength = Optional<CssLength>.None; }");
            AppendLf(sb, "    private static void __SetStyleBorderRadius(StyleDeclaration d, CssLength len) { d.BorderRadiusLength = len; d.BorderRadius = Optional<float>.None; }");
            AppendLf(sb, "    private static void __SetStyleFontSize(StyleDeclaration d, float px) { d.FontSize = px; d.FontSizeLength = Optional<CssLength>.None; }");
            AppendLf(sb, "    private static void __SetStyleFontSize(StyleDeclaration d, CssLength len) { d.FontSizeLength = len; d.FontSize = Optional<float>.None; }");
            AppendLf(sb, "    private static void __SetStyleBackground(StyleDeclaration d, ColorRgba c) { d.Background = c; }");
            AppendLf(sb, "    private static void __SetStyleBackground(StyleDeclaration d, string? s) { if (s is not null && ColorRgba.TryParse(s, out var c)) d.Background = c; }");
            AppendLf(sb, "    private static void __SetStyleColor(StyleDeclaration d, ColorRgba c) { d.Color = c; }");
            AppendLf(sb, "    private static void __SetStyleColor(StyleDeclaration d, string? s) { if (s is not null && ColorRgba.TryParse(s, out var c)) d.Color = c; }");
            AppendLf(sb, "    private static void __SetStyleBorderColor(StyleDeclaration d, ColorRgba c) { d.BorderColor = c; }");
            AppendLf(sb, "    private static void __SetStyleBorderColor(StyleDeclaration d, string? s) { if (s is not null && ColorRgba.TryParse(s, out var c)) d.BorderColor = c; }");
            AppendLf(sb, "    private static void __SetStyleBorderWidth(StyleDeclaration d, float px) { d.Border = EdgeInsets.All(px); d.BorderLength = Optional<CssEdgeInsets>.None; }");
            AppendLf(sb, "    private static void __SetStyleBorderWidth(StyleDeclaration d, EdgeInsets insets) { d.Border = insets; d.BorderLength = Optional<CssEdgeInsets>.None; }");
            AppendLf(sb, "    private static void __SetStylePadding(StyleDeclaration d, float px) { d.Padding = EdgeInsets.All(px); d.PaddingLength = Optional<CssEdgeInsets>.None; }");
            AppendLf(sb, "    private static void __SetStylePadding(StyleDeclaration d, EdgeInsets insets) { d.Padding = insets; d.PaddingLength = Optional<CssEdgeInsets>.None; }");
            AppendLf(sb, "    private static void __SetStyleMargin(StyleDeclaration d, float px) { d.Margin = EdgeInsets.All(px); d.MarginLength = Optional<CssEdgeInsets>.None; }");
            AppendLf(sb, "    private static void __SetStyleMargin(StyleDeclaration d, EdgeInsets insets) { d.Margin = insets; d.MarginLength = Optional<CssEdgeInsets>.None; }");
            AppendLf(sb, "    private static void __SetStyleGap(StyleDeclaration d, float px) { d.Gap = px; d.GapLength = Optional<CssLength>.None; }");
            AppendLf(sb, "    private static void __SetStyleGap(StyleDeclaration d, CssLength len) { d.GapLength = len; d.Gap = Optional<float>.None; }");
            AppendLf(sb, "    private static void __SetStyleScaleX(StyleDeclaration d, float v) { d.ScaleX = v; }");
            AppendLf(sb, "    private static void __SetStyleScaleY(StyleDeclaration d, float v) { d.ScaleY = v; }");
            AppendLf(sb, "    private static void __SetStyleRotate(StyleDeclaration d, float deg) { d.RotationDeg = deg; }");
            if (emitCtx.NeedsFlexGrowStyleHelper)
            {
                AppendLf(sb, "    private static void __SetStyleFlexGrow(StyleDeclaration d, float v) { d.FlexGrow = v; }");
            }
            if (emitCtx.NeedsFontFamilyStyleHelper)
            {
                AppendLf(sb, "    private static void __SetStyleFontFamily(StyleDeclaration d, string? family) { if (!string.IsNullOrWhiteSpace(family)) d.FontFamily = family; else d.FontFamily = default; }");
            }
            if (emitCtx.NeedsDirectionStyleHelper)
            {
                AppendLf(sb, "    private static void __SetStyleDirection(StyleDeclaration d, global::WowUI.Core.LayoutDirection dir) { d.Direction = dir; }");
                AppendLf(sb, "    private static void __SetStyleDirection(StyleDeclaration d, string? dir) { if (string.Equals(dir, \"rtl\", global::System.StringComparison.OrdinalIgnoreCase)) d.Direction = global::WowUI.Core.LayoutDirection.Rtl; else if (string.Equals(dir, \"ltr\", global::System.StringComparison.OrdinalIgnoreCase)) d.Direction = global::WowUI.Core.LayoutDirection.Ltr; else d.Direction = Optional<global::WowUI.Core.LayoutDirection>.None; }");
            }
            if (emitCtx.NeedsBackdropFilterStyleHelper)
            {
                AppendLf(sb, "    private static void __SetStyleBackdropFilter(StyleDeclaration d, float blurPx) { d.BackdropBlurRadius = blurPx > 0f ? blurPx : 0f; }");
                AppendLf(sb, "    private static void __SetStyleBackdropFilter(StyleDeclaration d, int blurPx) { d.BackdropBlurRadius = blurPx > 0 ? (float)blurPx : 0f; }");
                AppendLf(sb, "    private static void __SetStyleBackdropFilter(StyleDeclaration d, double blurPx) { d.BackdropBlurRadius = blurPx > 0.0 ? (float)blurPx : 0f; }");
                AppendLf(sb, "    private static void __SetStyleBackdropFilter(StyleDeclaration d, CssLength len) { d.BackdropBlurRadius = len.Unit == CssLengthUnit.Px && len.PxValue > 0f ? len.PxValue : 0f; }");
                AppendLf(sb, "    private static void __SetStyleBackdropFilter(StyleDeclaration d, string? raw) { if (string.IsNullOrWhiteSpace(raw)) { d.BackdropBlurRadius = Optional<float>.None; } else if (global::WowUI.Style.CssBackdropFilterParser.TryParseBlurPx(raw, out var px)) { d.BackdropBlurRadius = px; } else { var t = raw.Trim(); if (t.EndsWith(\"px\", global::System.StringComparison.OrdinalIgnoreCase)) t = t.Substring(0, t.Length - 2).Trim(); if (float.TryParse(t, global::System.Globalization.NumberStyles.Float, global::System.Globalization.CultureInfo.InvariantCulture, out var num) && num >= 0f) d.BackdropBlurRadius = num; } }");
            }
        }

        if (emitCtx.NeedsExtLayoutStyleHelper || emitCtx.HasInlineExtLayout)
        {
            sb.Append('\n');
            AppendLf(sb, "    private struct __InlineExtLayout");
            AppendLf(sb, "    {");
            AppendLf(sb, "        public NodeId Node;");
            AppendLf(sb, "        public ushort Mask;");
            AppendLf(sb, "        public global::WowUI.Layout.LayoutLength InsetLeft;");
            AppendLf(sb, "        public global::WowUI.Layout.LayoutLength InsetTop;");
            AppendLf(sb, "        public global::WowUI.Layout.LayoutLength InsetRight;");
            AppendLf(sb, "        public global::WowUI.Layout.LayoutLength InsetBottom;");
            AppendLf(sb, "        public global::WowUI.Layout.LayoutLength MinWidth;");
            AppendLf(sb, "        public global::WowUI.Layout.LayoutLength MaxWidth;");
            AppendLf(sb, "        public global::WowUI.Layout.LayoutLength MinHeight;");
            AppendLf(sb, "        public global::WowUI.Layout.LayoutLength MaxHeight;");
            AppendLf(sb, "        public float FlexShrink;");
            AppendLf(sb, "        public readonly void ApplyTo(ref global::WowUI.Layout.ExtendedLayoutStyle ext)");
            AppendLf(sb, "        {");
            AppendLf(sb, "            if ((Mask & (1 << 0)) != 0) ext.InsetLeft = InsetLeft;");
            AppendLf(sb, "            if ((Mask & (1 << 1)) != 0) ext.InsetTop = InsetTop;");
            AppendLf(sb, "            if ((Mask & (1 << 2)) != 0) ext.InsetRight = InsetRight;");
            AppendLf(sb, "            if ((Mask & (1 << 3)) != 0) ext.InsetBottom = InsetBottom;");
            AppendLf(sb, "            if ((Mask & (1 << 4)) != 0) ext.MinWidth = MinWidth;");
            AppendLf(sb, "            if ((Mask & (1 << 5)) != 0) ext.MaxWidth = MaxWidth;");
            AppendLf(sb, "            if ((Mask & (1 << 6)) != 0) ext.MinHeight = MinHeight;");
            AppendLf(sb, "            if ((Mask & (1 << 7)) != 0) ext.MaxHeight = MaxHeight;");
            AppendLf(sb, "            if ((Mask & (1 << 8)) != 0) { ext.HasFlexShrink = true; ext.FlexShrink = FlexShrink; }");
            AppendLf(sb, "        }");
            AppendLf(sb, "    }");
            AppendLf(sb, "    private global::System.Collections.Generic.Dictionary<uint, __InlineExtLayout>? __inlineExt;");
            AppendLf(sb, "    private void __RemoveInlineExt(NodeId node) => __inlineExt?.Remove(node.RawValue);");
            AppendLf(sb, "    private void __ApplyInlineExtAll(NodeArena arena)");
            AppendLf(sb, "    {");
            AppendLf(sb, "        if (__inlineExt is null || __inlineExt.Count == 0) return;");
            AppendLf(sb, "        foreach (var __kv in __inlineExt)");
            AppendLf(sb, "        {");
            AppendLf(sb, "            if (!arena.IsAlive(__kv.Value.Node)) continue;");
            AppendLf(sb, "            var __ext = global::WowUI.Layout.LayoutStyleTable.GetStyle(arena, __kv.Value.Node);");
            AppendLf(sb, "            __kv.Value.ApplyTo(ref __ext);");
            AppendLf(sb, "            global::WowUI.Layout.LayoutStyleTable.SetStyle(arena, __kv.Value.Node, in __ext);");
            AppendLf(sb, "        }");
            AppendLf(sb, "    }");
            AppendLf(sb, "    private void __SetExtLayoutLength(NodeArena arena, NodeId node, int slot, float px) => __SetExtLayoutLength(arena, node, slot, global::WowUI.Layout.LayoutLength.Px(px));");
            AppendLf(sb, "    private void __SetExtLayoutLength(NodeArena arena, NodeId node, int slot, global::WowUI.Style.CssLength len) => __SetExtLayoutLength(arena, node, slot, global::WowUI.Layout.LayoutLength.FromCss(len));");
            AppendLf(sb, "    private void __SetExtLayoutLength(NodeArena arena, NodeId node, int slot, string? raw) { if (raw is not null && global::WowUI.Layout.LayoutLength.TryParse(raw.AsSpan(), out var len)) __SetExtLayoutLength(arena, node, slot, len); }");
            AppendLf(sb, "    private void __SetExtLayoutLength(NodeArena arena, NodeId node, int slot, global::WowUI.Layout.LayoutLength len)");
            AppendLf(sb, "    {");
            AppendLf(sb, "        var map = __inlineExt ??= new global::System.Collections.Generic.Dictionary<uint, __InlineExtLayout>();");
            AppendLf(sb, "        map.TryGetValue(node.RawValue, out var entry);");
            AppendLf(sb, "        entry.Node = node;");
            AppendLf(sb, "        entry.Mask |= (ushort)(1 << slot);");
            AppendLf(sb, "        switch (slot) { case 0: entry.InsetLeft = len; break; case 1: entry.InsetTop = len; break; case 2: entry.InsetRight = len; break; case 3: entry.InsetBottom = len; break; case 4: entry.MinWidth = len; break; case 5: entry.MaxWidth = len; break; case 6: entry.MinHeight = len; break; case 7: entry.MaxHeight = len; break; }");
            AppendLf(sb, "        map[node.RawValue] = entry;");
            AppendLf(sb, "        if (arena.IsAlive(node)) { var ext = global::WowUI.Layout.LayoutStyleTable.GetStyle(arena, node); entry.ApplyTo(ref ext); global::WowUI.Layout.LayoutStyleTable.SetStyle(arena, node, in ext); }");
            AppendLf(sb, "    }");
            AppendLf(sb, "    private void __SetExtLayoutFlexShrink(NodeArena arena, NodeId node, float v)");
            AppendLf(sb, "    {");
            AppendLf(sb, "        var map = __inlineExt ??= new global::System.Collections.Generic.Dictionary<uint, __InlineExtLayout>();");
            AppendLf(sb, "        map.TryGetValue(node.RawValue, out var entry);");
            AppendLf(sb, "        entry.Node = node;");
            AppendLf(sb, "        entry.Mask |= (ushort)(1 << 8);");
            AppendLf(sb, "        entry.FlexShrink = v;");
            AppendLf(sb, "        map[node.RawValue] = entry;");
            AppendLf(sb, "        if (arena.IsAlive(node)) { var ext = global::WowUI.Layout.LayoutStyleTable.GetStyle(arena, node); entry.ApplyTo(ref ext); global::WowUI.Layout.LayoutStyleTable.SetStyle(arena, node, in ext); }");
            AppendLf(sb, "    }");
        }

        if (emitCtx.NeedsExtLayoutNodeRefresh)
        {
            sb.Append('\n');
            AppendLf(sb, "    private void __RefreshExtLayoutNode(NodeArena arena, NodeId node)");
            AppendLf(sb, "    {");
            AppendLf(sb, "        if (!__hasExtToken || node.IsNone || !arena.IsAlive(node)) return;");
            if (emitCtx.HasInlineExtLayout)
            {
                AppendLf(sb, "        ApplyExtendedLayoutNode(arena, node, in __lastExtToken, __inlineExt);");
            }
            else
            {
                AppendLf(sb, "        ApplyExtendedLayoutNode(arena, node, in __lastExtToken);");
            }
            AppendLf(sb, "    }");
        }

        if (emitCtx.NeedsExtLayoutScheduledRefresh)
        {
            sb.Append('\n');
            AppendLf(sb, "    private global::System.Action? __extFlushCallback;");
            AppendLf(sb, "    private void __ScheduleExtLayoutRefresh(NodeArena arena)");
            AppendLf(sb, "    {");
            AppendLf(sb, "        if (!__hasExtToken || RootNode.IsNone || !arena.IsAlive(RootNode)) return;");
            AppendLf(sb, "        ReactiveScheduler.Current.ScheduleAfterFlush(__extFlushCallback ??= __RunScheduledExtLayoutRefresh);");
            AppendLf(sb, "    }");
            AppendLf(sb, "    private void __RunScheduledExtLayoutRefresh()");
            AppendLf(sb, "    {");
            AppendLf(sb, "        var arena = HostNodeArena;");
            AppendLf(sb, "        if (__hasExtToken && arena is not null && !RootNode.IsNone && arena.IsAlive(RootNode))");
            AppendLf(sb, "        {");
            sb.Append("            ").Append(emitCtx.ExtLayoutRefreshMethod).Append("(arena, RootNode, in __lastExtToken);\n");
            AppendLf(sb, "        }");
            AppendLf(sb, "    }");
        }

        if (emitCtx.NeedsUntrackedHelper)
        {
            sb.Append('\n');
            AppendLf(sb, "    private static void __RunUntracked(ReactiveScheduler scheduler, Action action)");
            AppendLf(sb, "    {");
            AppendLf(sb, "        using var scope = scheduler.EnterScope();");
            AppendLf(sb, "        using var shield = new Computed<byte>(() => { action(); return 0; }, scheduler);");
            AppendLf(sb, "        _ = shield.Peek();");
            AppendLf(sb, "    }");
        }
    }

    private static string? GetBuiltInThemeTokenExpr(string tokenType)
    {
        if (string.Equals(tokenType, "AliasToken", StringComparison.Ordinal) ||
            string.Equals(tokenType, "WowUI.Style.AliasToken", StringComparison.Ordinal))
        {
            return "theme.Alias";
        }

        if (string.Equals(tokenType, "MapToken", StringComparison.Ordinal) ||
            string.Equals(tokenType, "WowUI.Style.MapToken", StringComparison.Ordinal))
        {
            return "theme.Alias.Map";
        }

        if (string.Equals(tokenType, "SeedToken", StringComparison.Ordinal) ||
            string.Equals(tokenType, "WowUI.Style.SeedToken", StringComparison.Ordinal))
        {
            return "theme.Alias.Map.Seed";
        }

        return null;
    }

    private static string EmitTemplateElement(StringBuilder sb, EmitContext emitCtx, EmitScope scope, WowTemplateElement elem)
    {
        if (elem.IsCustomComponent)
        {
            return EmitCustomComponent(sb, emitCtx, scope, elem);
        }

        var varName = $"__n{emitCtx.NodeCounter++}";
        var tagEnum = MapTagEnum(elem.Tag);
        var indent = scope.Indent;
        var ctxVar = scope.CtxVar;
        var dispVar = scope.DispVar;
        var loopLocalsReactive = emitCtx.FormatLoopLocals(peek: false);
        var loopLocalsPeek = emitCtx.FormatLoopLocals(peek: true);

        sb.Append(indent).Append("var ").Append(varName).Append(" = ").Append(ctxVar)
          .Append(".CreateElement(ElementTag.").Append(tagEnum)
          .Append(", \"").Append(elem.Tag).Append("\");\n");
        sb.Append(indent).Append("StyleResolver.SetNodeScope(").Append(ctxVar).Append(".Arena, ").Append(varName).Append(", ").Append(emitCtx.StyleKeyExpr).Append(".ScopeId);\n");

        if (scope.ParentVar != null)
        {
            if (scope.IsDirectSlotChild && scope.InsertBeforeVar != null)
            {
                sb.Append(indent).Append(ctxVar).Append(".AttachChild(").Append(scope.ParentVar)
                  .Append(", ").Append(varName).Append(", ").Append(scope.InsertBeforeVar).Append(");\n");
            }
            else
            {
                sb.Append(indent).Append(ctxVar).Append(".Arena.AppendChild(").Append(scope.ParentVar)
                  .Append(", ").Append(varName).Append(");\n");
            }
        }

        var styleBindings = new List<(string PropKey, string RawVal, WowSourceSpan Span)>();
        string? commandExpr = null;
        var commandSpan = WowSourceSpan.Empty;
        string? commandParamExpr = null;
        var commandParamSpan = WowSourceSpan.Empty;
        string? imgSrcRaw = null;
        var imgSrcSpan = WowSourceSpan.Empty;
        string? imgFitRaw = null;
        var imgFitSpan = WowSourceSpan.Empty;

        foreach (var kv in elem.Attributes)
        {
            elem.AttributeValueSpans.TryGetValue(kv.Key, out var valueSpan);

            if (kv.Key == "class")
            {
                var classes = kv.Value.Split(SpaceSeparator, StringSplitOptions.RemoveEmptyEntries);
                foreach (var cls in classes)
                {
                    sb.Append(indent).Append(ctxVar).Append(".Arena.ToggleClass(").Append(varName)
                      .Append(", CssAtomRegistry.Intern(\"").Append(EscapeString(cls)).Append("\"), true);\n");
                }
            }
            else if (kv.Key.StartsWith("class:", StringComparison.Ordinal))
            {
                var cls = kv.Key["class:".Length..];
                var expr = UnwrapBraces(kv.Value);
                var needsExtRefresh = emitCtx.NeedsExtLayoutForClass(cls);
                var inpcChains = ExtractInpcWatchChains(expr, emitCtx);
                if (inpcChains.Count > 0)
                {
                    emitCtx.NeedsInpcHelper = true;
                    var inpcVar = $"__inpc{emitCtx.InpcCounter++}";
                    sb.Append(indent).Append("{ var __arena = ").Append(ctxVar).Append(".Arena; var ").Append(inpcVar)
                      .Append(" = new __InpcObserver(ReactiveScheduler.Current); ").Append(dispVar).Append(".Add(").Append(inpcVar).Append("); ")
                      .Append(dispVar).Append(".Add(new ReactiveEffect(() => { ").Append(inpcVar).Append(".Begin(); try { ")
                      .Append(loopLocalsReactive);
                    AppendInpcWatchStatements(sb, inpcVar, inpcChains);
                    sb.Append("__arena.ToggleClass(").Append(varName)
                      .Append(", CssAtomRegistry.Intern(\"").Append(EscapeString(cls)).Append("\"),");
                    AppendMappedExpression(sb, emitCtx.FilePath, expr, valueSpan, indentSpaces: 12, spaceIfUnmapped: true);
                    sb.Append(");");
                    if (needsExtRefresh)
                    {
                        emitCtx.AppendDynamicExtLayoutRefresh(sb, varName);
                    }
                    sb.Append(" } finally { ").Append(inpcVar).Append(".End(); } })); }\n");
                }
                else if (loopLocalsReactive.Length > 0 || needsExtRefresh)
                {
                    sb.Append(indent).Append("{ var __arena = ").Append(ctxVar).Append(".Arena; ").Append(dispVar)
                      .Append(".Add(new ReactiveEffect(() => { ").Append(loopLocalsReactive)
                      .Append("__arena.ToggleClass(").Append(varName)
                      .Append(", CssAtomRegistry.Intern(\"").Append(EscapeString(cls)).Append("\"),");
                    AppendMappedExpression(sb, emitCtx.FilePath, expr, valueSpan, indentSpaces: 12, spaceIfUnmapped: true);
                    sb.Append(");");
                    if (needsExtRefresh)
                    {
                        emitCtx.AppendDynamicExtLayoutRefresh(sb, varName);
                    }
                    sb.Append(" })); }\n");
                }
                else
                {
                    sb.Append(indent).Append("{ var __arena = ").Append(ctxVar).Append(".Arena; ").Append(dispVar)
                      .Append(".Add(new ReactiveEffect(() => __arena.ToggleClass(")
                      .Append(varName).Append(", CssAtomRegistry.Intern(\"").Append(EscapeString(cls)).Append("\"),");
                    AppendMappedExpression(sb, emitCtx.FilePath, expr, valueSpan, indentSpaces: 12, spaceIfUnmapped: true);
                    sb.Append("))); }\n");
                }
            }
            else if (kv.Key.StartsWith("bind:", StringComparison.Ordinal))
            {
                var targetProp = kv.Key["bind:".Length..];
                if (string.Equals(targetProp, "value", StringComparison.OrdinalIgnoreCase))
                {
                    EmitBindValue(sb, emitCtx, scope, varName, UnwrapBraces(kv.Value), valueSpan, loopLocalsReactive);
                }
            }
            else if (kv.Key.StartsWith("style:", StringComparison.Ordinal))
            {
                var styleProp = kv.Key["style:".Length..];
                styleBindings.Add((styleProp, kv.Value, valueSpan));
            }
            else if (kv.Key.StartsWith("state:", StringComparison.Ordinal))
            {
                var stateName = kv.Key["state:".Length..];
                if (TryMapStateFlag(stateName, out var flagName))
                {
                    var expr = UnwrapBraces(kv.Value);
                    var needsExtRefresh = emitCtx.NeedsExtLayoutForState();
                    var inpcChains = ExtractInpcWatchChains(expr, emitCtx);
                    if (inpcChains.Count > 0)
                    {
                        emitCtx.NeedsInpcHelper = true;
                        var inpcVar = $"__inpc{emitCtx.InpcCounter++}";
                        sb.Append(indent).Append("{ var __arena = ").Append(ctxVar).Append(".Arena; var ").Append(inpcVar)
                          .Append(" = new __InpcObserver(ReactiveScheduler.Current); ").Append(dispVar).Append(".Add(").Append(inpcVar).Append("); ")
                          .Append(dispVar).Append(".Add(new ReactiveEffect(() => { ").Append(inpcVar).Append(".Begin(); try { ")
                          .Append(loopLocalsReactive);
                        AppendInpcWatchStatements(sb, inpcVar, inpcChains);
                        sb.Append("__arena.SetStateFlag(").Append(varName).Append(", ElementStateFlags.").Append(flagName).Append(',');
                        AppendMappedExpression(sb, emitCtx.FilePath, expr, valueSpan, indentSpaces: 12, spaceIfUnmapped: true);
                        sb.Append(");");
                        if (needsExtRefresh)
                        {
                            emitCtx.AppendDynamicExtLayoutRefresh(sb, varName);
                        }
                        sb.Append(" } finally { ").Append(inpcVar).Append(".End(); } })); }\n");
                    }
                    else if (loopLocalsReactive.Length > 0 || needsExtRefresh)
                    {
                        sb.Append(indent).Append("{ var __arena = ").Append(ctxVar).Append(".Arena; ").Append(dispVar)
                          .Append(".Add(new ReactiveEffect(() => { ").Append(loopLocalsReactive)
                          .Append("__arena.SetStateFlag(").Append(varName).Append(", ElementStateFlags.").Append(flagName).Append(',');
                        AppendMappedExpression(sb, emitCtx.FilePath, expr, valueSpan, indentSpaces: 12, spaceIfUnmapped: true);
                        sb.Append(");");
                        if (needsExtRefresh)
                        {
                            emitCtx.AppendDynamicExtLayoutRefresh(sb, varName);
                        }
                        sb.Append(" })); }\n");
                    }
                    else
                    {
                        sb.Append(indent).Append("{ var __arena = ").Append(ctxVar).Append(".Arena; ").Append(dispVar)
                          .Append(".Add(new ReactiveEffect(() => __arena.SetStateFlag(")
                          .Append(varName).Append(", ElementStateFlags.").Append(flagName).Append(',');
                        AppendMappedExpression(sb, emitCtx.FilePath, expr, valueSpan, indentSpaces: 12, spaceIfUnmapped: true);
                        sb.Append("))); }\n");
                    }
                }
            }
            else if (kv.Key.Equals("tabindex", StringComparison.OrdinalIgnoreCase))
            {
                var rawVal = kv.Value.Trim();
                if (IsSingleBraceExpression(rawVal))
                {
                    var expr = UnwrapBraces(rawVal);
                    sb.Append(indent).Append("{ var __arena = ").Append(ctxVar).Append(".Arena; ").Append(dispVar)
                      .Append(".Add(new ReactiveEffect(() => { ").Append(loopLocalsReactive)
                      .Append("__arena.SetTabIndex(").Append(varName).Append(',');
                    AppendMappedExpression(sb, emitCtx.FilePath, expr, valueSpan, indentSpaces: 12, spaceIfUnmapped: true);
                    sb.Append("); })); }\n");
                }
                else if (int.TryParse(rawVal, NumberStyles.Integer, CultureInfo.InvariantCulture, out var tabIdx))
                {
                    sb.Append(indent).Append(ctxVar).Append(".Arena.SetTabIndex(").Append(varName).Append(", ")
                      .Append(tabIdx.ToString(CultureInfo.InvariantCulture)).Append(");\n");
                }
            }
            else if (kv.Key.Equals("draggable", StringComparison.OrdinalIgnoreCase))
            {
                var rawVal = kv.Value.Trim();
                if (IsSingleBraceExpression(rawVal))
                {
                    var expr = UnwrapBraces(rawVal);
                    sb.Append(indent).Append("{ var __arena = ").Append(ctxVar).Append(".Arena; ").Append(dispVar)
                      .Append(".Add(new ReactiveEffect(() => { ").Append(loopLocalsReactive)
                      .Append("__arena.SetDraggable(").Append(varName).Append(',');
                    AppendMappedExpression(sb, emitCtx.FilePath, expr, valueSpan, indentSpaces: 12, spaceIfUnmapped: true);
                    sb.Append("); })); }\n");
                }
                else
                {
                    var isDraggable = rawVal.Length == 0 || rawVal.Equals("true", StringComparison.OrdinalIgnoreCase);
                    sb.Append(indent).Append(ctxVar).Append(".Arena.SetDraggable(").Append(varName).Append(", ")
                      .Append(isDraggable ? "true" : "false").Append(");\n");
                }
            }
            else if (kv.Key.Equals("boundary", StringComparison.OrdinalIgnoreCase))
            {
                var bVal = kv.Value.Trim().ToLowerInvariant();
                var bExpr = bVal switch
                {
                    "repaint" => "NodeBoundaryFlags.RepaintBoundary",
                    "relayout" => "NodeBoundaryFlags.RelayoutBoundary",
                    "both" => "NodeBoundaryFlags.RepaintBoundary | NodeBoundaryFlags.RelayoutBoundary",
                    _ => null
                };
                if (bExpr != null)
                {
                    sb.Append(indent).Append(ctxVar).Append(".Arena.SetBoundaries(").Append(varName).Append(", ")
                      .Append(bExpr).Append(");\n");
                }
            }
            else if (kv.Key.Equals("ref", StringComparison.Ordinal))
            {
                var refExpr = UnwrapBraces(kv.Value);
                sb.Append(indent).Append(refExpr).Append(" = ").Append(varName).Append(";\n");
                sb.Append(indent).Append(dispVar).Append(".Add(new ActionDisposable(() => { if (")
                  .Append(refExpr).Append(" == ").Append(varName).Append(") ").Append(refExpr).Append(" = NodeId.None; }));\n");
            }
            else if (kv.Key.Equals("command", StringComparison.OrdinalIgnoreCase))
            {
                commandExpr = UnwrapBraces(kv.Value);
                commandSpan = valueSpan;
            }
            else if (kv.Key.Equals("commandParameter", StringComparison.OrdinalIgnoreCase) ||
                     kv.Key.Equals("command-parameter", StringComparison.OrdinalIgnoreCase))
            {
                commandParamExpr = UnwrapBraces(kv.Value);
                commandParamSpan = valueSpan;
            }
            else if (tagEnum == "Image" && kv.Key.Equals("src", StringComparison.OrdinalIgnoreCase))
            {
                imgSrcRaw = kv.Value;
                imgSrcSpan = valueSpan;
            }
            else if (tagEnum == "Image" && kv.Key.Equals("fit", StringComparison.OrdinalIgnoreCase))
            {
                imgFitRaw = kv.Value;
                imgFitSpan = valueSpan;
            }
            else if (TryMapEventAttribute(kv.Key, out var eventKindName))
            {
                var expr = UnwrapBraces(kv.Value);
                if (loopLocalsPeek.Length > 0)
                {
                    emitCtx.NeedsLoopEventHelper = true;
                    sb.Append(indent).Append("__BindLoopEvent(").Append(ctxVar).Append(".Arena, ").Append(varName)
                      .Append(", EventKind.").Append(eventKindName).Append(", ref ").Append(dispVar)
                      .Append(", () => { ").Append(loopLocalsPeek).Append("return");
                    AppendMappedExpression(sb, emitCtx.FilePath, expr, valueSpan, indentSpaces: 12, spaceIfUnmapped: true);
                    sb.Append("; });\n");
                }
                else
                {
                    emitCtx.NeedsEventHelper = true;
                    sb.Append(indent).Append("__BindEvent(").Append(ctxVar).Append(".Arena, ").Append(varName)
                      .Append(", EventKind.").Append(eventKindName).Append(", ref ").Append(dispVar).Append(',');
                    AppendMappedExpression(sb, emitCtx.FilePath, expr, valueSpan, indentSpaces: 12, spaceIfUnmapped: true);
                    sb.Append(");\n");
                }
            }
            else if (string.Equals(kv.Key, "id", StringComparison.OrdinalIgnoreCase))
            {
                var rawVal = kv.Value.Trim();
                if (IsSingleBraceExpression(rawVal))
                {
                    var expr = UnwrapBraces(rawVal);
                    var needsExtRefresh = emitCtx.NeedsExtLayoutForId();
                    sb.Append(indent).Append("{ var __arena = ").Append(ctxVar).Append(".Arena; ").Append(dispVar)
                      .Append(".Add(new ReactiveEffect(() => { ").Append(loopLocalsReactive).Append("var __v =");
                    AppendMappedExpression(sb, emitCtx.FilePath, expr, valueSpan, indentSpaces: 12, spaceIfUnmapped: true);
                    sb.Append("; StyleResolver.SetElementId(__arena, ").Append(varName).Append(", __v?.ToString());");
                    if (needsExtRefresh)
                    {
                        emitCtx.AppendDynamicExtLayoutRefresh(sb, varName);
                    }
                    sb.Append(" })); }\n");
                }
                else
                {
                    sb.Append(indent).Append("StyleResolver.SetElementId(").Append(ctxVar).Append(".Arena, ").Append(varName)
                      .Append(", \"").Append(EscapeString(kv.Value)).Append("\");\n");
                }
            }
            else if (kv.Key.StartsWith("data-", StringComparison.OrdinalIgnoreCase))
            {
                var attrName = kv.Key.ToLowerInvariant();
                var rawVal = kv.Value.Trim();
                if (IsSingleBraceExpression(rawVal))
                {
                    var expr = UnwrapBraces(rawVal);
                    var needsExtRefresh = emitCtx.NeedsExtLayoutForAttribute(attrName);
                    var inpcChains = ExtractInpcWatchChains(expr, emitCtx);
                    if (inpcChains.Count > 0)
                    {
                        emitCtx.NeedsInpcHelper = true;
                        var inpcVar = $"__inpc{emitCtx.InpcCounter++}";
                        sb.Append(indent).Append("{ var __arena = ").Append(ctxVar).Append(".Arena; var ").Append(inpcVar)
                          .Append(" = new __InpcObserver(ReactiveScheduler.Current); ").Append(dispVar).Append(".Add(").Append(inpcVar).Append("); ")
                          .Append(dispVar).Append(".Add(new ReactiveEffect(() => { ").Append(inpcVar).Append(".Begin(); try { ")
                          .Append(loopLocalsReactive);
                        AppendInpcWatchStatements(sb, inpcVar, inpcChains);
                        sb.Append("var __v =");
                        AppendMappedExpression(sb, emitCtx.FilePath, expr, valueSpan, indentSpaces: 12, spaceIfUnmapped: true);
                        sb.Append("; StyleResolver.SetDataAttribute(__arena, ")
                          .Append(varName).Append(", \"").Append(EscapeString(attrName)).Append("\", $\"{__v}\");");
                        if (needsExtRefresh)
                        {
                            emitCtx.AppendDynamicExtLayoutRefresh(sb, varName);
                        }
                        sb.Append(" } finally { ").Append(inpcVar).Append(".End(); } })); }\n");
                    }
                    else
                    {
                        sb.Append(indent).Append("{ var __arena = ").Append(ctxVar).Append(".Arena; ").Append(dispVar)
                          .Append(".Add(new ReactiveEffect(() => { ").Append(loopLocalsReactive).Append("var __v =");
                        AppendMappedExpression(sb, emitCtx.FilePath, expr, valueSpan, indentSpaces: 12, spaceIfUnmapped: true);
                        sb.Append("; StyleResolver.SetDataAttribute(__arena, ")
                          .Append(varName).Append(", \"").Append(EscapeString(attrName)).Append("\", $\"{__v}\");");
                        if (needsExtRefresh)
                        {
                            emitCtx.AppendDynamicExtLayoutRefresh(sb, varName);
                        }
                        sb.Append(" })); }\n");
                    }
                }
                else
                {
                    sb.Append(indent).Append("StyleResolver.SetDataAttribute(").Append(ctxVar).Append(".Arena, ").Append(varName)
                      .Append(", \"").Append(EscapeString(attrName)).Append("\", \"")
                      .Append(EscapeString(kv.Value)).Append("\");\n");
                }
            }
        }

        if (commandExpr != null)
        {
            EmitCommandBinding(sb, emitCtx, scope, varName, commandExpr, commandSpan, commandParamExpr, commandParamSpan, loopLocalsReactive);
        }

        if (styleBindings.Count > 0)
        {
            EmitInlineStyleBindings(sb, emitCtx, scope, varName, styleBindings, loopLocalsReactive);
        }

        if (imgSrcRaw != null || imgFitRaw != null)
        {
            EmitImageBinding(sb, emitCtx, scope, varName, imgSrcRaw, imgSrcSpan, imgFitRaw, imgFitSpan, loopLocalsReactive);
        }

        if (emitCtx.HasExtendedLayout && scope.InDynamicScope)
        {
            sb.Append(indent).Append("if (__hasExtToken) ApplyExtendedLayoutNode(")
              .Append(ctxVar).Append(".Arena, ").Append(varName).Append(", in __lastExtToken);\n");
        }

        // Partition child nodes into inline text/interpolations vs structural children (elements & control-flow)
        var textParts = new List<WowTemplateNode>();
        var structuralChildren = new List<WowTemplateNode>();
        for (var i = 0; i < elem.ChildNodes.Count; i++)
        {
            var cn = elem.ChildNodes[i];
            if (cn is WowTemplateTextNode or WowTemplateInterpolationNode)
            {
                textParts.Add(cn);
            }
            else
            {
                structuralChildren.Add(cn);
            }
        }

        EmitElementTextContent(sb, emitCtx, scope, elem, varName, textParts, loopLocalsReactive);

        if (structuralChildren.Count > 0)
        {
            // Descending into a container element resets IsDirectSlotChild to false so nested slots anchor inside varName (NOT outer slot!),
            // while preserving InDynamicScope so child components inside @if/@for/slots bind disposal to the branch DisposableBag!
            var childScope = new EmitScope(ctxVar, dispVar, parentVar: varName, insertBeforeVar: null, isDirectSlotChild: false, inDynamicScope: scope.InDynamicScope, indent: indent);
            EmitNodeSequence(sb, emitCtx, childScope, structuralChildren);
        }

        return varName;
    }

    private static string EmitCustomComponent(StringBuilder sb, EmitContext emitCtx, EmitScope scope, WowTemplateElement elem)
    {
        var compVar = $"__k{emitCtx.ComponentCounter++}";
        var indent = scope.Indent;
        var ctxVar = scope.CtxVar;
        var dispVar = scope.DispVar;
        var loopLocalsReactive = emitCtx.FormatLoopLocals(peek: false);

        sb.Append(indent).Append("var ").Append(compVar).Append(" = new ").Append(elem.Tag).Append("();\n");

        string? refExpr = null;
        var reactiveProps = new List<WowTemplateAttributeNode>();

        for (var i = 0; i < elem.AttributeNodes.Count; i++)
        {
            var attr = elem.AttributeNodes[i];
            if (attr.Kind == WowAttributeKind.SlotTarget)
            {
                continue;
            }
            if (attr.Kind == WowAttributeKind.Ref)
            {
                refExpr = UnwrapBraces(attr.Value);
                continue;
            }
            if (attr.IsBooleanShorthand)
            {
                sb.Append(indent).Append(compVar).Append('.').Append(attr.Name).Append(" = true;\n");
                continue;
            }
            if (!attr.IsExpression)
            {
                sb.Append(indent).Append(compVar).Append('.').Append(attr.Name)
                  .Append(" = \"").Append(EscapeString(attr.Value)).Append("\";\n");
                continue;
            }

            // Sync all expression props (including dynamic callback props like OnClick={Handler.Value}) uniformly
            reactiveProps.Add(attr);
        }

        // Partition children into DefaultSlot and named slots (<template slot="name"> or <elem slot="name">)
        var defaultSlotNodes = new List<WowTemplateNode>();
        var namedSlots = new Dictionary<string, List<WowTemplateNode>>(StringComparer.Ordinal);
        var namedSlotOrder = new List<string>();

        for (var i = 0; i < elem.ChildNodes.Count; i++)
        {
            var child = elem.ChildNodes[i];
            if (child is WowTemplateElement childElem &&
                TryGetSlotTargetName(childElem, out var slotName))
            {
                if (!namedSlots.TryGetValue(slotName, out var list))
                {
                    list = [];
                    namedSlots[slotName] = list;
                    namedSlotOrder.Add(slotName);
                }

                if (string.Equals(childElem.Tag, "template", StringComparison.OrdinalIgnoreCase))
                {
                    // Unwrap <template slot="footer">...</template> without emitting a wrapper element
                    for (var j = 0; j < childElem.ChildNodes.Count; j++)
                    {
                        list.Add(childElem.ChildNodes[j]);
                    }
                }
                else
                {
                    list.Add(childElem);
                }
            }
            else
            {
                defaultSlotNodes.Add(child);
            }
        }

        if (defaultSlotNodes.Count > 0)
        {
            sb.Append(indent).Append(compVar).Append(".DefaultSlot = ");
            EmitWowSlotLambda(sb, emitCtx, indent + "    ", defaultSlotNodes, leadingIndentOnFirstLine: false);
            sb.Append(";\n");
        }

        for (var i = 0; i < namedSlotOrder.Count; i++)
        {
            var name = namedSlotOrder[i];
            sb.Append(indent).Append(compVar).Append(".SetSlot(\"").Append(EscapeString(name)).Append("\", ");
            EmitWowSlotLambda(sb, emitCtx, indent + "    ", namedSlots[name], leadingIndentOnFirstLine: false);
            sb.Append(");\n");
        }

        var mountedFlagVar = $"{compVar}_m";
        if (reactiveProps.Count > 0)
        {
            emitCtx.NeedsUntrackedHelper = true;
            var propInpcChains = new List<InpcWatchChain>();
            for (var i = 0; i < reactiveProps.Count; i++)
            {
                MergeInpcWatchChains(propInpcChains, ExtractInpcWatchChains(UnwrapBraces(reactiveProps[i].Value), emitCtx));
            }

            var schedVar = $"{compVar}_s";
            var effectVar = $"{compVar}_e";
            string? propInpcVar = null;
            sb.Append(indent).Append("var ").Append(mountedFlagVar).Append(" = false;\n");
            sb.Append(indent).Append("var ").Append(schedVar).Append(" = ReactiveScheduler.Current;\n");
            if (propInpcChains.Count > 0)
            {
                emitCtx.NeedsInpcHelper = true;
                propInpcVar = $"__inpc{emitCtx.InpcCounter++}";
                sb.Append(indent).Append("var ").Append(propInpcVar).Append(" = new __InpcObserver(").Append(schedVar).Append(");\n");
                sb.Append(indent).Append(dispVar).Append(".Add(").Append(propInpcVar).Append(");\n");
            }
            sb.Append(indent).Append("ReactiveEffect? ").Append(effectVar).Append(" = null;\n");
            sb.Append(indent).Append(effectVar).Append(" = new ReactiveEffect(() =>\n");
            sb.Append(indent).Append("{\n");
            sb.Append(indent).Append("    if (").Append(mountedFlagVar).Append(" && ").Append(compVar).Append(".RootNode.IsNone)\n");
            sb.Append(indent).Append("    {\n");
            if (refExpr != null)
            {
                sb.Append(indent).Append("        if (ReferenceEquals(").Append(refExpr).Append(", ").Append(compVar)
                  .Append(")) ").Append(refExpr).Append(" = default!;\n");
            }
            if (propInpcVar != null)
            {
                sb.Append(indent).Append("        ").Append(propInpcVar).Append(".Dispose();\n");
            }
            sb.Append(indent).Append("        ").Append(effectVar).Append("?.Dispose();\n");
            sb.Append(indent).Append("        return;\n");
            sb.Append(indent).Append("    }\n");
            if (propInpcVar != null)
            {
                sb.Append(indent).Append("    ").Append(propInpcVar).Append(".Begin();\n");
                sb.Append(indent).Append("    try\n");
                sb.Append(indent).Append("    {\n");
            }
            var bodyIndent = propInpcVar != null ? indent + "        " : indent + "    ";
            if (loopLocalsReactive.Length > 0)
            {
                sb.Append(bodyIndent).Append(loopLocalsReactive).Append('\n');
            }
            if (propInpcVar != null)
            {
                sb.Append(bodyIndent);
                AppendInpcWatchStatements(sb, propInpcVar, propInpcChains);
                sb.Append('\n');
            }
            for (var i = 0; i < reactiveProps.Count; i++)
            {
                var p = reactiveProps[i];
                var expr = UnwrapBraces(p.Value);
                sb.Append(bodyIndent).Append(compVar).Append('.').Append(p.Name).Append(" =");
                AppendMappedExpression(sb, emitCtx.FilePath, expr, p.ValueSpan, indentSpaces: 12, spaceIfUnmapped: true);
                sb.Append(";\n");
            }
            if (propInpcVar != null)
            {
                sb.Append(indent).Append("    }\n");
                sb.Append(indent).Append("    finally\n");
                sb.Append(indent).Append("    {\n");
                sb.Append(indent).Append("        ").Append(propInpcVar).Append(".End();\n");
                sb.Append(indent).Append("    }\n");
            }
            sb.Append(indent).Append("    if (").Append(mountedFlagVar).Append(" && !").Append(compVar)
              .Append(".RootNode.IsNone) __RunUntracked(").Append(schedVar).Append(", ").Append(compVar).Append(".OnParametersUpdated);\n");
            sb.Append(indent).Append("}, ").Append(schedVar).Append(");\n");
            sb.Append(indent).Append(dispVar).Append(".Add(").Append(effectVar).Append(");\n");
        }

        var parentArg = scope.ParentVar ?? "NodeId.None";
        var insertBeforeArg = scope.IsDirectSlotChild && scope.InsertBeforeVar != null ? scope.InsertBeforeVar : "NodeId.None";

        if (!scope.InDynamicScope)
        {
            sb.Append(indent).Append("MountChild(").Append(compVar).Append(", ").Append(ctxVar).Append(".Arena, ")
              .Append(parentArg).Append(", ").Append(insertBeforeArg).Append(");\n");
        }
        else
        {
            sb.Append(indent).Append(ctxVar).Append(".MountChild(").Append(compVar).Append(", ")
              .Append(parentArg).Append(", ref ").Append(dispVar).Append(", ").Append(insertBeforeArg).Append(");\n");
        }

        if (reactiveProps.Count > 0)
        {
            sb.Append(indent).Append(mountedFlagVar).Append(" = true;\n");
        }

        if (refExpr != null)
        {
            sb.Append(indent).Append(refExpr).Append(" = ").Append(compVar).Append(";\n");
            sb.Append(indent).Append(dispVar).Append(".Add(new ActionDisposable(() => { if (ReferenceEquals(")
              .Append(refExpr).Append(", ").Append(compVar).Append(")) ").Append(refExpr).Append(" = default!; }));\n");
        }

        return compVar + ".RootNode";
    }

    private static bool TryGetSlotTargetName(WowTemplateElement elem, out string slotName)
    {
        for (var i = 0; i < elem.AttributeNodes.Count; i++)
        {
            var a = elem.AttributeNodes[i];
            if (a.Kind == WowAttributeKind.SlotTarget && !string.IsNullOrWhiteSpace(a.Value))
            {
                slotName = a.Value.Trim();
                return true;
            }
        }
        slotName = string.Empty;
        return false;
    }

    private static HashSet<string> CollectDeclaredSignalNames(WowUiDocument doc)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < doc.Params.Count; i++)
        {
            var t = doc.Params[i].TypeName.Trim();
            if (t.StartsWith("Signal<", StringComparison.Ordinal) ||
                t.StartsWith("WowUI.Reactive.Signal<", StringComparison.Ordinal))
            {
                names.Add(doc.Params[i].PropertyName);
            }
        }

        var script = doc.ScriptCode;
        if (string.IsNullOrWhiteSpace(script)) return names;

        var pos = 0;
        var len = script.Length;
        while (pos < len)
        {
            var c = script[pos];
            // Skip line comments, block comments, string literals, and char literals so commented examples never pollute DeclaredSignalNames.
            if (c == '/' && pos + 1 < len && script[pos + 1] == '/')
            {
                pos += 2;
                while (pos < len && script[pos] != '\r' && script[pos] != '\n') pos++;
                continue;
            }
            if (c == '/' && pos + 1 < len && script[pos + 1] == '*')
            {
                var closeIdx = script.IndexOf("*/", pos + 2, StringComparison.Ordinal);
                pos = closeIdx >= 0 ? closeIdx + 2 : len;
                continue;
            }
            if (WowUiLexer.TrySkipCSharpStringLiteral(script, ref pos, len))
            {
                continue;
            }
            if (c == '\'')
            {
                WowUiLexer.SkipCSharpCharLiteral(script, ref pos, len);
                continue;
            }

            if (c != 'S' || pos + 7 > len || string.Compare(script, pos, "Signal<", 0, 7, StringComparison.Ordinal) != 0)
            {
                pos++;
                continue;
            }

            var idx = pos;
            // Ensure word boundary before "Signal<" (allow '.' for WowUI.Reactive.Signal<)
            if (idx > 0 && (char.IsLetterOrDigit(script[idx - 1]) || script[idx - 1] == '_'))
            {
                pos = idx + 7;
                continue;
            }

            // Skip balanced generic type arguments '<...>'
            var cursor = idx + 6;
            var depth = 0;
            while (cursor < len)
            {
                if (script[cursor] == '<') depth++;
                else if (script[cursor] == '>')
                {
                    depth--;
                    if (depth == 0) { cursor++; break; }
                }
                cursor++;
            }
            if (depth != 0) break;

            // Optional nullable '?' after Signal<T>
            if (cursor < len && script[cursor] == '?') cursor++;

            var wsStart = cursor;
            while (cursor < len && (script[cursor] == ' ' || script[cursor] == '\t')) cursor++;
            if (cursor > wsStart && cursor < len && (char.IsLetter(script[cursor]) || script[cursor] == '_'))
            {
                var idStart = cursor++;
                while (cursor < len && (char.IsLetterOrDigit(script[cursor]) || script[cursor] == '_')) cursor++;
                var ident = script[idStart..cursor];
                if (ident is not "new" and not "where" and not "return")
                {
                    names.Add(ident);
                }
            }

            pos = cursor;
        }

        return names;
    }

    private sealed class InpcWatchChain(string root, List<string> segments)
    {
        public string Root { get; } = root;
        public List<string> Segments { get; } = segments;
    }

    private static HashSet<string> CollectDeclaredValueRoots(WowUiDocument doc, HashSet<string> declaredSignalNames)
    {
        var roots = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < doc.Params.Count; i++)
        {
            var p = doc.Params[i];
            if (!declaredSignalNames.Contains(p.PropertyName) && !IsKnownNonInpcType(p.TypeName))
            {
                roots.Add(p.PropertyName);
            }
        }

        var script = doc.ScriptCode;
        if (string.IsNullOrWhiteSpace(script))
        {
            return roots;
        }

        var pos = 0;
        var len = script.Length;
        var headerTokens = new List<string>(8);
        var savedFieldTypeTokens = new List<string>(4);
        var headerHasParen = false;
        var skippingInitializer = false;

        while (pos < len)
        {
            SkipWhitespaceAndComments(script, ref pos);
            if (pos >= len) break;

            var c = script[pos];

            if (c == '\'')
            {
                WowUiLexer.SkipCSharpCharLiteral(script, ref pos, len);
                continue;
            }
            if (WowUiLexer.TrySkipCSharpStringLiteral(script, ref pos, len))
            {
                continue;
            }

            // Skip top-level attribute lists such as [ObservableProperty] when not inside a declaration header
            if (c == '[' && headerTokens.Count == 0 && !skippingInitializer)
            {
                SkipBalanced(script, ref pos, '[', ']');
                continue;
            }

            if (c == '{')
            {
                if (skippingInitializer)
                {
                    // Object / collection / lambda initializer inside '=' or '=>' — stay in skippingInitializer until ';' or ','.
                    SkipBalanced(script, ref pos, '{', '}');
                    continue;
                }

                if (!headerHasParen)
                {
                    TryAddDeclaredMemberRoot(headerTokens, declaredSignalNames, roots);
                }
                headerTokens.Clear();
                savedFieldTypeTokens.Clear();
                headerHasParen = false;
                SkipBalanced(script, ref pos, '{', '}');
                // Skip optional property initializer after '}' (e.g. "public MyVm Vm { get; } = new() { ... };")
                SkipWhitespaceAndComments(script, ref pos);
                if (pos < len && script[pos] == '=')
                {
                    skippingInitializer = true;
                    pos += (pos + 1 < len && script[pos + 1] == '>') ? 2 : 1;
                }
                continue;
            }

            if (c == ';')
            {
                if (!skippingInitializer && !headerHasParen)
                {
                    TryAddDeclaredMemberRoot(headerTokens, declaredSignalNames, roots);
                }
                headerTokens.Clear();
                savedFieldTypeTokens.Clear();
                headerHasParen = false;
                skippingInitializer = false;
                pos++;
                continue;
            }

            if (c == '=' && !skippingInitializer)
            {
                var isArrow = pos + 1 < len && script[pos + 1] == '>';
                savedFieldTypeTokens.Clear();
                if (!headerHasParen)
                {
                    TryAddDeclaredMemberRoot(headerTokens, declaredSignalNames, roots);
                    // Preserve leading modifiers + type tokens for multi-declarator fields (e.g. "private MyVm _a = new(), _b = new();")
                    if (!isArrow && headerTokens.Count >= 2)
                    {
                        for (var i = 0; i < headerTokens.Count - 1; i++)
                        {
                            savedFieldTypeTokens.Add(headerTokens[i]);
                        }
                    }
                }
                headerTokens.Clear();
                headerHasParen = false;
                skippingInitializer = true;
                pos += isArrow ? 2 : 1;
                continue;
            }

            if (skippingInitializer)
            {
                if (c == '(') SkipBalanced(script, ref pos, '(', ')');
                else if (c == '[') SkipBalanced(script, ref pos, '[', ']');
                else if (c == ',' && savedFieldTypeTokens.Count > 0)
                {
                    // Next declarator in a multi-field declaration after an initialized field
                    headerTokens.Clear();
                    for (var i = 0; i < savedFieldTypeTokens.Count; i++)
                    {
                        headerTokens.Add(savedFieldTypeTokens[i]);
                    }
                    skippingInitializer = false;
                    pos++;
                }
                else pos++;
                continue;
            }

            if (c == '(')
            {
                headerHasParen = true;
                SkipBalanced(script, ref pos, '(', ')');
                continue;
            }

            if (c == '<')
            {
                var start = pos;
                SkipBalanced(script, ref pos, '<', '>');
                var genericArg = script[start..pos];
                if (headerTokens.Count > 0)
                {
                    headerTokens[^1] += genericArg;
                }
                continue;
            }

            if (c == '[')
            {
                var start = pos;
                SkipBalanced(script, ref pos, '[', ']');
                var bracket = script[start..pos];
                if (headerTokens.Count > 0)
                {
                    headerTokens[^1] += bracket;
                }
                continue;
            }

            if (c is '.' or '?' or ':')
            {
                var tokenStr = (c == ':' && pos + 1 < len && script[pos + 1] == ':') ? "::" : c.ToString();
                pos += tokenStr.Length;
                if (headerTokens.Count > 0)
                {
                    headerTokens[^1] += tokenStr;
                }
                continue;
            }

            if (char.IsLetter(c) || c == '_')
            {
                var start = pos++;
                while (pos < len && (char.IsLetterOrDigit(script[pos]) || script[pos] == '_')) pos++;
                var ident = script[start..pos];
                if (headerTokens.Count > 0 &&
                    (headerTokens[^1].EndsWith('.') ||
                     headerTokens[^1].EndsWith("::", StringComparison.Ordinal)))
                {
                    headerTokens[^1] += ident;
                }
                else
                {
                    headerTokens.Add(ident);
                }
                continue;
            }

            if (c == ',')
            {
                if (!headerHasParen)
                {
                    TryAddDeclaredMemberRoot(headerTokens, declaredSignalNames, roots);
                    // Retain type tokens before the comma for multi-field declarations (e.g. "private MyVm _a, _b;")
                    if (headerTokens.Count >= 2)
                    {
                        headerTokens.RemoveAt(headerTokens.Count - 1);
                    }
                }
                pos++;
                continue;
            }

            pos++;
        }

        return roots;
    }

    private static void TryAddDeclaredMemberRoot(
        List<string> headerTokens,
        HashSet<string> declaredSignalNames,
        HashSet<string> roots)
    {
        if (headerTokens.Count < 2) return;

        var idx = 0;
        while (idx < headerTokens.Count && IsMemberModifier(headerTokens[idx]))
        {
            if (string.Equals(headerTokens[idx], "const", StringComparison.Ordinal))
            {
                return;
            }
            idx++;
        }

        if (headerTokens.Count - idx < 2) return;

        var first = headerTokens[idx];
        if (first is "class" or "struct" or "record" or "interface" or
            "enum" or "delegate" or "event" or "namespace" or
            "using" or "void" or "operator" or "implicit" or
            "explicit")
        {
            return;
        }

        var memberName = headerTokens[^1];
        if (!IsSimpleIdent(memberName) || IsCSharpKeyword(memberName) || declaredSignalNames.Contains(memberName))
        {
            return;
        }

        var typeName = headerTokens[^2];
        if (headerTokens.Count - idx > 2)
        {
            // E.g. "ref readonly MyType Field" or multi-part declaration
            var sb = new StringBuilder();
            for (var i = idx; i < headerTokens.Count - 1; i++)
            {
                if (sb.Length > 0) sb.Append(' ');
                sb.Append(headerTokens[i]);
            }
            typeName = sb.ToString();
        }

        if (!IsKnownNonInpcType(typeName))
        {
            roots.Add(memberName);
        }
    }

    private static bool IsMemberModifier(string token) => token switch
    {
        "public" or "private" or "protected" or "internal" or "static" or "readonly" or
        "volatile" or "new" or "required" or "virtual" or "override" or "sealed" or
        "abstract" or "partial" or "unsafe" or "extern" or "ref" or "file" or "scoped" or "const" => true,
        _ => false
    };

    private static bool IsKnownNonInpcType(string rawType)
    {
        var t = rawType.Trim();
        while (t.EndsWith('?')) t = t[..^1].TrimEnd();
        if (t.StartsWith("global::", StringComparison.Ordinal)) t = t["global::".Length..];
        if (t.StartsWith("System.", StringComparison.Ordinal)) t = t["System.".Length..];
        if (t.StartsWith("WowUI.Reactive.", StringComparison.Ordinal)) t = t["WowUI.Reactive.".Length..];
        if (t.StartsWith("WowUI.Core.", StringComparison.Ordinal)) t = t["WowUI.Core.".Length..];
        if (t.StartsWith("WowUI.Style.", StringComparison.Ordinal)) t = t["WowUI.Style.".Length..];

        if (t.StartsWith("Signal<", StringComparison.Ordinal) ||
            t.StartsWith("IReadOnlySignal<", StringComparison.Ordinal) ||
            t.StartsWith("Computed<", StringComparison.Ordinal) ||
            t.StartsWith("Action<", StringComparison.Ordinal) ||
            t.StartsWith("Func<", StringComparison.Ordinal))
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
            "DateTimeOffset" or "TimeSpan" or "Action" or "NodeId" or "ColorRgba" or
            "EdgeInsets" or "LayoutRect" or "CssLength" or "CssEdgeInsets" or
            "ElementTag" or "ElementStateFlags" or "DirtyFlags" or
            "VirtualKey" or "KeyModifiers" => true,
            _ => false
        };
    }

    private static bool IsCSharpKeyword(string ident) => ident switch
    {
        "abstract" or "as" or "base" or "bool" or "break" or "byte" or "case" or "catch" or
        "char" or "checked" or "class" or "const" or "continue" or "decimal" or "default" or
        "delegate" or "do" or "double" or "else" or "enum" or "event" or "explicit" or "extern" or
        "false" or "finally" or "fixed" or "float" or "for" or "foreach" or "goto" or "if" or
        "implicit" or "in" or "int" or "interface" or "internal" or "is" or "lock" or "long" or
        "namespace" or "new" or "null" or "object" or "operator" or "out" or "override" or
        "params" or "private" or "protected" or "public" or "readonly" or "ref" or "return" or
        "sbyte" or "sealed" or "short" or "sizeof" or "stackalloc" or "static" or "string" or
        "struct" or "switch" or "this" or "throw" or "true" or "try" or "typeof" or "uint" or
        "ulong" or "unchecked" or "unsafe" or "ushort" or "using" or "virtual" or "void" or
        "volatile" or "while" or "nameof" or "var" => true,
        _ => false
    };

    private static bool TryScanInterpolatedStringStart(
        string expr,
        int pos,
        int end,
        out int dollarCount,
        out bool isVerbatim,
        out int quoteCount,
        out int bodyStart)
    {
        dollarCount = 0;
        isVerbatim = false;
        quoteCount = 0;
        bodyStart = pos;
        if (pos >= end) return false;

        var scan = pos;
        if (expr[scan] == '@')
        {
            isVerbatim = true;
            scan++;
            var dStart = scan;
            while (scan < end && expr[scan] == '$') scan++;
            dollarCount = scan - dStart;
        }
        else if (expr[scan] == '$')
        {
            var dStart = scan;
            while (scan < end && expr[scan] == '$') scan++;
            dollarCount = scan - dStart;
            if (scan < end && expr[scan] == '@')
            {
                isVerbatim = true;
                scan++;
            }
        }

        if (dollarCount <= 0 || scan >= end || expr[scan] != '"')
        {
            return false;
        }

        var qStart = scan;
        while (scan < end && expr[scan] == '"') scan++;
        quoteCount = scan - qStart;
        if (isVerbatim || quoteCount < 3)
        {
            quoteCount = 1;
            bodyStart = qStart + 1;
            return true;
        }

        bodyStart = scan;
        return true;
    }

    private static List<InpcWatchChain> ExtractInpcWatchChains(string expr, EmitContext emitCtx)
    {
        var result = new List<InpcWatchChain>();
        if (string.IsNullOrWhiteSpace(expr)) return result;

        var activeRoots = new HashSet<string>(StringComparer.Ordinal) { "this" };
        foreach (var r in emitCtx.DeclaredValueRoots) activeRoots.Add(r);
        for (var i = 0; i < emitCtx.LoopScopes.Count; i++)
        {
            if (!emitCtx.LoopScopes[i].IsIndex)
            {
                activeRoots.Add(emitCtx.LoopScopes[i].VarName);
            }
        }

        ExtractInpcWatchChainsCore(expr, 0, expr.Length, activeRoots, emitCtx.DeclaredSignalNames, result);
        return result;
    }

    private static void ExtractInpcWatchChainsCore(
        string expr,
        int start,
        int end,
        HashSet<string> activeRoots,
        HashSet<string> signalNames,
        List<InpcWatchChain> result)
    {
        var pos = start;
        var prevToken = string.Empty;

        while (pos < end)
        {
            var c = expr[pos];
            if (char.IsWhiteSpace(c)) { pos++; continue; }

            // Comments
            if (c == '/' && pos + 1 < end && expr[pos + 1] == '/')
            {
                pos += 2;
                while (pos < end && expr[pos] != '\n') pos++;
                continue;
            }
            if (c == '/' && pos + 1 < end && expr[pos + 1] == '*')
            {
                pos += 2;
                while (pos + 1 < end && !(expr[pos] == '*' && expr[pos + 1] == '/')) pos++;
                pos = Math.Min(end, pos + 2);
                continue;
            }

            // Interpolated strings ($"...", @$"...", $@"...", $$"...", $"""...""", $$"""...""") — recursively scan {hole} expressions
            if (TryScanInterpolatedStringStart(expr, pos, end, out var dollarCount, out var isVerbatim, out var quoteCount, out var bodyStart))
            {
                pos = bodyStart;
                var isRaw = !isVerbatim && quoteCount >= 3;
                while (pos < end)
                {
                    var sc = expr[pos];
                    if (isRaw)
                    {
                        if (sc == '"')
                        {
                            var qRun = 0;
                            while (pos < end && expr[pos] == '"') { qRun++; pos++; }
                            if (qRun >= quoteCount) break;
                            continue;
                        }
                    }
                    else if (isVerbatim)
                    {
                        if (sc == '"')
                        {
                            if (pos + 1 < end && expr[pos + 1] == '"') { pos += 2; continue; }
                            pos++;
                            break;
                        }
                    }
                    else
                    {
                        if (sc == '\\' && pos + 1 < end) { pos += 2; continue; }
                        if (sc == '"') { pos++; break; }
                    }

                    if (sc == '{')
                    {
                        var braceRun = 0;
                        while (pos + braceRun < end && expr[pos + braceRun] == '{') braceRun++;
                        if (dollarCount == 1)
                        {
                            var escapedPairs = braceRun / 2;
                            pos += escapedPairs * 2;
                            if ((braceRun & 1) == 0)
                            {
                                continue;
                            }
                            var holeStart = pos + 1;
                            var bracePos = pos;
                            if (WowUiLexer.TrySkipBalancedBraces(expr, ref bracePos, end))
                            {
                                var holeEnd = FindInterpolationHoleExpressionEnd(expr, holeStart, bracePos - 1);
                                ExtractInpcWatchChainsCore(expr, holeStart, holeEnd, activeRoots, signalNames, result);
                                pos = bracePos;
                                continue;
                            }
                        }
                        else if (braceRun >= dollarCount)
                        {
                            var extraLiteralBraces = braceRun - dollarCount;
                            pos += extraLiteralBraces;
                            var holeOpen = pos + dollarCount - 1;
                            var holeStart = holeOpen + 1;
                            var bracePos = holeOpen;
                            if (WowUiLexer.TrySkipBalancedBraces(expr, ref bracePos, end))
                            {
                                var holeEnd = FindInterpolationHoleExpressionEnd(expr, holeStart, bracePos - 1);
                                ExtractInpcWatchChainsCore(expr, holeStart, holeEnd, activeRoots, signalNames, result);
                                pos = bracePos;
                                var consumedClose = 1;
                                while (consumedClose < dollarCount && pos < end && expr[pos] == '}')
                                {
                                    pos++;
                                    consumedClose++;
                                }
                                continue;
                            }
                        }
                        else
                        {
                            pos += braceRun;
                            continue;
                        }
                    }
                    pos++;
                }
                prevToken = "\"\"";
                continue;
            }

            // Regular / verbatim / raw strings and char literals
            if (c == '\'')
            {
                WowUiLexer.SkipCSharpCharLiteral(expr, ref pos, end);
                prevToken = "\"\"";
                continue;
            }
            if (WowUiLexer.TrySkipCSharpStringLiteral(expr, ref pos, end))
            {
                prevToken = "\"\"";
                continue;
            }

            // Identifiers & chained member accesses
            if (char.IsLetter(c) || c == '_')
            {
                var idStart = pos++;
                while (pos < end && (char.IsLetterOrDigit(expr[pos]) || expr[pos] == '_')) pos++;
                var ident = expr[idStart..pos];

                // Compile-time operators (nameof/typeof/sizeof) never evaluate their argument at runtime
                if (ident is "nameof" or "typeof" or "sizeof")
                {
                    var parenPos = pos;
                    while (parenPos < end && char.IsWhiteSpace(expr[parenPos])) parenPos++;
                    if (parenPos < end && expr[parenPos] == '(')
                    {
                        SkipBalanced(expr, ref parenPos, '(', ')');
                        pos = Math.Min(end, parenPos);
                        prevToken = ")";
                        continue;
                    }
                }

                var disqualifiedPrev =
                    prevToken is "." or "?." or "::" or "->" or
                    "new" or "typeof" or "nameof" or
                    "default" or "is" or "as" or "case";

                if (!disqualifiedPrev && activeRoots.Contains(ident))
                {
                    var probe = pos;
                    SkipChainSpacesAndBang(expr, ref probe, end);

                    // Skip lambda parameters (e.g. "x => ..."), method calls ("foo(...)"), or named arguments ("foo: ...")
                    var isChainStart =
                        (probe < end && expr[probe] == '.') ||
                        (probe + 1 < end && expr[probe] == '?' && expr[probe + 1] == '.');

                    if (isChainStart)
                    {
                        var segments = new List<string>(3);
                        var scan = probe;
                        while (scan < end)
                        {
                            if (expr[scan] == '.') scan++;
                            else if (scan + 1 < end && expr[scan] == '?' && expr[scan + 1] == '.') scan += 2;
                            else break;

                            while (scan < end && char.IsWhiteSpace(expr[scan])) scan++;
                            if (scan >= end || !(char.IsLetter(expr[scan]) || expr[scan] == '_')) break;

                            var segStart = scan++;
                            while (scan < end && (char.IsLetterOrDigit(expr[scan]) || expr[scan] == '_')) scan++;
                            var segName = expr[segStart..scan];

                            var afterSeg = scan;
                            while (afterSeg < end && char.IsWhiteSpace(expr[afterSeg])) afterSeg++;

                            // Stop before method calls (".ToUpper()"), generic method calls (".Cast<T>()"), or inline assignments.
                            // Do NOT confuse '<' / '<=' comparison operators (e.g. "ViewModel.Count < 10") with generic invocations.
                            if (afterSeg < end &&
                                (expr[afterSeg] == '(' ||
                                 (expr[afterSeg] == '<' && IsGenericMethodInvocation(expr, afterSeg, end))))
                            {
                                break;
                            }
                            if (afterSeg < end && expr[afterSeg] == '=' &&
                                !(afterSeg + 1 < end && (expr[afterSeg + 1] == '=' || expr[afterSeg + 1] == '>')))
                            {
                                break;
                            }

                            if (segments.Count == 0 && signalNames.Contains(ident) &&
                                string.Equals(segName, "Value", StringComparison.Ordinal))
                            {
                                break;
                            }

                            segments.Add(segName);
                            SkipChainSpacesAndBang(expr, ref scan, end);
                            if (scan < end && (expr[scan] == '.' || (scan + 1 < end && expr[scan] == '?' && expr[scan + 1] == '.')))
                            {
                                continue;
                            }
                            break;
                        }

                        if (segments.Count > 0)
                        {
                            AddUniqueInpcChain(result, new InpcWatchChain(ident, segments));
                            pos = scan;
                            prevToken = segments[^1];
                            continue;
                        }
                    }
                }

                prevToken = ident;
                continue;
            }

            // Multi-char operators
            if (c == '?' && pos + 1 < end && expr[pos + 1] == '.') { prevToken = "?."; pos += 2; continue; }
            if (c == ':' && pos + 1 < end && expr[pos + 1] == ':') { prevToken = "::"; pos += 2; continue; }
            if (c == '-' && pos + 1 < end && expr[pos + 1] == '>') { prevToken = "->"; pos += 2; continue; }
            if (c == '=' && pos + 1 < end && expr[pos + 1] == '>') { prevToken = "=>"; pos += 2; continue; }

            prevToken = c.ToString();
            pos++;
        }
    }

    private static bool IsGenericMethodInvocation(string expr, int ltPos, int end)
    {
        if (ltPos >= end || expr[ltPos] != '<') return false;
        // Reject '<=' comparison and '<<' left-shift operators immediately
        if (ltPos + 1 < end && (expr[ltPos + 1] == '=' || expr[ltPos + 1] == '<')) return false;

        var depth = 0;
        var parenDepth = 0;
        var hasContent = false;
        var pos = ltPos;
        while (pos < end)
        {
            var c = expr[pos];
            if (c == '<' && parenDepth == 0)
            {
                depth++;
                pos++;
                continue;
            }
            if (c == '>' && parenDepth == 0)
            {
                depth--;
                pos++;
                if (depth == 0)
                {
                    if (!hasContent) return false;
                    while (pos < end && char.IsWhiteSpace(expr[pos])) pos++;
                    return pos < end && expr[pos] == '(';
                }
                continue;
            }
            if (c == '(')
            {
                parenDepth++;
                hasContent = true;
                pos++;
                continue;
            }
            if (c == ')')
            {
                if (parenDepth == 0) return false;
                parenDepth--;
                pos++;
                continue;
            }

            if (char.IsWhiteSpace(c))
            {
                pos++;
                continue;
            }

            // Allow '::' (alias qualifier such as global::System.String), but reject single ':' (ternary)
            if (c == ':')
            {
                if (pos + 1 < end && expr[pos + 1] == ':')
                {
                    hasContent = true;
                    pos += 2;
                    continue;
                }
                return false;
            }

            // Valid C# type-argument list characters (identifiers, qualified names, tuples, arrays, nullables)
            if (char.IsLetterOrDigit(c) || c == '_' || c == '.' || c == ',' || c == '?' ||
                c == '[' || c == ']')
            {
                hasContent = true;
                pos++;
                continue;
            }

            return false;
        }

        return false;
    }

    private static void SkipChainSpacesAndBang(string expr, ref int pos, int end)
    {
        while (pos < end)
        {
            if (char.IsWhiteSpace(expr[pos])) { pos++; continue; }
            // Null-forgiving '!' (only when not '!=')
            if (expr[pos] == '!' && !(pos + 1 < end && expr[pos + 1] == '=')) { pos++; continue; }
            break;
        }
    }

    private static void MergeInpcWatchChains(List<InpcWatchChain> target, List<InpcWatchChain> source)
    {
        for (var i = 0; i < source.Count; i++)
        {
            AddUniqueInpcChain(target, source[i]);
        }
    }

    private static void AddUniqueInpcChain(List<InpcWatchChain> list, InpcWatchChain candidate)
    {
        for (var i = 0; i < list.Count; i++)
        {
            var existing = list[i];
            if (!string.Equals(existing.Root, candidate.Root, StringComparison.Ordinal) ||
                existing.Segments.Count != candidate.Segments.Count)
            {
                continue;
            }

            var same = true;
            for (var s = 0; s < existing.Segments.Count; s++)
            {
                if (!string.Equals(existing.Segments[s], candidate.Segments[s], StringComparison.Ordinal))
                {
                    same = false;
                    break;
                }
            }
            if (same) return;
        }
        list.Add(candidate);
    }

    private static int FindInterpolationHoleExpressionEnd(string expr, int start, int end)
    {
        var parenDepth = 0;
        var bracketDepth = 0;
        var braceDepth = 0;
        var ternaryDepth = 0;
        var i = start;
        while (i < end)
        {
            var ch = expr[i];
            if (WowUiLexer.TrySkipCSharpStringLiteral(expr, ref i, end))
            {
                continue;
            }
            if (ch == '\'')
            {
                WowUiLexer.SkipCSharpCharLiteral(expr, ref i, end);
                continue;
            }
            if (ch == '(') { parenDepth++; i++; continue; }
            if (ch == ')' && parenDepth > 0) { parenDepth--; i++; continue; }
            if (ch == '[') { bracketDepth++; i++; continue; }
            if (ch == ']' && bracketDepth > 0) { bracketDepth--; i++; continue; }
            if (ch == '{') { braceDepth++; i++; continue; }
            if (ch == '}' && braceDepth > 0) { braceDepth--; i++; continue; }

            if (parenDepth == 0 && bracketDepth == 0 && braceDepth == 0)
            {
                if (ch == '?')
                {
                    if (i + 1 < end && (expr[i + 1] == '.' || expr[i + 1] == '[' || expr[i + 1] == '?'))
                    {
                        i += 2;
                        continue;
                    }
                    ternaryDepth++;
                    i++;
                    continue;
                }
                if (ch == ':')
                {
                    if (i + 1 < end && expr[i + 1] == ':')
                    {
                        i += 2;
                        continue;
                    }
                    if (ternaryDepth > 0)
                    {
                        ternaryDepth--;
                        i++;
                        continue;
                    }
                    return i;
                }
                if (ch == ',')
                {
                    return i;
                }
            }

            i++;
        }
        return end;
    }

    private static void AppendInpcWatchStatements(StringBuilder sb, string inpcVar, List<InpcWatchChain> chains)
    {
        for (var ci = 0; ci < chains.Count; ci++)
        {
            var chain = chains[ci];
            if (chain.Segments.Count == 1)
            {
                sb.Append(inpcVar).Append(".Watch(").Append(chain.Root)
                  .Append(", \"").Append(EscapeString(chain.Segments[0])).Append("\"); ");
                continue;
            }

            sb.Append("{ ");
            var isThisRoot = string.Equals(chain.Root, "this", StringComparison.Ordinal);
            var openBlocks = 0;

            if (isThisRoot)
            {
                sb.Append(inpcVar).Append(".Watch(this, \"").Append(EscapeString(chain.Segments[0])).Append("\"); ");
                var prevExpr = "this." + chain.Segments[0];
                for (var s = 1; s < chain.Segments.Count; s++)
                {
                    var seg = chain.Segments[s];
                    var varName = $"__w{ci}_{s}";
                    if (string.Equals(seg, "Value", StringComparison.Ordinal) ||
                        string.Equals(seg, "HasValue", StringComparison.Ordinal))
                    {
                        // Preserve Nullable<T> type (do not unwrap via 'is { }') so '.Value' / '.HasValue' compiles without CS1061.
                        sb.Append("var ").Append(varName).Append(" = ").Append(prevExpr).Append("; if (").Append(varName).Append(" is not null) { ");
                    }
                    else
                    {
                        sb.Append("if (").Append(prevExpr).Append(" is { } ").Append(varName).Append(") { ");
                    }
                    openBlocks++;
                    sb.Append(inpcVar).Append(".Watch(").Append(varName)
                      .Append(", \"").Append(EscapeString(seg)).Append("\"); ");
                    prevExpr = varName + "." + seg;
                }
            }
            else
            {
                var firstVar = $"__w{ci}_0";
                var firstSeg = chain.Segments[0];
                if (string.Equals(firstSeg, "Value", StringComparison.Ordinal) ||
                    string.Equals(firstSeg, "HasValue", StringComparison.Ordinal))
                {
                    sb.Append("var ").Append(firstVar).Append(" = ").Append(chain.Root).Append("; if (").Append(firstVar).Append(" is not null) { ");
                }
                else
                {
                    sb.Append("if (").Append(chain.Root).Append(" is { } ").Append(firstVar).Append(") { ");
                }
                openBlocks++;
                sb.Append(inpcVar).Append(".Watch(").Append(firstVar)
                  .Append(", \"").Append(EscapeString(firstSeg)).Append("\"); ");
                var prevExpr = firstVar + "." + firstSeg;
                for (var s = 1; s < chain.Segments.Count; s++)
                {
                    var seg = chain.Segments[s];
                    var varName = $"__w{ci}_{s}";
                    if (string.Equals(seg, "Value", StringComparison.Ordinal) ||
                        string.Equals(seg, "HasValue", StringComparison.Ordinal))
                    {
                        sb.Append("var ").Append(varName).Append(" = ").Append(prevExpr).Append("; if (").Append(varName).Append(" is not null) { ");
                    }
                    else
                    {
                        sb.Append("if (").Append(prevExpr).Append(" is { } ").Append(varName).Append(") { ");
                    }
                    openBlocks++;
                    sb.Append(inpcVar).Append(".Watch(").Append(varName)
                      .Append(", \"").Append(EscapeString(seg)).Append("\"); ");
                    prevExpr = varName + "." + seg;
                }
            }

            for (var b = 0; b < openBlocks; b++) sb.Append("} ");
            sb.Append("} ");
        }
    }

    private static bool TrySplitSimpleMemberChain(string expr, out List<string> parts)
    {
        parts = [with(3)];
        if (string.IsNullOrWhiteSpace(expr)) return false;

        var pos = 0;
        var len = expr.Length;
        while (pos < len)
        {
            while (pos < len && char.IsWhiteSpace(expr[pos])) pos++;
            var start = pos;
            if (pos >= len || !(char.IsLetter(expr[pos]) || expr[pos] == '_')) return false;
            pos++;
            while (pos < len && (char.IsLetterOrDigit(expr[pos]) || expr[pos] == '_')) pos++;
            parts.Add(expr[start..pos]);

            while (pos < len && char.IsWhiteSpace(expr[pos])) pos++;
            if (pos >= len) break;
            if (expr[pos] != '.') return false;
            pos++;
            if (pos >= len) return false;
        }

        return parts.Count > 0;
    }

    private static void SkipWhitespaceAndComments(string s, ref int pos)
    {
        var len = s.Length;
        while (pos < len)
        {
            if (char.IsWhiteSpace(s[pos])) { pos++; continue; }
            if (s[pos] == '/' && pos + 1 < len && s[pos + 1] == '/')
            {
                pos += 2;
                while (pos < len && s[pos] != '\n') pos++;
                continue;
            }
            if (s[pos] == '/' && pos + 1 < len && s[pos + 1] == '*')
            {
                pos += 2;
                while (pos + 1 < len && !(s[pos] == '*' && s[pos + 1] == '/')) pos++;
                pos = Math.Min(len, pos + 2);
                continue;
            }
            break;
        }
    }

    private static void SkipCSharpStringOrChar(string s, ref int pos)
    {
        var len = s.Length;
        if (pos >= len) return;

        if (s[pos] == '\'')
        {
            WowUiLexer.SkipCSharpCharLiteral(s, ref pos, len);
            return;
        }

        _ = WowUiLexer.TrySkipCSharpStringLiteral(s, ref pos, len);
    }

    private static void SkipBalanced(string s, ref int pos, char open, char close)
    {
        var len = s.Length;
        if (pos >= len || s[pos] != open) return;
        var depth = 0;
        while (pos < len)
        {
            var c = s[pos];
            if (c == '/' && pos + 1 < len && (s[pos + 1] == '/' || s[pos + 1] == '*'))
            {
                SkipWhitespaceAndComments(s, ref pos);
                continue;
            }
            if (c == '\'')
            {
                WowUiLexer.SkipCSharpCharLiteral(s, ref pos, len);
                continue;
            }
            if (WowUiLexer.TrySkipCSharpStringLiteral(s, ref pos, len))
            {
                continue;
            }
            if (c == open) depth++;
            else if (c == close)
            {
                depth--;
                pos++;
                if (depth <= 0) return;
                continue;
            }
            pos++;
        }
    }

    private static bool TryMapEventAttribute(string attrName, out string eventKindName)
    {
        if (attrName.Equals("onClick", StringComparison.OrdinalIgnoreCase)) { eventKindName = "Click"; return true; }
        if (attrName.Equals("onDoubleClick", StringComparison.OrdinalIgnoreCase)) { eventKindName = "DoubleClick"; return true; }
        if (attrName.Equals("onPointerDown", StringComparison.OrdinalIgnoreCase)) { eventKindName = "PointerDown"; return true; }
        if (attrName.Equals("onPointerUp", StringComparison.OrdinalIgnoreCase)) { eventKindName = "PointerUp"; return true; }
        if (attrName.Equals("onPointerEnter", StringComparison.OrdinalIgnoreCase)) { eventKindName = "PointerEnter"; return true; }
        if (attrName.Equals("onPointerLeave", StringComparison.OrdinalIgnoreCase)) { eventKindName = "PointerLeave"; return true; }
        if (attrName.Equals("onPointerMove", StringComparison.OrdinalIgnoreCase)) { eventKindName = "PointerMove"; return true; }
        if (attrName.Equals("onKeyDown", StringComparison.OrdinalIgnoreCase)) { eventKindName = "KeyDown"; return true; }
        if (attrName.Equals("onKeyUp", StringComparison.OrdinalIgnoreCase)) { eventKindName = "KeyUp"; return true; }
        if (attrName.Equals("onFocus", StringComparison.OrdinalIgnoreCase)) { eventKindName = "Focus"; return true; }
        if (attrName.Equals("onBlur", StringComparison.OrdinalIgnoreCase)) { eventKindName = "Blur"; return true; }
        if (attrName.Equals("onScroll", StringComparison.OrdinalIgnoreCase)) { eventKindName = "Scroll"; return true; }
        if (attrName.Equals("onPointerCancel", StringComparison.OrdinalIgnoreCase)) { eventKindName = "PointerCancel"; return true; }
        if (attrName.Equals("onGotPointerCapture", StringComparison.OrdinalIgnoreCase)) { eventKindName = "GotPointerCapture"; return true; }
        if (attrName.Equals("onLostPointerCapture", StringComparison.OrdinalIgnoreCase)) { eventKindName = "LostPointerCapture"; return true; }
        if (attrName.Equals("onTextInput", StringComparison.OrdinalIgnoreCase)) { eventKindName = "TextInput"; return true; }
        if (attrName.Equals("onDragStart", StringComparison.OrdinalIgnoreCase)) { eventKindName = "DragStart"; return true; }
        if (attrName.Equals("onDragMove", StringComparison.OrdinalIgnoreCase)) { eventKindName = "DragMove"; return true; }
        if (attrName.Equals("onDragEnter", StringComparison.OrdinalIgnoreCase)) { eventKindName = "DragEnter"; return true; }
        if (attrName.Equals("onDragOver", StringComparison.OrdinalIgnoreCase)) { eventKindName = "DragOver"; return true; }
        if (attrName.Equals("onDragLeave", StringComparison.OrdinalIgnoreCase)) { eventKindName = "DragLeave"; return true; }
        if (attrName.Equals("onDrop", StringComparison.OrdinalIgnoreCase)) { eventKindName = "Drop"; return true; }
        if (attrName.Equals("onDragEnd", StringComparison.OrdinalIgnoreCase)) { eventKindName = "DragEnd"; return true; }
        eventKindName = string.Empty;
        return false;
    }

    private static bool TryMapStateFlag(string stateName, out string flagName)
    {
        switch (stateName.Trim().ToLowerInvariant())
        {
            case "disabled": flagName = "Disabled"; return true;
            case "checked": flagName = "Checked"; return true;
            case "selected": flagName = "Selected"; return true;
            case "loading": flagName = "Loading"; return true;
            case "hover": flagName = "Hover"; return true;
            case "active": flagName = "Active"; return true;
            case "focus": flagName = "Focus"; return true;
            case "focus-visible":
            case "focusvisible": flagName = "FocusVisible"; return true;
            case "dragging": flagName = "Dragging"; return true;
            case "drag-over":
            case "dragover": flagName = "DragOver"; return true;
            default: flagName = string.Empty; return false;
        }
    }

    private static void EmitBindValue(
        StringBuilder sb,
        EmitContext emitCtx,
        EmitScope scope,
        string varName,
        string rawExpr,
        WowSourceSpan valueSpan,
        string loopLocalsReactive)
    {
        emitCtx.NeedsBindValueHelper = true;
        var indent = scope.Indent;
        var ctxVar = scope.CtxVar;
        var dispVar = scope.DispVar;
        var loopLocalsPeek = emitCtx.FormatLoopLocals(peek: true);

        var targetExpr = rawExpr.Trim();
        var isDeclaredSignal = IsSimpleIdent(targetExpr) && emitCtx.DeclaredSignalNames.Contains(targetExpr);
        var boundTarget = isDeclaredSignal ? targetExpr + ".Value" : targetExpr;

        // Only treat ".Value" as a Signal<T> access when the receiver is actually a declared Signal<T>,
        // so ViewModel properties named "Value" (e.g. ViewModel.Value or ViewModel.Setting.Value) remain INPC-tracked.
        var isSignalValue = isDeclaredSignal;
        if (!isSignalValue && boundTarget.EndsWith(".Value", StringComparison.Ordinal))
        {
            var receiver = boundTarget[..^".Value".Length].Trim();
            isSignalValue = IsSimpleIdent(receiver) && emitCtx.DeclaredSignalNames.Contains(receiver);
        }
        List<string>? simpleChain = null;
        if (!isSignalValue && TrySplitSimpleMemberChain(boundTarget, out var parsedChain) && parsedChain.Count >= 3)
        {
            simpleChain = parsedChain;
        }

        if (simpleChain != null)
        {
            // Multi-segment two-way binding (e.g. bind:value={ViewModel.Profile.DisplayName}):
            // null-safe read/write + automatic intermediate INotifyPropertyChanged chain tracking.
            var startIdx = string.Equals(simpleChain[0], "this", StringComparison.Ordinal) ? 1 : 0;
            var rootExpr = startIdx == 1 ? "this." + simpleChain[1] : simpleChain[0];
            var intermediateCount = simpleChain.Count - 1 - startIdx;
            var leafProp = simpleChain[^1];

            var guardSb = new StringBuilder();
            var prevVar = string.Empty;
            for (var i = 0; i < intermediateCount; i++)
            {
                if (i > 0) guardSb.Append(" && ");
                var stepExpr = i == 0 ? rootExpr : $"{prevVar}.{simpleChain[startIdx + i]}";
                var nextVar = $"__b{i}";
                guardSb.Append(stepExpr).Append(" is { } ").Append(nextVar);
                prevVar = nextVar;
            }
            var guardCondition = guardSb.ToString();

            var watchChain = new InpcWatchChain(simpleChain[0], simpleChain.GetRange(1, simpleChain.Count - 1));

            sb.Append(indent).Append("__BindValue(\n");
            sb.Append(indent).Append("    ").Append(ctxVar).Append(".Arena, ").Append(varName).Append(", ref ").Append(dispVar).Append(",\n");
            sb.Append(indent).Append("    () => { ").Append(loopLocalsReactive)
              .Append("if (").Append(guardCondition).Append(") return (true, ").Append(prevVar).Append('.').Append(leafProp)
              .Append("); return (false, default!); },\n");
            sb.Append(indent).Append("    (__bv) => { ").Append(loopLocalsPeek)
              .Append("if (").Append(guardCondition).Append(") ").Append(prevVar).Append('.').Append(leafProp).Append(" = __bv; },\n");
            sb.Append(indent).Append("    watchInpc: (__o) => { ").Append(loopLocalsReactive);
            AppendInpcWatchStatements(sb, "__o", [watchChain]);
            sb.Append("});\n");
            return;
        }

        string? notifyReceiver = null;
        string? notifyPropName = null;
        if (!isSignalValue)
        {
            var lastDot = FindLastTopLevelDot(boundTarget);
            if (lastDot > 0)
            {
                var candidateProp = boundTarget[(lastDot + 1)..].Trim();
                if (IsSimpleIdent(candidateProp))
                {
                    notifyReceiver = boundTarget[..lastDot].Trim();
                    notifyPropName = candidateProp;
                }
            }
            else if (IsSimpleIdent(boundTarget))
            {
                notifyReceiver = "this";
                notifyPropName = boundTarget;
            }
        }

        sb.Append(indent).Append("__BindValue(\n");
        sb.Append(indent).Append("    ").Append(ctxVar).Append(".Arena, ").Append(varName).Append(", ref ").Append(dispVar).Append(",\n");
        sb.Append(indent).Append("    () => { ").Append(loopLocalsReactive).Append("return");
        if (isDeclaredSignal)
        {
            sb.Append(' ').Append(boundTarget);
        }
        else
        {
            AppendMappedExpression(sb, emitCtx.FilePath, boundTarget, valueSpan, indentSpaces: 12, spaceIfUnmapped: true);
        }
        sb.Append("; },\n");

        sb.Append(indent).Append("    (__bv) => { ").Append(loopLocalsPeek).Append(boundTarget).Append(" = __bv; }");
        if (notifyReceiver != null && notifyPropName != null)
        {
            sb.Append(",\n");
            sb.Append(indent).Append("    watchInpc: (__o) => { ").Append(loopLocalsReactive)
              .Append("__o.Watch(").Append(notifyReceiver).Append(", \"").Append(EscapeString(notifyPropName)).Append("\"); }");
        }
        sb.Append(");\n");
    }

    private static void EmitCommandBinding(
        StringBuilder sb,
        EmitContext emitCtx,
        EmitScope scope,
        string varName,
        string commandExpr,
        WowSourceSpan commandSpan,
        string? paramExpr,
        WowSourceSpan paramSpan,
        string loopLocalsReactive)
    {
        var indent = scope.Indent;
        var ctxVar = scope.CtxVar;
        var dispVar = scope.DispVar;

        var cmdChains = ExtractInpcWatchChains(commandExpr, emitCtx);
        var paramChains = paramExpr != null ? ExtractInpcWatchChains(paramExpr, emitCtx) : null;

        string? cmdInpcVar = null;
        if (cmdChains.Count > 0)
        {
            emitCtx.NeedsInpcHelper = true;
            cmdInpcVar = $"__inpc{emitCtx.InpcCounter++}";
            sb.Append(indent).Append("var ").Append(cmdInpcVar).Append(" = new __InpcObserver(ReactiveScheduler.Current);\n");
            sb.Append(indent).Append(dispVar).Append(".Add(").Append(cmdInpcVar).Append(");\n");
        }

        string? paramInpcVar = null;
        if (paramChains != null && paramChains.Count > 0)
        {
            emitCtx.NeedsInpcHelper = true;
            paramInpcVar = $"__inpc{emitCtx.InpcCounter++}";
            sb.Append(indent).Append("var ").Append(paramInpcVar).Append(" = new __InpcObserver(ReactiveScheduler.Current);\n");
            sb.Append(indent).Append(dispVar).Append(".Add(").Append(paramInpcVar).Append(");\n");
        }

        sb.Append(indent).Append("global::WowUI.Controls.ReactiveSlotBindings.BindCommand(\n");
        sb.Append(indent).Append("    ").Append(ctxVar).Append(".Arena, ").Append(varName).Append(", ref ").Append(dispVar).Append(",\n");
        if (cmdInpcVar != null)
        {
            sb.Append(indent).Append("    () => { ").Append(cmdInpcVar).Append(".Begin(); try { ").Append(loopLocalsReactive);
            AppendInpcWatchStatements(sb, cmdInpcVar, cmdChains);
            sb.Append("return");
            AppendMappedExpression(sb, emitCtx.FilePath, commandExpr, commandSpan, indentSpaces: 12, spaceIfUnmapped: true);
            sb.Append("; } finally { ").Append(cmdInpcVar).Append(".End(); } }");
        }
        else
        {
            sb.Append(indent).Append("    () => { ").Append(loopLocalsReactive).Append("return");
            AppendMappedExpression(sb, emitCtx.FilePath, commandExpr, commandSpan, indentSpaces: 12, spaceIfUnmapped: true);
            sb.Append("; }");
        }

        if (paramExpr != null)
        {
            sb.Append(",\n");
            if (paramInpcVar != null)
            {
                sb.Append(indent).Append("    parameterGetter: () => { ").Append(paramInpcVar).Append(".Begin(); try { ").Append(loopLocalsReactive);
                AppendInpcWatchStatements(sb, paramInpcVar, paramChains!);
                sb.Append("return (object?)(");
                AppendMappedExpression(sb, emitCtx.FilePath, paramExpr, paramSpan, indentSpaces: 12, spaceIfUnmapped: false);
                sb.Append("); } finally { ").Append(paramInpcVar).Append(".End(); } }");
            }
            else
            {
                sb.Append(indent).Append("    parameterGetter: () => { ").Append(loopLocalsReactive).Append("return (object?)(");
                AppendMappedExpression(sb, emitCtx.FilePath, paramExpr, paramSpan, indentSpaces: 12, spaceIfUnmapped: false);
                sb.Append("); }");
            }
        }
        sb.Append(");\n");
    }

    private static void EmitImageBinding(
        StringBuilder sb,
        EmitContext emitCtx,
        EmitScope scope,
        string varName,
        string? srcRaw,
        WowSourceSpan srcSpan,
        string? fitRaw,
        WowSourceSpan fitSpan,
        string loopLocalsReactive)
    {
        var indent = scope.Indent;
        var ctxVar = scope.CtxVar;
        var dispVar = scope.DispVar;

        var srcIsExpr = srcRaw != null && IsSingleBraceExpression(srcRaw.Trim());
        var fitIsExpr = fitRaw != null && IsSingleBraceExpression(fitRaw.Trim());

        if (!srcIsExpr && !fitIsExpr)
        {
            if (srcRaw != null)
            {
                sb.Append(indent).Append("{ var __arena = ").Append(ctxVar).Append(".Arena; global::WowUI.Rendering.Abstractions.NodeImageBinding.BindSource(__arena, ")
                  .Append(varName).Append(", \"").Append(EscapeString(srcRaw)).Append('"');
                if (fitRaw != null)
                {
                    sb.Append(", ").Append(MapStaticImageFitExpr(fitRaw));
                }
                sb.Append("); ").Append(dispVar).Append(".Add(new ActionDisposable(() => global::WowUI.Rendering.Abstractions.NodeImageBinding.Unbind(__arena, ")
                  .Append(varName).Append("))); }\n");
            }
            else if (fitRaw != null)
            {
                sb.Append(indent).Append("global::WowUI.Rendering.Abstractions.NodeImageBinding.SetFit(").Append(ctxVar).Append(".Arena, ")
                  .Append(varName).Append(", ").Append(MapStaticImageFitExpr(fitRaw)).Append(");\n");
            }
            return;
        }

        var inpcChains = new List<InpcWatchChain>();
        if (srcIsExpr)
        {
            MergeInpcWatchChains(inpcChains, ExtractInpcWatchChains(UnwrapBraces(srcRaw!.Trim()), emitCtx));
        }
        if (fitIsExpr)
        {
            MergeInpcWatchChains(inpcChains, ExtractInpcWatchChains(UnwrapBraces(fitRaw!.Trim()), emitCtx));
        }

        sb.Append(indent).Append("{ var __arena = ").Append(ctxVar).Append(".Arena; ");
        string? inpcVar = null;
        if (inpcChains.Count > 0)
        {
            emitCtx.NeedsInpcHelper = true;
            inpcVar = $"__inpc{emitCtx.InpcCounter++}";
            sb.Append("var ").Append(inpcVar).Append(" = new __InpcObserver(ReactiveScheduler.Current); ")
              .Append(dispVar).Append(".Add(").Append(inpcVar).Append("); ");
        }

        sb.Append(dispVar).Append(".Add(new ActionDisposable(() => global::WowUI.Rendering.Abstractions.NodeImageBinding.Unbind(__arena, ")
          .Append(varName).Append("))); ");
        sb.Append(dispVar).Append(".Add(new ReactiveEffect(() => { ");
        if (inpcVar != null)
        {
            sb.Append(inpcVar).Append(".Begin(); try { ");
        }
        if (loopLocalsReactive.Length > 0)
        {
            sb.Append(loopLocalsReactive);
        }
        if (inpcVar != null)
        {
            AppendInpcWatchStatements(sb, inpcVar, inpcChains);
        }

        if (srcRaw != null)
        {
            sb.Append("global::WowUI.Rendering.Abstractions.NodeImageBinding.BindSource(__arena, ").Append(varName).Append(", ");
            if (srcIsExpr)
            {
                AppendMappedExpression(sb, emitCtx.FilePath, UnwrapBraces(srcRaw.Trim()), srcSpan, indentSpaces: 12, spaceIfUnmapped: false);
            }
            else
            {
                sb.Append('"').Append(EscapeString(srcRaw)).Append('"');
            }

            if (fitRaw != null)
            {
                sb.Append(", ");
                if (fitIsExpr)
                {
                    sb.Append("global::WowUI.Rendering.Abstractions.NodeImageBinding.ParseFit(");
                    AppendMappedExpression(sb, emitCtx.FilePath, UnwrapBraces(fitRaw.Trim()), fitSpan, indentSpaces: 12, spaceIfUnmapped: false);
                    sb.Append(')');
                }
                else
                {
                    sb.Append(MapStaticImageFitExpr(fitRaw));
                }
            }
            sb.Append(");");
        }
        else if (fitRaw != null)
        {
            sb.Append("global::WowUI.Rendering.Abstractions.NodeImageBinding.SetFit(__arena, ").Append(varName)
              .Append(", global::WowUI.Rendering.Abstractions.NodeImageBinding.ParseFit(");
            AppendMappedExpression(sb, emitCtx.FilePath, UnwrapBraces(fitRaw.Trim()), fitSpan, indentSpaces: 12, spaceIfUnmapped: false);
            sb.Append("));");
        }

        if (inpcVar != null)
        {
            sb.Append(" } finally { ").Append(inpcVar).Append(".End(); }");
        }
        sb.Append(" })); }\n");
    }

    private static string MapStaticImageFitExpr(string fitRaw)
    {
        var norm = fitRaw.Trim().ToLowerInvariant();
        return norm switch
        {
            "fill" => "global::WowUI.Rendering.Abstractions.ImageFit.Fill",
            "contain" => "global::WowUI.Rendering.Abstractions.ImageFit.Contain",
            "scale-down" => "global::WowUI.Rendering.Abstractions.ImageFit.Contain",
            "cover" => "global::WowUI.Rendering.Abstractions.ImageFit.Cover",
            "none" => "global::WowUI.Rendering.Abstractions.ImageFit.None",
            _ => $"global::WowUI.Rendering.Abstractions.NodeImageBinding.ParseFit(\"{EscapeString(fitRaw)}\")"
        };
    }

    private static void EmitInlineStyleBindings(
        StringBuilder sb,
        EmitContext emitCtx,
        EmitScope scope,
        string varName,
        List<(string PropKey, string RawVal, WowSourceSpan Span)> bindings,
        string loopLocalsReactive)
    {
        var indent = scope.Indent;
        var ctxVar = scope.CtxVar;
        var dispVar = scope.DispVar;

        var layoutOrPaint = new List<(string Normalized, string RawVal, WowSourceSpan Span)>();
        var extLayout = new List<(string Normalized, string RawVal, WowSourceSpan Span)>();
        (string RawVal, WowSourceSpan Span)? tx = null;
        (string RawVal, WowSourceSpan Span)? ty = null;
        (string RawVal, WowSourceSpan Span)? op = null;

        for (var i = 0; i < bindings.Count; i++)
        {
            var b = bindings[i];
            var norm = NormalizeStyleBindingKey(b.PropKey);
            if (norm == "translatex") tx = (b.RawVal, b.Span);
            else if (norm == "translatey") ty = (b.RawVal, b.Span);
            else if (norm == "opacity") op = (b.RawVal, b.Span);
            else if (IsExtLayoutStyleBindingKey(norm))
            {
                emitCtx.NeedsExtLayoutStyleHelper = true;
                extLayout.Add((norm, b.RawVal, b.Span));
            }
            else if (norm is "width" or "height" or "background" or "backgroundcolor" or
                     "color" or "borderradius" or "fontsize" or "fontfamily" or
                     "direction" or "bordercolor" or "borderwidth" or "padding" or
                     "margin" or "gap" or "scalex" or "scaley" or
                     "rotate" or "rotation" or "flexgrow" or "backdropfilter")
            {
                if (norm == "fontfamily")
                {
                    emitCtx.NeedsFontFamilyStyleHelper = true;
                }
                else if (norm == "direction")
                {
                    emitCtx.NeedsDirectionStyleHelper = true;
                }
                else if (norm == "flexgrow")
                {
                    emitCtx.NeedsFlexGrowStyleHelper = true;
                }
                else if (norm == "backdropfilter")
                {
                    emitCtx.NeedsBackdropFilterStyleHelper = true;
                }
                layoutOrPaint.Add((norm, b.RawVal, b.Span));
            }
        }

        if (extLayout.Count > 0)
        {
            sb.Append(indent).Append(dispVar).Append(".Add(new ActionDisposable(() => __RemoveInlineExt(").Append(varName).Append(")));\n");
            for (var i = 0; i < extLayout.Count; i++)
            {
                var (norm, rawVal, span) = extLayout[i];
                var isFlexShrink = norm == "flexshrink";
                var slot = norm switch
                {
                    "left" => 0,
                    "top" => 1,
                    "right" => 2,
                    "bottom" => 3,
                    "minwidth" => 4,
                    "maxwidth" => 5,
                    "minheight" => 6,
                    "maxheight" => 7,
                    _ => -1
                };
                var trimmed = rawVal.Trim();
                if (IsSingleBraceExpression(trimmed))
                {
                    var expr = UnwrapBraces(trimmed);
                    var propChains = ExtractInpcWatchChains(expr, emitCtx);
                    if (propChains.Count > 0)
                    {
                        emitCtx.NeedsInpcHelper = true;
                        var inpcVar = $"__inpc{emitCtx.InpcCounter++}";
                        sb.Append(indent).Append("{ var __arena = ").Append(ctxVar).Append(".Arena; var ").Append(inpcVar)
                          .Append(" = new __InpcObserver(ReactiveScheduler.Current); ").Append(dispVar).Append(".Add(").Append(inpcVar).Append("); ")
                          .Append(dispVar).Append(".Add(new ReactiveEffect(() => { ").Append(inpcVar).Append(".Begin(); try { ")
                          .Append(loopLocalsReactive);
                        AppendInpcWatchStatements(sb, inpcVar, propChains);
                        if (isFlexShrink)
                        {
                            sb.Append("__SetExtLayoutFlexShrink(__arena, ").Append(varName).Append(',');
                        }
                        else
                        {
                            sb.Append("__SetExtLayoutLength(__arena, ").Append(varName).Append(", ").Append(slot.ToString(CultureInfo.InvariantCulture)).Append(',');
                        }
                        AppendMappedExpression(sb, emitCtx.FilePath, expr, span, indentSpaces: 12, spaceIfUnmapped: true);
                        sb.Append("); } finally { ").Append(inpcVar).Append(".End(); } })); }\n");
                    }
                    else
                    {
                        sb.Append(indent).Append("{ var __arena = ").Append(ctxVar).Append(".Arena; ").Append(dispVar)
                          .Append(".Add(new ReactiveEffect(() => { ").Append(loopLocalsReactive);
                        if (isFlexShrink)
                        {
                            sb.Append("__SetExtLayoutFlexShrink(__arena, ").Append(varName).Append(',');
                        }
                        else
                        {
                            sb.Append("__SetExtLayoutLength(__arena, ").Append(varName).Append(", ").Append(slot.ToString(CultureInfo.InvariantCulture)).Append(',');
                        }
                        AppendMappedExpression(sb, emitCtx.FilePath, expr, span, indentSpaces: 12, spaceIfUnmapped: true);
                        sb.Append("); })); }\n");
                    }
                }
                else if (isFlexShrink)
                {
                    sb.Append(indent).Append("__SetExtLayoutFlexShrink(").Append(ctxVar).Append(".Arena, ").Append(varName)
                      .Append(", ").Append(ToFloatExpr(trimmed)).Append(");\n");
                }
                else
                {
                    sb.Append(indent).Append("__SetExtLayoutLength(").Append(ctxVar).Append(".Arena, ").Append(varName)
                      .Append(", ").Append(slot.ToString(CultureInfo.InvariantCulture)).Append(", ")
                      .Append(ToLengthExpr(trimmed)).Append(");\n");
                }
            }
        }

        var hasCompositor = tx.HasValue || ty.HasValue || op.HasValue;

        // Fast path: compositor-only style:* bindings (translateX / translateY / opacity) -> StyleResolver.SetInlineTransform
        if (layoutOrPaint.Count == 0 && hasCompositor)
        {
            var compChains = CollectCompositorInpcChains(emitCtx, tx, ty, op);
            if (compChains.Count > 0)
            {
                emitCtx.NeedsInpcHelper = true;
                var inpcVar = $"__inpc{emitCtx.InpcCounter++}";
                sb.Append(indent).Append("{ var __arena = ").Append(ctxVar).Append(".Arena; var ").Append(inpcVar)
                  .Append(" = new __InpcObserver(ReactiveScheduler.Current); ").Append(dispVar).Append(".Add(").Append(inpcVar).Append("); ")
                  .Append(dispVar).Append(".Add(new ReactiveEffect(() => { ").Append(inpcVar).Append(".Begin(); try { ")
                  .Append(loopLocalsReactive);
                AppendInpcWatchStatements(sb, inpcVar, compChains);
                sb.Append("StyleResolver.SetInlineTransform(__arena, ").Append(varName).Append(", ");
                AppendInlineFloatArg(sb, emitCtx.FilePath, tx, defaultExpr: "0f");
                sb.Append(", ");
                AppendInlineFloatArg(sb, emitCtx.FilePath, ty, defaultExpr: "0f");
                sb.Append(", ");
                AppendInlineFloatArg(sb, emitCtx.FilePath, op, defaultExpr: "1f");
                sb.Append("); } finally { ").Append(inpcVar).Append(".End(); } })); }\n");
            }
            else
            {
                sb.Append(indent).Append("{ var __arena = ").Append(ctxVar).Append(".Arena; ").Append(dispVar)
                  .Append(".Add(new ReactiveEffect(() => { ").Append(loopLocalsReactive);
                sb.Append("StyleResolver.SetInlineTransform(__arena, ").Append(varName).Append(", ");
                AppendInlineFloatArg(sb, emitCtx.FilePath, tx, defaultExpr: "0f");
                sb.Append(", ");
                AppendInlineFloatArg(sb, emitCtx.FilePath, ty, defaultExpr: "0f");
                sb.Append(", ");
                AppendInlineFloatArg(sb, emitCtx.FilePath, op, defaultExpr: "1f");
                sb.Append("); })); }\n");
            }
            return;
        }

        if (layoutOrPaint.Count == 0) return;

        emitCtx.NeedsStyleHelper = true;
        var stVar = $"__st{emitCtx.StyleDeclCounter++}";
        sb.Append(indent).Append("var ").Append(stVar).Append(" = new StyleDeclaration();\n");
        var hasStaticOnly = false;

        for (var i = 0; i < layoutOrPaint.Count; i++)
        {
            var (norm, rawVal, span) = layoutOrPaint[i];
            var helperMethod = norm switch
            {
                "width" => "__SetStyleWidth",
                "height" => "__SetStyleHeight",
                "background" or "backgroundcolor" => "__SetStyleBackground",
                "color" => "__SetStyleColor",
                "bordercolor" => "__SetStyleBorderColor",
                "borderwidth" => "__SetStyleBorderWidth",
                "padding" => "__SetStylePadding",
                "margin" => "__SetStyleMargin",
                "gap" => "__SetStyleGap",
                "scalex" => "__SetStyleScaleX",
                "scaley" => "__SetStyleScaleY",
                "rotate" or "rotation" => "__SetStyleRotate",
                "flexgrow" => "__SetStyleFlexGrow",
                "borderradius" => "__SetStyleBorderRadius",
                "fontfamily" => "__SetStyleFontFamily",
                "direction" => "__SetStyleDirection",
                "backdropfilter" => "__SetStyleBackdropFilter",
                _ => "__SetStyleFontSize"
            };

            var trimmed = rawVal.Trim();
            if (IsSingleBraceExpression(trimmed))
            {
                var expr = UnwrapBraces(trimmed);
                var propChains = ExtractInpcWatchChains(expr, emitCtx);
                if (propChains.Count > 0)
                {
                    emitCtx.NeedsInpcHelper = true;
                    var inpcVar = $"__inpc{emitCtx.InpcCounter++}";
                    sb.Append(indent).Append("{ var __arena = ").Append(ctxVar).Append(".Arena; var ").Append(inpcVar)
                      .Append(" = new __InpcObserver(ReactiveScheduler.Current); ").Append(dispVar).Append(".Add(").Append(inpcVar).Append("); ")
                      .Append(dispVar).Append(".Add(new ReactiveEffect(() => { ").Append(inpcVar).Append(".Begin(); try { ")
                      .Append(loopLocalsReactive);
                    AppendInpcWatchStatements(sb, inpcVar, propChains);
                    sb.Append(helperMethod).Append('(').Append(stVar).Append(',');
                    AppendMappedExpression(sb, emitCtx.FilePath, expr, span, indentSpaces: 12, spaceIfUnmapped: true);
                    sb.Append("); StyleResolver.SetInlineStyle(__arena, ").Append(varName).Append(", ").Append(stVar)
                      .Append("); } finally { ").Append(inpcVar).Append(".End(); } })); }\n");
                }
                else
                {
                    sb.Append(indent).Append("{ var __arena = ").Append(ctxVar).Append(".Arena; ").Append(dispVar)
                      .Append(".Add(new ReactiveEffect(() => { ").Append(loopLocalsReactive)
                      .Append(helperMethod).Append('(').Append(stVar).Append(',');
                    AppendMappedExpression(sb, emitCtx.FilePath, expr, span, indentSpaces: 12, spaceIfUnmapped: true);
                    sb.Append("); StyleResolver.SetInlineStyle(__arena, ").Append(varName).Append(", ").Append(stVar).Append("); })); }\n");
                }
            }
            else
            {
                var literalExpr = norm == "fontfamily"
                    ? ToFontFamilyExpr(trimmed)
                    : norm == "direction"
                        ? ToDirectionExpr(trimmed)
                        : norm == "backdropfilter"
                            ? ToBackdropFilterExpr(trimmed)
                            : (norm is "background" or "backgroundcolor" or "color" or "bordercolor")
                                ? ToColorExpr(trimmed)
                                : (norm is "scalex" or "scaley" or "rotate" or "rotation" or "borderwidth" or "padding" or "margin" or "flexgrow")
                                    ? ToFloatExpr(trimmed)
                                    : ToLengthExpr(trimmed);
                sb.Append(indent).Append(helperMethod).Append('(').Append(stVar).Append(", ").Append(literalExpr).Append(");\n");
                hasStaticOnly = true;
            }
        }

        if (hasStaticOnly)
        {
            sb.Append(indent).Append("StyleResolver.SetInlineStyle(").Append(ctxVar).Append(".Arena, ")
              .Append(varName).Append(", ").Append(stVar).Append(");\n");
        }

        // If compositor properties coexist on the same node, keep __stN synchronized AND still use SetInlineTransform fast path!
        if (hasCompositor)
        {
            var compChains = CollectCompositorInpcChains(emitCtx, tx, ty, op);
            if (compChains.Count > 0)
            {
                emitCtx.NeedsInpcHelper = true;
                var inpcVar = $"__inpc{emitCtx.InpcCounter++}";
                sb.Append(indent).Append("{ var __arena = ").Append(ctxVar).Append(".Arena; var ").Append(inpcVar)
                  .Append(" = new __InpcObserver(ReactiveScheduler.Current); ").Append(dispVar).Append(".Add(").Append(inpcVar).Append("); ")
                  .Append(dispVar).Append(".Add(new ReactiveEffect(() => { ").Append(inpcVar).Append(".Begin(); try { ")
                  .Append(loopLocalsReactive);
                AppendInpcWatchStatements(sb, inpcVar, compChains);
                sb.Append("var __tx = ");
                AppendInlineFloatArg(sb, emitCtx.FilePath, tx, defaultExpr: "0f");
                sb.Append("; var __ty = ");
                AppendInlineFloatArg(sb, emitCtx.FilePath, ty, defaultExpr: "0f");
                sb.Append("; var __op = ");
                AppendInlineFloatArg(sb, emitCtx.FilePath, op, defaultExpr: "1f");
                sb.Append("; ").Append(stVar).Append(".TranslateX = __tx; ").Append(stVar).Append(".TranslateY = __ty; ")
                  .Append(stVar).Append(".Opacity = __op; StyleResolver.SetInlineTransform(__arena, ")
                  .Append(varName).Append(", __tx, __ty, __op); } finally { ").Append(inpcVar).Append(".End(); } })); }\n");
            }
            else
            {
                sb.Append(indent).Append("{ var __arena = ").Append(ctxVar).Append(".Arena; ").Append(dispVar)
                  .Append(".Add(new ReactiveEffect(() => { ").Append(loopLocalsReactive);
                sb.Append("var __tx = ");
                AppendInlineFloatArg(sb, emitCtx.FilePath, tx, defaultExpr: "0f");
                sb.Append("; var __ty = ");
                AppendInlineFloatArg(sb, emitCtx.FilePath, ty, defaultExpr: "0f");
                sb.Append("; var __op = ");
                AppendInlineFloatArg(sb, emitCtx.FilePath, op, defaultExpr: "1f");
                sb.Append("; ").Append(stVar).Append(".TranslateX = __tx; ").Append(stVar).Append(".TranslateY = __ty; ")
                  .Append(stVar).Append(".Opacity = __op; StyleResolver.SetInlineTransform(__arena, ")
                  .Append(varName).Append(", __tx, __ty, __op); })); }\n");
            }
        }
    }

    private static List<InpcWatchChain> CollectCompositorInpcChains(
        EmitContext emitCtx,
        (string RawVal, WowSourceSpan Span)? tx,
        (string RawVal, WowSourceSpan Span)? ty,
        (string RawVal, WowSourceSpan Span)? op)
    {
        var chains = new List<InpcWatchChain>();
        if (tx.HasValue && IsSingleBraceExpression(tx.Value.RawVal.Trim()))
            MergeInpcWatchChains(chains, ExtractInpcWatchChains(UnwrapBraces(tx.Value.RawVal), emitCtx));
        if (ty.HasValue && IsSingleBraceExpression(ty.Value.RawVal.Trim()))
            MergeInpcWatchChains(chains, ExtractInpcWatchChains(UnwrapBraces(ty.Value.RawVal), emitCtx));
        if (op.HasValue && IsSingleBraceExpression(op.Value.RawVal.Trim()))
            MergeInpcWatchChains(chains, ExtractInpcWatchChains(UnwrapBraces(op.Value.RawVal), emitCtx));
        return chains;
    }

    private static void AppendInlineFloatArg(
        StringBuilder sb,
        string filePath,
        (string RawVal, WowSourceSpan Span)? binding,
        string defaultExpr)
    {
        if (!binding.HasValue)
        {
            sb.Append(defaultExpr);
            return;
        }

        var trimmed = binding.Value.RawVal.Trim();
        if (IsSingleBraceExpression(trimmed))
        {
            var expr = UnwrapBraces(trimmed);
            sb.Append("(float)(");
            AppendMappedExpression(sb, filePath, expr, binding.Value.Span, indentSpaces: 12, spaceIfUnmapped: false);
            sb.Append(')');
        }
        else
        {
            sb.Append(ToFloatExpr(trimmed));
        }
    }

    private static string NormalizeStyleBindingKey(string key)
    {
        var lower = key.Trim().ToLowerInvariant();
        if (lower is "background-color" or "backgroundcolor") return "background";
        if (lower == "translate-x") return "translatex";
        if (lower == "translate-y") return "translatey";
        if (lower == "border-radius") return "borderradius";
        if (lower == "border-color") return "bordercolor";
        if (lower == "border-width") return "borderwidth";
        if (lower == "scale-x") return "scalex";
        if (lower == "scale-y") return "scaley";
        if (lower == "font-size") return "fontsize";
        if (lower == "font-family") return "fontfamily";
        if (lower == "flex-grow") return "flexgrow";
        if (lower == "flex-shrink") return "flexshrink";
        if (lower == "min-width") return "minwidth";
        if (lower == "max-width") return "maxwidth";
        if (lower == "min-height") return "minheight";
        if (lower == "max-height") return "maxheight";
        if (lower is "backdrop-filter" or "backdropfilter" or "-webkit-backdrop-filter" or "webkitbackdropfilter") return "backdropfilter";
        return lower;
    }

    private static bool IsExtLayoutStyleBindingKey(string normalizedKey)
        => normalizedKey is "left" or "top" or "right" or "bottom"
            or "flexshrink" or "minwidth" or "maxwidth" or "minheight" or "maxheight";

    /// <summary>Returns true when the <c>style:*</c> property name (raw or hyphen/camelCase) is supported by the compiler emitter.</summary>
    public static bool IsSupportedStyleBindingKey(string propKey)
    {
        var norm = NormalizeStyleBindingKey(propKey);
        return norm is "translatex" or "translatey" or "opacity"
            or "width" or "height" or "background" or "backgroundcolor"
            or "color" or "borderradius" or "fontsize" or "fontfamily"
            or "direction" or "bordercolor" or "borderwidth" or "padding"
            or "margin" or "gap" or "scalex" or "scaley" or "rotate" or "rotation"
            or "flexgrow" or "backdropfilter"
            || IsExtLayoutStyleBindingKey(norm);
    }

    /// <summary>Walks template AST nodes and emits <c>WOW033</c> warnings for any unsupported <c>style:*</c> bindings.</summary>
    public static void ValidateInlineStyleBindings(IReadOnlyList<WowTemplateNode> nodes, List<WowDiagnostic> diagnostics)
    {
        for (var i = 0; i < nodes.Count; i++)
        {
            var node = nodes[i];
            if (node is WowTemplateElement elem)
            {
                for (var a = 0; a < elem.AttributeNodes.Count; a++)
                {
                    var attr = elem.AttributeNodes[a];
                    if (attr.Kind != WowAttributeKind.StyleBinding) continue;
                    var key = attr.BindingTarget ?? (attr.Name.StartsWith("style:", StringComparison.Ordinal) ? attr.Name["style:".Length..] : attr.Name);
                    if (!IsSupportedStyleBindingKey(key))
                    {
                        diagnostics.Add(new WowDiagnostic(
                            "WOW033",
                            $"Unsupported inline style binding 'style:{key}' on '<{elem.Tag}>' will be ignored. Supported keys include width, height, flexGrow, flexShrink, left, top, right, bottom, minWidth, maxWidth, minHeight, maxHeight, background, color, borderRadius, borderColor, borderWidth, padding, margin, gap, fontSize, fontFamily, direction, backdropFilter, opacity, translateX, translateY, scaleX, scaleY, and rotate.",
                            WowDiagnosticSeverity.Warning,
                            attr.NameSpan.IsEmpty ? attr.Span : attr.NameSpan));
                    }
                }
                if (elem.ChildNodes.Count > 0)
                {
                    ValidateInlineStyleBindings(elem.ChildNodes, diagnostics);
                }
            }
            else if (node is WowIfNode ifNode)
            {
                for (var b = 0; b < ifNode.Branches.Count; b++)
                {
                    ValidateInlineStyleBindings(ifNode.Branches[b].Body, diagnostics);
                }
            }
            else if (node is WowForNode forNode)
            {
                ValidateInlineStyleBindings(forNode.Body, diagnostics);
            }
            else if (node is WowSwitchNode switchNode)
            {
                for (var c = 0; c < switchNode.Cases.Count; c++)
                {
                    ValidateInlineStyleBindings(switchNode.Cases[c].Body, diagnostics);
                }
            }
            else if (node is WowSlotNode slotNode && slotNode.FallbackChildren.Count > 0)
            {
                ValidateInlineStyleBindings(slotNode.FallbackChildren, diagnostics);
            }
        }
    }

    private static bool HasInlineExtLayoutBindings(List<WowTemplateNode> nodes)
    {
        for (var i = 0; i < nodes.Count; i++)
        {
            var node = nodes[i];
            if (node is WowTemplateElement elem)
            {
                for (var a = 0; a < elem.AttributeNodes.Count; a++)
                {
                    var attr = elem.AttributeNodes[a];
                    if (attr.Kind != WowAttributeKind.StyleBinding) continue;
                    var key = attr.BindingTarget ?? (attr.Name.StartsWith("style:", StringComparison.Ordinal) ? attr.Name["style:".Length..] : attr.Name);
                    if (IsExtLayoutStyleBindingKey(NormalizeStyleBindingKey(key))) return true;
                }
                if (elem.ChildNodes.Count > 0 && HasInlineExtLayoutBindings(elem.ChildNodes)) return true;
            }
            else if (node is WowIfNode ifNode)
            {
                for (var b = 0; b < ifNode.Branches.Count; b++)
                {
                    if (HasInlineExtLayoutBindings(ifNode.Branches[b].Body)) return true;
                }
            }
            else if (node is WowForNode forNode && HasInlineExtLayoutBindings(forNode.Body))
            {
                return true;
            }
            else if (node is WowSwitchNode switchNode)
            {
                for (var c = 0; c < switchNode.Cases.Count; c++)
                {
                    if (HasInlineExtLayoutBindings(switchNode.Cases[c].Body)) return true;
                }
            }
            else if (node is WowSlotNode slotNode && slotNode.FallbackChildren.Count > 0 && HasInlineExtLayoutBindings(slotNode.FallbackChildren))
            {
                return true;
            }
        }
        return false;
    }

    private static bool IsSimpleIdent(string text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        if (!(char.IsLetter(text[0]) || text[0] == '_')) return false;
        for (var i = 1; i < text.Length; i++)
        {
            if (!(char.IsLetterOrDigit(text[i]) || text[i] == '_')) return false;
        }
        return true;
    }

    private static int FindLastTopLevelDot(string expr)
    {
        var paren = 0;
        var bracket = 0;
        var angle = 0;
        var quote = '\0';
        var lastDot = -1;
        for (var i = 0; i < expr.Length; i++)
        {
            var c = expr[i];
            if (quote != '\0')
            {
                if (c == '\\' && i + 1 < expr.Length) { i++; continue; }
                if (c == quote) quote = '\0';
                continue;
            }
            if (c is '"' or '\'') quote = c;
            else if (c == '(') paren++;
            else if (c == ')' && paren > 0) paren--;
            else if (c == '[') bracket++;
            else if (c == ']' && bracket > 0) bracket--;
            else if (c == '<') angle++;
            else if (c == '>' && angle > 0) angle--;
            else if (c == '.' && paren == 0 && bracket == 0 && angle == 0) lastDot = i;
        }
        return lastDot;
    }

    private static void EmitElementTextContent(
        StringBuilder sb,
        EmitContext emitCtx,
        EmitScope scope,
        WowTemplateElement elem,
        string varName,
        List<WowTemplateNode> textParts,
        string loopLocalsReactive)
    {
        var indent = scope.Indent;
        var ctxVar = scope.CtxVar;
        var dispVar = scope.DispVar;

        // Fast path preserving exact snapshots for legacy elements constructed without ChildNodes or single static/interpolated text
        if (textParts.Count == 0)
        {
            if (!string.IsNullOrWhiteSpace(elem.TextContent))
            {
                var text = elem.TextContent!.Trim();
                if (IsSingleBraceExpression(text))
                {
                    var expr = UnwrapBraces(text);
                    var inpcChains = ExtractInpcWatchChains(expr, emitCtx);
                    if (inpcChains.Count > 0)
                    {
                        emitCtx.NeedsInpcHelper = true;
                        var inpcVar = $"__inpc{emitCtx.InpcCounter++}";
                        sb.Append(indent).Append("{ var __arena = ").Append(ctxVar).Append(".Arena; var ").Append(inpcVar)
                          .Append(" = new __InpcObserver(ReactiveScheduler.Current); ").Append(dispVar).Append(".Add(").Append(inpcVar).Append("); ")
                          .Append(dispVar).Append(".Add(new ReactiveEffect(() => { ").Append(inpcVar).Append(".Begin(); try { ")
                          .Append(loopLocalsReactive);
                        AppendInpcWatchStatements(sb, inpcVar, inpcChains);
                        sb.Append("var __v =");
                        AppendMappedExpression(sb, emitCtx.FilePath, expr, elem.TextExpressionSpan, indentSpaces: 12, spaceIfUnmapped: true);
                        sb.Append("; __arena.SetText(").Append(varName).Append(", $\"{__v}\"); } finally { ").Append(inpcVar).Append(".End(); } })); }\n");
                    }
                    else
                    {
                        sb.Append(indent).Append("{ var __arena = ").Append(ctxVar).Append(".Arena; ").Append(dispVar)
                          .Append(".Add(new ReactiveEffect(() => { ").Append(loopLocalsReactive).Append("var __v =");
                        AppendMappedExpression(sb, emitCtx.FilePath, expr, elem.TextExpressionSpan, indentSpaces: 12, spaceIfUnmapped: true);
                        sb.Append("; __arena.SetText(").Append(varName).Append(", $\"{__v}\"); })); }\n");
                    }
                }
                else
                {
                    sb.Append(indent).Append(ctxVar).Append(".Arena.SetText(").Append(varName).Append(", \"")
                      .Append(EscapeString(text)).Append("\");\n");
                }
            }
            return;
        }

        var hasInterpolation = false;
        for (var i = 0; i < textParts.Count; i++)
        {
            if (textParts[i] is WowTemplateInterpolationNode)
            {
                hasInterpolation = true;
                break;
            }
        }

        if (!hasInterpolation)
        {
            var combined = new StringBuilder();
            for (var i = 0; i < textParts.Count; i++)
            {
                combined.Append(((WowTemplateTextNode)textParts[i]).Text);
            }
            var staticText = combined.ToString().Trim();
            if (staticText.Length > 0)
            {
                sb.Append(indent).Append(ctxVar).Append(".Arena.SetText(").Append(varName).Append(", \"")
                  .Append(EscapeString(staticText)).Append("\");\n");
            }
            return;
        }

        if (textParts.Count == 1 && textParts[0] is WowTemplateInterpolationNode onlyInterp)
        {
            var inpcChains = ExtractInpcWatchChains(onlyInterp.Expression, emitCtx);
            if (inpcChains.Count > 0)
            {
                emitCtx.NeedsInpcHelper = true;
                var inpcVar = $"__inpc{emitCtx.InpcCounter++}";
                sb.Append(indent).Append("{ var __arena = ").Append(ctxVar).Append(".Arena; var ").Append(inpcVar)
                  .Append(" = new __InpcObserver(ReactiveScheduler.Current); ").Append(dispVar).Append(".Add(").Append(inpcVar).Append("); ")
                  .Append(dispVar).Append(".Add(new ReactiveEffect(() => { ").Append(inpcVar).Append(".Begin(); try { ")
                  .Append(loopLocalsReactive);
                AppendInpcWatchStatements(sb, inpcVar, inpcChains);
                sb.Append("var __v =");
                AppendMappedExpression(sb, emitCtx.FilePath, onlyInterp.Expression, onlyInterp.ExpressionSpan, indentSpaces: 12, spaceIfUnmapped: true);
                sb.Append("; __arena.SetText(").Append(varName).Append(", $\"{__v}\"); } finally { ").Append(inpcVar).Append(".End(); } })); }\n");
            }
            else
            {
                sb.Append(indent).Append("{ var __arena = ").Append(ctxVar).Append(".Arena; ").Append(dispVar)
                  .Append(".Add(new ReactiveEffect(() => { ").Append(loopLocalsReactive).Append("var __v =");
                AppendMappedExpression(sb, emitCtx.FilePath, onlyInterp.Expression, onlyInterp.ExpressionSpan, indentSpaces: 12, spaceIfUnmapped: true);
                sb.Append("; __arena.SetText(").Append(varName).Append(", $\"{__v}\"); })); }\n");
            }
            return;
        }

        // Mixed literal text + multiple {expr} interpolations inside a single element
        var mixedInpcChains = new List<InpcWatchChain>();
        for (var i = 0; i < textParts.Count; i++)
        {
            if (textParts[i] is WowTemplateInterpolationNode interp)
            {
                MergeInpcWatchChains(mixedInpcChains, ExtractInpcWatchChains(interp.Expression, emitCtx));
            }
        }

        string? mixedInpcVar = null;
        if (mixedInpcChains.Count > 0)
        {
            emitCtx.NeedsInpcHelper = true;
            mixedInpcVar = $"__inpc{emitCtx.InpcCounter++}";
            sb.Append(indent).Append("{ var __arena = ").Append(ctxVar).Append(".Arena; var ").Append(mixedInpcVar)
              .Append(" = new __InpcObserver(ReactiveScheduler.Current); ").Append(dispVar).Append(".Add(").Append(mixedInpcVar).Append("); ")
              .Append(dispVar).Append(".Add(new ReactiveEffect(() => { ").Append(mixedInpcVar).Append(".Begin(); try { ")
              .Append(loopLocalsReactive);
            AppendInpcWatchStatements(sb, mixedInpcVar, mixedInpcChains);
        }
        else
        {
            sb.Append(indent).Append("{ var __arena = ").Append(ctxVar).Append(".Arena; ").Append(dispVar)
              .Append(".Add(new ReactiveEffect(() => { ").Append(loopLocalsReactive);
        }
        var partVars = new List<string>(textParts.Count);
        for (var i = 0; i < textParts.Count; i++)
        {
            if (textParts[i] is WowTemplateInterpolationNode interp)
            {
                var pv = $"__tp{i}";
                partVars.Add($"$\"{{{pv}}}\"");
                sb.Append("var ").Append(pv).Append(" =");
                AppendMappedExpression(sb, emitCtx.FilePath, interp.Expression, interp.ExpressionSpan, indentSpaces: 12, spaceIfUnmapped: true);
                sb.Append("; ");
            }
            else if (textParts[i] is WowTemplateTextNode txt)
            {
                var segment = txt.Text;
                if (i == 0) segment = segment.TrimStart();
                if (i == textParts.Count - 1) segment = segment.TrimEnd();
                if (segment.Length > 0)
                {
                    partVars.Add("\"" + EscapeString(segment) + "\"");
                }
            }
        }
        sb.Append("__arena.SetText(").Append(varName).Append(", string.Concat(")
          .Append(string.Join(", ", partVars)).Append("));");
        if (mixedInpcVar != null)
        {
            sb.Append(" } finally { ").Append(mixedInpcVar).Append(".End(); }");
        }
        sb.Append(" })); }\n");
    }

    private static void EmitNodeSequence(
        StringBuilder sb,
        EmitContext emitCtx,
        EmitScope scope,
        IReadOnlyList<WowTemplateNode> nodes)
    {
        string? prevDynamicSlotVar = null;

        for (var i = 0; i < nodes.Count; i++)
        {
            var node = nodes[i];
            if (node is WowTemplateElement elem)
            {
                var nodeVar = EmitTemplateElement(sb, emitCtx, scope, elem);
                if (!scope.IsDirectSlotChild && prevDynamicSlotVar != null)
                {
                    sb.Append(scope.Indent).Append(prevDynamicSlotVar).Append(".SetTrailingNode(").Append(nodeVar).Append(");\n");
                    prevDynamicSlotVar = null;
                }
            }
            else if (node is WowIfNode ifNode)
            {
                var slotVar = EmitIfNode(sb, emitCtx, scope, ifNode);
                if (!scope.IsDirectSlotChild && prevDynamicSlotVar != null)
                {
                    sb.Append(scope.Indent).Append(prevDynamicSlotVar).Append(".SetTrailingSlot(").Append(slotVar).Append(");\n");
                }
                prevDynamicSlotVar = slotVar;
            }
            else if (node is WowForNode forNode)
            {
                var slotVar = EmitForNode(sb, emitCtx, scope, forNode);
                if (!scope.IsDirectSlotChild && prevDynamicSlotVar != null)
                {
                    sb.Append(scope.Indent).Append(prevDynamicSlotVar).Append(".SetTrailingSlot(").Append(slotVar).Append(");\n");
                }
                prevDynamicSlotVar = slotVar;
            }
            else if (node is WowSwitchNode switchNode)
            {
                var slotVar = EmitSwitchNode(sb, emitCtx, scope, switchNode);
                if (!scope.IsDirectSlotChild && prevDynamicSlotVar != null)
                {
                    sb.Append(scope.Indent).Append(prevDynamicSlotVar).Append(".SetTrailingSlot(").Append(slotVar).Append(");\n");
                }
                prevDynamicSlotVar = slotVar;
            }
            else if (node is WowSlotNode slotNode)
            {
                var slotVar = EmitSlotOutletNode(sb, emitCtx, scope, slotNode);
                if (!scope.IsDirectSlotChild && prevDynamicSlotVar != null)
                {
                    sb.Append(scope.Indent).Append(prevDynamicSlotVar).Append(".SetTrailingSlot(").Append(slotVar).Append(");\n");
                }
                prevDynamicSlotVar = slotVar;
            }
            else if (node is WowTemplateTextNode txtNode)
            {
                var text = txtNode.Text.Trim();
                if (text.Length == 0) continue;
                var nodeVar = EmitStandaloneTextNode(sb, emitCtx, scope, text, isInterp: false, WowSourceSpan.Empty);
                if (!scope.IsDirectSlotChild && prevDynamicSlotVar != null)
                {
                    sb.Append(scope.Indent).Append(prevDynamicSlotVar).Append(".SetTrailingNode(").Append(nodeVar).Append(");\n");
                    prevDynamicSlotVar = null;
                }
            }
            else if (node is WowTemplateInterpolationNode interpNode)
            {
                var nodeVar = EmitStandaloneTextNode(sb, emitCtx, scope, interpNode.Expression, isInterp: true, interpNode.ExpressionSpan);
                if (!scope.IsDirectSlotChild && prevDynamicSlotVar != null)
                {
                    sb.Append(scope.Indent).Append(prevDynamicSlotVar).Append(".SetTrailingNode(").Append(nodeVar).Append(");\n");
                    prevDynamicSlotVar = null;
                }
            }
        }
    }

    private static string EmitSlotOutletNode(StringBuilder sb, EmitContext emitCtx, EmitScope scope, WowSlotNode slotNode)
    {
        var slotVar = $"__s{emitCtx.SlotCounter++}";
        var indent = scope.Indent;
        var ctxVar = scope.CtxVar;
        var dispVar = scope.DispVar;
        var parentVar = scope.ParentVar!;
        var anchorExpr = scope.IsDirectSlotChild && scope.InsertBeforeVar != null
            ? $"{ctxVar}.GetTrailingAnchor({scope.InsertBeforeVar})"
            : "SlotAnchor.End";

        sb.Append(indent).Append("var ").Append(slotVar).Append(" = new AnchorSlot(")
          .Append(ctxVar).Append(".Arena, ").Append(parentVar).Append(", trailingAnchor: ").Append(anchorExpr).Append(");\n");
        sb.Append(indent).Append(dispVar).Append(".Add(").Append(slotVar).Append(");\n");

        var slotNameExpr = string.IsNullOrEmpty(slotNode.Name)
            ? "null"
            : "\"" + EscapeString(slotNode.Name!) + "\"";

        sb.Append(indent).Append("{ var __slotFn = GetSlot(").Append(slotNameExpr).Append(')');
        if (slotNode.FallbackChildren.Count > 0)
        {
            sb.Append(" ?? (WowSlot)(");
            EmitWowSlotLambda(sb, emitCtx, indent + "    ", slotNode.FallbackChildren, leadingIndentOnFirstLine: false);
            sb.Append(')');
        }
        sb.Append("; if (__slotFn is not null) ").Append(slotVar).Append(".Mount(__slotFn); }\n");

        if (scope.IsDirectSlotChild)
        {
            sb.Append(indent).Append(ctxVar).Append(".RegisterNestedSlot(").Append(slotVar).Append(");\n");
        }

        return slotVar;
    }

    private static string EmitStandaloneTextNode(
        StringBuilder sb,
        EmitContext emitCtx,
        EmitScope scope,
        string contentOrExpr,
        bool isInterp,
        WowSourceSpan exprSpan)
    {
        var nodeVar = $"__n{emitCtx.NodeCounter++}";
        var indent = scope.Indent;
        var ctxVar = scope.CtxVar;
        var dispVar = scope.DispVar;
        var parentVar = scope.ParentVar!;
        var insertBefore = scope.IsDirectSlotChild && scope.InsertBeforeVar != null ? scope.InsertBeforeVar : "NodeId.None";

        if (!isInterp)
        {
            sb.Append(indent).Append("var ").Append(nodeVar).Append(" = ").Append(ctxVar)
              .Append(".CreateTextBefore(").Append(parentVar).Append(", ").Append(insertBefore)
              .Append(", \"").Append(EscapeString(contentOrExpr)).Append("\");\n");
            sb.Append(indent).Append("StyleResolver.SetNodeScope(").Append(ctxVar).Append(".Arena, ").Append(nodeVar).Append(", ").Append(emitCtx.StyleKeyExpr).Append(".ScopeId);\n");
            return nodeVar;
        }

        var loopLocalsReactive = emitCtx.FormatLoopLocals(peek: false);
        sb.Append(indent).Append("var ").Append(nodeVar).Append(" = ").Append(ctxVar)
          .Append(".CreateTextBefore(").Append(parentVar).Append(", ").Append(insertBefore).Append(", string.Empty);\n");
        sb.Append(indent).Append("StyleResolver.SetNodeScope(").Append(ctxVar).Append(".Arena, ").Append(nodeVar).Append(", ").Append(emitCtx.StyleKeyExpr).Append(".ScopeId);\n");
        var inpcChains = ExtractInpcWatchChains(contentOrExpr, emitCtx);
        if (inpcChains.Count > 0)
        {
            emitCtx.NeedsInpcHelper = true;
            var inpcVar = $"__inpc{emitCtx.InpcCounter++}";
            sb.Append(indent).Append("{ var __arena = ").Append(ctxVar).Append(".Arena; var ").Append(inpcVar)
              .Append(" = new __InpcObserver(ReactiveScheduler.Current); ").Append(dispVar).Append(".Add(").Append(inpcVar).Append("); ")
              .Append(dispVar).Append(".Add(new ReactiveEffect(() => { ").Append(inpcVar).Append(".Begin(); try { ")
              .Append(loopLocalsReactive);
            AppendInpcWatchStatements(sb, inpcVar, inpcChains);
            sb.Append("var __v =");
            AppendMappedExpression(sb, emitCtx.FilePath, contentOrExpr, exprSpan, indentSpaces: 12, spaceIfUnmapped: true);
            sb.Append("; __arena.SetText(").Append(nodeVar).Append(", $\"{__v}\"); } finally { ").Append(inpcVar).Append(".End(); } })); }\n");
        }
        else
        {
            sb.Append(indent).Append("{ var __arena = ").Append(ctxVar).Append(".Arena; ").Append(dispVar)
              .Append(".Add(new ReactiveEffect(() => { ").Append(loopLocalsReactive).Append("var __v =");
            AppendMappedExpression(sb, emitCtx.FilePath, contentOrExpr, exprSpan, indentSpaces: 12, spaceIfUnmapped: true);
            sb.Append("; __arena.SetText(").Append(nodeVar).Append(", $\"{__v}\"); })); }\n");
        }
        return nodeVar;
    }

    private static string EmitIfNode(StringBuilder sb, EmitContext emitCtx, EmitScope scope, WowIfNode ifNode)
    {
        var slotVar = $"__s{emitCtx.SlotCounter++}";
        var indent = scope.Indent;
        var ctxVar = scope.CtxVar;
        var dispVar = scope.DispVar;
        var parentVar = scope.ParentVar!;
        var anchorExpr = scope.IsDirectSlotChild && scope.InsertBeforeVar != null
            ? $"{ctxVar}.GetTrailingAnchor({scope.InsertBeforeVar})"
            : "SlotAnchor.End";
        var loopLocals = emitCtx.FormatLoopLocals(peek: false);

        // Simple @if or @if / @else without @else if -> boolean overload
        var isSimpleBool =
            ifNode.Branches.Count == 1 ||
            (ifNode.Branches.Count == 2 && ifNode.Branches[1].IsElse);

        if (isSimpleBool && ifNode.Branches.Count > 0)
        {
            var trueBranch = ifNode.Branches[0];
            var falseBranch = ifNode.Branches.Count == 2 ? ifNode.Branches[1] : null;
            var condExpr = trueBranch.Condition ?? "false";
            var condChains = ExtractInpcWatchChains(condExpr, emitCtx);
            string? inpcVar = null;
            if (condChains.Count > 0)
            {
                emitCtx.NeedsInpcHelper = true;
                inpcVar = $"__inpc{emitCtx.InpcCounter++}";
                sb.Append(indent).Append("var ").Append(inpcVar).Append(" = new __InpcObserver(ReactiveScheduler.Current);\n");
                sb.Append(indent).Append(dispVar).Append(".Add(").Append(inpcVar).Append(");\n");
            }

            sb.Append(indent).Append("var ").Append(slotVar).Append(" = global::WowUI.Controls.ReactiveSlotBindings.BindConditional(\n");
            sb.Append(indent).Append("    ").Append(ctxVar).Append(".Arena, ").Append(parentVar).Append(", ref ").Append(dispVar).Append(",\n");
            if (inpcVar != null)
            {
                sb.Append(indent).Append("    () => { ").Append(inpcVar).Append(".Begin(); try { ").Append(loopLocals);
                AppendInpcWatchStatements(sb, inpcVar, condChains);
                sb.Append("return");
                AppendMappedExpression(sb, emitCtx.FilePath, condExpr, trueBranch.ConditionSpan, indentSpaces: 12, spaceIfUnmapped: true);
                sb.Append("; } finally { ").Append(inpcVar).Append(".End(); } },\n");
            }
            else
            {
                sb.Append(indent).Append("    () => { ").Append(loopLocals).Append("return");
                AppendMappedExpression(sb, emitCtx.FilePath, condExpr, trueBranch.ConditionSpan, indentSpaces: 12, spaceIfUnmapped: true);
                sb.Append("; },\n");
            }

            EmitWowSlotLambda(sb, emitCtx, indent + "    ", trueBranch.Body);
            sb.Append(",\n");

            if (falseBranch != null)
            {
                EmitWowSlotLambda(sb, emitCtx, indent + "    ", falseBranch.Body);
            }
            else
            {
                sb.Append(indent).Append("    null");
            }

            sb.Append(",\n");
            sb.Append(indent).Append("    trailingAnchor: ").Append(anchorExpr).Append(");\n");
        }
        else
        {
            // Multi-branch @if / @else if / @else -> integer branch selector overload
            var branchChains = new List<InpcWatchChain>();
            for (var b = 0; b < ifNode.Branches.Count; b++)
            {
                if (!ifNode.Branches[b].IsElse && !string.IsNullOrWhiteSpace(ifNode.Branches[b].Condition))
                {
                    MergeInpcWatchChains(branchChains, ExtractInpcWatchChains(ifNode.Branches[b].Condition!, emitCtx));
                }
            }
            string? inpcVar = null;
            if (branchChains.Count > 0)
            {
                emitCtx.NeedsInpcHelper = true;
                inpcVar = $"__inpc{emitCtx.InpcCounter++}";
                sb.Append(indent).Append("var ").Append(inpcVar).Append(" = new __InpcObserver(ReactiveScheduler.Current);\n");
                sb.Append(indent).Append(dispVar).Append(".Add(").Append(inpcVar).Append(");\n");
            }

            sb.Append(indent).Append("var ").Append(slotVar).Append(" = global::WowUI.Controls.ReactiveSlotBindings.BindConditional(\n");
            sb.Append(indent).Append("    ").Append(ctxVar).Append(".Arena, ").Append(parentVar).Append(", ref ").Append(dispVar).Append(",\n");
            sb.Append(indent).Append("    () =>\n");
            sb.Append(indent).Append("    {\n");
            if (inpcVar != null)
            {
                sb.Append(indent).Append("        ").Append(inpcVar).Append(".Begin();\n");
                sb.Append(indent).Append("        try\n");
                sb.Append(indent).Append("        {\n");
            }
            var bodyIndent = inpcVar != null ? indent + "            " : indent + "        ";
            if (loopLocals.Length > 0)
            {
                sb.Append(bodyIndent).Append(loopLocals).Append('\n');
            }
            if (inpcVar != null)
            {
                sb.Append(bodyIndent);
                AppendInpcWatchStatements(sb, inpcVar, branchChains);
                sb.Append('\n');
            }

            var hasElse = false;
            for (var b = 0; b < ifNode.Branches.Count; b++)
            {
                var br = ifNode.Branches[b];
                if (br.IsElse)
                {
                    hasElse = true;
                    sb.Append(bodyIndent).Append("return ").Append(b).Append(";\n");
                }
                else
                {
                    sb.Append(bodyIndent).Append("if (");
                    AppendMappedExpression(sb, emitCtx.FilePath, br.Condition ?? "false", br.ConditionSpan, indentSpaces: 12, spaceIfUnmapped: false);
                    sb.Append(") return ").Append(b).Append(";\n");
                }
            }
            if (!hasElse)
            {
                sb.Append(bodyIndent).Append("return ConditionalSlot.NoBranch;\n");
            }
            if (inpcVar != null)
            {
                sb.Append(indent).Append("        }\n");
                sb.Append(indent).Append("        finally\n");
                sb.Append(indent).Append("        {\n");
                sb.Append(indent).Append("            ").Append(inpcVar).Append(".End();\n");
                sb.Append(indent).Append("        }\n");
            }
            sb.Append(indent).Append("    },\n");

            var branchParam = $"__br{emitCtx.LambdaCounter++}";
            sb.Append(indent).Append("    (").Append(branchParam).Append(") => ").Append(branchParam).Append(" switch\n");
            sb.Append(indent).Append("    {\n");
            for (var b = 0; b < ifNode.Branches.Count; b++)
            {
                sb.Append(indent).Append("        ").Append(b).Append(" => ");
                EmitWowSlotLambda(sb, emitCtx, indent + "        ", ifNode.Branches[b].Body, leadingIndentOnFirstLine: false);
                sb.Append(",\n");
            }
            sb.Append(indent).Append("        _ => null\n");
            sb.Append(indent).Append("    },\n");
            sb.Append(indent).Append("    trailingAnchor: ").Append(anchorExpr).Append(");\n");
        }

        if (scope.IsDirectSlotChild)
        {
            sb.Append(indent).Append(ctxVar).Append(".RegisterNestedSlot(").Append(slotVar).Append(");\n");
        }

        return slotVar;
    }

    private static string EmitSwitchNode(StringBuilder sb, EmitContext emitCtx, EmitScope scope, WowSwitchNode switchNode)
    {
        emitCtx.NeedsSwitchHelper = true;
        var slotVar = $"__s{emitCtx.SlotCounter++}";
        var indent = scope.Indent;
        var ctxVar = scope.CtxVar;
        var dispVar = scope.DispVar;
        var parentVar = scope.ParentVar!;
        var anchorExpr = scope.IsDirectSlotChild && scope.InsertBeforeVar != null
            ? $"{ctxVar}.GetTrailingAnchor({scope.InsertBeforeVar})"
            : "SlotAnchor.End";
        var loopLocals = emitCtx.FormatLoopLocals(peek: false);
        var swValVar = $"__sw{emitCtx.LambdaCounter++}";

        var swChains = ExtractInpcWatchChains(switchNode.Expression, emitCtx);
        string? swInpcVar = null;
        if (swChains.Count > 0)
        {
            emitCtx.NeedsInpcHelper = true;
            swInpcVar = $"__inpc{emitCtx.InpcCounter++}";
            sb.Append(indent).Append("var ").Append(swInpcVar).Append(" = new __InpcObserver(ReactiveScheduler.Current);\n");
            sb.Append(indent).Append(dispVar).Append(".Add(").Append(swInpcVar).Append(");\n");
        }

        sb.Append(indent).Append("var ").Append(slotVar).Append(" = global::WowUI.Controls.ReactiveSlotBindings.BindConditional(\n");
        sb.Append(indent).Append("    ").Append(ctxVar).Append(".Arena, ").Append(parentVar).Append(", ref ").Append(dispVar).Append(",\n");
        sb.Append(indent).Append("    () =>\n");
        sb.Append(indent).Append("    {\n");
        if (swInpcVar != null)
        {
            sb.Append(indent).Append("        ").Append(swInpcVar).Append(".Begin();\n");
            sb.Append(indent).Append("        try\n");
            sb.Append(indent).Append("        {\n");
        }
        var swBodyIndent = swInpcVar != null ? indent + "            " : indent + "        ";
        if (loopLocals.Length > 0)
        {
            sb.Append(swBodyIndent).Append(loopLocals).Append('\n');
        }
        if (swInpcVar != null)
        {
            sb.Append(swBodyIndent);
            AppendInpcWatchStatements(sb, swInpcVar, swChains);
            sb.Append('\n');
        }
        sb.Append(swBodyIndent).Append("var ").Append(swValVar).Append(" =");
        AppendMappedExpression(sb, emitCtx.FilePath, switchNode.Expression, switchNode.ExpressionSpan, indentSpaces: 12, spaceIfUnmapped: true);
        sb.Append(";\n");

        var defaultIdx = -1;
        for (var i = 0; i < switchNode.Cases.Count; i++)
        {
            var arm = switchNode.Cases[i];
            if (arm.IsDefault)
            {
                if (defaultIdx < 0) defaultIdx = i;
                continue;
            }
            sb.Append(swBodyIndent).Append("if (__SwitchEquals(").Append(swValVar).Append(',');
            AppendMappedExpression(sb, emitCtx.FilePath, arm.CaseExpression ?? "default", arm.CaseExpressionSpan, indentSpaces: 12, spaceIfUnmapped: true);
            sb.Append(")) return ").Append(i).Append(";\n");
        }

        if (defaultIdx >= 0)
        {
            sb.Append(swBodyIndent).Append("return ").Append(defaultIdx).Append(";\n");
        }
        else
        {
            sb.Append(swBodyIndent).Append("return ConditionalSlot.NoBranch;\n");
        }
        if (swInpcVar != null)
        {
            sb.Append(indent).Append("        }\n");
            sb.Append(indent).Append("        finally\n");
            sb.Append(indent).Append("        {\n");
            sb.Append(indent).Append("            ").Append(swInpcVar).Append(".End();\n");
            sb.Append(indent).Append("        }\n");
        }
        sb.Append(indent).Append("    },\n");

        var branchParam = $"__br{emitCtx.LambdaCounter++}";
        sb.Append(indent).Append("    (").Append(branchParam).Append(") => ").Append(branchParam).Append(" switch\n");
        sb.Append(indent).Append("    {\n");
        for (var i = 0; i < switchNode.Cases.Count; i++)
        {
            sb.Append(indent).Append("        ").Append(i).Append(" => ");
            EmitWowSlotLambda(sb, emitCtx, indent + "        ", switchNode.Cases[i].Body, leadingIndentOnFirstLine: false);
            sb.Append(",\n");
        }
        sb.Append(indent).Append("        _ => null\n");
        sb.Append(indent).Append("    },\n");
        sb.Append(indent).Append("    trailingAnchor: ").Append(anchorExpr).Append(");\n");

        if (scope.IsDirectSlotChild)
        {
            sb.Append(indent).Append(ctxVar).Append(".RegisterNestedSlot(").Append(slotVar).Append(");\n");
        }

        return slotVar;
    }

    private static string EmitForNode(StringBuilder sb, EmitContext emitCtx, EmitScope scope, WowForNode forNode)
    {
        emitCtx.NeedsForHelper = true;
        var slotVar = $"__s{emitCtx.SlotCounter++}";
        var loopId = emitCtx.LoopCounter++;
        var itemSigVar = $"__fi{loopId}";
        var idxSigVar = $"__fx{loopId}";
        var lambdaId = emitCtx.LambdaCounter++;
        var cVar = $"__c{lambdaId}";
        var pVar = $"__p{lambdaId}";
        var ibVar = $"__ib{lambdaId}";
        var dVar = $"__d{lambdaId}";

        var indent = scope.Indent;
        var ctxVar = scope.CtxVar;
        var dispVar = scope.DispVar;
        var parentVar = scope.ParentVar!;
        var anchorExpr = scope.IsDirectSlotChild && scope.InsertBeforeVar != null
            ? $"{ctxVar}.GetTrailingAnchor({scope.InsertBeforeVar})"
            : "SlotAnchor.End";
        var outerLoopLocals = emitCtx.FormatLoopLocals(peek: false);
        var keyParamDecl = string.IsNullOrEmpty(forNode.ItemType)
            ? $"({forNode.ItemVariable})"
            : $"({forNode.ItemType} {forNode.ItemVariable})";
        var keyExpr = string.IsNullOrWhiteSpace(forNode.KeyExpression) ? forNode.ItemVariable + "!" : forNode.KeyExpression!;

        var srcChains = ExtractInpcWatchChains(forNode.SourceExpression, emitCtx);
        string? forInpcVar = null;
        if (srcChains.Count > 0)
        {
            emitCtx.NeedsInpcHelper = true;
            forInpcVar = $"__inpc{emitCtx.InpcCounter++}";
            sb.Append(indent).Append("var ").Append(forInpcVar).Append(" = new __InpcObserver(ReactiveScheduler.Current);\n");
            sb.Append(indent).Append(dispVar).Append(".Add(").Append(forInpcVar).Append(");\n");
        }

        sb.Append(indent).Append("var ").Append(slotVar).Append(" = __BindFor(\n");
        sb.Append(indent).Append("    ").Append(ctxVar).Append(".Arena, ").Append(parentVar).Append(", ref ").Append(dispVar).Append(",\n");

        // itemsGetter
        if (forInpcVar != null)
        {
            sb.Append(indent).Append("    () => { ").Append(forInpcVar).Append(".Begin(); try { ").Append(outerLoopLocals);
            AppendInpcWatchStatements(sb, forInpcVar, srcChains);
            sb.Append("return");
            AppendMappedExpression(sb, emitCtx.FilePath, forNode.SourceExpression, forNode.SourceSpan, indentSpaces: 12, spaceIfUnmapped: true);
            sb.Append("; } finally { ").Append(forInpcVar).Append(".End(); } },\n");
        }
        else
        {
            sb.Append(indent).Append("    () => { ").Append(outerLoopLocals).Append("return");
            AppendMappedExpression(sb, emitCtx.FilePath, forNode.SourceExpression, forNode.SourceSpan, indentSpaces: 12, spaceIfUnmapped: true);
            sb.Append("; },\n");
        }

        // keySelector
        var keyOuterLocals = emitCtx.FormatLoopLocals(peek: false, excludeVarName: forNode.ItemVariable);
        if (string.IsNullOrEmpty(keyOuterLocals))
        {
            sb.Append(indent).Append("    ").Append(keyParamDecl).Append(" =>");
            AppendMappedExpression(sb, emitCtx.FilePath, keyExpr, forNode.KeySpan, indentSpaces: 12, spaceIfUnmapped: true);
            sb.Append(",\n");
        }
        else
        {
            sb.Append(indent).Append("    ").Append(keyParamDecl).Append(" => { ").Append(keyOuterLocals).Append("return");
            AppendMappedExpression(sb, emitCtx.FilePath, keyExpr, forNode.KeySpan, indentSpaces: 12, spaceIfUnmapped: true);
            sb.Append("; },\n");
        }

        // mountBody (C# 14 implicit lambda parameters with ref modifiers allow full TItem inference)
        sb.Append(indent).Append("    (").Append(itemSigVar).Append(", ").Append(idxSigVar)
          .Append(", ref ").Append(cVar).Append(", ").Append(pVar).Append(", ").Append(ibVar).Append(", ref ").Append(dVar).Append(") =>\n");
        sb.Append(indent).Append("    {\n");

        var pushedCount = 0;
        emitCtx.LoopScopes.Add(new LoopBinding(forNode.ItemVariable, itemSigVar, isIndex: false));
        pushedCount++;
        if (!string.IsNullOrEmpty(forNode.IndexVariable))
        {
            emitCtx.LoopScopes.Add(new LoopBinding(forNode.IndexVariable!, idxSigVar, isIndex: true));
            pushedCount++;
        }

        try
        {
            var bodyScope = new EmitScope(cVar, dVar, pVar, ibVar, isDirectSlotChild: true, inDynamicScope: true, indent: indent + "        ");
            EmitNodeSequence(sb, emitCtx, bodyScope, forNode.Body);
        }
        finally
        {
            emitCtx.LoopScopes.RemoveRange(emitCtx.LoopScopes.Count - pushedCount, pushedCount);
        }

        sb.Append(indent).Append("    },\n");
        sb.Append(indent).Append("    trailingAnchor: ").Append(anchorExpr).Append(");\n");

        if (scope.IsDirectSlotChild)
        {
            sb.Append(indent).Append(ctxVar).Append(".RegisterNestedSlot(").Append(slotVar).Append(");\n");
        }

        return slotVar;
    }

    private static void EmitWowSlotLambda(
        StringBuilder sb,
        EmitContext emitCtx,
        string indent,
        IReadOnlyList<WowTemplateNode> body,
        bool leadingIndentOnFirstLine = true)
    {
        var lambdaId = emitCtx.LambdaCounter++;
        var cVar = $"__c{lambdaId}";
        var pVar = $"__p{lambdaId}";
        var ibVar = $"__ib{lambdaId}";
        var dVar = $"__d{lambdaId}";

        if (leadingIndentOnFirstLine) sb.Append(indent);
        sb.Append("(ref ComponentMountContext ").Append(cVar)
          .Append(", NodeId ").Append(pVar)
          .Append(", NodeId ").Append(ibVar)
          .Append(", ref global::WowUI.Core.DisposableBag ").Append(dVar).Append(") =>\n");
        sb.Append(indent).Append("{\n");

        var bodyScope = new EmitScope(cVar, dVar, pVar, ibVar, isDirectSlotChild: true, inDynamicScope: true, indent: indent + "    ");
        EmitNodeSequence(sb, emitCtx, bodyScope, body);

        sb.Append(indent).Append('}');
    }

    private static void EmitKeyframeRegistration(StringBuilder sb, WowCssKeyframesRule kf)
    {
        if (string.IsNullOrWhiteSpace(kf.Name) || kf.Stops.Count == 0) return;
        sb.Append("        css.Keyframe(new global::WowUI.Style.KeyframeAnimation(\"")
          .Append(EscapeString(kf.Name))
          .Append("\", new global::WowUI.Style.KeyframeStop[] {\n");
        for (var i = 0; i < kf.Stops.Count; i++)
        {
            var stop = kf.Stops[i];
            var inits = new List<string>();
            for (var j = 0; j < stop.Declarations.Count; j++)
            {
                var d = stop.Declarations[j];
                var p = d.Property.Trim().ToLowerInvariant();
                var v = d.RawValue.Trim();
                if (p == "opacity" && TryToNumberExpr(v, out var op)) inits.Add($"Opacity = {op}");
                else if (p is "background" or "background-color") { if (TryToColorExpr(v, out var bg)) inits.Add($"Background = {bg}"); }
                else if (p == "color") { if (TryToColorExpr(v, out var fg)) inits.Add($"Color = {fg}"); }
                else if (p == "border-color") { if (TryToColorExpr(v, out var bc)) inits.Add($"BorderColor = {bc}"); }
                else if (p == "border-radius" && TryToPxGapFloatExpr(v, out var br)) inits.Add($"BorderRadius = {br}");
                else if (p == "width" && TryToPxGapFloatExpr(v, out var w)) inits.Add($"Width = {w}");
                else if (p == "height" && TryToPxGapFloatExpr(v, out var h)) inits.Add($"Height = {h}");
                else if (p == "font-size" && TryToPxGapFloatExpr(v, out var fs)) inits.Add($"FontSize = {fs}");
                else if (p == "animation-timing-function" && CssPropertyCatalog.TryParseEasingExpr(v, out var ke)) inits.Add($"Easing = {ke}");
                else if (p == "transform" && CssPropertyCatalog.TryParseTransform(v, out var tr))
                {
                    if (tr.TranslateX != 0f || tr.IsNone) inits.Add($"TranslateX = {FormatFloat(tr.TranslateX)}");
                    if (tr.TranslateY != 0f || tr.IsNone) inits.Add($"TranslateY = {FormatFloat(tr.TranslateY)}");
                    if (tr.ScaleX != 1f || tr.IsNone) inits.Add($"ScaleX = {FormatFloat(tr.ScaleX)}");
                    if (tr.ScaleY != 1f || tr.IsNone) inits.Add($"ScaleY = {FormatFloat(tr.ScaleY)}");
                    if (tr.RotationDeg != 0f || tr.IsNone) inits.Add($"RotationDeg = {FormatFloat(tr.RotationDeg)}");
                }
            }
            sb.Append("            new global::WowUI.Style.KeyframeStop(").Append(FormatFloat(stop.Offset)).Append(')');
            if (inits.Count > 0)
            {
                sb.Append(" { ").Append(string.Join(", ", inits)).Append(" }");
            }
            sb.Append(i + 1 < kf.Stops.Count ? ",\n" : "\n");
        }
        sb.Append("        }));\n");
    }

    private static void EmitCssRule(StringBuilder sb, string defaultFilePath, WowCssRule rule, bool emitStyleOrigins)
    {
        if (!CssSelectorParser.TryParseSelectorList(rule.Selector, out var selectors, out _))
        {
            return;
        }

        var ruleFilePath = !string.IsNullOrEmpty(rule.SourceFilePath) ? rule.SourceFilePath! : defaultFilePath;
        var normalDeclSb = new StringBuilder();
        StringBuilder? importantDeclSb = null;
        foreach (var d in rule.Declarations)
        {
            var declSb = d.IsImportant ? (importantDeclSb ??= new StringBuilder()) : normalDeclSb;
            var rawProp = d.Property.Trim();
            var p = rawProp.ToLowerInvariant();
            var v = d.RawValue.Trim();

            if (CssPropertyCatalog.IsCustomPropertyName(rawProp))
            {
                declSb.Append(".CustomProperty(\"").Append(EscapeString(rawProp)).Append("\", \"").Append(EscapeString(v)).Append("\")");
                continue;
            }
            if (CssPropertyCatalog.ContainsCssVarFunction(v))
            {
                declSb.Append(".VarProperty(\"").Append(EscapeString(p)).Append("\", \"").Append(EscapeString(v)).Append("\")");
                continue;
            }

            if (p == "flex-direction" && string.Equals(v, "row", StringComparison.OrdinalIgnoreCase)) declSb.Append(".FlexRow()");
            else if (p == "flex-direction" && string.Equals(v, "column", StringComparison.OrdinalIgnoreCase)) declSb.Append(".FlexColumn()");
            else if (p == "flex-flow" && CssPropertyCatalog.TryParseFlexFlowTokens(v, out var flowDirTok, out _))
            {
                if (string.Equals(flowDirTok, "row", StringComparison.OrdinalIgnoreCase)) declSb.Append(".FlexRow()");
                else if (string.Equals(flowDirTok, "column", StringComparison.OrdinalIgnoreCase)) declSb.Append(".FlexColumn()");
            }
            else if (p == "flex" && CssPropertyCatalog.TryParseFlexShorthand(v, out var flexGrowExpr, out _, out _))
            {
                declSb.Append(".FlexGrow(").Append(flexGrowExpr).Append(')');
            }
            else if (p == "width") { if (TryToLengthExpr(v, allowAuto: true, out var lenExpr)) AppendCssCall(declSb, ".Width(", ruleFilePath, v, lenExpr, d.ValueSpan); }
            else if (p == "height") { if (TryToLengthExpr(v, allowAuto: true, out var lenExpr)) AppendCssCall(declSb, ".Height(", ruleFilePath, v, lenExpr, d.ValueSpan); }
            else if (p == "gap")
            {
                if ((IsSingleBraceExpression(v) || SplitTopLevelWhitespace(v).Count == 1)
                    && TryToLengthExpr(v, allowAuto: false, out var gapExpr))
                {
                    AppendCssCall(declSb, ".Gap(", ruleFilePath, v, gapExpr, d.ValueSpan);
                }
            }
            else if (p == "flex-grow") { if (TryToNonNegativeFloatExpr(v, out var fgExpr)) AppendCssCall(declSb, ".FlexGrow(", ruleFilePath, v, fgExpr, d.ValueSpan); }
            else if (p == "padding") { if (TryToBoxSpacingExpr(v, allowAuto: false, out var padExpr)) AppendCssCall(declSb, ".Padding(", ruleFilePath, v, padExpr, d.ValueSpan); }
            else if (p == "padding-top") { if (TryToLengthExpr(v, allowAuto: false, out var lenExpr)) AppendCssCall(declSb, ".PaddingTop(", ruleFilePath, v, lenExpr, d.ValueSpan); }
            else if (p == "padding-right") { if (TryToLengthExpr(v, allowAuto: false, out var lenExpr)) AppendCssCall(declSb, ".PaddingRight(", ruleFilePath, v, lenExpr, d.ValueSpan); }
            else if (p == "padding-bottom") { if (TryToLengthExpr(v, allowAuto: false, out var lenExpr)) AppendCssCall(declSb, ".PaddingBottom(", ruleFilePath, v, lenExpr, d.ValueSpan); }
            else if (p == "padding-left") { if (TryToLengthExpr(v, allowAuto: false, out var lenExpr)) AppendCssCall(declSb, ".PaddingLeft(", ruleFilePath, v, lenExpr, d.ValueSpan); }
            else if (p == "margin")
            {
                if (CssPropertyCatalog.TryParseMarginAuto(v, out var autoMarginRuleArgs, out _))
                {
                    declSb.Append(".Margin(").Append(autoMarginRuleArgs).Append(')');
                }
                else if (TryToBoxSpacingExpr(v, allowAuto: false, out var marginExpr))
                {
                    AppendCssCall(declSb, ".Margin(", ruleFilePath, v, marginExpr, d.ValueSpan);
                }
            }
            else if (p is "margin-top" or "margin-right" or "margin-bottom" or "margin-left")
            {
                var sideCall = p switch
                {
                    "margin-top" => ".MarginTop(",
                    "margin-right" => ".MarginRight(",
                    "margin-bottom" => ".MarginBottom(",
                    _ => ".MarginLeft("
                };
                if (string.Equals(v, "auto", StringComparison.OrdinalIgnoreCase))
                {
                    declSb.Append(sideCall).Append("0f)");
                }
                else if (TryToLengthExpr(v, allowAuto: false, out var lenExpr))
                {
                    AppendCssCall(declSb, sideCall, ruleFilePath, v, lenExpr, d.ValueSpan);
                }
            }
            else if (p == "border")
            {
                if (CssPropertyCatalog.TryParseBorderShorthand(v, out var bwExpr, out var bcExpr, out var bsExpr, out var bcIsCurrentColor))
                {
                    if (bwExpr != null && bcExpr != null)
                    {
                        declSb.Append(".Border(").Append(bwExpr).Append(", ").Append(bcExpr).Append(')');
                    }
                    else
                    {
                        if (bwExpr != null) declSb.Append(".BorderWidth(").Append(bwExpr).Append(')');
                        if (bcIsCurrentColor) declSb.Append(".BorderColorCurrentColor()");
                        else if (bcExpr != null) declSb.Append(".BorderColor(").Append(bcExpr).Append(')');
                    }
                    if (bsExpr != null)
                    {
                        declSb.Append(".BorderStyle(").Append(bsExpr).Append(')');
                    }
                }
            }
            else if (p is "border-top" or "border-right" or "border-bottom" or "border-left")
            {
                if (CssPropertyCatalog.TryParseBorderShorthand(v, out var bwExpr, out var bcExpr, out var bsExpr, out var bcIsCurrentColor))
                {
                    var sidePrefix = p switch
                    {
                        "border-top" => ".BorderTop",
                        "border-right" => ".BorderRight",
                        "border-bottom" => ".BorderBottom",
                        _ => ".BorderLeft"
                    };
                    if (bwExpr != null && bcExpr != null)
                    {
                        declSb.Append(sidePrefix).Append('(').Append(bwExpr).Append(", ").Append(bcExpr).Append(')');
                    }
                    else
                    {
                        if (bwExpr != null) declSb.Append(sidePrefix).Append("Width(").Append(bwExpr).Append(')');
                        if (bcIsCurrentColor) declSb.Append(sidePrefix).Append("ColorCurrentColor()");
                        else if (bcExpr != null) declSb.Append(sidePrefix).Append("Color(").Append(bcExpr).Append(')');
                    }
                    if (bsExpr != null)
                    {
                        declSb.Append(sidePrefix).Append("Style(").Append(bsExpr).Append(')');
                    }
                }
            }
            else if (p == "border-style")
            {
                if (IsSingleBraceExpression(v))
                {
                    AppendCssCall(declSb, ".BorderStyle(", ruleFilePath, v, UnwrapBraces(v), d.ValueSpan);
                }
                else if (CssPropertyCatalog.TryParseBorderStyleShorthand(v, out var styles))
                {
                    if (styles.Count == 1)
                    {
                        declSb.Append(".BorderStyle(").Append(styles[0]).Append(')');
                    }
                    else if (styles.Count == 2)
                    {
                        declSb.Append(".BorderTopStyle(").Append(styles[0])
                              .Append(").BorderRightStyle(").Append(styles[1])
                              .Append(").BorderBottomStyle(").Append(styles[0])
                              .Append(").BorderLeftStyle(").Append(styles[1]).Append(')');
                    }
                    else if (styles.Count == 3)
                    {
                        declSb.Append(".BorderTopStyle(").Append(styles[0])
                              .Append(").BorderRightStyle(").Append(styles[1])
                              .Append(").BorderBottomStyle(").Append(styles[2])
                              .Append(").BorderLeftStyle(").Append(styles[1]).Append(')');
                    }
                    else
                    {
                        declSb.Append(".BorderTopStyle(").Append(styles[0])
                              .Append(").BorderRightStyle(").Append(styles[1])
                              .Append(").BorderBottomStyle(").Append(styles[2])
                              .Append(").BorderLeftStyle(").Append(styles[3]).Append(')');
                    }
                }
            }
            else if (p is "border-top-style" or "border-right-style" or "border-bottom-style" or "border-left-style")
            {
                var sideStyleCall = p switch
                {
                    "border-top-style" => ".BorderTopStyle(",
                    "border-right-style" => ".BorderRightStyle(",
                    "border-bottom-style" => ".BorderBottomStyle(",
                    _ => ".BorderLeftStyle("
                };
                if (IsSingleBraceExpression(v)) AppendCssCall(declSb, sideStyleCall, ruleFilePath, v, UnwrapBraces(v), d.ValueSpan);
                else if (CssPropertyCatalog.TryMapBorderStyle(v, out var sideStyleEnum)) declSb.Append(sideStyleCall).Append(sideStyleEnum).Append(')');
            }
            else if (p == "border-top-width") { if (TryToBorderWidthLengthExpr(v, out var lenExpr)) AppendCssCall(declSb, ".BorderTopWidth(", ruleFilePath, v, lenExpr, d.ValueSpan); }
            else if (p == "border-right-width") { if (TryToBorderWidthLengthExpr(v, out var lenExpr)) AppendCssCall(declSb, ".BorderRightWidth(", ruleFilePath, v, lenExpr, d.ValueSpan); }
            else if (p == "border-bottom-width") { if (TryToBorderWidthLengthExpr(v, out var lenExpr)) AppendCssCall(declSb, ".BorderBottomWidth(", ruleFilePath, v, lenExpr, d.ValueSpan); }
            else if (p == "border-left-width") { if (TryToBorderWidthLengthExpr(v, out var lenExpr)) AppendCssCall(declSb, ".BorderLeftWidth(", ruleFilePath, v, lenExpr, d.ValueSpan); }
            else if (p == "border-top-color")
            {
                if (CssValueParser.IsCurrentColor(v)) declSb.Append(".BorderTopColorCurrentColor()");
                else if (TryToColorExpr(v, out var colExpr)) AppendCssCall(declSb, ".BorderTopColor(", ruleFilePath, v, colExpr, d.ValueSpan);
            }
            else if (p == "border-right-color")
            {
                if (CssValueParser.IsCurrentColor(v)) declSb.Append(".BorderRightColorCurrentColor()");
                else if (TryToColorExpr(v, out var colExpr)) AppendCssCall(declSb, ".BorderRightColor(", ruleFilePath, v, colExpr, d.ValueSpan);
            }
            else if (p == "border-bottom-color")
            {
                if (CssValueParser.IsCurrentColor(v)) declSb.Append(".BorderBottomColorCurrentColor()");
                else if (TryToColorExpr(v, out var colExpr)) AppendCssCall(declSb, ".BorderBottomColor(", ruleFilePath, v, colExpr, d.ValueSpan);
            }
            else if (p == "border-left-color")
            {
                if (CssValueParser.IsCurrentColor(v)) declSb.Append(".BorderLeftColorCurrentColor()");
                else if (TryToColorExpr(v, out var colExpr)) AppendCssCall(declSb, ".BorderLeftColor(", ruleFilePath, v, colExpr, d.ValueSpan);
            }
            else if (p == "border-radius")
            {
                var rParts = SplitTopLevelWhitespace(v);
                if (!IsSingleBraceExpression(v) && rParts.Count >= 2 && rParts.Count <= 4
                    && TryToPxGapFloatExpr(rParts[0], out var rtl)
                    && TryToPxGapFloatExpr(rParts[1], out var rtr))
                {
                    var rbr = rParts.Count >= 3 && TryToPxGapFloatExpr(rParts[2], out var r2) ? r2 : rtl;
                    var rbl = rParts.Count == 4 && TryToPxGapFloatExpr(rParts[3], out var r3) ? r3 : rtr;
                    declSb.Append(".BorderRadius(").Append(rtl).Append(", ").Append(rtr).Append(", ").Append(rbr).Append(", ").Append(rbl).Append(')');
                }
                else if (TryToLengthExpr(v, allowAuto: false, out var lenExpr))
                {
                    AppendCssCall(declSb, ".BorderRadius(", ruleFilePath, v, lenExpr, d.ValueSpan);
                }
            }
            else if (p == "border-top-left-radius") { if (TryToPxGapFloatExpr(v, out var cr)) AppendCssCall(declSb, ".BorderTopLeftRadius(", ruleFilePath, v, cr, d.ValueSpan); }
            else if (p == "border-top-right-radius") { if (TryToPxGapFloatExpr(v, out var cr)) AppendCssCall(declSb, ".BorderTopRightRadius(", ruleFilePath, v, cr, d.ValueSpan); }
            else if (p == "border-bottom-right-radius") { if (TryToPxGapFloatExpr(v, out var cr)) AppendCssCall(declSb, ".BorderBottomRightRadius(", ruleFilePath, v, cr, d.ValueSpan); }
            else if (p == "border-bottom-left-radius") { if (TryToPxGapFloatExpr(v, out var cr)) AppendCssCall(declSb, ".BorderBottomLeftRadius(", ruleFilePath, v, cr, d.ValueSpan); }
            else if (p == "font-style") { if (CssPropertyCatalog.TryMapFontStyle(v, out var fsEnum)) declSb.Append(".FontStyle(").Append(fsEnum).Append(')'); }
            else if (p is "text-decoration" or "text-decoration-line")
            {
                if (CssPropertyCatalog.TryParseTextDecoration(v, out var tdLine, out var tdCol))
                {
                    declSb.Append(".TextDecoration(").Append(tdLine).Append(')');
                    if (tdCol != null) declSb.Append(".TextDecorationColor(").Append(tdCol).Append(')');
                }
            }
            else if (p == "text-decoration-color") { if (TryToColorExpr(v, out var tdc)) AppendCssCall(declSb, ".TextDecorationColor(", ruleFilePath, v, tdc, d.ValueSpan); }
            else if (p == "text-transform") { if (CssPropertyCatalog.TryMapTextTransform(v, out var ttEnum)) declSb.Append(".TextTransform(").Append(ttEnum).Append(')'); }
            else if (p == "letter-spacing")
            {
                if (string.Equals(v, "normal", StringComparison.OrdinalIgnoreCase)) declSb.Append(".LetterSpacing(0f)");
                else if (TryToLengthExpr(v, allowAuto: false, out var ls)) AppendCssCall(declSb, ".LetterSpacing(", ruleFilePath, v, ls, d.ValueSpan);
            }
            else if (p == "word-break") { if (CssPropertyCatalog.TryMapWordBreak(v, out var wbEnum)) declSb.Append(".WordBreak(").Append(wbEnum).Append(')'); }
            else if (p is "overflow-wrap" or "word-wrap") { if (CssPropertyCatalog.TryMapOverflowWrap(v, out var owEnum)) declSb.Append(".OverflowWrap(").Append(owEnum).Append(')'); }
            else if (p == "text-shadow") { if (CssPropertyCatalog.TryParseTextShadow(v, out var tsExpr)) declSb.Append(".TextShadow(").Append(tsExpr).Append(')'); }
            else if (p == "visibility") { if (CssPropertyCatalog.TryMapVisibility(v, out var visEnum)) declSb.Append(".Visibility(").Append(visEnum).Append(')'); }
            else if (p == "pointer-events") { if (CssPropertyCatalog.TryMapPointerEvents(v, out var peEnum)) declSb.Append(".PointerEvents(").Append(peEnum).Append(')'); }
            else if (p == "cursor") { if (CssPropertyCatalog.TryMapCursor(v, out var curEnum)) declSb.Append(".Cursor(").Append(curEnum).Append(')'); }
            else if (p == "outline")
            {
                if (CssPropertyCatalog.TryParseBorderShorthand(v, out var owExpr, out var ocExpr, out var osExpr, out _))
                {
                    if (owExpr != null) declSb.Append(".OutlineWidth(").Append(owExpr).Append(')');
                    if (osExpr != null) declSb.Append(".OutlineStyle(").Append(osExpr).Append(')');
                    if (ocExpr != null) declSb.Append(".OutlineColor(").Append(ocExpr).Append(')');
                }
            }
            else if (p == "outline-width") { if (TryToBorderWidthLengthExpr(v, out var ow)) AppendCssCall(declSb, ".OutlineWidth(", ruleFilePath, v, ow, d.ValueSpan); }
            else if (p == "outline-style") { if (CssPropertyCatalog.TryMapBorderStyle(v, out var os)) declSb.Append(".OutlineStyle(").Append(os).Append(')'); }
            else if (p == "outline-color") { if (TryToColorExpr(v, out var oc)) AppendCssCall(declSb, ".OutlineColor(", ruleFilePath, v, oc, d.ValueSpan); }
            else if (p == "outline-offset") { if (TryToLengthExpr(v, allowAuto: false, out var oo)) AppendCssCall(declSb, ".OutlineOffset(", ruleFilePath, v, oo, d.ValueSpan); }
            else if (p == "font-family") AppendCssCall(declSb, ".FontFamily(", ruleFilePath, v, ToFontFamilyExpr(v), d.ValueSpan);
            else if (p == "text-align")
            {
                if (CssPropertyCatalog.TryMapTextAlign(v, out var alignEnum))
                {
                    declSb.Append(".TextAlign(").Append(alignEnum).Append(')');
                }
                else if (IsSingleBraceExpression(v))
                {
                    AppendCssCall(declSb, ".TextAlign(", ruleFilePath, v, UnwrapBraces(v), d.ValueSpan);
                }
            }
            else if (p == "white-space")
            {
                if (CssPropertyCatalog.TryMapWhiteSpace(v, out var wsEnum))
                {
                    declSb.Append(".WhiteSpace(").Append(wsEnum).Append(')');
                }
                else if (IsSingleBraceExpression(v))
                {
                    AppendCssCall(declSb, ".WhiteSpace(", ruleFilePath, v, UnwrapBraces(v), d.ValueSpan);
                }
            }
            else if (p == "text-overflow")
            {
                if (CssPropertyCatalog.TryMapTextOverflow(v, out var ovEnum))
                {
                    declSb.Append(".TextOverflow(").Append(ovEnum).Append(')');
                }
                else if (IsSingleBraceExpression(v))
                {
                    AppendCssCall(declSb, ".TextOverflow(", ruleFilePath, v, UnwrapBraces(v), d.ValueSpan);
                }
            }
            else if (p == "direction")
            {
                if (string.Equals(v, "ltr", StringComparison.OrdinalIgnoreCase))
                {
                    declSb.Append(".DirectionLtr()");
                }
                else if (string.Equals(v, "rtl", StringComparison.OrdinalIgnoreCase))
                {
                    declSb.Append(".DirectionRtl()");
                }
                else if (IsSingleBraceExpression(v))
                {
                    AppendCssCall(declSb, ".Direction(", ruleFilePath, v, UnwrapBraces(v), d.ValueSpan);
                }
            }
            else if (p == "font-size") { if (TryToLengthExpr(v, allowAuto: false, out var fsExpr)) AppendCssCall(declSb, ".FontSize(", ruleFilePath, v, fsExpr, d.ValueSpan); }
            else if (p == "font-weight") { if (TryToFontWeightExpr(v, out var fwExpr)) AppendCssCall(declSb, ".FontWeight(", ruleFilePath, v, fwExpr, d.ValueSpan); }
            else if (p == "line-height") { if (TryToLineHeightExpr(v, out var lhExpr)) AppendCssCall(declSb, ".LineHeight(", ruleFilePath, v, lhExpr, d.ValueSpan); }
            else if (p == "opacity") { if (TryToNumberExpr(v, out var opExpr)) AppendCssCall(declSb, ".Opacity(", ruleFilePath, v, opExpr, d.ValueSpan); }
            else if (p == "background")
            {
                if (string.Equals(v, "none", StringComparison.OrdinalIgnoreCase))
                {
                    declSb.Append(".Background(new ColorRgba(0, 0, 0, 0))");
                }
                else if (CssValueParser.IsCurrentColor(v))
                {
                    declSb.Append(".BackgroundCurrentColor()");
                }
                else if (CssPropertyCatalog.IsGradientFunction(v) && CssPropertyCatalog.TryParseBackgroundGradient(v, out var gradExpr))
                {
                    declSb.Append(".BackgroundGradient(").Append(gradExpr).Append(')');
                }
                else if (TryToColorExpr(v, out var bgExpr))
                {
                    AppendCssCall(declSb, ".Background(", ruleFilePath, v, bgExpr, d.ValueSpan);
                }
            }
            else if (p == "background-image")
            {
                if (string.Equals(v, "none", StringComparison.OrdinalIgnoreCase))
                {
                    declSb.Append(".BackgroundGradient((string?)null)");
                }
                else if (CssPropertyCatalog.TryParseBackgroundGradient(v, out var gradExpr))
                {
                    declSb.Append(".BackgroundGradient(").Append(gradExpr).Append(')');
                }
                else if (IsSingleBraceExpression(v))
                {
                    AppendCssCall(declSb, ".BackgroundGradient(", ruleFilePath, v, UnwrapBraces(v), d.ValueSpan);
                }
            }
            else if (p == "background-color")
            {
                if (CssValueParser.IsCurrentColor(v)) declSb.Append(".BackgroundCurrentColor()");
                else if (TryToColorExpr(v, out var bgcExpr)) AppendCssCall(declSb, ".Background(", ruleFilePath, v, bgcExpr, d.ValueSpan);
            }
            else if (p == "border-color")
            {
                if (CssValueParser.IsCurrentColor(v)) declSb.Append(".BorderColorCurrentColor()");
                else if (TryToColorExpr(v, out var bcExpr)) AppendCssCall(declSb, ".BorderColor(", ruleFilePath, v, bcExpr, d.ValueSpan);
            }
            else if (p == "border-width")
            {
                var bwTokens = SplitTopLevelWhitespace(v);
                if (!IsSingleBraceExpression(v) && bwTokens.Count > 1)
                {
                    if (TryToBoxSpacingExpr(v, allowAuto: false, out var bwBoxExpr, allowBorderWidthKeywords: true))
                        AppendCssCall(declSb, ".BorderWidth(", ruleFilePath, v, bwBoxExpr, d.ValueSpan);
                }
                else
                {
                    if (TryToBorderWidthLengthExpr(v, out var bwSingleExpr))
                        AppendCssCall(declSb, ".BorderWidth(", ruleFilePath, v, bwSingleExpr, d.ValueSpan);
                }
            }
            else if (p == "color") { if (TryToColorExpr(v, out var cExpr)) AppendCssCall(declSb, ".Color(", ruleFilePath, v, cExpr, d.ValueSpan); }
            else if (p == "box-shadow")
            {
                if (CssPropertyCatalog.TryParseBoxShadow(v, out var shadowExpr, out var isSingleBrace))
                {
                    if (isSingleBrace)
                    {
                        AppendCssCall(declSb, ".BoxShadow(", ruleFilePath, v, shadowExpr, d.ValueSpan);
                    }
                    else
                    {
                        declSb.Append(".BoxShadow(").Append(shadowExpr).Append(')');
                    }
                }
            }
            else if (p is "backdrop-filter" or "-webkit-backdrop-filter")
            {
                if (CssPropertyCatalog.TryParseBackdropFilterBlur(v, out var blurPx, out var dynBlurExpr))
                {
                    if (dynBlurExpr != null)
                    {
                        AppendCssCall(declSb, ".BackdropFilter(", ruleFilePath, v, dynBlurExpr, d.ValueSpan);
                    }
                    else if (blurPx <= 0f)
                    {
                        declSb.Append(".BackdropFilterNone()");
                    }
                    else
                    {
                        declSb.Append(".BackdropBlur(").Append(FormatFloat(blurPx)).Append(')');
                    }
                }
            }
            else if (p == "transform")
            {
                if (IsSingleBraceExpression(v))
                {
                    AppendCssCall(declSb, ".Transform(", ruleFilePath, v, UnwrapBraces(v), d.ValueSpan);
                }
                else if (CssPropertyCatalog.TryParseTransform(v, out var tr))
                {
                    declSb.Append(".Translate(").Append(FormatFloat(tr.TranslateX)).Append(", ").Append(FormatFloat(tr.TranslateY)).Append(')');
                    declSb.Append(".Scale(").Append(FormatFloat(tr.ScaleX)).Append(", ").Append(FormatFloat(tr.ScaleY)).Append(')');
                    declSb.Append(".Rotate(").Append(FormatFloat(tr.RotationDeg)).Append(')');
                    if (tr.SkewXDeg != 0f || tr.SkewYDeg != 0f || tr.IsNone)
                    {
                        declSb.Append(".Skew(").Append(FormatFloat(tr.SkewXDeg)).Append(", ").Append(FormatFloat(tr.SkewYDeg)).Append(')');
                    }
                    if (tr.HasCustomMatrix)
                    {
                        declSb.Append(".TransformMatrix(")
                              .Append(FormatFloat(tr.M11)).Append(", ")
                              .Append(FormatFloat(tr.M12)).Append(", ")
                              .Append(FormatFloat(tr.M21)).Append(", ")
                              .Append(FormatFloat(tr.M22)).Append(')');
                    }
                }
            }
            else if (p == "transform-origin")
            {
                if (CssPropertyCatalog.TryParseTransformOrigin(v, out var ox, out var oy))
                {
                    declSb.Append(".TransformOrigin(").Append(FormatFloat(ox)).Append(", ").Append(FormatFloat(oy)).Append(')');
                }
            }
            else if (p == "transition")
            {
                if (IsSingleBraceExpression(v))
                {
                    AppendCssCall(declSb, ".Transition(", ruleFilePath, v, UnwrapBraces(v), d.ValueSpan);
                }
                else if (CssPropertyCatalog.TryParseTransitionShorthand(v))
                {
                    declSb.Append(".Transition(\"").Append(EscapeString(v)).Append("\")");
                }
            }
            else if (p == "transition-property")
            {
                if (IsSingleBraceExpression(v)) AppendCssCall(declSb, ".TransitionProperty(", ruleFilePath, v, UnwrapBraces(v), d.ValueSpan);
                else if (CssPropertyCatalog.TryParseTransitionPropertyList(v, out var tpExpr)) declSb.Append(".TransitionProperty(").Append(tpExpr).Append(')');
            }
            else if (p == "transition-duration")
            {
                if (IsSingleBraceExpression(v)) AppendCssCall(declSb, ".TransitionDuration(", ruleFilePath, v, UnwrapBraces(v), d.ValueSpan);
                else if (CssPropertyCatalog.TryParseTimeMs(v, out var tdMs) && tdMs >= 0f) declSb.Append(".TransitionDuration(").Append(FormatFloat(tdMs)).Append(')');
            }
            else if (p == "transition-timing-function")
            {
                if (IsSingleBraceExpression(v)) AppendCssCall(declSb, ".TransitionTimingFunction(", ruleFilePath, v, UnwrapBraces(v), d.ValueSpan);
                else if (CssPropertyCatalog.TryParseEasingExpr(v, out var teExpr)) declSb.Append(".TransitionTimingFunction(").Append(teExpr).Append(')');
            }
            else if (p == "transition-delay")
            {
                if (IsSingleBraceExpression(v)) AppendCssCall(declSb, ".TransitionDelay(", ruleFilePath, v, UnwrapBraces(v), d.ValueSpan);
                else if (CssPropertyCatalog.TryParseTimeMs(v, out var tdelMs)) declSb.Append(".TransitionDelay(").Append(FormatFloat(tdelMs)).Append(')');
            }
            else if (p == "animation")
            {
                if (IsSingleBraceExpression(v))
                {
                    AppendCssCall(declSb, ".Animation(", ruleFilePath, v, UnwrapBraces(v), d.ValueSpan);
                }
                else if (CssPropertyCatalog.TryParseAnimationShorthand(v))
                {
                    declSb.Append(".Animation(\"").Append(EscapeString(v)).Append("\")");
                }
            }
            else if (p == "animation-name")
            {
                if (IsSingleBraceExpression(v)) AppendCssCall(declSb, ".AnimationName(", ruleFilePath, v, UnwrapBraces(v), d.ValueSpan);
                else if (string.Equals(v, "none", StringComparison.OrdinalIgnoreCase)) declSb.Append(".AnimationName(null)");
                else declSb.Append(".AnimationName(\"").Append(EscapeString(v)).Append("\")");
            }
            else if (p == "animation-duration")
            {
                if (IsSingleBraceExpression(v)) AppendCssCall(declSb, ".AnimationDuration(", ruleFilePath, v, UnwrapBraces(v), d.ValueSpan);
                else if (CssPropertyCatalog.TryParseTimeMs(v, out var adMs) && adMs >= 0f) declSb.Append(".AnimationDuration(").Append(FormatFloat(adMs)).Append(')');
            }
            else if (p == "animation-timing-function")
            {
                if (IsSingleBraceExpression(v)) AppendCssCall(declSb, ".AnimationTimingFunction(", ruleFilePath, v, UnwrapBraces(v), d.ValueSpan);
                else if (CssPropertyCatalog.TryParseEasingExpr(v, out var aeExpr)) declSb.Append(".AnimationTimingFunction(").Append(aeExpr).Append(')');
            }
            else if (p == "animation-delay")
            {
                if (IsSingleBraceExpression(v)) AppendCssCall(declSb, ".AnimationDelay(", ruleFilePath, v, UnwrapBraces(v), d.ValueSpan);
                else if (CssPropertyCatalog.TryParseTimeMs(v, out var adelMs)) declSb.Append(".AnimationDelay(").Append(FormatFloat(adelMs)).Append(')');
            }
            else if (p == "animation-iteration-count")
            {
                if (IsSingleBraceExpression(v)) AppendCssCall(declSb, ".AnimationIterationCount(", ruleFilePath, v, UnwrapBraces(v), d.ValueSpan);
                else if (CssPropertyCatalog.TryParseAnimationIterationCount(v, out var aicExpr)) declSb.Append(".AnimationIterationCount(").Append(aicExpr).Append(')');
            }
            else if (p == "animation-direction")
            {
                if (IsSingleBraceExpression(v)) AppendCssCall(declSb, ".AnimationDirection(", ruleFilePath, v, UnwrapBraces(v), d.ValueSpan);
                else if (CssPropertyCatalog.TryMapAnimationDirection(v, out var adirExpr)) declSb.Append(".AnimationDirection(").Append(adirExpr).Append(')');
            }
            else if (p == "animation-fill-mode")
            {
                if (IsSingleBraceExpression(v)) AppendCssCall(declSb, ".AnimationFillMode(", ruleFilePath, v, UnwrapBraces(v), d.ValueSpan);
                else if (CssPropertyCatalog.TryMapAnimationFillMode(v, out var afmExpr)) declSb.Append(".AnimationFillMode(").Append(afmExpr).Append(')');
            }
            else if (p == "animation-play-state")
            {
                if (IsSingleBraceExpression(v)) AppendCssCall(declSb, ".AnimationPlayState(", ruleFilePath, v, UnwrapBraces(v), d.ValueSpan);
                else if (CssPropertyCatalog.TryMapAnimationPlayState(v, out var apsExpr)) declSb.Append(".AnimationPlayState(").Append(apsExpr).Append(')');
            }
            else if (p == "justify-content" && string.Equals(v, "center", StringComparison.OrdinalIgnoreCase))
            {
                declSb.Append(".JustifyCenter()");
            }
            else if (p == "align-items" && string.Equals(v, "center", StringComparison.OrdinalIgnoreCase))
            {
                declSb.Append(".AlignCenter()");
            }
            else if (p == "align-items" && string.Equals(v, "baseline", StringComparison.OrdinalIgnoreCase))
            {
                declSb.Append(".AlignItems(4)");
            }
        }

        if (normalDeclSb.Length == 0 && (importantDeclSb == null || importantDeclSb.Length == 0))
        {
            return;
        }

        var normalChain = normalDeclSb.Length > 0 ? normalDeclSb.ToString() : null;
        var importantChain = importantDeclSb is { Length: > 0 } ? importantDeclSb.ToString() : null;
        for (var i = 0; i < selectors.Count; i++)
        {
            var complex = selectors[i];
            if (!TryFormatSelectorCall(complex, out var ruleCall))
            {
                continue;
            }

            if (normalChain != null)
            {
                EmitFormattedCssRule(sb, ruleCall, ruleFilePath, rule.Line, emitStyleOrigins, rule.MediaQuery, isImportant: false, normalChain);
            }
            if (importantChain != null)
            {
                EmitFormattedCssRule(sb, ruleCall, ruleFilePath, rule.Line, emitStyleOrigins, rule.MediaQuery, isImportant: true, importantChain);
            }
        }
    }

    private static void EmitFormattedCssRule(
        StringBuilder sb,
        string ruleCall,
        string ruleFilePath,
        int line,
        bool emitStyleOrigins,
        string? mediaQuery,
        bool isImportant,
        string declChain)
    {
        sb.Append("        ").Append(ruleCall);
        if (emitStyleOrigins && !string.IsNullOrEmpty(ruleFilePath))
        {
            sb.Append(".FromSource(\"")
              .Append(EscapeString(ruleFilePath))
              .Append("\", ")
              .Append(line.ToString(CultureInfo.InvariantCulture))
              .Append(')');
        }
        if (!string.IsNullOrEmpty(mediaQuery))
        {
            sb.Append(".Media(\"")
              .Append(EscapeString(mediaQuery!))
              .Append("\")");
        }
        if (isImportant)
        {
            sb.Append(".Important()");
        }
        sb.Append(declChain).Append(";\n");
    }

    private sealed class ExtendedLayoutRuleEntry(
        string selectorExpr,
        ParsedComplexSelector parsedSelector,
        int idSpecificity,
        int classLikeSpecificity,
        int typeSpecificity,
        int sourceOrder,
        List<WowCssDeclaration> declarations,
        string? mediaQuery = null,
        bool isImportant = false)
    {
        public string SelectorExpr { get; } = selectorExpr;
        public ParsedComplexSelector ParsedSelector { get; } = parsedSelector;
        public int IdSpecificity { get; } = idSpecificity;
        public int ClassLikeSpecificity { get; } = classLikeSpecificity;
        public int TypeSpecificity { get; } = typeSpecificity;
        public int SourceOrder { get; } = sourceOrder;
        public List<WowCssDeclaration> Declarations { get; } = declarations;
        public string? MediaQuery { get; } = mediaQuery;
        public bool IsImportant { get; } = isImportant;
    }

    private static List<ExtendedLayoutRuleEntry> CollectExtendedLayoutRules(WowUiDocument doc)
    {
        var entries = new List<ExtendedLayoutRuleEntry>();
        var order = 0;

        for (var i = 0; i < doc.CssRules.Count; i++)
        {
            var rule = doc.CssRules[i];
            var normalExtDecls = new List<WowCssDeclaration>();
            List<WowCssDeclaration>? importantExtDecls = null;
            for (var j = 0; j < rule.Declarations.Count; j++)
            {
                var d = rule.Declarations[j];
                if (CssPropertyCatalog.DeclarationAppliesInExtendedLayout(d))
                {
                    if (d.IsImportant) (importantExtDecls ??= []).Add(d);
                    else normalExtDecls.Add(d);
                }
            }
            if (normalExtDecls.Count == 0 && (importantExtDecls == null || importantExtDecls.Count == 0)) continue;

            if (!CssSelectorParser.TryParseSelectorList(rule.Selector, out var selectors, out _))
            {
                continue;
            }

            for (var s = 0; s < selectors.Count; s++)
            {
                var complex = selectors[s];
                if (!TryFormatStyleSelectorExpr(complex, out var selExpr))
                {
                    continue;
                }

                ComputeSelectorSpecificity(complex, out var idCount, out var classLike, out var typeCount);
                if (normalExtDecls.Count > 0)
                {
                    entries.Add(new ExtendedLayoutRuleEntry(selExpr, complex, idCount, classLike, typeCount, order++, normalExtDecls, rule.MediaQuery, isImportant: false));
                }
                if (importantExtDecls is { Count: > 0 })
                {
                    entries.Add(new ExtendedLayoutRuleEntry(selExpr, complex, idCount, classLike, typeCount, order++, importantExtDecls, rule.MediaQuery, isImportant: true));
                }
            }
        }

        // Sort by CSS cascade order: (IsImportant, Specificity, SourceOrder) ascending so later/more-specific/important rules override earlier ones
        entries.Sort(static (a, b) =>
        {
            var cmp = a.IsImportant.CompareTo(b.IsImportant);
            if (cmp != 0) return cmp;
            cmp = a.IdSpecificity.CompareTo(b.IdSpecificity);
            if (cmp != 0) return cmp;
            cmp = a.ClassLikeSpecificity.CompareTo(b.ClassLikeSpecificity);
            if (cmp != 0) return cmp;
            cmp = a.TypeSpecificity.CompareTo(b.TypeSpecificity);
            if (cmp != 0) return cmp;
            return a.SourceOrder.CompareTo(b.SourceOrder);
        });

        return entries;
    }

    private static ExtLayoutSelectorAnalysis AnalyzeExtendedLayoutSelectors(List<ExtendedLayoutRuleEntry>? entries)
    {
        var analysis = new ExtLayoutSelectorAnalysis();
        if (entries == null || entries.Count == 0) return analysis;

        for (var i = 0; i < entries.Count; i++)
        {
            AnalyzeComplexSelectorForExtLayout(entries[i].ParsedSelector, analysis);
        }

        return analysis;
    }

    private static void AnalyzeComplexSelectorForExtLayout(ParsedComplexSelector complex, ExtLayoutSelectorAnalysis analysis)
    {
        if (complex.Segments.Count > 1)
        {
            analysis.HasCombinators = true;
        }

        for (var i = 0; i < complex.Segments.Count; i++)
        {
            var seg = complex.Segments[i];
            if (seg.Ids.Count > 0)
            {
                analysis.HasIdSelectors = true;
            }

            for (var c = 0; c < seg.Classes.Count; c++)
            {
                analysis.Classes.Add(seg.Classes[c]);
            }

            for (var a = 0; a < seg.Attributes.Count; a++)
            {
                var attrName = seg.Attributes[a].Name;
                if (string.Equals(attrName, "class", StringComparison.OrdinalIgnoreCase))
                {
                    analysis.MatchesAnyClass = true;
                }
                else if (string.Equals(attrName, "id", StringComparison.OrdinalIgnoreCase))
                {
                    analysis.HasIdSelectors = true;
                }
                else
                {
                    analysis.Attributes.Add(attrName);
                }
            }

            for (var p = 0; p < seg.PseudoClasses.Count; p++)
            {
                var pseudo = seg.PseudoClasses[p];
                var parenIdx = pseudo.IndexOf('(');
                if (parenIdx > 0 && pseudo[pseudo.Length - 1] == ')')
                {
                    var fn = pseudo.Substring(0, parenIdx);
                    var inner = pseudo.Substring(parenIdx + 1, pseudo.Length - parenIdx - 2).Trim();
                    if (string.Equals(fn, "has", StringComparison.OrdinalIgnoreCase))
                    {
                        analysis.HasCombinators = true;
                    }
                    if ((string.Equals(fn, "not", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(fn, "is", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(fn, "where", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(fn, "has", StringComparison.OrdinalIgnoreCase))
                        && CssSelectorParser.TryParseSelectorList(inner, out var innerList, out _))
                    {
                        for (var k = 0; k < innerList.Count; k++)
                        {
                            AnalyzeComplexSelectorForExtLayout(innerList[k], analysis);
                        }
                        continue;
                    }
                }
                analysis.HasPseudoSelectors = true;
            }
        }
    }

    private static bool HasDynamicExtendedLayoutRules(List<ExtendedLayoutRuleEntry>? entries)
    {
        if (entries == null || entries.Count == 0) return false;
        for (var i = 0; i < entries.Count; i++)
        {
            var e = entries[i];
            if (!string.IsNullOrEmpty(e.MediaQuery)) return true;
            for (var d = 0; d < e.Declarations.Count; d++)
            {
                var decl = e.Declarations[d];
                var v = decl.RawValue.Trim();
                if (CssPropertyCatalog.ContainsCssVarFunction(v)) return true;
                var p = decl.Property.Trim().ToLowerInvariant();
                if (p is "gap" or "row-gap" or "column-gap")
                {
                    var parts = SplitTopLevelWhitespace(v);
                    for (var k = 0; k < parts.Count; k++)
                    {
                        if (CssValueParser.TryParseLength(parts[k], out var gl) && gl.Kind != ParsedCssLengthKind.Px)
                        {
                            return true;
                        }
                    }
                }
            }
        }
        return false;
    }

    private static void EmitExtendedLayoutSupport(
        StringBuilder sb,
        WowUiDocument doc,
        string tokenType,
        List<ExtendedLayoutRuleEntry> entries,
        string styleKeyExpr,
        bool hasInlineExtLayout)
    {
        var staticGridFields = new List<(string FieldName, string InitExpr)>();
        var ruleBodies = new List<List<string>>(entries.Count);

        for (var i = 0; i < entries.Count; i++)
        {
            var stmts = new List<string>();
            var decls = entries[i].Declarations;
            for (var d = 0; d < decls.Count; d++)
            {
                AppendExtendedLayoutStatement(stmts, staticGridFields, decls[d]);
            }
            ruleBodies.Add(stmts);
        }

        sb.Append("#pragma warning disable CS0414\n");
        sb.Append("    private ").Append(tokenType).Append(" __lastExtToken = default!;\n");
        sb.Append("    private bool __hasExtToken;\n");
        sb.Append("#pragma warning restore CS0414\n");

        for (var i = 0; i < staticGridFields.Count; i++)
        {
            sb.Append("    private static readonly global::WowUI.Layout.GridTemplateTracks ")
              .Append(staticGridFields[i].FieldName).Append(" = ").Append(staticGridFields[i].InitExpr).Append(";\n");
        }

        sb.Append("    private static readonly StyleSelector[] __ExtLayoutSelectors =\n");
        sb.Append("    {\n");
        for (var i = 0; i < entries.Count; i++)
        {
            sb.Append("        ").Append(entries[i].SelectorExpr);
            if (i + 1 < entries.Count) sb.Append(',');
            sb.Append('\n');
        }
        sb.Append("    };\n\n");

        var hasAnyExtMedia = false;
        for (var i = 0; i < entries.Count; i++)
        {
            if (!string.IsNullOrEmpty(entries[i].MediaQuery)) { hasAnyExtMedia = true; break; }
        }
        if (hasAnyExtMedia)
        {
            sb.Append("    private static readonly global::WowUI.Style.CssMediaQuery?[] __ExtLayoutMedia =\n");
            sb.Append("    {\n");
            for (var i = 0; i < entries.Count; i++)
            {
                var mq = entries[i].MediaQuery;
                sb.Append("        ");
                if (string.IsNullOrEmpty(mq)) sb.Append("null");
                else sb.Append("global::WowUI.Style.CssMediaQuery.TryParse(\"").Append(EscapeString(mq!)).Append("\", out var __mq").Append(i.ToString(CultureInfo.InvariantCulture)).Append(") ? __mq").Append(i.ToString(CultureInfo.InvariantCulture)).Append(" : null");
                if (i + 1 < entries.Count) sb.Append(',');
                sb.Append('\n');
            }
            sb.Append("    };\n\n");
        }

        if (hasInlineExtLayout)
        {
            sb.Append("    private static void ApplyExtendedLayoutTree(NodeArena arena, NodeId node, in ").Append(tokenType).Append(" token, global::System.Collections.Generic.Dictionary<uint, __InlineExtLayout>? inlineExt = null)\n");
            AppendLf(sb, "    {");
            AppendLf(sb, "        if (node.IsNone || !arena.IsAlive(node)) return;");
            AppendLf(sb, "        ApplyExtendedLayoutNode(arena, node, in token, inlineExt);");
            AppendLf(sb, "        var child = arena.GetTopology(node).FirstChild;");
            AppendLf(sb, "        while (!child.IsNone)");
            AppendLf(sb, "        {");
            AppendLf(sb, "            ApplyExtendedLayoutTree(arena, child, in token, inlineExt);");
            AppendLf(sb, "            child = arena.GetTopology(child).NextSibling;");
            AppendLf(sb, "        }");
            AppendLf(sb, "    }");
            sb.Append('\n');
        }
        else
        {
            sb.Append("    private static void ApplyExtendedLayoutTree(NodeArena arena, NodeId node, in ").Append(tokenType).Append(" token)\n");
            AppendLf(sb, "    {");
            AppendLf(sb, "        if (node.IsNone || !arena.IsAlive(node)) return;");
            AppendLf(sb, "        ApplyExtendedLayoutNode(arena, node, in token);");
            AppendLf(sb, "        var child = arena.GetTopology(node).FirstChild;");
            AppendLf(sb, "        while (!child.IsNone)");
            AppendLf(sb, "        {");
            AppendLf(sb, "            ApplyExtendedLayoutTree(arena, child, in token);");
            AppendLf(sb, "            child = arena.GetTopology(child).NextSibling;");
            AppendLf(sb, "        }");
            AppendLf(sb, "    }");
            sb.Append('\n');
        }

        var scopeArg = doc.StyleScoped ? $"{styleKeyExpr}.ScopeId" : "(ushort)0";
        if (hasInlineExtLayout)
        {
            sb.Append("    private static void ApplyExtendedLayoutNode(NodeArena arena, NodeId node, in ").Append(tokenType).Append(" token, global::System.Collections.Generic.Dictionary<uint, __InlineExtLayout>? inlineExt = null)\n");
        }
        else
        {
            sb.Append("    private static void ApplyExtendedLayoutNode(NodeArena arena, NodeId node, in ").Append(tokenType).Append(" token)\n");
        }
        AppendLf(sb, "    {");
        if (doc.StyleScoped)
        {
            sb.Append("        if (StyleResolver.GetNodeScope(arena, node) != ").Append(styleKeyExpr).Append(".ScopeId) return;\n");
        }
        AppendLf(sb, "        var ext = default(global::WowUI.Layout.ExtendedLayoutStyle);");
        AppendLf(sb, "        var matched = false;");
        if (hasAnyExtMedia)
        {
            AppendLf(sb, "        var __mediaEnv = StyleResolver.GetMediaEnvironment(arena);");
        }

        for (var i = 0; i < entries.Count; i++)
        {
            var stmts = ruleBodies[i];
            if (stmts.Count == 0) continue;

            var idxStr = i.ToString(CultureInfo.InvariantCulture);
            if (!string.IsNullOrEmpty(entries[i].MediaQuery))
            {
                sb.Append("        if ((__ExtLayoutMedia[").Append(idxStr).Append("]?.Matches(in __mediaEnv) ?? false) && __ExtLayoutSelectors[").Append(idxStr)
                  .Append("].Matches(arena, node, ").Append(scopeArg).Append("))\n");
            }
            else
            {
                sb.Append("        if (__ExtLayoutSelectors[").Append(idxStr)
                  .Append("].Matches(arena, node, ").Append(scopeArg).Append("))\n");
            }
            AppendLf(sb, "        {");
            AppendLf(sb, "            matched = true;");
            for (var s = 0; s < stmts.Count; s++)
            {
                sb.Append("            ").Append(stmts[s]).Append('\n');
            }
            AppendLf(sb, "        }");
        }

        if (hasInlineExtLayout)
        {
            AppendLf(sb, "        if (inlineExt is not null && inlineExt.TryGetValue(node.RawValue, out var __inl))");
            AppendLf(sb, "        {");
            AppendLf(sb, "            matched = true;");
            AppendLf(sb, "            __inl.ApplyTo(ref ext);");
            AppendLf(sb, "        }");
        }

        AppendLf(sb, "        if (matched)");
        AppendLf(sb, "        {");
        AppendLf(sb, "            global::WowUI.Layout.LayoutStyleTable.SetStyle(arena, node, in ext);");
        AppendLf(sb, "        }");
        AppendLf(sb, "        else if (global::WowUI.Layout.LayoutStyleTable.TryGetTable(arena, out var __lt) && __lt is not null && __lt.HasStyle(arena, node))");
        AppendLf(sb, "        {");
        AppendLf(sb, "            __lt.Clear(arena, node);");
        AppendLf(sb, "        }");
        AppendLf(sb, "    }");
        sb.Append('\n');
        if (hasInlineExtLayout)
        {
            sb.Append("    private void __RefreshExtendedLayout(NodeArena arena, NodeId node, in ").Append(tokenType).Append(" token)\n");
            AppendLf(sb, "    {");
            AppendLf(sb, "        ApplyExtendedLayoutTree(arena, node, in token, __inlineExt);");
            AppendLf(sb, "        __ApplyInlineExtAll(arena);");
            AppendLf(sb, "    }");
            sb.Append('\n');
        }
    }

    private static void AppendExtendedLayoutStatement(
        List<string> stmts,
        List<(string FieldName, string InitExpr)> staticGridFields,
        WowCssDeclaration decl)
    {
        var p = decl.Property.Trim().ToLowerInvariant();
        var v = decl.RawValue.Trim();

        if (CssPropertyCatalog.ContainsCssVarFunction(v))
        {
            stmts.Add($"if (StyleResolver.TryExpandCustomProperties(arena, node, \"{EscapeString(v)}\", out var __varExp{stmts.Count})) global::WowUI.Layout.ExtendedLayoutCssApplier.TryApply(arena, node, ref ext, \"{EscapeString(p)}\", __varExp{stmts.Count});");
            return;
        }

        switch (p)
        {
            case "display":
                if (CssPropertyCatalog.TryMapDisplay(v, out var disp))
                    stmts.Add($"ext.Display = {disp};");
                break;
            case "box-sizing":
                if (CssPropertyCatalog.TryMapBoxSizing(v, out var bsVal))
                    stmts.Add($"ext.BoxSizing = {bsVal};");
                break;
            case "aspect-ratio":
                if (IsSingleBraceExpression(v))
                    stmts.Add($"ext.AspectRatio = (float)({UnwrapBraces(v)});");
                else if (CssPropertyCatalog.TryParseAspectRatio(v, out var arVal))
                    stmts.Add($"ext.AspectRatio = {FormatFloat(arVal)};");
                break;
            case "flex":
                if (CssPropertyCatalog.TryParseFlexShorthand(v, out _, out var flexShrinkVal, out var flexBasisVal))
                {
                    stmts.Add("ext.HasFlexShrink = true;");
                    stmts.Add($"ext.FlexShrink = {flexShrinkVal};");
                    stmts.Add($"ext.FlexBasis = {flexBasisVal};");
                }
                break;
            case "flex-flow":
                if (CssPropertyCatalog.TryParseFlexFlowShorthand(v, out var flowDir, out var flowWrap))
                {
                    if (flowDir != null)
                    {
                        stmts.Add("ext.HasFlexDirection = true;");
                        stmts.Add($"ext.FlexDirection = {flowDir};");
                    }
                    if (flowWrap != null)
                    {
                        stmts.Add($"ext.FlexWrap = {flowWrap};");
                    }
                }
                break;
            case "flex-direction":
                if (CssPropertyCatalog.TryMapFlexDirection(v, out var dir))
                {
                    stmts.Add("ext.HasFlexDirection = true;");
                    stmts.Add($"ext.FlexDirection = {dir};");
                }
                break;
            case "flex-wrap":
                if (CssPropertyCatalog.TryMapFlexWrap(v, out var wrap))
                    stmts.Add($"ext.FlexWrap = {wrap};");
                break;
            case "flex-shrink":
                if (TryToNonNegativeFloatExpr(v, out var fsVal))
                {
                    stmts.Add("ext.HasFlexShrink = true;");
                    stmts.Add($"ext.FlexShrink = {fsVal};");
                }
                break;
            case "flex-basis":
                if (CssPropertyCatalog.TryParseLayoutLength(v, allowNoneAsAuto: false, out var basis))
                    stmts.Add($"ext.FlexBasis = {basis};");
                break;
            case "justify-content":
                if (CssPropertyCatalog.TryMapJustifyContent(v, out var jc))
                {
                    stmts.Add("ext.HasJustifyContent = true;");
                    stmts.Add($"ext.JustifyContent = {jc};");
                }
                break;
            case "align-items":
                if (CssPropertyCatalog.TryMapAlignItems(v, out var ai))
                {
                    stmts.Add("ext.HasAlignItems = true;");
                    stmts.Add($"ext.AlignItems = {ai};");
                }
                break;
            case "align-self":
                if (CssPropertyCatalog.TryMapAlignSelf(v, out var als))
                    stmts.Add($"ext.AlignSelf = {als};");
                break;
            case "align-content":
                if (CssPropertyCatalog.TryMapAlignContent(v, out var ac))
                    stmts.Add($"ext.AlignContent = {ac};");
                break;
            case "order":
                if (TryToIntExpr(v, out var ordVal))
                    stmts.Add($"ext.Order = {ordVal};");
                break;
            case "row-gap":
                if (TryToDynamicGapFloatExpr(v, out var rgVal))
                {
                    stmts.Add("ext.HasRowGap = true;");
                    stmts.Add($"ext.RowGap = {rgVal};");
                }
                break;
            case "column-gap":
                if (TryToDynamicGapFloatExpr(v, out var cgVal))
                {
                    stmts.Add("ext.HasColumnGap = true;");
                    stmts.Add($"ext.ColumnGap = {cgVal};");
                }
                break;
            case "gap":
                {
                    var parts = SplitTopLevelWhitespace(v);
                    if (parts.Count == 2 && TryToDynamicGapFloatExpr(parts[0], out var gRow) && TryToDynamicGapFloatExpr(parts[1], out var gCol))
                    {
                        stmts.Add($"ext.SetGap({gRow}, {gCol});");
                    }
                    else if (parts.Count == 1 && TryToDynamicGapFloatExpr(parts[0], out var gBoth))
                    {
                        stmts.Add($"ext.SetGap({gBoth});");
                    }
                }
                break;
            case "min-width":
                if (CssPropertyCatalog.TryParseLayoutLength(v, allowNoneAsAuto: false, out var minW))
                    stmts.Add($"ext.MinWidth = {minW};");
                break;
            case "max-width":
                if (CssPropertyCatalog.TryParseLayoutLength(v, allowNoneAsAuto: true, out var maxW))
                    stmts.Add($"ext.MaxWidth = {maxW};");
                break;
            case "min-height":
                if (CssPropertyCatalog.TryParseLayoutLength(v, allowNoneAsAuto: false, out var minH))
                    stmts.Add($"ext.MinHeight = {minH};");
                break;
            case "max-height":
                if (CssPropertyCatalog.TryParseLayoutLength(v, allowNoneAsAuto: true, out var maxH))
                    stmts.Add($"ext.MaxHeight = {maxH};");
                break;
            case "margin":
                if (CssPropertyCatalog.TryParseMarginAuto(v, out _, out var autoEdges))
                    stmts.Add($"ext.AutoMargins = {autoEdges};");
                else
                    stmts.Add("ext.AutoMargins = global::WowUI.Layout.AutoMarginEdges.None;");
                break;
            case "margin-top":
            case "margin-right":
            case "margin-bottom":
            case "margin-left":
                if (CssPropertyCatalog.TryMapMarginSideEdgeFlag(p, out var marginSideFlag))
                {
                    if (string.Equals(v, "auto", StringComparison.OrdinalIgnoreCase))
                        stmts.Add($"ext.AutoMargins |= {marginSideFlag};");
                    else
                        stmts.Add($"ext.AutoMargins &= ~{marginSideFlag};");
                }
                break;
            case "overflow":
                if (CssPropertyCatalog.TryMapOverflowShorthand(v, out var ox, out var oy))
                {
                    stmts.Add(ox == oy ? $"ext.SetOverflow({ox});" : $"ext.SetOverflow({ox}, {oy});");
                }
                break;
            case "overflow-x":
                if (CssPropertyCatalog.TryMapOverflow(v, out var oxOnly))
                    stmts.Add($"ext.OverflowX = {oxOnly};");
                break;
            case "overflow-y":
                if (CssPropertyCatalog.TryMapOverflow(v, out var oyOnly))
                    stmts.Add($"ext.OverflowY = {oyOnly};");
                break;
            case "position":
                if (CssPropertyCatalog.TryMapPosition(v, out var pos))
                    stmts.Add($"ext.Position = {pos};");
                break;
            case "top":
                if (CssPropertyCatalog.TryParseLayoutLength(v, allowNoneAsAuto: false, out var top))
                    stmts.Add($"ext.InsetTop = {top};");
                break;
            case "right":
                if (CssPropertyCatalog.TryParseLayoutLength(v, allowNoneAsAuto: false, out var right))
                    stmts.Add($"ext.InsetRight = {right};");
                break;
            case "bottom":
                if (CssPropertyCatalog.TryParseLayoutLength(v, allowNoneAsAuto: false, out var bottom))
                    stmts.Add($"ext.InsetBottom = {bottom};");
                break;
            case "left":
                if (CssPropertyCatalog.TryParseLayoutLength(v, allowNoneAsAuto: false, out var left))
                    stmts.Add($"ext.InsetLeft = {left};");
                break;
            case "inset":
                if (CssPropertyCatalog.TryParseInsetShorthand(v, out var insets))
                {
                    if (insets.Count == 1) stmts.Add($"ext.SetInset({insets[0]});");
                    else if (insets.Count == 2) stmts.Add($"ext.SetInset({insets[0]}, {insets[1]});");
                    else if (insets.Count == 3) stmts.Add($"ext.SetInset({insets[0]}, {insets[1]}, {insets[2]}, {insets[1]});");
                    else stmts.Add($"ext.SetInset({insets[0]}, {insets[1]}, {insets[2]}, {insets[3]});");
                }
                break;
            case "z-index":
                if (string.Equals(v, "auto", StringComparison.OrdinalIgnoreCase))
                {
                    stmts.Add("ext.HasZIndex = false; ext.ZIndex = 0;");
                }
                else if (TryToIntExpr(v, out var zVal))
                {
                    stmts.Add($"ext.SetZIndex({zVal});");
                }
                break;
            case "grid-template-columns":
                if (CssPropertyCatalog.TryParseGridTemplateTracks(v, out var gtcExpr, out var gtcDyn))
                {
                    if (gtcDyn)
                    {
                        stmts.Add($"ext.GridTemplateColumns = {gtcExpr};");
                    }
                    else
                    {
                        var fieldName = $"__ExtGridTracks{staticGridFields.Count}";
                        staticGridFields.Add((fieldName, gtcExpr));
                        stmts.Add($"ext.GridTemplateColumns = {fieldName};");
                    }
                }
                break;
            case "grid-template-rows":
                if (CssPropertyCatalog.TryParseGridTemplateTracks(v, out var gtrExpr, out var gtrDyn))
                {
                    if (gtrDyn)
                    {
                        stmts.Add($"ext.GridTemplateRows = {gtrExpr};");
                    }
                    else
                    {
                        var fieldName = $"__ExtGridTracks{staticGridFields.Count}";
                        staticGridFields.Add((fieldName, gtrExpr));
                        stmts.Add($"ext.GridTemplateRows = {fieldName};");
                    }
                }
                break;
            case "grid-auto-rows":
                if (CssPropertyCatalog.TryParseGridTrackSize(v, out var gar))
                    stmts.Add($"ext.GridAutoRows = {gar};");
                break;
            case "grid-auto-columns":
                if (CssPropertyCatalog.TryParseGridTrackSize(v, out var gac))
                    stmts.Add($"ext.GridAutoColumns = {gac};");
                break;
            case "grid-auto-flow":
                if (CssPropertyCatalog.TryMapGridAutoFlow(v, out var gaf))
                    stmts.Add($"ext.GridAutoFlow = {gaf};");
                break;
            case "grid-template-areas":
                if (string.Equals(v, "none", StringComparison.OrdinalIgnoreCase))
                    stmts.Add("ext.GridTemplateAreas = null;");
                else if (CssPropertyCatalog.TryValidateGridTemplateAreas(v))
                    stmts.Add($"ext.SetGridTemplateAreas(\"{EscapeString(v)}\");");
                break;
            case "grid-area":
                if (CssPropertyCatalog.TryParseGridArea(v, out var areaName, out var gaRs, out var gaCs, out var gaRe, out var gaCe))
                {
                    if (areaName != null)
                    {
                        stmts.Add($"ext.GridAreaName = \"{EscapeString(areaName)}\";");
                    }
                    else
                    {
                        stmts.Add("ext.GridAreaName = null;");
                        if (gaRs != null) stmts.Add($"ext.GridPlacement.RowStart = {gaRs};");
                        if (gaCs != null) stmts.Add($"ext.GridPlacement.ColumnStart = {gaCs};");
                        if (gaRe != null) stmts.Add($"ext.GridPlacement.RowEnd = {gaRe};");
                        if (gaCe != null) stmts.Add($"ext.GridPlacement.ColumnEnd = {gaCe};");
                    }
                }
                break;
            case "place-items":
                if (CssPropertyCatalog.TryParsePlaceItems(v, out var piAlign, out var piJustify))
                {
                    stmts.Add("ext.HasAlignItems = true;");
                    stmts.Add($"ext.AlignItems = {piAlign};");
                    stmts.Add($"ext.JustifyItems = {piJustify};");
                }
                break;
            case "place-self":
                if (CssPropertyCatalog.TryParsePlaceSelf(v, out var psAlign, out var psJustify))
                {
                    stmts.Add($"ext.AlignSelf = {psAlign};");
                    stmts.Add($"ext.JustifySelf = {psJustify};");
                }
                break;
            case "place-content":
                if (CssPropertyCatalog.TryParsePlaceContent(v, out var pcAlign, out var pcJustify))
                {
                    stmts.Add($"ext.AlignContent = {pcAlign};");
                    stmts.Add("ext.HasJustifyContent = true;");
                    stmts.Add($"ext.JustifyContent = {pcJustify};");
                }
                break;
            case "grid-column":
                if (IsSingleBraceExpression(v))
                    stmts.Add($"ext.SetGridColumn({UnwrapBraces(v)});");
                else if (CssPropertyCatalog.TryParseGridAxisShorthand(v, out var cs, out var ce))
                    stmts.Add($"ext.GridPlacement.SetColumn({cs}, {ce});");
                break;
            case "grid-row":
                if (IsSingleBraceExpression(v))
                    stmts.Add($"ext.SetGridRow({UnwrapBraces(v)});");
                else if (CssPropertyCatalog.TryParseGridAxisShorthand(v, out var rs, out var re))
                    stmts.Add($"ext.GridPlacement.SetRow({rs}, {re});");
                break;
            case "grid-column-start":
                if (CssPropertyCatalog.TryParseGridLinePlacement(v, out var gcs))
                    stmts.Add($"ext.GridPlacement.ColumnStart = {gcs};");
                break;
            case "grid-column-end":
                if (CssPropertyCatalog.TryParseGridLinePlacement(v, out var gce))
                    stmts.Add($"ext.GridPlacement.ColumnEnd = {gce};");
                break;
            case "grid-row-start":
                if (CssPropertyCatalog.TryParseGridLinePlacement(v, out var grs))
                    stmts.Add($"ext.GridPlacement.RowStart = {grs};");
                break;
            case "grid-row-end":
                if (CssPropertyCatalog.TryParseGridLinePlacement(v, out var gre))
                    stmts.Add($"ext.GridPlacement.RowEnd = {gre};");
                break;
            case "justify-items":
                if (CssPropertyCatalog.TryMapAlignItems(v, out var ji))
                    stmts.Add($"ext.JustifyItems = {ji};");
                break;
            case "justify-self":
                if (CssPropertyCatalog.TryMapAlignSelf(v, out var js))
                    stmts.Add($"ext.JustifySelf = {js};");
                break;
        }
    }

    private static void ComputeSelectorSpecificity(ParsedComplexSelector complex, out int idCount, out int classLike, out int typeCount)
    {
        idCount = 0;
        classLike = 0;
        typeCount = 0;
        for (var i = 0; i < complex.Segments.Count; i++)
        {
            var seg = complex.Segments[i];
            if (seg.TagName != null) typeCount++;
            idCount += seg.Ids.Count;
            classLike += seg.Classes.Count + seg.Attributes.Count;

            var uniquePseudos = new HashSet<string>(StringComparer.Ordinal);
            for (var p = 0; p < seg.PseudoClasses.Count; p++)
            {
                var pseudo = seg.PseudoClasses[p];
                var parenIdx = pseudo.IndexOf('(');
                if (parenIdx > 0 && pseudo[^1] == ')')
                {
                    var fn = pseudo[..parenIdx];
                    var inner = pseudo.Substring(parenIdx + 1, pseudo.Length - parenIdx - 2).Trim();
                    if (fn == "where")
                    {
                        continue;
                    }
                    if ((fn == "not" || fn == "is") && CssSelectorParser.TryParseSelectorList(inner, out var innerList, out _))
                    {
                        var maxId = 0;
                        var maxCls = 0;
                        var maxType = 0;
                        for (var k = 0; k < innerList.Count; k++)
                        {
                            ComputeSelectorSpecificity(innerList[k], out var iid, out var icls, out var itype);
                            if (iid > maxId || (iid == maxId && (icls > maxCls || (icls == maxCls && itype > maxType))))
                            {
                                maxId = iid;
                                maxCls = icls;
                                maxType = itype;
                            }
                        }
                        idCount += maxId;
                        classLike += maxCls;
                        typeCount += maxType;
                        continue;
                    }
                }
                uniquePseudos.Add(pseudo);
            }
            classLike += uniquePseudos.Count;
        }
    }

    private static bool TryToIntExpr(string raw, out string expr)
    {
        if (IsSingleBraceExpression(raw))
        {
            expr = UnwrapBraces(raw);
            return true;
        }
        if (int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var val))
        {
            expr = val.ToString(CultureInfo.InvariantCulture);
            return true;
        }
        expr = string.Empty;
        return false;
    }

    private static bool TryToNumberExpr(string raw, out string expr)
    {
        if (IsSingleBraceExpression(raw))
        {
            expr = UnwrapBraces(raw);
            return true;
        }
        if (CssValueParser.TryParseNumber(raw, out var val))
        {
            expr = FormatFloat(val);
            return true;
        }
        expr = string.Empty;
        return false;
    }

    private static bool TryToNonNegativeFloatExpr(string raw, out string expr)
    {
        if (IsSingleBraceExpression(raw))
        {
            expr = UnwrapBraces(raw);
            return true;
        }
        if (CssValueParser.TryParseNumber(raw, out var val) && val >= 0f)
        {
            expr = FormatFloat(val);
            return true;
        }
        expr = string.Empty;
        return false;
    }

    private static bool TryToDynamicGapFloatExpr(string raw, out string expr)
    {
        if (IsSingleBraceExpression(raw))
        {
            expr = UnwrapBraces(raw);
            return true;
        }
        var t = raw.Trim();
        if (CssValueParser.TryParseLength(t, out var len) && len.Kind != ParsedCssLengthKind.Auto)
        {
            if (len.Kind == ParsedCssLengthKind.Px)
            {
                expr = FormatFloat(len.Px);
                return true;
            }
            expr = $"StyleResolver.ResolveLengthPx(arena, node, CssLength.Parse(\"{EscapeString(t)}\"))";
            return true;
        }
        expr = string.Empty;
        return false;
    }

    private static bool TryToPxGapFloatExpr(string raw, out string expr)
    {
        if (IsSingleBraceExpression(raw))
        {
            expr = UnwrapBraces(raw);
            return true;
        }
        if (CssValueParser.TryParseLength(raw, out var len))
        {
            if (len.Kind == ParsedCssLengthKind.Px)
            {
                expr = FormatFloat(len.Px);
                return true;
            }
            if (len.Kind == ParsedCssLengthKind.Rem)
            {
                expr = FormatFloat(len.Rem * 16f);
                return true;
            }
            if (len.Kind == ParsedCssLengthKind.Em)
            {
                expr = FormatFloat(len.Em * 14f);
                return true;
            }
        }
        expr = string.Empty;
        return false;
    }

    private static bool TryToLineHeightExpr(string raw, out string expr)
    {
        if (IsSingleBraceExpression(raw))
        {
            expr = UnwrapBraces(raw);
            return true;
        }
        if (CssValueParser.TryParseLineHeight(raw, out var val, out _))
        {
            expr = FormatFloat(val);
            return true;
        }
        expr = string.Empty;
        return false;
    }

    private static bool TryToLengthExpr(string raw, bool allowAuto, out string expr)
    {
        if (IsSingleBraceExpression(raw))
        {
            expr = UnwrapBraces(raw);
            return true;
        }
        if (CssValueParser.TryParseLength(raw, out var parsed) && (allowAuto || parsed.Kind != ParsedCssLengthKind.Auto))
        {
            expr = parsed.Kind == ParsedCssLengthKind.Px
                ? FormatFloat(parsed.Px)
                : FormatCssLengthCtor(parsed);
            return true;
        }
        expr = string.Empty;
        return false;
    }

    private static bool TryToBorderWidthLengthExpr(string raw, out string expr)
    {
        var t = raw.Trim();
        if (string.Equals(t, "thin", StringComparison.OrdinalIgnoreCase)) { expr = "1f"; return true; }
        if (string.Equals(t, "medium", StringComparison.OrdinalIgnoreCase)) { expr = "2f"; return true; }
        if (string.Equals(t, "thick", StringComparison.OrdinalIgnoreCase)) { expr = "4f"; return true; }
        return TryToLengthExpr(t, allowAuto: false, out expr);
    }

    private static bool TryToBoxSpacingTokenCssLength(string token, bool allowBorderWidthKeywords, out string cssLengthExpr)
    {
        var t = token.Trim();
        if (IsSingleBraceExpression(t))
        {
            cssLengthExpr = $"CssLength.Px({UnwrapBraces(t)})";
            return true;
        }
        if (allowBorderWidthKeywords)
        {
            if (string.Equals(t, "thin", StringComparison.OrdinalIgnoreCase)) { cssLengthExpr = "CssLength.Px(1f)"; return true; }
            if (string.Equals(t, "medium", StringComparison.OrdinalIgnoreCase)) { cssLengthExpr = "CssLength.Px(2f)"; return true; }
            if (string.Equals(t, "thick", StringComparison.OrdinalIgnoreCase)) { cssLengthExpr = "CssLength.Px(4f)"; return true; }
        }
        if (CssValueParser.TryParseLength(t, out var len) && len.Kind != ParsedCssLengthKind.Auto)
        {
            cssLengthExpr = FormatCssLengthCtor(len);
            return true;
        }
        cssLengthExpr = string.Empty;
        return false;
    }

    private static bool TryToBoxSpacingExpr(string raw, bool allowAuto, out string expr, bool allowBorderWidthKeywords = false)
    {
        if (IsSingleBraceExpression(raw))
        {
            expr = UnwrapBraces(raw);
            return true;
        }

        if (!allowBorderWidthKeywords && CssValueParser.TrySplitLengthTokens(raw, out var tokens))
        {
            for (var i = 0; i < tokens.Count; i++)
            {
                if (!allowAuto && tokens[i].Kind == ParsedCssLengthKind.Auto)
                {
                    expr = string.Empty;
                    return false;
                }
            }
            if (tokens.Count == 1)
            {
                expr = tokens[0].Kind == ParsedCssLengthKind.Px
                    ? FormatFloat(tokens[0].Px)
                    : FormatCssLengthCtor(tokens[0]);
                return true;
            }
            if (tokens.Count == 2)
            {
                expr = (tokens[0].Kind == ParsedCssLengthKind.Px && tokens[1].Kind == ParsedCssLengthKind.Px)
                    ? $"{FormatFloat(tokens[0].Px)}, {FormatFloat(tokens[1].Px)}"
                    : $"{FormatCssLengthCtor(tokens[0])}, {FormatCssLengthCtor(tokens[1])}";
                return true;
            }
            if (tokens.Count == 3)
            {
                expr = $"new CssEdgeInsets({FormatCssLengthCtor(tokens[0])}, {FormatCssLengthCtor(tokens[1])}, {FormatCssLengthCtor(tokens[2])}, {FormatCssLengthCtor(tokens[1])})";
                return true;
            }
            expr = $"new CssEdgeInsets({FormatCssLengthCtor(tokens[0])}, {FormatCssLengthCtor(tokens[1])}, {FormatCssLengthCtor(tokens[2])}, {FormatCssLengthCtor(tokens[3])})";
            return true;
        }

        // Space-separated mixed dynamic expressions or border-width keywords
        var parts = SplitTopLevelWhitespace(raw);
        if (parts.Count is < 1 or > 4)
        {
            expr = string.Empty;
            return false;
        }

        var cssTokens = new string[parts.Count];
        var allPlainPxOrBrace = true;
        var plainExprs = new string[parts.Count];
        for (var i = 0; i < parts.Count; i++)
        {
            var pt = parts[i];
            if (!TryToBoxSpacingTokenCssLength(pt, allowBorderWidthKeywords, out cssTokens[i]))
            {
                expr = string.Empty;
                return false;
            }
            if (IsSingleBraceExpression(pt))
            {
                plainExprs[i] = UnwrapBraces(pt);
            }
            else if (allowBorderWidthKeywords && TryToBorderWidthLengthExpr(pt, out var bwLit) && bwLit.Length > 0 && bwLit[^1] == 'f')
            {
                plainExprs[i] = bwLit;
            }
            else if (CssValueParser.TryParseLength(pt, out var parsed) && parsed.Kind == ParsedCssLengthKind.Px)
            {
                plainExprs[i] = FormatFloat(parsed.Px);
            }
            else
            {
                allPlainPxOrBrace = false;
            }
        }

        if (parts.Count == 1)
        {
            expr = allPlainPxOrBrace ? plainExprs[0] : cssTokens[0];
            return true;
        }
        if (parts.Count == 2)
        {
            expr = allPlainPxOrBrace ? $"{plainExprs[0]}, {plainExprs[1]}" : $"{cssTokens[0]}, {cssTokens[1]}";
            return true;
        }
        if (parts.Count == 3)
        {
            expr = $"new CssEdgeInsets({cssTokens[0]}, {cssTokens[1]}, {cssTokens[2]}, {cssTokens[1]})";
            return true;
        }
        expr = $"new CssEdgeInsets({cssTokens[0]}, {cssTokens[1]}, {cssTokens[2]}, {cssTokens[3]})";
        return true;
    }

    private static bool TryToFontWeightExpr(string raw, out string expr)
    {
        if (IsSingleBraceExpression(raw))
        {
            expr = UnwrapBraces(raw);
            return true;
        }
        if (CssValueParser.TryParseFontWeight(raw, out var w))
        {
            expr = w.ToString(CultureInfo.InvariantCulture);
            return true;
        }
        expr = string.Empty;
        return false;
    }

    private static bool TryToColorExpr(string raw, out string expr)
    {
        if (IsSingleBraceExpression(raw))
        {
            expr = UnwrapBraces(raw);
            return true;
        }
        if (raw.StartsWith('#') && (raw.Length == 7 || raw.Length == 9) &&
            CssValueParser.TryParseColor(raw, out _, out _, out _, out _))
        {
            expr = $"ColorRgba.FromHex(\"{EscapeString(raw)}\")";
            return true;
        }
        if (CssValueParser.TryParseColor(raw, out var r, out var g, out var b, out var a))
        {
            expr = $"new ColorRgba({r}, {g}, {b}, {a})";
            return true;
        }
        expr = string.Empty;
        return false;
    }

    private static void AppendCssCall(
        StringBuilder sb,
        string methodPrefix,
        string filePath,
        string rawValue,
        string emittedExpr,
        WowSourceSpan valueSpan)
    {
        sb.Append(methodPrefix);
        if (IsSingleBraceExpression(rawValue) && !valueSpan.IsEmpty && !string.IsNullOrEmpty(filePath))
        {
            AppendMappedExpression(sb, filePath, emittedExpr, valueSpan, indentSpaces: 12, spaceIfUnmapped: false);
        }
        else
        {
            sb.Append(emittedExpr);
        }
        sb.Append(')');
    }

    private static void AppendMappedExpression(
        StringBuilder sb,
        string filePath,
        string expr,
        WowSourceSpan span,
        int indentSpaces,
        bool spaceIfUnmapped)
    {
        if (!span.IsEmpty && !string.IsNullOrEmpty(filePath))
        {
            sb.Append("\n#line (")
              .Append(span.StartLine).Append(", ").Append(span.StartColumn)
              .Append(") - (")
              .Append(span.EndLine).Append(", ").Append(span.EndColumn)
              .Append(") ")
              .Append(indentSpaces)
              .Append(" \"")
              .Append(EscapePath(filePath))
              .Append("\"\n")
              .Append(' ', indentSpaces)
              .Append(NormalizeLf(expr))
              .Append("\n#line default\n")
              .Append(' ', indentSpaces);
        }
        else
        {
            if (spaceIfUnmapped) sb.Append(' ');
            sb.Append(expr);
        }
    }

    private static bool TryFormatSelectorCall(ParsedComplexSelector complex, out string ruleCall)
    {
        ruleCall = string.Empty;
        if (complex.Segments.Count == 0) return false;

        // Compact overload for simple 0..2 class selectors without tag, IDs, attributes, or combinators
        if (complex.Segments.Count == 1)
        {
            var only = complex.Segments[0];
            if (only.TagName == null && only.Ids.Count == 0 && only.Attributes.Count == 0 && only.Classes.Count <= 2 &&
                TryFormatStateFlags(only.PseudoClasses, out var stateExpr))
            {
                var primary = only.Classes.Count > 0 ? $"CssAtomRegistry.Intern(\"{EscapeString(only.Classes[0])}\")" : "(ushort)0";
                var extra = only.Classes.Count > 1 ? $"CssAtomRegistry.Intern(\"{EscapeString(only.Classes[1])}\")" : "(ushort)0";
                ruleCall = $"css.Rule({primary}, {extra}, {stateExpr})";
                return true;
            }
        }

        if (!TryFormatComplexStyleSelectorExpr(complex, out var selExpr))
        {
            return false;
        }

        ruleCall = $"css.Rule({selExpr})";
        return true;
    }

    private static bool TryFormatStyleSelectorExpr(ParsedComplexSelector complex, out string selectorExpr)
    {
        selectorExpr = string.Empty;
        if (complex.Segments.Count == 0) return false;

        if (complex.Segments.Count == 1)
        {
            var only = complex.Segments[0];
            if (only.TagName == null && only.Ids.Count == 0 && only.Attributes.Count == 0 && only.Classes.Count <= 2 &&
                TryFormatStateFlags(only.PseudoClasses, out var stateExpr))
            {
                var primary = only.Classes.Count > 0 ? $"CssAtomRegistry.Intern(\"{EscapeString(only.Classes[0])}\")" : "(ushort)0";
                var extra = only.Classes.Count > 1 ? $"CssAtomRegistry.Intern(\"{EscapeString(only.Classes[1])}\")" : "(ushort)0";
                selectorExpr = $"StyleSelector.ForClass({primary}, {extra}, {stateExpr})";
                return true;
            }
        }

        return TryFormatComplexStyleSelectorExpr(complex, out selectorExpr);
    }

    private static bool RequiresRuntimeSelectorParse(ParsedComplexSelector complex)
    {
        for (var i = 0; i < complex.Segments.Count; i++)
        {
            var seg = complex.Segments[i];
            if (seg.Ids.Count > 0) return true;
            if (seg.CombinatorFromLeft is ParsedSelectorCombinator.AdjacentSibling or
                ParsedSelectorCombinator.GeneralSibling) return true;
            if (!TryFormatStateFlags(seg.PseudoClasses, out _)) return true;
        }
        return false;
    }

    private static bool TryReconstructSelectorString(ParsedComplexSelector complex, out string text)
    {
        var sb = new StringBuilder();
        for (var i = 0; i < complex.Segments.Count; i++)
        {
            var seg = complex.Segments[i];
            if (i > 0)
            {
                sb.Append(seg.CombinatorFromLeft switch
                {
                    ParsedSelectorCombinator.Child => " > ",
                    ParsedSelectorCombinator.AdjacentSibling => " + ",
                    ParsedSelectorCombinator.GeneralSibling => " ~ ",
                    _ => " "
                });
            }
            var wroteAny = false;
            if (seg.TagName != null) { sb.Append(seg.TagName); wroteAny = true; }
            for (var id = 0; id < seg.Ids.Count; id++) { sb.Append('#').Append(seg.Ids[id]); wroteAny = true; }
            for (var c = 0; c < seg.Classes.Count; c++) { sb.Append('.').Append(seg.Classes[c]); wroteAny = true; }
            for (var a = 0; a < seg.Attributes.Count; a++)
            {
                var attr = seg.Attributes[a];
                if (!attr.Name.StartsWith("data-", StringComparison.Ordinal)) { text = string.Empty; return false; }
                sb.Append('[').Append(attr.Name);
                if (attr.MatchKind != ParsedAttributeMatchKind.Exists)
                {
                    sb.Append(attr.MatchKind switch
                    {
                        ParsedAttributeMatchKind.Equals => "=",
                        ParsedAttributeMatchKind.Prefix => "^=",
                        ParsedAttributeMatchKind.Suffix => "$=",
                        ParsedAttributeMatchKind.Substring => "*=",
                        ParsedAttributeMatchKind.IncludesWord => "~=",
                        ParsedAttributeMatchKind.DashMatch => "|=",
                        _ => "="
                    });
                    sb.Append('"').Append((attr.Value ?? string.Empty).Replace("\\", "\\\\").Replace("\"", "\\\"")).Append('"');
                }
                sb.Append(']');
                wroteAny = true;
            }
            for (var p = 0; p < seg.PseudoClasses.Count; p++)
            {
                var pseudo = seg.PseudoClasses[p];
                if (!IsSupportedRuntimePseudo(pseudo)) { text = string.Empty; return false; }
                sb.Append(':').Append(pseudo);
                wroteAny = true;
            }
            if (!wroteAny) sb.Append('*');
        }
        text = sb.ToString();
        return text.Length > 0;
    }

    private static bool IsSupportedRuntimePseudo(string pseudo)
    {
        var parenIdx = pseudo.IndexOf('(');
        if (parenIdx > 0 && pseudo[^1] == ')')
        {
            var fn = pseudo[..parenIdx];
            var inner = pseudo.Substring(parenIdx + 1, pseudo.Length - parenIdx - 2).Trim();
            if (fn is "nth-child" or "nth-last-child")
            {
                return CssSelectorParser.TryParseNthExpression(inner, out _, out _);
            }
            if (fn is "not" or "is" or "where")
            {
                if (!CssSelectorParser.TryParseSelectorList(inner, out var innerList, out _)) return false;
                for (var i = 0; i < innerList.Count; i++)
                {
                    if (!TryReconstructSelectorString(innerList[i], out _)) return false;
                }
                return true;
            }
            return false;
        }
        return pseudo is "hover" or "active" or "focus" or "focus-visible" or
               "focus-within" or "disabled" or "enabled" or "checked" or
               "selected" or "loading" or "dragging" or "drag-over" or
               "first-child" or "last-child" or "only-child" or "empty";
    }

    private static bool TryFormatComplexStyleSelectorExpr(ParsedComplexSelector complex, out string selectorExpr)
    {
        selectorExpr = string.Empty;
        if (RequiresRuntimeSelectorParse(complex))
        {
            if (!TryReconstructSelectorString(complex, out var rawText)) return false;
            selectorExpr = $"StyleSelector.Parse(\"{EscapeString(rawText)}\")";
            return true;
        }

        var sb = new StringBuilder();
        sb.Append("new StyleSelector(");
        for (var i = 0; i < complex.Segments.Count; i++)
        {
            if (i > 0) sb.Append(", ");
            var seg = complex.Segments[i];
            if (!TryFormatStateFlags(seg.PseudoClasses, out var stateExpr)) return false;

            var tagExpr = seg.TagName != null ? $"ElementTag.{MapTagEnum(seg.TagName)}" : "null";

            string classesExpr;
            if (seg.Classes.Count == 0)
            {
                classesExpr = "null";
            }
            else
            {
                var csb = new StringBuilder("new ushort[] { ");
                for (var c = 0; c < seg.Classes.Count; c++)
                {
                    if (c > 0) csb.Append(", ");
                    csb.Append("CssAtomRegistry.Intern(\"").Append(EscapeString(seg.Classes[c])).Append("\")");
                }
                csb.Append(" }");
                classesExpr = csb.ToString();
            }

            string attrsExpr;
            if (seg.Attributes.Count == 0)
            {
                attrsExpr = "null";
            }
            else
            {
                var asb = new StringBuilder("new AttributeSelector[] { ");
                for (var a = 0; a < seg.Attributes.Count; a++)
                {
                    var attr = seg.Attributes[a];
                    if (!attr.Name.StartsWith("data-", StringComparison.Ordinal)) return false;
                    if (a > 0) asb.Append(", ");
                    var matchKind = FormatAttributeMatchKind(attr.MatchKind);
                    var valExpr = attr.Value != null ? $"\"{EscapeString(attr.Value)}\"" : "null";
                    asb.Append("new AttributeSelector(CssAtomRegistry.Intern(\"")
                       .Append(EscapeString(attr.Name))
                       .Append("\"), ")
                       .Append(matchKind)
                       .Append(", ")
                       .Append(valExpr)
                       .Append(')');
                }
                asb.Append(" }");
                attrsExpr = asb.ToString();
            }

            var combExpr = seg.CombinatorFromLeft switch
            {
                ParsedSelectorCombinator.Descendant => "SelectorCombinator.Descendant",
                ParsedSelectorCombinator.Child => "SelectorCombinator.Child",
                _ => "SelectorCombinator.None"
            };

            sb.Append("new CompoundSelector(")
              .Append(tagExpr).Append(", ")
              .Append(classesExpr).Append(", ")
              .Append(stateExpr).Append(", ")
              .Append(attrsExpr).Append(", ")
              .Append(combExpr).Append(')');
        }
        sb.Append(')');
        selectorExpr = sb.ToString();
        return true;
    }

    private static bool TryFormatStateFlags(IReadOnlyList<string> pseudos, out string expr)
    {
        if (pseudos.Count == 0)
        {
            expr = "ElementStateFlags.None";
            return true;
        }

        var parts = new List<string>(pseudos.Count);
        for (var i = 0; i < pseudos.Count; i++)
        {
            string mapped;
            switch (pseudos[i])
            {
                case "hover": mapped = "ElementStateFlags.Hover"; break;
                case "active": mapped = "ElementStateFlags.Active"; break;
                case "focus": mapped = "ElementStateFlags.Focus"; break;
                case "focus-visible": mapped = "ElementStateFlags.FocusVisible"; break;
                case "disabled": mapped = "ElementStateFlags.Disabled"; break;
                case "checked": mapped = "ElementStateFlags.Checked"; break;
                case "selected": mapped = "ElementStateFlags.Selected"; break;
                case "loading": mapped = "ElementStateFlags.Loading"; break;
                case "dragging": mapped = "ElementStateFlags.Dragging"; break;
                case "drag-over": mapped = "ElementStateFlags.DragOver"; break;
                default:
                    expr = "ElementStateFlags.None";
                    return false;
            }
            if (!parts.Contains(mapped))
            {
                parts.Add(mapped);
            }
        }

        expr = string.Join(" | ", parts);
        return true;
    }

    private static string FormatAttributeMatchKind(ParsedAttributeMatchKind kind) => kind switch
    {
        ParsedAttributeMatchKind.Equals => "AttributeMatchKind.Equals",
        ParsedAttributeMatchKind.Prefix => "AttributeMatchKind.Prefix",
        ParsedAttributeMatchKind.Suffix => "AttributeMatchKind.Suffix",
        ParsedAttributeMatchKind.Substring => "AttributeMatchKind.Substring",
        ParsedAttributeMatchKind.IncludesWord => "AttributeMatchKind.IncludesWord",
        ParsedAttributeMatchKind.DashMatch => "AttributeMatchKind.DashMatch",
        _ => "AttributeMatchKind.Exists"
    };

    private static string ToFloatExpr(string raw)
    {
        if (IsSingleBraceExpression(raw))
            return UnwrapBraces(raw);
        var stripped = raw.EndsWith("px", StringComparison.OrdinalIgnoreCase) ? raw[..^2] : raw;
        return float.TryParse(stripped, NumberStyles.Float, CultureInfo.InvariantCulture, out var f)
            ? FormatFloat(f)
            : "0f";
    }

    private static string ToLineHeightExpr(string raw)
    {
        if (IsSingleBraceExpression(raw))
            return UnwrapBraces(raw);
        if (CssValueParser.TryParseLength(raw, out var parsed))
        {
            if (parsed.Kind == ParsedCssLengthKind.Percent)
                return FormatFloat(parsed.Percent * 0.01f);
            if (parsed.Kind == ParsedCssLengthKind.Em)
                return FormatFloat(parsed.Em);
            if (parsed.Kind == ParsedCssLengthKind.Px)
                return FormatFloat(parsed.Px);
        }
        return ToFloatExpr(raw);
    }

    private static string ToLengthExpr(string raw)
    {
        if (IsSingleBraceExpression(raw))
            return UnwrapBraces(raw);

        if (CssValueParser.TryParseLength(raw, out var parsed))
        {
            // Preserve compact float literal emission for plain px values (keeps snapshot compatibility & zero overhead)
            if (parsed.Kind == ParsedCssLengthKind.Px)
            {
                return FormatFloat(parsed.Px);
            }
            return FormatCssLengthCtor(parsed);
        }

        return ToFloatExpr(raw);
    }

    private static string ToBoxSpacingExpr(string raw)
    {
        if (IsSingleBraceExpression(raw))
            return UnwrapBraces(raw);

        if (CssValueParser.TrySplitLengthTokens(raw, out var tokens))
        {
            if (tokens.Count == 1)
            {
                return tokens[0].Kind == ParsedCssLengthKind.Px
                    ? FormatFloat(tokens[0].Px)
                    : FormatCssLengthCtor(tokens[0]);
            }
            if (tokens.Count == 2)
            {
                if (tokens[0].Kind == ParsedCssLengthKind.Px && tokens[1].Kind == ParsedCssLengthKind.Px)
                {
                    return $"{FormatFloat(tokens[0].Px)}, {FormatFloat(tokens[1].Px)}";
                }
                return $"{FormatCssLengthCtor(tokens[0])}, {FormatCssLengthCtor(tokens[1])}";
            }
            if (tokens.Count == 3)
            {
                return $"new CssEdgeInsets({FormatCssLengthCtor(tokens[0])}, {FormatCssLengthCtor(tokens[1])}, {FormatCssLengthCtor(tokens[2])}, {FormatCssLengthCtor(tokens[1])})";
            }
            return $"new CssEdgeInsets({FormatCssLengthCtor(tokens[0])}, {FormatCssLengthCtor(tokens[1])}, {FormatCssLengthCtor(tokens[2])}, {FormatCssLengthCtor(tokens[3])})";
        }

        // Handle space-separated dynamic expressions such as "{token.PaddingXS} {token.PaddingMD}"
        var parts = SplitTopLevelWhitespace(raw);
        if (parts.Count == 2)
        {
            return $"{ToFloatExpr(parts[0])}, {ToFloatExpr(parts[1])}";
        }
        if (parts.Count == 3)
        {
            return $"new CssEdgeInsets(CssLength.Px({ToFloatExpr(parts[0])}), CssLength.Px({ToFloatExpr(parts[1])}), CssLength.Px({ToFloatExpr(parts[2])}), CssLength.Px({ToFloatExpr(parts[1])}))";
        }
        if (parts.Count == 4)
        {
            return $"new CssEdgeInsets(CssLength.Px({ToFloatExpr(parts[0])}), CssLength.Px({ToFloatExpr(parts[1])}), CssLength.Px({ToFloatExpr(parts[2])}), CssLength.Px({ToFloatExpr(parts[3])}))";
        }

        return ToFloatExpr(raw);
    }

    private static string FormatCssLengthCtor(ParsedCssLength len) => len.Kind switch
    {
        ParsedCssLengthKind.Px => $"CssLength.Px({FormatFloat(len.Px)})",
        ParsedCssLengthKind.Percent => $"CssLength.Percent({FormatFloat(len.Percent)})",
        ParsedCssLengthKind.Em => $"CssLength.Em({FormatFloat(len.Em)})",
        ParsedCssLengthKind.Rem => $"CssLength.Rem({FormatFloat(len.Rem)})",
        ParsedCssLengthKind.Vw => $"CssLength.Vw({FormatFloat(len.Px)})",
        ParsedCssLengthKind.Vh => $"CssLength.Vh({FormatFloat(len.Px)})",
        ParsedCssLengthKind.Vmin => $"CssLength.Vmin({FormatFloat(len.Px)})",
        ParsedCssLengthKind.Vmax => $"CssLength.Vmax({FormatFloat(len.Px)})",
        ParsedCssLengthKind.Auto => "CssLength.Auto",
        ParsedCssLengthKind.Calc => $"CssLength.Calc({FormatFloat(len.Px)}, {FormatFloat(len.Percent)}, {FormatFloat(len.Em)}, {FormatFloat(len.Rem)})",
        ParsedCssLengthKind.MathFunc => $"CssLength.Parse(\"{EscapeString(len.RawMathExpr ?? "0px")}\")",
        _ => "CssLength.Zero"
    };

    private static string FormatFloat(float value)
    {
        if (value == 0f) value = 0f; // normalize -0f to 0f
        return value.ToString(CultureInfo.InvariantCulture) + "f";
    }

    private static string ToFontFamilyExpr(string raw)
    {
        if (IsSingleBraceExpression(raw))
            return UnwrapBraces(raw);
        if (CssPropertyCatalog.TryParseFontFamily(raw, out var normalized))
            return $"\"{EscapeString(normalized)}\"";
        return $"\"{EscapeString(raw.Trim().Trim('"', '\''))}\"";
    }

    private static string ToDirectionExpr(string raw)
    {
        if (IsSingleBraceExpression(raw))
            return UnwrapBraces(raw);
        if (CssPropertyCatalog.TryMapDirection(raw, out var enumExpr))
            return enumExpr;
        return $"\"{EscapeString(raw.Trim().Trim('"', '\''))}\"";
    }

    private static string ToBackdropFilterExpr(string raw)
    {
        if (CssPropertyCatalog.TryParseBackdropFilterBlur(raw, out var blurPx, out var dynExpr))
        {
            return dynExpr ?? FormatFloat(blurPx);
        }
        return ToFloatExpr(raw);
    }

    private static string ToFontWeightExpr(string raw)
    {
        if (IsSingleBraceExpression(raw))
            return UnwrapBraces(raw);
        if (string.Equals(raw, "normal", StringComparison.OrdinalIgnoreCase)) return "400";
        if (string.Equals(raw, "bold", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(raw, "bolder", StringComparison.OrdinalIgnoreCase)) return "700";
        if (string.Equals(raw, "lighter", StringComparison.OrdinalIgnoreCase)) return "300";
        return int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var w)
            ? w.ToString(CultureInfo.InvariantCulture)
            : "400";
    }

    private static string ToColorExpr(string raw)
    {
        if (IsSingleBraceExpression(raw))
            return UnwrapBraces(raw);
        if (raw.StartsWith('#') && (raw.Length == 7 || raw.Length == 9))
            return $"ColorRgba.FromHex(\"{EscapeString(raw)}\")";
        if (CssValueParser.TryParseColor(raw, out var r, out var g, out var b, out var a))
            return $"new ColorRgba({r}, {g}, {b}, {a})";
        return "default(ColorRgba)";
    }

    private static bool IsSingleBraceExpression(string raw)
    {
        var t = raw.Trim();
        if (t.Length < 2 || t[0] != '{' || t[^1] != '}') return false;
        var pos = 0;
        return WowUiLexer.TrySkipBalancedBraces(t, ref pos, t.Length) && pos == t.Length;
    }

    private static List<string> SplitTopLevelWhitespace(string raw)
    {
        var parts = new List<string>(4);
        var pos = 0;
        var len = raw.Length;
        while (pos < len)
        {
            while (pos < len && char.IsWhiteSpace(raw[pos])) pos++;
            if (pos >= len) break;
            var start = pos;
            var brace = 0;
            var paren = 0;
            var quote = '\0';
            while (pos < len)
            {
                var c = raw[pos];
                if (quote != '\0')
                {
                    if (c == '\\' && pos + 1 < len) { pos += 2; continue; }
                    if (c == quote) quote = '\0';
                    pos++;
                    continue;
                }
                if (c is '"' or '\'') quote = c;
                else if (c == '{') brace++;
                else if (c == '}' && brace > 0) brace--;
                else if (c == '(') paren++;
                else if (c == ')' && paren > 0) paren--;
                else if (brace == 0 && paren == 0 && char.IsWhiteSpace(c)) break;
                pos++;
            }
            parts.Add(raw[start..pos]);
        }
        return parts;
    }

    private static string UnwrapBraces(string expr)
    {
        var t = expr.Trim();
        if (t.StartsWith('{') && t.EndsWith('}'))
            return t[1..^1].Trim();
        return t;
    }

    private static string MapTagEnum(string tag) => tag.ToLowerInvariant() switch
    {
        "root" => "Root",
        "div" => "Div",
        "span" => "Span",
        "text" => "Text",
        "button" => "Button",
        "input" => "Input",
        "img" => "Image",
        "scroll-view" => "ScrollView",
        "virtual-list" => "VirtualList",
        "portal" => "Portal",
        "overlay" => "Overlay",
        "path" => "Path",
        _ => "Div"
    };

    private static string EscapeString(string s)
        => s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "").Replace("\n", "\\n");

    private static string EscapePath(string path) => path.Replace("\\", "\\\\");

    private static string NormalizeLf(string text) => text.Replace("\r\n", "\n").Replace("\r", "\n");

    private static void AppendLf(StringBuilder sb, string line) => sb.Append(line).Append('\n');

    // =========================================================================
    // Zero-Reflection DevTools Component Inspection Emission
    // =========================================================================

    private enum EmittedDevToolsEditorKind : byte
    {
        ReadOnly = 0,
        String = 1,
        Bool = 2,
        Integer = 3,
        Float = 4,
        Color = 5,
        Enum = 6
    }

    private sealed class DevToolsEnumHelperSpec(int index, string enumTypeExpr, string[] members)
    {
        public int Index { get; } = index;
        public string EnumTypeExpr { get; } = enumTypeExpr;
        public string[] Members { get; } = members;
    }

    private sealed class DevToolsInspectablePropSpec(
        string displayName,
        string csharpMemberName,
        string displayTypeName,
        string category,
        bool isSignal,
WowUiCodeEmitter.EmittedDevToolsEditorKind editorKind,
        bool isNullable,
        string canonicalScalarType,
WowUiCodeEmitter.DevToolsEnumHelperSpec? enumHelper,
        string? defaultValue,
        string? sourceFile,
        int sourceLine)
    {
        public string DisplayName { get; } = displayName;
        public string CSharpMemberName { get; } = csharpMemberName;
        public string DisplayTypeName { get; } = displayTypeName;
        public string Category { get; } = category;
        public bool IsSignal { get; } = isSignal;
        public EmittedDevToolsEditorKind EditorKind { get; } = editorKind;
        public bool IsNullable { get; } = isNullable;
        public string CanonicalScalarType { get; } = canonicalScalarType;
        public DevToolsEnumHelperSpec? EnumHelper { get; } = enumHelper;
        public string? DefaultValue { get; } = defaultValue;
        public string? SourceFile { get; } = sourceFile;
        public int SourceLine { get; } = sourceLine;

        public bool IsReadOnly => EditorKind == EmittedDevToolsEditorKind.ReadOnly;
    }

    private static void EmitDevToolsInspectionMembers(StringBuilder sb, WowUiDocument doc, WowUiEmitOptions options)
    {
        var typeParamNames = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < doc.TypeParams.Count; i++)
        {
            var tp = doc.TypeParams[i].Name;
            if (!string.IsNullOrWhiteSpace(tp))
            {
                typeParamNames.Add(tp.Trim());
            }
        }

        var enumHelpersByTypeExpr = new Dictionary<string, DevToolsEnumHelperSpec>(StringComparer.Ordinal);
        var enumHelpers = new List<DevToolsEnumHelperSpec>();
        var props = CollectDevToolsInspectableProperties(doc, options, typeParamNames, enumHelpersByTypeExpr, enumHelpers);

        var hasWritable = false;
        var needsBadLabel = false;
        for (var i = 0; i < props.Count; i++)
        {
            if (!props[i].IsReadOnly)
            {
                hasWritable = true;
                if (props[i].EditorKind != EmittedDevToolsEditorKind.String)
                {
                    needsBadLabel = true;
                }
            }
        }

        sb.Append('\n');

        for (var i = 0; i < enumHelpers.Count; i++)
        {
            var eh = enumHelpers[i];
            sb.Append("    private static readonly string[] __dt_enum_").Append(eh.Index).Append(" = new string[] { ");
            for (var m = 0; m < eh.Members.Length; m++)
            {
                if (m > 0) sb.Append(", ");
                sb.Append('"').Append(EscapeString(eh.Members[m])).Append('"');
            }
            sb.Append(" };\n");

            sb.Append("    private static string __dt_fmt_enum_").Append(eh.Index).Append('(').Append(eh.EnumTypeExpr).Append(" __v)\n");
            AppendLf(sb, "    {");
            for (var m = 0; m < eh.Members.Length; m++)
            {
                var memberName = eh.Members[m];
                var csIdent = FormatDevToolsCSharpIdent(memberName);
                sb.Append("        if (__v == ").Append(eh.EnumTypeExpr).Append('.').Append(csIdent)
                  .Append(") return \"").Append(EscapeString(memberName)).Append("\";\n");
            }
            AppendLf(sb, "        return unchecked((long)__v).ToString(global::System.Globalization.CultureInfo.InvariantCulture);");
            AppendLf(sb, "    }");

            sb.Append("    private static bool __dt_parse_enum_").Append(eh.Index).Append("(string __s, out ").Append(eh.EnumTypeExpr).Append(" __result)\n");
            AppendLf(sb, "    {");
            for (var m = 0; m < eh.Members.Length; m++)
            {
                var memberName = eh.Members[m];
                var csIdent = FormatDevToolsCSharpIdent(memberName);
                sb.Append("        if (string.Equals(__s, \"").Append(EscapeString(memberName))
                  .Append("\", global::System.StringComparison.OrdinalIgnoreCase)) { __result = ")
                  .Append(eh.EnumTypeExpr).Append('.').Append(csIdent).Append("; return true; }\n");
            }
            AppendLf(sb, "        __result = default;");
            AppendLf(sb, "        return false;");
            AppendLf(sb, "    }");
        }

        var componentDisplayName = doc.ComponentName ?? string.Empty;
        var componentStartLine = !doc.ComponentHeaderSpan.IsEmpty && doc.ComponentHeaderSpan.StartLine > 0
            ? doc.ComponentHeaderSpan.StartLine
            : (!doc.ComponentNameSpan.IsEmpty && doc.ComponentNameSpan.StartLine > 0
                ? doc.ComponentNameSpan.StartLine
                : 1);

        sb.Append("    string global::WowUI.Core.IDevToolsInspectableComponent.DevToolsComponentName => \"")
          .Append(EscapeString(componentDisplayName)).Append("\";\n");

        if (string.IsNullOrEmpty(doc.FilePath))
        {
            AppendLf(sb, "    string? global::WowUI.Core.IDevToolsInspectableComponent.DevToolsSourceFile => null;");
        }
        else
        {
            sb.Append("    string? global::WowUI.Core.IDevToolsInspectableComponent.DevToolsSourceFile => global::WowUI.Core.WowDevToolsFeature.IsSupported ? \"")
              .Append(EscapeString(doc.FilePath)).Append("\" : null;\n");
        }

        sb.Append("    int global::WowUI.Core.IDevToolsInspectableComponent.DevToolsSourceLine => ")
          .Append(componentStartLine.ToString(CultureInfo.InvariantCulture)).Append(";\n");

        AppendLf(sb, "    void global::WowUI.Core.IDevToolsInspectableComponent.CollectDevToolsProperties(global::System.Collections.Generic.List<global::WowUI.Core.DevToolsComponentProperty> destination)");
        AppendLf(sb, "    {");
        AppendLf(sb, "        if (!global::WowUI.Core.WowDevToolsFeature.IsSupported || destination is null) return;");
        if (hasWritable)
        {
            AppendLf(sb, "        var __dt_m = global::WowUI.Core.DevToolsInspectionHelpers.GetModifiedSet(this);");
        }
        for (var i = 0; i < props.Count; i++)
        {
            var prop = props[i];
            var editorEnumExpr = FormatDevToolsEditorKindExpr(prop.EditorKind);
            var valExpr = BuildDevToolsReadValueExpr(prop, i);
            var defaultExpr = prop.DefaultValue is null ? "null" : $"\"{EscapeString(prop.DefaultValue)}\"";
            var isReadOnlyExpr = prop.IsReadOnly ? "true" : "false";
            var isModifiedExpr = !prop.IsReadOnly && hasWritable
                ? $"__dt_m is not null && __dt_m.Contains(\"{EscapeString(prop.DisplayName)}\")"
                : "false";
            var enumOptionsExpr = prop.EnumHelper is not null ? $"__dt_enum_{prop.EnumHelper.Index}" : "null";
            var srcFileExpr = string.IsNullOrEmpty(prop.SourceFile) ? "null" : $"\"{EscapeString(prop.SourceFile!)}\"";
            var srcLineExpr = (prop.SourceLine > 0 ? prop.SourceLine : 0).ToString(CultureInfo.InvariantCulture);

            sb.Append("        destination.Add(new global::WowUI.Core.DevToolsComponentProperty(\"")
              .Append(EscapeString(prop.DisplayName)).Append("\", \"")
              .Append(EscapeString(prop.DisplayTypeName)).Append("\", \"")
              .Append(EscapeString(prop.Category)).Append("\", ")
              .Append(editorEnumExpr).Append(", ")
              .Append(valExpr).Append(", ")
              .Append(defaultExpr).Append(", ")
              .Append(isReadOnlyExpr).Append(", ")
              .Append(isModifiedExpr).Append(", ")
              .Append(enumOptionsExpr).Append(", ")
              .Append(srcFileExpr).Append(", ")
              .Append(srcLineExpr).Append("));\n");
        }
        AppendLf(sb, "    }");

        AppendLf(sb, "    bool global::WowUI.Core.IDevToolsInspectableComponent.TrySetDevToolsProperty(string name, string rawValue, out string? error)");
        AppendLf(sb, "    {");
        AppendLf(sb, "        if (!global::WowUI.Core.WowDevToolsFeature.IsSupported) { error = null; return false; }");
        AppendLf(sb, "        if (string.IsNullOrEmpty(name)) { error = \"Property name cannot be empty.\"; return false; }");
        if (hasWritable)
        {
            AppendLf(sb, "        var __dt_raw = rawValue ?? string.Empty;");
            AppendLf(sb, "        var __dt_notifyParam = false;");
            AppendLf(sb, "        try");
            AppendLf(sb, "        {");
        }
        if (props.Count > 0)
        {
            AppendLf(sb, "            switch (name)");
            AppendLf(sb, "            {");
            for (var i = 0; i < props.Count; i++)
            {
                EmitDevToolsSetterSwitchCase(sb, props[i]);
            }
            AppendLf(sb, "            }");
        }
        if (hasWritable)
        {
            AppendLf(sb, "        }");
            AppendLf(sb, "        catch (global::System.Exception __dt_ex) when (__dt_ex is global::System.ArgumentException or global::System.InvalidOperationException or global::System.FormatException or global::System.NotSupportedException)");
            AppendLf(sb, "        {");
            AppendLf(sb, "            error = __dt_ex.Message;");
            AppendLf(sb, "            return false;");
            AppendLf(sb, "        }");
        }
        sb.Append("        error = $\"Unknown property '{name}' on component '")
          .Append(EscapeString(componentDisplayName)).Append("'.\";\n");
        AppendLf(sb, "        return false;");
        if (hasWritable)
        {
            AppendLf(sb, "    __dt_ok:");
            AppendLf(sb, "        if (__dt_notifyParam && !this.RootNode.IsNone) this.OnParametersUpdated();");
            AppendLf(sb, "        global::WowUI.Core.DevToolsInspectionHelpers.MarkModified(this, name);");
            AppendLf(sb, "        error = null;");
            AppendLf(sb, "        return true;");
            if (needsBadLabel)
            {
                AppendLf(sb, "    __dt_bad:");
                AppendLf(sb, "        error = $\"Invalid value for '{name}'.\";");
                AppendLf(sb, "        return false;");
            }
        }
        AppendLf(sb, "    }");
    }

    private static string FormatDevToolsEditorKindExpr(EmittedDevToolsEditorKind kind) => kind switch
    {
        EmittedDevToolsEditorKind.String => "global::WowUI.Core.DevToolsPropertyEditorKind.String",
        EmittedDevToolsEditorKind.Bool => "global::WowUI.Core.DevToolsPropertyEditorKind.Bool",
        EmittedDevToolsEditorKind.Integer => "global::WowUI.Core.DevToolsPropertyEditorKind.Integer",
        EmittedDevToolsEditorKind.Float => "global::WowUI.Core.DevToolsPropertyEditorKind.Float",
        EmittedDevToolsEditorKind.Color => "global::WowUI.Core.DevToolsPropertyEditorKind.Color",
        EmittedDevToolsEditorKind.Enum => "global::WowUI.Core.DevToolsPropertyEditorKind.Enum",
        _ => "global::WowUI.Core.DevToolsPropertyEditorKind.ReadOnly"
    };

    private static string BuildDevToolsReadValueExpr(DevToolsInspectablePropSpec prop, int index)
    {
        if (prop.EditorKind == EmittedDevToolsEditorKind.ReadOnly)
        {
            return $"\"({EscapeString(prop.DisplayTypeName)})\"";
        }

        if (prop.IsSignal)
        {
            var sigVar = $"__dt_s{index}";
            var innerExpr = BuildDevToolsScalarFormatExpr(prop, $"{sigVar}.Value", index);
            return $"(this.{prop.CSharpMemberName} is {{ }} {sigVar} ? {innerExpr} : \"(null)\")";
        }

        return BuildDevToolsScalarFormatExpr(prop, $"this.{prop.CSharpMemberName}", index);
    }

    private static string BuildDevToolsScalarFormatExpr(DevToolsInspectablePropSpec prop, string accessExpr, int index)
    {
        switch (prop.EditorKind)
        {
            case EmittedDevToolsEditorKind.String:
                return $"({accessExpr} ?? string.Empty)";

            case EmittedDevToolsEditorKind.Bool:
                if (prop.IsNullable)
                {
                    var bv = $"__dt_v{index}";
                    return $"({accessExpr} is bool {bv} ? ({bv} ? \"True\" : \"False\") : \"(null)\")";
                }
                return $"({accessExpr} ? \"True\" : \"False\")";

            case EmittedDevToolsEditorKind.Integer:
            case EmittedDevToolsEditorKind.Float:
                if (prop.IsNullable)
                {
                    var nv = $"__dt_v{index}";
                    return $"({accessExpr} is {prop.CanonicalScalarType} {nv} ? {nv}.ToString(global::System.Globalization.CultureInfo.InvariantCulture) : \"(null)\")";
                }
                return $"{accessExpr}.ToString(global::System.Globalization.CultureInfo.InvariantCulture)";

            case EmittedDevToolsEditorKind.Color:
                if (prop.IsNullable)
                {
                    var cv = $"__dt_v{index}";
                    return $"({accessExpr} is global::WowUI.Style.ColorRgba {cv} ? {cv}.ToHex() : \"(null)\")";
                }
                return $"{accessExpr}.ToHex()";

            case EmittedDevToolsEditorKind.Enum:
                var helperIdx = prop.EnumHelper!.Index;
                if (prop.IsNullable)
                {
                    var ev = $"__dt_v{index}";
                    return $"({accessExpr} is {prop.EnumHelper.EnumTypeExpr} {ev} ? __dt_fmt_enum_{helperIdx}({ev}) : \"(null)\")";
                }
                return $"__dt_fmt_enum_{helperIdx}({accessExpr})";

            default:
                return $"\"({EscapeString(prop.DisplayTypeName)})\"";
        }
    }

    private static void EmitDevToolsSetterSwitchCase(StringBuilder sb, DevToolsInspectablePropSpec prop)
    {
        var escapedName = EscapeString(prop.DisplayName);
        sb.Append("                case \"").Append(escapedName).Append("\":\n");
        AppendLf(sb, "                {");

        if (prop.IsReadOnly)
        {
            sb.Append("                    error = \"Property '").Append(escapedName)
              .Append("' (").Append(EscapeString(prop.DisplayTypeName)).Append(") is read-only in DevTools.\";\n");
            AppendLf(sb, "                    return false;");
            AppendLf(sb, "                }");
            return;
        }

        if (prop.IsSignal)
        {
            sb.Append("                    if (this.").Append(prop.CSharpMemberName)
              .Append(" is not { } __dt_sig) { error = \"Signal '").Append(escapedName)
              .Append("' is null.\"; return false; }\n");
        }

        switch (prop.EditorKind)
        {
            case EmittedDevToolsEditorKind.String:
            {
                var rhs = prop.IsNullable ? "rawValue" : "__dt_raw";
                EmitDevToolsCompactAssignment(sb, prop, rhs);
                break;
            }

            case EmittedDevToolsEditorKind.Bool:
            {
                var helper = prop.IsNullable ? "TryParseNullableBool" : "TryParseBool";
                sb.Append("                    if (!global::WowUI.Core.DevToolsInspectionHelpers.").Append(helper)
                  .Append("(__dt_raw, out var __dt_parsed)) goto __dt_bad;\n");
                EmitDevToolsCompactAssignment(sb, prop, "__dt_parsed");
                break;
            }

            case EmittedDevToolsEditorKind.Integer:
            {
                var cType = prop.CanonicalScalarType;
                if (cType == "int")
                {
                    var helper = prop.IsNullable ? "TryParseNullableInt32" : "TryParseInt32";
                    sb.Append("                    if (!global::WowUI.Core.DevToolsInspectionHelpers.").Append(helper)
                      .Append("(__dt_raw, out var __dt_parsed)) goto __dt_bad;\n");
                }
                else
                {
                    AppendLf(sb, "                    var __dt_t = __dt_raw.Trim();");
                    if (prop.IsNullable)
                    {
                        sb.Append("                    ").Append(cType).Append("? __dt_parsed = null;\n");
                        sb.Append("                    if (!global::WowUI.Core.DevToolsInspectionHelpers.IsNullToken(__dt_t)) { if (!")
                          .Append(cType).Append(".TryParse(__dt_t, global::System.Globalization.NumberStyles.Integer, global::System.Globalization.CultureInfo.InvariantCulture, out var __dt_v)) goto __dt_bad; __dt_parsed = __dt_v; }\n");
                    }
                    else
                    {
                        sb.Append("                    if (!").Append(cType)
                          .Append(".TryParse(__dt_t, global::System.Globalization.NumberStyles.Integer, global::System.Globalization.CultureInfo.InvariantCulture, out var __dt_parsed)) goto __dt_bad;\n");
                    }
                }
                EmitDevToolsCompactAssignment(sb, prop, "__dt_parsed");
                break;
            }

            case EmittedDevToolsEditorKind.Float:
            {
                var cType = prop.CanonicalScalarType;
                if (cType == "float")
                {
                    var helper = prop.IsNullable ? "TryParseNullableSingle" : "TryParseSingle";
                    sb.Append("                    if (!global::WowUI.Core.DevToolsInspectionHelpers.").Append(helper)
                      .Append("(__dt_raw, out var __dt_parsed)) goto __dt_bad;\n");
                }
                else if (cType == "double")
                {
                    var helper = prop.IsNullable ? "TryParseNullableDouble" : "TryParseDouble";
                    sb.Append("                    if (!global::WowUI.Core.DevToolsInspectionHelpers.").Append(helper)
                      .Append("(__dt_raw, out var __dt_parsed)) goto __dt_bad;\n");
                }
                else
                {
                    AppendLf(sb, "                    var __dt_t = __dt_raw.Trim();");
                    if (prop.IsNullable)
                    {
                        sb.Append("                    ").Append(cType).Append("? __dt_parsed = null;\n");
                        sb.Append("                    if (!global::WowUI.Core.DevToolsInspectionHelpers.IsNullToken(__dt_t)) { if (!")
                          .Append(cType).Append(".TryParse(global::WowUI.Core.DevToolsInspectionHelpers.StripPxSuffix(__dt_t), global::System.Globalization.NumberStyles.Float, global::System.Globalization.CultureInfo.InvariantCulture, out var __dt_v)) goto __dt_bad; __dt_parsed = __dt_v; }\n");
                    }
                    else
                    {
                        sb.Append("                    if (!").Append(cType)
                          .Append(".TryParse(global::WowUI.Core.DevToolsInspectionHelpers.StripPxSuffix(__dt_t), global::System.Globalization.NumberStyles.Float, global::System.Globalization.CultureInfo.InvariantCulture, out var __dt_parsed)) goto __dt_bad;\n");
                    }
                }
                EmitDevToolsCompactAssignment(sb, prop, "__dt_parsed");
                break;
            }

            case EmittedDevToolsEditorKind.Color:
            {
                AppendLf(sb, "                    var __dt_t = __dt_raw.Trim();");
                if (prop.IsNullable)
                {
                    AppendLf(sb, "                    global::WowUI.Style.ColorRgba? __dt_parsed = null;");
                    AppendLf(sb, "                    if (!global::WowUI.Core.DevToolsInspectionHelpers.IsNullToken(__dt_t)) { if (!global::WowUI.Style.ColorRgba.TryParse(__dt_t, out var __dt_c)) goto __dt_bad; __dt_parsed = __dt_c; }");
                }
                else
                {
                    AppendLf(sb, "                    if (!global::WowUI.Style.ColorRgba.TryParse(__dt_t, out var __dt_parsed)) goto __dt_bad;");
                }
                EmitDevToolsCompactAssignment(sb, prop, "__dt_parsed");
                break;
            }

            case EmittedDevToolsEditorKind.Enum:
            {
                var eh = prop.EnumHelper!;
                AppendLf(sb, "                    var __dt_t = __dt_raw.Trim();");
                if (prop.IsNullable)
                {
                    sb.Append("                    ").Append(eh.EnumTypeExpr).Append("? __dt_parsed = null;\n");
                    sb.Append("                    if (!global::WowUI.Core.DevToolsInspectionHelpers.IsNullToken(__dt_t)) { if (!__dt_parse_enum_")
                      .Append(eh.Index).Append("(__dt_t, out var __dt_e)) goto __dt_bad; __dt_parsed = __dt_e; }\n");
                }
                else
                {
                    sb.Append("                    if (!__dt_parse_enum_").Append(eh.Index)
                      .Append("(__dt_t, out var __dt_parsed)) goto __dt_bad;\n");
                }
                EmitDevToolsCompactAssignment(sb, prop, "__dt_parsed");
                break;
            }
        }

        AppendLf(sb, "                }");
    }

    private static void EmitDevToolsCompactAssignment(StringBuilder sb, DevToolsInspectablePropSpec prop, string valueExpr)
    {
        if (prop.IsSignal)
        {
            sb.Append("                    __dt_sig.Value = ").Append(valueExpr).Append(";\n");
        }
        else
        {
            sb.Append("                    this.").Append(prop.CSharpMemberName).Append(" = ").Append(valueExpr).Append(";\n");
            AppendLf(sb, "                    __dt_notifyParam = true;");
        }
        AppendLf(sb, "                    goto __dt_ok;");
    }

    private static List<DevToolsInspectablePropSpec> CollectDevToolsInspectableProperties(
        WowUiDocument doc,
        WowUiEmitOptions options,
        HashSet<string> typeParamNames,
        Dictionary<string, DevToolsEnumHelperSpec> enumHelpersByTypeExpr,
        List<DevToolsEnumHelperSpec> enumHelpers)
    {
        var list = new List<DevToolsInspectablePropSpec>(doc.Params.Count + 4);
        var seenNames = new HashSet<string>(StringComparer.Ordinal);
        var docFilePath = string.IsNullOrEmpty(doc.FilePath) ? null : doc.FilePath;

        // 1. @param / @component(...) parameters
        for (var i = 0; i < doc.Params.Count; i++)
        {
            var p = doc.Params[i];
            if (string.IsNullOrWhiteSpace(p.PropertyName)) continue;

            var rawIdent = p.PropertyName.Trim();
            var displayName = rawIdent.StartsWith('@') ? rawIdent[1..] : rawIdent;
            if (displayName.Length == 0 || !seenNames.Add(displayName)) continue;

            var csMemberName = FormatDevToolsCSharpIdent(displayName);
            var displayType = CollapseNewlines(p.TypeName).Trim();
            var defaultVal = string.IsNullOrWhiteSpace(p.DefaultExpression)
                ? null
                : CollapseNewlines(p.DefaultExpression!).Trim();
            var sourceLine = !p.Span.IsEmpty && p.Span.StartLine > 0
                ? p.Span.StartLine
                : (p.Line > 0 ? p.Line : 0);

            ClassifyDevToolsType(
                displayType,
                options,
                typeParamNames,
                enumHelpersByTypeExpr,
                enumHelpers,
                out var editorKind,
                out var isNullable,
                out var canonicalScalarType,
                out var enumHelper);

            list.Add(new DevToolsInspectablePropSpec(
                displayName,
                csMemberName,
                displayType,
                "@param",
                isSignal: false,
                editorKind,
                isNullable,
                canonicalScalarType,
                enumHelper,
                defaultVal,
                docFilePath,
                sourceLine));
        }

        // 2. Top-level Signal<T> fields and auto-properties in doc.ScriptCode
        if (!string.IsNullOrWhiteSpace(doc.ScriptCode))
        {
            var scriptSignals = ExtractTopLevelScriptSignals(doc.ScriptCode, Math.Max(1, doc.ScriptStartLine));
            for (var i = 0; i < scriptSignals.Count; i++)
            {
                var sig = scriptSignals[i];
                var displayName = sig.Ident.StartsWith('@') ? sig.Ident[1..] : sig.Ident;
                if (displayName.Length == 0 || !seenNames.Add(displayName)) continue;

                var csMemberName = FormatDevToolsCSharpIdent(displayName);
                ClassifyDevToolsType(
                    sig.InnerType,
                    options,
                    typeParamNames,
                    enumHelpersByTypeExpr,
                    enumHelpers,
                    out var editorKind,
                    out var isNullable,
                    out var canonicalScalarType,
                    out var enumHelper);

                list.Add(new DevToolsInspectablePropSpec(
                    displayName,
                    csMemberName,
                    sig.DeclaredSignalType,
                    "Signal",
                    isSignal: true,
                    editorKind,
                    isNullable,
                    canonicalScalarType,
                    enumHelper,
                    defaultValue: null,
                    docFilePath,
                    sig.SourceLine));
            }
        }

        // 3. Optional public properties and Signal<T> members from partial C# code-behind (.wowui.cs)
        if (options.ExternalInspectableMembers is not null)
        {
            for (var i = 0; i < options.ExternalInspectableMembers.Count; i++)
            {
                var ext = options.ExternalInspectableMembers[i];
                if (ext is null || string.IsNullOrWhiteSpace(ext.Name)) continue;

                var rawIdent = ext.Name.Trim();
                var displayName = rawIdent.StartsWith('@') ? rawIdent[1..] : rawIdent;
                if (displayName.Length == 0 || !seenNames.Add(displayName)) continue;

                var csMemberName = FormatDevToolsCSharpIdent(displayName);
                var displayType = CollapseNewlines(ext.TypeName).Trim();
                var extFile = string.IsNullOrEmpty(ext.SourceFile) ? docFilePath : ext.SourceFile;

                if (ext.IsSignal && TryExtractDevToolsSignalInnerType(displayType, out var innerType))
                {
                    ClassifyDevToolsType(
                        innerType,
                        options,
                        typeParamNames,
                        enumHelpersByTypeExpr,
                        enumHelpers,
                        out var sigEditorKind,
                        out var sigIsNullable,
                        out var sigScalarType,
                        out var sigEnumHelper);

                    list.Add(new DevToolsInspectablePropSpec(
                        displayName,
                        csMemberName,
                        displayType,
                        "Signal",
                        isSignal: true,
                        sigEditorKind,
                        sigIsNullable,
                        sigScalarType,
                        sigEnumHelper,
                        defaultValue: null,
                        extFile,
                        ext.SourceLine));
                }
                else if (!ext.IsSignal)
                {
                    ClassifyDevToolsType(
                        displayType,
                        options,
                        typeParamNames,
                        enumHelpersByTypeExpr,
                        enumHelpers,
                        out var propEditorKind,
                        out var propIsNullable,
                        out var propScalarType,
                        out var propEnumHelper);

                    list.Add(new DevToolsInspectablePropSpec(
                        displayName,
                        csMemberName,
                        displayType,
                        "@param",
                        isSignal: false,
                        propEditorKind,
                        propIsNullable,
                        propScalarType,
                        propEnumHelper,
                        defaultValue: null,
                        extFile,
                        ext.SourceLine));
                }
            }
        }

        return list;
    }

    private static void ClassifyDevToolsType(
        string rawTypeName,
        WowUiEmitOptions options,
        HashSet<string> typeParamNames,
        Dictionary<string, DevToolsEnumHelperSpec> enumHelpersByTypeExpr,
        List<DevToolsEnumHelperSpec> enumHelpers,
        out EmittedDevToolsEditorKind editorKind,
        out bool isNullable,
        out string canonicalScalarType,
        out DevToolsEnumHelperSpec? enumHelper)
    {
        editorKind = EmittedDevToolsEditorKind.ReadOnly;
        isNullable = false;
        canonicalScalarType = string.Empty;
        enumHelper = null;

        var baseType = UnwrapNullableDevToolsType(rawTypeName, out isNullable);
        if (baseType.Length == 0)
        {
            return;
        }

        var withoutGlobal = baseType.StartsWith("global::", StringComparison.Ordinal)
            ? baseType["global::".Length..].TrimStart()
            : baseType;

        if (typeParamNames.Contains(withoutGlobal))
        {
            return;
        }

        var stripped = withoutGlobal;
        if (stripped.StartsWith("System.", StringComparison.Ordinal))
        {
            stripped = stripped["System.".Length..].TrimStart();
        }
        else if (stripped.StartsWith("WowUI.Style.", StringComparison.Ordinal))
        {
            stripped = stripped["WowUI.Style.".Length..].TrimStart();
        }

        switch (stripped)
        {
            case "bool":
            case "Boolean":
                editorKind = EmittedDevToolsEditorKind.Bool;
                canonicalScalarType = "bool";
                return;

            case "int":
            case "Int32":
                editorKind = EmittedDevToolsEditorKind.Integer;
                canonicalScalarType = "int";
                return;

            case "long":
            case "Int64":
                editorKind = EmittedDevToolsEditorKind.Integer;
                canonicalScalarType = "long";
                return;

            case "short":
            case "Int16":
                editorKind = EmittedDevToolsEditorKind.Integer;
                canonicalScalarType = "short";
                return;

            case "sbyte":
            case "SByte":
                editorKind = EmittedDevToolsEditorKind.Integer;
                canonicalScalarType = "sbyte";
                return;

            case "byte":
            case "Byte":
                editorKind = EmittedDevToolsEditorKind.Integer;
                canonicalScalarType = "byte";
                return;

            case "ushort":
            case "UInt16":
                editorKind = EmittedDevToolsEditorKind.Integer;
                canonicalScalarType = "ushort";
                return;

            case "uint":
            case "UInt32":
                editorKind = EmittedDevToolsEditorKind.Integer;
                canonicalScalarType = "uint";
                return;

            case "ulong":
            case "UInt64":
                editorKind = EmittedDevToolsEditorKind.Integer;
                canonicalScalarType = "ulong";
                return;

            case "float":
            case "Single":
                editorKind = EmittedDevToolsEditorKind.Float;
                canonicalScalarType = "float";
                return;

            case "double":
            case "Double":
                editorKind = EmittedDevToolsEditorKind.Float;
                canonicalScalarType = "double";
                return;

            case "decimal":
            case "Decimal":
                editorKind = EmittedDevToolsEditorKind.Float;
                canonicalScalarType = "decimal";
                return;

            case "string":
            case "String":
                editorKind = EmittedDevToolsEditorKind.String;
                canonicalScalarType = "string";
                return;

            case "ColorRgba":
                editorKind = EmittedDevToolsEditorKind.Color;
                canonicalScalarType = "global::WowUI.Style.ColorRgba";
                return;
        }

        if (options.KnownEnumTypes is null || HasGenericArrayOrTupleSyntax(withoutGlobal))
        {
            return;
        }

        var lastDot = withoutGlobal.LastIndexOf('.');
        var simpleName = lastDot >= 0 ? withoutGlobal[(lastDot + 1)..].Trim() : withoutGlobal;
        if (simpleName.Length == 0 || typeParamNames.Contains(simpleName))
        {
            return;
        }

        string? matchedKey = null;
        string[]? members = null;
        if (options.KnownEnumTypes.TryGetValue(withoutGlobal, out var fullMembers) && fullMembers is not null && fullMembers.Length > 0)
        {
            matchedKey = withoutGlobal;
            members = fullMembers;
        }
        else if (options.KnownEnumTypes.TryGetValue(simpleName, out var simpleMembers) && simpleMembers is not null && simpleMembers.Length > 0)
        {
            matchedKey = simpleName;
            members = simpleMembers;
        }

        if (members is null || matchedKey is null)
        {
            return;
        }

        var enumTypeExpr = baseType;
        if (options.KnownEnumQualifiedNames is not null)
        {
            if (options.KnownEnumQualifiedNames.TryGetValue(matchedKey, out var fq) && !string.IsNullOrWhiteSpace(fq))
            {
                enumTypeExpr = fq.Trim();
            }
            else if (options.KnownEnumQualifiedNames.TryGetValue(withoutGlobal, out fq) && !string.IsNullOrWhiteSpace(fq))
            {
                enumTypeExpr = fq.Trim();
            }
            else if (options.KnownEnumQualifiedNames.TryGetValue(simpleName, out fq) && !string.IsNullOrWhiteSpace(fq))
            {
                enumTypeExpr = fq.Trim();
            }
        }

        if (!enumHelpersByTypeExpr.TryGetValue(enumTypeExpr, out var helper))
        {
            helper = new DevToolsEnumHelperSpec(enumHelpers.Count, enumTypeExpr, members);
            enumHelpersByTypeExpr[enumTypeExpr] = helper;
            enumHelpers.Add(helper);
        }

        editorKind = EmittedDevToolsEditorKind.Enum;
        enumHelper = helper;
    }

    internal static string UnwrapNullableDevToolsType(string rawTypeName, out bool isNullable)
    {
        isNullable = false;
        if (string.IsNullOrWhiteSpace(rawTypeName))
        {
            return string.Empty;
        }

        var t = CollapseNewlines(rawTypeName).Trim();
        while (t.Length > 0 && t[^1] == '?')
        {
            isNullable = true;
            t = t[..^1].TrimEnd();
        }

        var probe = t;
        if (probe.StartsWith("global::", StringComparison.Ordinal))
        {
            probe = probe["global::".Length..].TrimStart();
        }
        if (probe.StartsWith("System.", StringComparison.Ordinal))
        {
            probe = probe["System.".Length..].TrimStart();
        }
        if (probe.StartsWith("Nullable<", StringComparison.Ordinal) &&
            probe.EndsWith('>') &&
            TryExtractSingleGenericArgument(probe, "Nullable<".Length - 1, out var nullableArg))
        {
            isNullable = true;
            t = nullableArg;
        }

        return t;
    }

    internal static bool TryExtractDevToolsSignalInnerType(string rawTypeName, out string innerType)
    {
        innerType = string.Empty;
        if (string.IsNullOrWhiteSpace(rawTypeName))
        {
            return false;
        }

        var t = CollapseNewlines(rawTypeName).Trim();
        while (t.Length > 0 && t[^1] == '?')
        {
            t = t[..^1].TrimEnd();
        }

        if (t.StartsWith("global::", StringComparison.Ordinal))
        {
            t = t["global::".Length..].TrimStart();
        }
        if (t.StartsWith("WowUI.Reactive.", StringComparison.Ordinal))
        {
            t = t["WowUI.Reactive.".Length..].TrimStart();
        }

        if (!t.StartsWith("Signal<", StringComparison.Ordinal) || !t.EndsWith('>'))
        {
            return false;
        }

        return TryExtractSingleGenericArgument(t, "Signal<".Length - 1, out innerType);
    }

    private static bool TryExtractSingleGenericArgument(string text, int openAngleIndex, out string argument)
    {
        argument = string.Empty;
        if (openAngleIndex < 0 || openAngleIndex >= text.Length || text[openAngleIndex] != '<')
        {
            return false;
        }

        var depth = 0;
        var parenDepth = 0;
        var bracketDepth = 0;
        for (var i = openAngleIndex; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '<') depth++;
            else if (c == '>')
            {
                depth--;
                if (depth == 0)
                {
                    if (i != text.Length - 1)
                    {
                        return false;
                    }
                    argument = text.Substring(openAngleIndex + 1, i - openAngleIndex - 1).Trim();
                    return argument.Length > 0;
                }
            }
            else if (c == '(') parenDepth++;
            else if (c == ')' && parenDepth > 0) parenDepth--;
            else if (c == '[') bracketDepth++;
            else if (c == ']' && bracketDepth > 0) bracketDepth--;
            else if (c == ',' && depth == 1 && parenDepth == 0 && bracketDepth == 0)
            {
                return false;
            }
        }

        return false;
    }

    private static bool HasGenericArrayOrTupleSyntax(string typeName)
    {
        for (var i = 0; i < typeName.Length; i++)
        {
            var c = typeName[i];
            if (c is '<' or '>' or '[' or ']' or '(' or ')' or ',' or '*')
            {
                return true;
            }
        }
        return false;
    }

    private static string FormatDevToolsCSharpIdent(string displayName)
        => IsCSharpKeyword(displayName) ? "@" + displayName : displayName;

    private readonly struct ExtractedScriptSignal(string ident, string declaredSignalType, string innerType, int sourceLine)
    {
        public string Ident { get; } = ident;
        public string DeclaredSignalType { get; } = declaredSignalType;
        public string InnerType { get; } = innerType;
        public int SourceLine { get; } = sourceLine;
    }

    private static List<ExtractedScriptSignal> ExtractTopLevelScriptSignals(string script, int scriptStartLine)
    {
        var results = new List<ExtractedScriptSignal>();
        var pos = 0;
        var len = script.Length;
        var headerTokens = new List<(string Text, int Offset)>(8);
        var savedFieldTypeTokens = new List<(string Text, int Offset)>(4);
        var headerHasParen = false;
        var skippingInitializer = false;

        while (pos < len)
        {
            SkipWhitespaceAndComments(script, ref pos);
            if (pos >= len) break;

            var c = script[pos];

            if (c == '\'')
            {
                WowUiLexer.SkipCSharpCharLiteral(script, ref pos, len);
                continue;
            }
            if (WowUiLexer.TrySkipCSharpStringLiteral(script, ref pos, len))
            {
                continue;
            }

            if (c == '[' && headerTokens.Count == 0 && !skippingInitializer)
            {
                SkipBalanced(script, ref pos, '[', ']');
                continue;
            }

            if (c == '{')
            {
                if (skippingInitializer)
                {
                    SkipBalanced(script, ref pos, '{', '}');
                    continue;
                }

                var braceStart = pos;
                SkipBalanced(script, ref pos, '{', '}');
                var braceEnd = pos;

                if (!headerHasParen && PropertyAccessorBlockContainsGet(script, braceStart, braceEnd))
                {
                    TryAddExtractedScriptSignal(headerTokens, script, scriptStartLine, results);
                }

                headerTokens.Clear();
                savedFieldTypeTokens.Clear();
                headerHasParen = false;

                SkipWhitespaceAndComments(script, ref pos);
                if (pos < len && script[pos] == '=')
                {
                    skippingInitializer = true;
                    pos += (pos + 1 < len && script[pos + 1] == '>') ? 2 : 1;
                }
                continue;
            }

            if (c == ';')
            {
                if (!skippingInitializer && !headerHasParen)
                {
                    TryAddExtractedScriptSignal(headerTokens, script, scriptStartLine, results);
                }
                headerTokens.Clear();
                savedFieldTypeTokens.Clear();
                headerHasParen = false;
                skippingInitializer = false;
                pos++;
                continue;
            }

            if (c == '=' && !skippingInitializer)
            {
                var isArrow = pos + 1 < len && script[pos + 1] == '>';
                savedFieldTypeTokens.Clear();
                if (!isArrow && !headerHasParen)
                {
                    TryAddExtractedScriptSignal(headerTokens, script, scriptStartLine, results);
                    if (headerTokens.Count >= 2)
                    {
                        for (var i = 0; i < headerTokens.Count - 1; i++)
                        {
                            savedFieldTypeTokens.Add(headerTokens[i]);
                        }
                    }
                }
                headerTokens.Clear();
                headerHasParen = false;
                skippingInitializer = true;
                pos += isArrow ? 2 : 1;
                continue;
            }

            if (skippingInitializer)
            {
                if (c == '(') SkipBalanced(script, ref pos, '(', ')');
                else if (c == '[') SkipBalanced(script, ref pos, '[', ']');
                else if (c == ',' && savedFieldTypeTokens.Count > 0)
                {
                    headerTokens.Clear();
                    for (var i = 0; i < savedFieldTypeTokens.Count; i++)
                    {
                        headerTokens.Add(savedFieldTypeTokens[i]);
                    }
                    skippingInitializer = false;
                    pos++;
                }
                else pos++;
                continue;
            }

            if (c == '(')
            {
                headerHasParen = true;
                SkipBalanced(script, ref pos, '(', ')');
                continue;
            }

            if (c == '<')
            {
                var start = pos;
                SkipBalanced(script, ref pos, '<', '>');
                var genericArg = script[start..pos];
                if (headerTokens.Count > 0)
                {
                    var last = headerTokens[^1];
                    headerTokens[^1] = (last.Text + genericArg, last.Offset);
                }
                continue;
            }

            if (c == '[')
            {
                var start = pos;
                SkipBalanced(script, ref pos, '[', ']');
                var bracket = script[start..pos];
                if (headerTokens.Count > 0)
                {
                    var last = headerTokens[^1];
                    headerTokens[^1] = (last.Text + bracket, last.Offset);
                }
                continue;
            }

            if (c is '.' or '?' or ':')
            {
                var tokenStr = (c == ':' && pos + 1 < len && script[pos + 1] == ':') ? "::" : c.ToString();
                pos += tokenStr.Length;
                if (headerTokens.Count > 0)
                {
                    var last = headerTokens[^1];
                    headerTokens[^1] = (last.Text + tokenStr, last.Offset);
                }
                continue;
            }

            if (char.IsLetter(c) || c == '_' || (c == '@' && pos + 1 < len && (char.IsLetter(script[pos + 1]) || script[pos + 1] == '_')))
            {
                var start = pos;
                if (script[pos] == '@') pos++;
                pos++;
                while (pos < len && (char.IsLetterOrDigit(script[pos]) || script[pos] == '_')) pos++;
                var ident = script[start..pos];
                if (headerTokens.Count > 0 &&
                    (headerTokens[^1].Text.EndsWith('.') ||
                     headerTokens[^1].Text.EndsWith("::", StringComparison.Ordinal)))
                {
                    var last = headerTokens[^1];
                    headerTokens[^1] = (last.Text + ident, last.Offset);
                }
                else
                {
                    headerTokens.Add((ident, start));
                }
                continue;
            }

            if (c == ',')
            {
                if (!headerHasParen)
                {
                    TryAddExtractedScriptSignal(headerTokens, script, scriptStartLine, results);
                    if (headerTokens.Count >= 2)
                    {
                        headerTokens.RemoveAt(headerTokens.Count - 1);
                    }
                }
                pos++;
                continue;
            }

            pos++;
        }

        return results;
    }

    private static bool PropertyAccessorBlockContainsGet(string script, int braceStart, int braceEnd)
    {
        if (braceEnd - braceStart < 5) return false;
        var pos = braceStart + 1;
        var limit = braceEnd - 1;
        while (pos < limit)
        {
            SkipWhitespaceAndComments(script, ref pos);
            if (pos >= limit) break;
            var c = script[pos];
            if (c == '[')
            {
                SkipBalanced(script, ref pos, '[', ']');
                continue;
            }
            if (c == '{')
            {
                SkipBalanced(script, ref pos, '{', '}');
                continue;
            }
            if (c == '\'')
            {
                WowUiLexer.SkipCSharpCharLiteral(script, ref pos, limit);
                continue;
            }
            if (WowUiLexer.TrySkipCSharpStringLiteral(script, ref pos, limit))
            {
                continue;
            }
            if (char.IsLetter(c) || c == '_')
            {
                var start = pos++;
                while (pos < limit && (char.IsLetterOrDigit(script[pos]) || script[pos] == '_')) pos++;
                var word = script[start..pos];
                if (string.Equals(word, "get", StringComparison.Ordinal))
                {
                    return true;
                }
                continue;
            }
            pos++;
        }
        return false;
    }

    private static void TryAddExtractedScriptSignal(
        List<(string Text, int Offset)> headerTokens,
        string script,
        int scriptStartLine,
        List<ExtractedScriptSignal> results)
    {
        if (headerTokens.Count < 2) return;

        var idx = 0;
        while (idx < headerTokens.Count && IsMemberModifier(headerTokens[idx].Text))
        {
            var mod = headerTokens[idx].Text;
            if (!IsAllowedInstanceSignalModifier(mod))
            {
                return;
            }
            idx++;
        }

        if (headerTokens.Count - idx != 2)
        {
            return;
        }

        var typeToken = headerTokens[idx].Text;
        var identToken = headerTokens[idx + 1].Text;
        var identOffset = headerTokens[idx + 1].Offset;

        var plainIdent = identToken.StartsWith('@') ? identToken[1..] : identToken;
        if (!IsSimpleIdent(plainIdent))
        {
            return;
        }
        if (!identToken.StartsWith('@') && IsCSharpKeyword(identToken))
        {
            return;
        }

        if (!TryExtractDevToolsSignalInnerType(typeToken, out var innerType))
        {
            return;
        }

        var line = scriptStartLine + CountLineBreaksBefore(script, identOffset);
        results.Add(new ExtractedScriptSignal(identToken, CollapseNewlines(typeToken).Trim(), innerType, line));
    }

    private static bool IsAllowedInstanceSignalModifier(string mod) => mod switch
    {
        "public" or "private" or "protected" or "internal" or "readonly" or "required" or "new" => true,
        _ => false
    };

    private static int CountLineBreaksBefore(string text, int offset)
    {
        var end = Math.Min(offset, text.Length);
        var lines = 0;
        for (var i = 0; i < end; i++)
        {
            if (text[i] == '\r')
            {
                lines++;
                if (i + 1 < end && text[i + 1] == '\n')
                {
                    i++;
                }
            }
            else if (text[i] == '\n')
            {
                lines++;
            }
        }
        return lines;
    }
}
