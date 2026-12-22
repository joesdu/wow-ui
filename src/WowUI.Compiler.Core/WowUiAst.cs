using System;
using System.Collections.Generic;

namespace WowUI.Compiler.Core;

/// <summary>Severity level of a WowUI compiler or language-service diagnostic.</summary>
public enum WowDiagnosticSeverity
{
    Info = 1,
    Warning = 2,
    Error = 3
}

/// <summary>Top-level syntax form of a <c>.wowui</c> single-file component.</summary>
public enum WowComponentSyntaxKind
{
    /// <summary>Legacy three-section syntax (<c>&lt;script&gt;</c>, <c>&lt;template&gt;</c>, <c>&lt;style&gt;</c>).</summary>
    LegacyThreeSection = 0,

    /// <summary>C+D <c>@component Name(...) { ... return (...); }</c> declaration syntax.</summary>
    ComponentDeclaration = 1
}

/// <summary>Classification of a top-level <c>@import</c> directive target.</summary>
public enum WowImportKind
{
    /// <summary>Legacy unquoted C# namespace or type alias import.</summary>
    NamespaceOrType = 0,

    /// <summary>Quoted relative path import pointing to a <c>.wowui</c> component file.</summary>
    ComponentFile = 1,

    /// <summary>Quoted relative path import pointing to a <c>.css</c> or <c>.less</c> stylesheet file.</summary>
    StyleFile = 2,

    /// <summary>Quoted import with an unsupported file extension, invalid alias, or remote URI.</summary>
    UnsupportedFile = 3,

    /// <summary>Quoted relative path import pointing to a <c>.svg</c> vector asset file.</summary>
    SvgFile = 4
}

/// <summary>Origin kind of a compiled stylesheet attached to a component.</summary>
public enum WowStyleSourceKind
{
    /// <summary>Inline <c>&lt;style&gt;</c> block inside the <c>.wowui</c> file.</summary>
    Inline = 0,

    /// <summary>External <c>.css</c> or <c>.less</c> stylesheet imported via top-level <c>@import</c>.</summary>
    External = 1
}

/// <summary>Positioned diagnostic produced by lexing, parsing, LESS compilation, or semantic validation.</summary>
public sealed class WowDiagnostic
{
    public string Code { get; }
    public string Message { get; }
    public WowDiagnosticSeverity Severity { get; }
    public int Line { get; }          // 1-based start line
    public int Column { get; }        // 1-based start column
    public int Length { get; }        // UTF-16 character length
    public int StartOffset { get; }   // 0-based UTF-16 offset in original source
    public int EndLine { get; }       // 1-based end line
    public int EndColumn { get; }     // 1-based end column (exclusive)
    public WowSourceSpan Span { get; }

    /// <summary>Optional originating file path when the diagnostic comes from an imported external file.</summary>
    public string? FilePath { get; }

    public WowDiagnostic(string code, string message, WowDiagnosticSeverity severity, WowSourceSpan span, string? filePath = null)
    {
        Code = code;
        Message = message;
        Severity = severity;
        Span = span;
        FilePath = filePath;
        StartOffset = span.StartOffset;
        Length = span.Length;
        Line = span.StartLine;
        Column = span.StartColumn;
        EndLine = span.EndLine;
        EndColumn = span.EndColumn;
    }

    public WowDiagnostic(string code, string message, WowDiagnosticSeverity severity, int line, int column, int length = 1, string? filePath = null)
        : this(
            code,
            message,
            severity,
            new WowSourceSpan(
                startOffset: 0,
                length: Math.Max(0, length),
                startLine: Math.Max(1, line),
                startColumn: Math.Max(1, column),
                endLine: Math.Max(1, line),
                endColumn: Math.Max(1, column) + Math.Max(0, length)),
            filePath)
    {
    }

    /// <summary>Returns a diagnostic identical to this instance tagged with <paramref name="filePath"/>.</summary>
    public WowDiagnostic WithFilePath(string? filePath)
    {
        if (string.Equals(FilePath, filePath, StringComparison.Ordinal))
        {
            return this;
        }
        return new WowDiagnostic(Code, Message, Severity, Span, filePath);
    }
}

/// <summary>Structured representation of a top-level <c>@using</c> directive.</summary>
public sealed class WowUsingDirective
{
    /// <summary>Normalized C# using specification without leading <c>@using</c> or trailing semicolon.</summary>
    public string RawText { get; }

    /// <summary>Optional alias identifier for <c>@using Alias = Target;</c>.</summary>
    public string? Alias { get; }

    /// <summary>Namespace or qualified type target of the directive.</summary>
    public string Target { get; }

    /// <summary>True when this directive declares a C# using alias.</summary>
    public bool IsAlias { get; }

    /// <summary>True when this directive uses the <c>static</c> modifier.</summary>
    public bool IsStatic { get; }

    /// <summary>1-based line number of the directive.</summary>
    public int Line { get; }

    /// <summary>Full source span of the directive.</summary>
    public WowSourceSpan Span { get; }

    /// <summary>Source span of the alias identifier when <see cref="IsAlias"/> is true.</summary>
    public WowSourceSpan AliasSpan { get; }

    /// <summary>Source span of the target namespace or type.</summary>
    public WowSourceSpan TargetSpan { get; }

    public WowUsingDirective(
        string rawText,
        string? alias,
        string target,
        bool isAlias,
        bool isStatic,
        int line,
        WowSourceSpan span = default,
        WowSourceSpan aliasSpan = default,
        WowSourceSpan targetSpan = default)
    {
        RawText = rawText;
        Alias = alias;
        Target = target;
        IsAlias = isAlias;
        IsStatic = isStatic;
        Line = line;
        Span = span;
        AliasSpan = aliasSpan;
        TargetSpan = targetSpan;
    }
}

/// <summary>Parsed top-level <c>@import</c> directive covering legacy namespace/type imports and quoted component/style file imports.</summary>
public sealed class WowImportDirective
{
    public string? Alias { get; }
    public string Target { get; }
    public int Line { get; }
    public WowSourceSpan Span { get; }
    public WowSourceSpan TargetSpan { get; }
    public bool IsAlias => !string.IsNullOrEmpty(Alias);

    /// <summary>Classification of the import target.</summary>
    public WowImportKind Kind { get; }

    /// <summary>True when this directive imports a quoted file path rather than a legacy C# namespace or type.</summary>
    public bool IsPathImport => Kind != WowImportKind.NamespaceOrType;

    /// <summary>Stylesheet language (<c>"css"</c> or <c>"less"</c>) when <see cref="Kind"/> is <see cref="WowImportKind.StyleFile"/>.</summary>
    public string? StyleLang { get; }

    /// <summary>Source span of the alias identifier when <see cref="IsAlias"/> is true.</summary>
    public WowSourceSpan AliasSpan { get; }

    public WowImportDirective(
        string? alias,
        string target,
        int line,
        WowSourceSpan span = default,
        WowSourceSpan targetSpan = default,
        WowImportKind kind = WowImportKind.NamespaceOrType,
        string? styleLang = null,
        WowSourceSpan aliasSpan = default)
    {
        Alias = alias;
        Target = target;
        Line = line;
        Span = span;
        TargetSpan = targetSpan;
        Kind = kind;
        StyleLang = styleLang;
        AliasSpan = aliasSpan;
    }
}

/// <summary>Parsed <c>@typeparam T [where T : ...]</c> generic type parameter directive.</summary>
public sealed class WowTypeParamDirective
{
    public string Name { get; }
    public string? ConstraintClause { get; }
    public int Line { get; }
    public WowSourceSpan Span { get; }

    public WowTypeParamDirective(string name, string? constraintClause, int line, WowSourceSpan span = default)
    {
        Name = name;
        ConstraintClause = constraintClause;
        Line = line;
        Span = span;
    }
}

/// <summary>Parsed <c>@param Type Name [= default]</c> or <c>@component Name(Type Param [= default])</c> parameter declaration.</summary>
public sealed class WowParamDirective
{
    public string TypeName { get; }
    public string PropertyName { get; }
    public string? DefaultExpression { get; }
    public int Line { get; }
    public WowSourceSpan DefaultExpressionSpan { get; }
    public WowSourceSpan Span { get; }

    /// <summary>Exact source span of <see cref="PropertyName"/>.</summary>
    public WowSourceSpan NameSpan { get; }

    /// <summary>Exact source span of <see cref="TypeName"/>.</summary>
    public WowSourceSpan TypeSpan { get; }

    public WowParamDirective(
        string typeName,
        string propertyName,
        string? defaultExpression,
        int line,
        WowSourceSpan defaultExpressionSpan = default,
        WowSourceSpan span = default,
        WowSourceSpan nameSpan = default,
        WowSourceSpan typeSpan = default)
    {
        TypeName = typeName;
        PropertyName = propertyName;
        DefaultExpression = defaultExpression;
        Line = line;
        DefaultExpressionSpan = defaultExpressionSpan;
        Span = span;
        NameSpan = nameSpan;
        TypeSpan = typeSpan;
    }
}

/// <summary>Discriminator for template AST nodes.</summary>
public enum WowTemplateNodeKind
{
    Element = 0,
    Text = 1,
    Interpolation = 2,
    If = 3,
    For = 4,
    Switch = 5,
    Slot = 6
}

/// <summary>Semantic classification of a template element attribute.</summary>
public enum WowAttributeKind
{
    Static = 0,
    Expression = 1,
    BooleanShorthand = 2,
    ClassBinding = 3,
    Bind = 4,
    StyleBinding = 5,
    Event = 6,
    Ref = 7,
    Command = 8,
    SlotTarget = 9,
    StateBinding = 10
}

/// <summary>Positioned attribute node on a template element or component tag.</summary>
public sealed class WowTemplateAttributeNode
{
    public string Name { get; }
    public WowSourceSpan NameSpan { get; }
    public string Value { get; }
    public WowSourceSpan ValueSpan { get; }
    public WowSourceSpan Span { get; }
    public WowAttributeKind Kind { get; }
    public bool IsExpression { get; }
    public bool IsBooleanShorthand { get; }
    public string? BindingTarget { get; }

    public WowTemplateAttributeNode(
        string name,
        WowSourceSpan nameSpan,
        string value,
        WowSourceSpan valueSpan,
        WowSourceSpan span,
        WowAttributeKind kind,
        bool isExpression,
        bool isBooleanShorthand,
        string? bindingTarget = null)
    {
        Name = name;
        NameSpan = nameSpan;
        Value = value;
        ValueSpan = valueSpan;
        Span = span;
        Kind = kind;
        IsExpression = isExpression;
        IsBooleanShorthand = isBooleanShorthand;
        BindingTarget = bindingTarget;
    }
}

/// <summary>Base type for all positioned template AST nodes.</summary>
public abstract class WowTemplateNode
{
    public abstract WowTemplateNodeKind Kind { get; }
    public WowSourceSpan Span { get; protected set; }
    public int Line => Span.StartLine;

    protected WowTemplateNode(WowSourceSpan span)
    {
        Span = span;
    }
}

/// <summary>Literal text run inside a template element or control-flow body.</summary>
public sealed class WowTemplateTextNode : WowTemplateNode
{
    public override WowTemplateNodeKind Kind => WowTemplateNodeKind.Text;
    public string Text { get; }
    public string RawText { get; }

    public WowTemplateTextNode(string text, string rawText, WowSourceSpan span)
        : base(span)
    {
        Text = text;
        RawText = rawText;
    }
}

/// <summary>Embedded C# interpolation expression <c>{expr}</c> inside template content.</summary>
public sealed class WowTemplateInterpolationNode : WowTemplateNode
{
    public override WowTemplateNodeKind Kind => WowTemplateNodeKind.Interpolation;
    public string Expression { get; }
    public WowSourceSpan ExpressionSpan { get; }

    public WowTemplateInterpolationNode(string expression, WowSourceSpan expressionSpan, WowSourceSpan fullSpan)
        : base(fullSpan)
    {
        Expression = expression;
        ExpressionSpan = expressionSpan;
    }
}

/// <summary>Template element (lowercase intrinsic host element or PascalCase custom component).</summary>
public sealed class WowTemplateElement : WowTemplateNode
{
    public override WowTemplateNodeKind Kind => WowTemplateNodeKind.Element;
    public string Tag { get; }
    public Dictionary<string, string> Attributes { get; } = new Dictionary<string, string>(StringComparer.Ordinal);
    public Dictionary<string, WowSourceSpan> AttributeValueSpans { get; } = new Dictionary<string, WowSourceSpan>(StringComparer.Ordinal);
    public List<WowTemplateAttributeNode> AttributeNodes { get; } = new List<WowTemplateAttributeNode>();
    public List<WowTemplateElement> Children { get; } = new List<WowTemplateElement>();
    public List<WowTemplateNode> ChildNodes { get; } = new List<WowTemplateNode>();
    public string? TextContent { get; set; }
    public WowSourceSpan TextExpressionSpan { get; set; }
    public WowSourceSpan TagSpan { get; }
    public WowSourceSpan CloseTagSpan { get; set; }
    public bool IsSelfClosing { get; set; }
    public bool IsCustomComponent { get; }
    public bool IsSlotOutlet { get; }
    public new int Line { get; }

    public WowTemplateElement(string tag, int line, WowSourceSpan tagSpan = default)
        : base(tagSpan)
    {
        Tag = tag;
        Line = line;
        TagSpan = tagSpan;
        IsCustomComponent = IsPascalCaseComponentTag(tag);
        IsSlotOutlet = string.Equals(tag, "slot", StringComparison.Ordinal);
    }

    internal void UpdateFullSpan(WowSourceSpan closeSpan)
    {
        CloseTagSpan = closeSpan;
        if (!TagSpan.IsEmpty && !closeSpan.IsEmpty && closeSpan.EndOffset >= TagSpan.StartOffset)
        {
            Span = new WowSourceSpan(
                TagSpan.StartOffset,
                closeSpan.EndOffset - TagSpan.StartOffset,
                TagSpan.StartLine,
                TagSpan.StartColumn,
                closeSpan.EndLine,
                closeSpan.EndColumn);
        }
    }

    /// <summary>
    /// Returns true when <paramref name="tag"/> follows React/WowUI custom component naming (PascalCase simple name
    /// or namespace-qualified PascalCase type such as <c>Button</c>, <c>Card</c>, or <c>MyNs.Badge</c>).
    /// </summary>
    public static bool IsPascalCaseComponentTag(string tag)
    {
        if (string.IsNullOrEmpty(tag)) return false;
        var lastDot = tag.LastIndexOf('.');
        var startIdx = lastDot >= 0 ? lastDot + 1 : 0;
        if (startIdx >= tag.Length) return false;
        var first = tag[startIdx];
        return first >= 'A' && first <= 'Z';
    }
}

/// <summary>Slot outlet node representing <c>&lt;slot /&gt;</c> or <c>&lt;slot name="header"&gt;fallback&lt;/slot&gt;</c>.</summary>
public sealed class WowSlotNode : WowTemplateNode
{
    public override WowTemplateNodeKind Kind => WowTemplateNodeKind.Slot;
    public string? Name { get; }
    public WowSourceSpan NameSpan { get; }
    public WowSourceSpan TagSpan { get; }
    public List<WowTemplateNode> FallbackChildren { get; } = new List<WowTemplateNode>();

    public WowSlotNode(string? name, WowSourceSpan nameSpan, WowSourceSpan tagSpan, WowSourceSpan fullSpan = default)
        : base(fullSpan.IsEmpty ? tagSpan : fullSpan)
    {
        Name = name;
        NameSpan = nameSpan;
        TagSpan = tagSpan;
    }

    internal void SetSpan(WowSourceSpan fullSpan) => Span = fullSpan;
}

/// <summary>Single branch (<c>@if</c>, <c>@else if</c>, or <c>@else</c>) inside a <see cref="WowIfNode"/>.</summary>
public sealed class WowIfBranch
{
    public string? Condition { get; }
    public WowSourceSpan ConditionSpan { get; }
    public WowSourceSpan KeywordSpan { get; }
    public List<WowTemplateNode> Body { get; } = new List<WowTemplateNode>();
    public bool IsElse => Condition is null;

    public WowIfBranch(string? condition, WowSourceSpan conditionSpan, WowSourceSpan keywordSpan)
    {
        Condition = condition;
        ConditionSpan = conditionSpan;
        KeywordSpan = keywordSpan;
    }
}

/// <summary>Conditional control-flow node (<c>@if / @else if / @else</c>).</summary>
public sealed class WowIfNode : WowTemplateNode
{
    public override WowTemplateNodeKind Kind => WowTemplateNodeKind.If;
    public List<WowIfBranch> Branches { get; } = new List<WowIfBranch>();

    public WowIfNode(WowSourceSpan span)
        : base(span)
    {
    }

    internal void SetSpan(WowSourceSpan fullSpan) => Span = fullSpan;
}

/// <summary>Keyed list iteration control-flow node (<c>@for (var item in source; key: expr) { ... }</c>).</summary>
public sealed class WowForNode : WowTemplateNode
{
    public override WowTemplateNodeKind Kind => WowTemplateNodeKind.For;
    public string? ItemType { get; }
    public string ItemVariable { get; }
    public WowSourceSpan ItemVariableSpan { get; }
    public string SourceExpression { get; }
    public WowSourceSpan SourceSpan { get; }
    public string? KeyExpression { get; }
    public WowSourceSpan KeySpan { get; }
    public string? IndexVariable { get; }
    public WowSourceSpan IndexVariableSpan { get; }
    public List<WowTemplateNode> Body { get; } = new List<WowTemplateNode>();

    public WowForNode(
        string? itemType,
        string itemVariable,
        WowSourceSpan itemVariableSpan,
        string sourceExpression,
        WowSourceSpan sourceSpan,
        string? keyExpression,
        WowSourceSpan keySpan,
        string? indexVariable,
        WowSourceSpan indexVariableSpan,
        WowSourceSpan fullSpan)
        : base(fullSpan)
    {
        ItemType = itemType;
        ItemVariable = itemVariable;
        ItemVariableSpan = itemVariableSpan;
        SourceExpression = sourceExpression;
        SourceSpan = sourceSpan;
        KeyExpression = keyExpression;
        KeySpan = keySpan;
        IndexVariable = indexVariable;
        IndexVariableSpan = indexVariableSpan;
    }

    internal void SetSpan(WowSourceSpan fullSpan) => Span = fullSpan;
}

/// <summary>Single <c>@case expr:</c> or <c>@default:</c> arm inside a <see cref="WowSwitchNode"/>.</summary>
public sealed class WowSwitchCase
{
    public bool IsDefault { get; }
    public string? CaseExpression { get; }
    public WowSourceSpan CaseExpressionSpan { get; }
    public WowSourceSpan KeywordSpan { get; }
    public List<WowTemplateNode> Body { get; } = new List<WowTemplateNode>();

    public WowSwitchCase(bool isDefault, string? caseExpression, WowSourceSpan caseExpressionSpan, WowSourceSpan keywordSpan)
    {
        IsDefault = isDefault;
        CaseExpression = caseExpression;
        CaseExpressionSpan = caseExpressionSpan;
        KeywordSpan = keywordSpan;
    }
}

/// <summary>Multi-way switch control-flow node (<c>@switch (expr) { @case v: ... @default: ... }</c>).</summary>
public sealed class WowSwitchNode : WowTemplateNode
{
    public override WowTemplateNodeKind Kind => WowTemplateNodeKind.Switch;
    public string Expression { get; }
    public WowSourceSpan ExpressionSpan { get; }
    public List<WowSwitchCase> Cases { get; } = new List<WowSwitchCase>();

    public WowSwitchNode(string expression, WowSourceSpan expressionSpan, WowSourceSpan span)
        : base(span)
    {
        Expression = expression;
        ExpressionSpan = expressionSpan;
    }

    internal void SetSpan(WowSourceSpan fullSpan) => Span = fullSpan;
}

/// <summary>Compiled CSS property declaration with exact source span.</summary>
public sealed class WowCssDeclaration
{
    public string Property { get; }
    public string RawValue { get; }
    public int Line { get; }
    public WowSourceSpan ValueSpan { get; }
    public WowSourceSpan PropertySpan { get; }
    public bool IsImportant { get; }

    public WowCssDeclaration(
        string property,
        string rawValue,
        int line,
        WowSourceSpan valueSpan = default,
        WowSourceSpan propertySpan = default,
        bool isImportant = false)
    {
        Property = property;
        RawValue = rawValue;
        Line = line;
        ValueSpan = valueSpan;
        PropertySpan = propertySpan;
        IsImportant = isImportant;
    }
}

/// <summary>Single keyframe stop inside a CSS <c>@keyframes</c> rule (e.g. <c>from</c>, <c>50%</c>, <c>to</c>).</summary>
public sealed class WowCssKeyframeStop
{
    /// <summary>Normalized stop offset in <c>[0, 1]</c>.</summary>
    public float Offset { get; }
    public List<WowCssDeclaration> Declarations { get; } = new List<WowCssDeclaration>();
    public WowSourceSpan Span { get; }

    public WowCssKeyframeStop(float offset, WowSourceSpan span = default)
    {
        Offset = offset;
        Span = span;
    }
}

/// <summary>Compiled CSS <c>@keyframes &lt;name&gt; { ... }</c> definition.</summary>
public sealed class WowCssKeyframesRule
{
    public string Name { get; }
    public List<WowCssKeyframeStop> Stops { get; } = new List<WowCssKeyframeStop>();
    public int Line { get; }
    public WowSourceSpan Span { get; }
    public string? SourceFilePath { get; set; }

    public WowCssKeyframesRule(string name, int line, WowSourceSpan span = default, string? sourceFilePath = null)
    {
        Name = name;
        Line = line;
        Span = span;
        SourceFilePath = sourceFilePath;
    }
}

/// <summary>Compiled flat CSS rule ready for code emission or hot-reload style evaluation.</summary>
public sealed class WowCssRule
{
    public string Selector { get; }
    public List<WowCssDeclaration> Declarations { get; } = new List<WowCssDeclaration>();
    public int Line { get; }
    public WowSourceSpan SelectorSpan { get; }

    /// <summary>Originating stylesheet file path (external <c>.css</c>/<c>.less</c> or owning <c>.wowui</c>).</summary>
    public string? SourceFilePath { get; set; }

    /// <summary>Zero-based cascade order of the owning <see cref="WowStyleSource"/> within the component.</summary>
    public int StyleSourceOrder { get; set; }

    /// <summary>Optional CSS <c>@media</c> query condition gating this rule (null when unconditional).</summary>
    public string? MediaQuery { get; set; }

    public WowCssRule(
        string selector,
        int line,
        WowSourceSpan selectorSpan = default,
        string? sourceFilePath = null,
        int styleSourceOrder = 0,
        string? mediaQuery = null)
    {
        Selector = selector;
        Line = line;
        SelectorSpan = selectorSpan;
        SourceFilePath = sourceFilePath;
        StyleSourceOrder = styleSourceOrder;
        MediaQuery = mediaQuery;
    }
}

/// <summary>Single ordered stylesheet source (external <c>@import</c> or inline <c>&lt;style&gt;</c>) attached to a component.</summary>
public sealed class WowStyleSource
{
    /// <summary>Whether this stylesheet originated from an inline <c>&lt;style&gt;</c> block or an external <c>@import</c>.</summary>
    public WowStyleSourceKind Kind { get; }

    /// <summary>Resolved file path of the stylesheet (or owning <c>.wowui</c> file for inline blocks).</summary>
    public string FilePath { get; }

    /// <summary>Original relative import path written in <c>@import "..."</c>, or <c>null</c> for inline styles.</summary>
    public string? ImportPath { get; }

    /// <summary>Stylesheet language (<c>"css"</c> or <c>"less"</c>).</summary>
    public string Lang { get; }

    /// <summary>Whether rules from this source are scoped to the component.</summary>
    public bool Scoped { get; }

    /// <summary>Effective design token type name used when evaluating <c>{token.*}</c> expressions in this source.</summary>
    public string? TokenType { get; }

    /// <summary>Raw source text of the stylesheet.</summary>
    public string RawText { get; }

    /// <summary>1-based starting line of <see cref="RawText"/> in <see cref="FilePath"/>.</summary>
    public int StartLine { get; }

    /// <summary>UTF-16 source span of <see cref="RawText"/> in <see cref="FilePath"/>.</summary>
    public WowSourceSpan Span { get; }

    /// <summary>Compiled CSS rules produced from this source.</summary>
    public List<WowCssRule> Rules { get; } = new List<WowCssRule>();

    /// <summary>Compiled CSS <c>@keyframes</c> definitions produced from this source.</summary>
    public List<WowCssKeyframesRule> Keyframes { get; } = new List<WowCssKeyframesRule>();

    /// <summary>Zero-based cascade order of this stylesheet source (external imports 0..k-1, inline block last).</summary>
    public int Order { get; }

    public WowStyleSource(
        WowStyleSourceKind kind,
        string filePath,
        string? importPath,
        string lang,
        bool scoped,
        string? tokenType,
        string rawText,
        int startLine,
        WowSourceSpan span,
        int order,
        IEnumerable<WowCssRule>? rules = null)
    {
        Kind = kind;
        FilePath = filePath ?? string.Empty;
        ImportPath = importPath;
        Lang = string.IsNullOrWhiteSpace(lang) ? "css" : lang;
        Scoped = scoped;
        TokenType = tokenType;
        RawText = rawText ?? string.Empty;
        StartLine = Math.Max(1, startLine);
        Span = span;
        Order = order;
        if (rules != null)
        {
            foreach (var r in rules)
            {
                Rules.Add(r);
            }
        }
    }
}

/// <summary>Root AST document representing a parsed <c>.wowui</c> single-file component.</summary>
public sealed class WowUiDocument
{
    public string FilePath { get; }
    public string ComponentName { get; set; }
    public int SourceLength { get; set; }
    public string Namespace { get; set; } = "WowUI.Generated";
    public WowSourceSpan NamespaceSpan { get; set; }

    /// <summary>Top-level syntax form of this component file.</summary>
    public WowComponentSyntaxKind SyntaxKind { get; set; } = WowComponentSyntaxKind.LegacyThreeSection;

    /// <summary>True when <see cref="ComponentName"/> was explicitly declared via <c>@component Name</c>.</summary>
    public bool HasExplicitComponentName { get; set; }

    /// <summary>Exact source span of the exported component name in a <c>@component</c> declaration.</summary>
    public WowSourceSpan ComponentNameSpan { get; set; }

    /// <summary>Source span covering the <c>@component</c> header up to the opening brace.</summary>
    public WowSourceSpan ComponentHeaderSpan { get; set; }

    /// <summary>Source span covering the <c>@component</c> body block <c>{ ... }</c>.</summary>
    public WowSourceSpan ComponentBodySpan { get; set; }

    /// <summary>Source span covering the top-level <c>return (...)</c> view expression inside <c>@component</c>.</summary>
    public WowSourceSpan ReturnSpan { get; set; }

    /// <summary>True when the component declaration header or parameter list had syntax errors.</summary>
    public bool HasHeaderErrors { get; set; }

    public string? BaseType { get; set; }
    public WowSourceSpan BaseTypeSpan { get; set; }
    public string? StyleKeyName { get; set; }
    public List<WowTypeParamDirective> TypeParams { get; } = new List<WowTypeParamDirective>();
    public bool CodeBehindHooks { get; set; }
    public List<string> Usings { get; } = new List<string>();

    /// <summary>Structured <c>@using</c> directives kept in sync with <see cref="Usings"/>.</summary>
    public List<WowUsingDirective> UsingDirectives { get; } = new List<WowUsingDirective>();

    public List<WowImportDirective> Imports { get; } = new List<WowImportDirective>();
    public List<WowParamDirective> Params { get; } = new List<WowParamDirective>();
    public string ScriptCode { get; set; } = string.Empty;
    public int ScriptStartLine { get; set; } = 1;
    public WowSourceSpan ScriptSpan { get; set; }
    public string TemplateRaw { get; set; } = string.Empty;
    public int TemplateStartLine { get; set; } = 1;
    public WowSourceSpan TemplateSpan { get; set; }
    public WowTemplateElement? TemplateRoot { get; set; }
    public List<WowTemplateNode> TemplateRootNodes { get; } = new List<WowTemplateNode>();
    public string StyleRaw { get; set; } = string.Empty;
    public int StyleStartLine { get; set; } = 1;
    public WowSourceSpan StyleSpan { get; set; }
    public string? StyleTokenType { get; set; }
    public string StyleLang { get; set; } = "css";
    public bool StyleScoped { get; set; } = true;

    /// <summary>Ordered stylesheet sources (external <c>.css</c>/<c>.less</c> imports in declaration order, followed by inline <c>&lt;style&gt;</c>).</summary>
    public List<WowStyleSource> StyleSources { get; } = new List<WowStyleSource>();

    public List<WowCssRule> CssRules { get; } = new List<WowCssRule>();
    public List<WowCssKeyframesRule> Keyframes { get; } = new List<WowCssKeyframesRule>();
    public List<WowDiagnostic> Diagnostics { get; } = new List<WowDiagnostic>();

    public WowUiDocument(string filePath, string componentName)
    {
        FilePath = filePath;
        ComponentName = componentName;
    }
}

/// <summary>
/// Lightweight component header summary extracted without full LESS compilation,
/// used by incremental Roslyn project export indexing and the language server.
/// </summary>
public sealed class WowUiComponentHeaderSummary
{
    public string FilePath { get; }
    public string Namespace { get; }
    public string ComponentName { get; }
    public bool HasExplicitComponentName { get; }
    public WowComponentSyntaxKind SyntaxKind { get; }
    public bool HasHeaderErrors { get; }
    public string? BaseType { get; }
    public string? StyleKeyName { get; }
    public string StyleTokenType { get; }
    public bool StyleScoped { get; }
    public IReadOnlyList<WowTypeParamDirective> TypeParams { get; }
    public IReadOnlyList<WowParamDirective> Params { get; }
    public IReadOnlyList<WowImportDirective> Imports { get; }
    public IReadOnlyList<WowUsingDirective> UsingDirectives { get; }
    public IReadOnlyList<string> DeclaredSlotNames { get; }
    public bool HasDefaultSlot { get; }

    public WowUiComponentHeaderSummary(
        string filePath,
        string @namespace,
        string componentName,
        bool hasExplicitComponentName,
        WowComponentSyntaxKind syntaxKind,
        bool hasHeaderErrors,
        string? baseType,
        string? styleKeyName,
        string styleTokenType,
        bool styleScoped,
        IReadOnlyList<WowTypeParamDirective> typeParams,
        IReadOnlyList<WowParamDirective> @params,
        IReadOnlyList<WowImportDirective> imports,
        IReadOnlyList<WowUsingDirective> usingDirectives,
        IReadOnlyList<string> declaredSlotNames,
        bool hasDefaultSlot)
    {
        FilePath = filePath ?? string.Empty;
        Namespace = string.IsNullOrWhiteSpace(@namespace) ? "WowUI.Generated" : @namespace;
        ComponentName = componentName ?? string.Empty;
        HasExplicitComponentName = hasExplicitComponentName;
        SyntaxKind = syntaxKind;
        HasHeaderErrors = hasHeaderErrors;
        BaseType = baseType;
        StyleKeyName = styleKeyName;
        StyleTokenType = string.IsNullOrWhiteSpace(styleTokenType) ? "AliasToken" : styleTokenType;
        StyleScoped = styleScoped;
        TypeParams = typeParams ?? Array.Empty<WowTypeParamDirective>();
        Params = @params ?? Array.Empty<WowParamDirective>();
        Imports = imports ?? Array.Empty<WowImportDirective>();
        UsingDirectives = usingDirectives ?? Array.Empty<WowUsingDirective>();
        DeclaredSlotNames = declaredSlotNames ?? Array.Empty<string>();
        HasDefaultSlot = hasDefaultSlot;
    }
}
