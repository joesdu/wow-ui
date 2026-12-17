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

    public WowDiagnostic(string code, string message, WowDiagnosticSeverity severity, WowSourceSpan span)
    {
        Code = code;
        Message = message;
        Severity = severity;
        Span = span;
        StartOffset = span.StartOffset;
        Length = span.Length;
        Line = span.StartLine;
        Column = span.StartColumn;
        EndLine = span.EndLine;
        EndColumn = span.EndColumn;
    }

    public WowDiagnostic(string code, string message, WowDiagnosticSeverity severity, int line, int column, int length = 1)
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
                endColumn: Math.Max(1, column) + Math.Max(0, length)))
    {
    }
}

/// <summary>Parsed <c>@import Namespace</c> or <c>@import Alias = Namespace.Type</c> directive.</summary>
public sealed class WowImportDirective
{
    public string? Alias { get; }
    public string Target { get; }
    public int Line { get; }
    public WowSourceSpan Span { get; }
    public WowSourceSpan TargetSpan { get; }
    public bool IsAlias => !string.IsNullOrEmpty(Alias);

    public WowImportDirective(
        string? alias,
        string target,
        int line,
        WowSourceSpan span = default,
        WowSourceSpan targetSpan = default)
    {
        Alias = alias;
        Target = target;
        Line = line;
        Span = span;
        TargetSpan = targetSpan;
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

/// <summary>Parsed <c>@param Type Name [= default]</c> directive.</summary>
public sealed class WowParamDirective
{
    public string TypeName { get; }
    public string PropertyName { get; }
    public string? DefaultExpression { get; }
    public int Line { get; }
    public WowSourceSpan DefaultExpressionSpan { get; }
    public WowSourceSpan Span { get; }

    public WowParamDirective(
        string typeName,
        string propertyName,
        string? defaultExpression,
        int line,
        WowSourceSpan defaultExpressionSpan = default,
        WowSourceSpan span = default)
    {
        TypeName = typeName;
        PropertyName = propertyName;
        DefaultExpression = defaultExpression;
        Line = line;
        DefaultExpressionSpan = defaultExpressionSpan;
        Span = span;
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

    public WowCssDeclaration(
        string property,
        string rawValue,
        int line,
        WowSourceSpan valueSpan = default,
        WowSourceSpan propertySpan = default)
    {
        Property = property;
        RawValue = rawValue;
        Line = line;
        ValueSpan = valueSpan;
        PropertySpan = propertySpan;
    }
}

/// <summary>Compiled flat CSS rule ready for code emission or hot-reload style evaluation.</summary>
public sealed class WowCssRule
{
    public string Selector { get; }
    public List<WowCssDeclaration> Declarations { get; } = new List<WowCssDeclaration>();
    public int Line { get; }
    public WowSourceSpan SelectorSpan { get; }

    public WowCssRule(string selector, int line, WowSourceSpan selectorSpan = default)
    {
        Selector = selector;
        Line = line;
        SelectorSpan = selectorSpan;
    }
}

/// <summary>Root AST document representing a parsed <c>.wowui</c> single-file component.</summary>
public sealed class WowUiDocument
{
    public string FilePath { get; }
    public string ComponentName { get; }
    public int SourceLength { get; set; }
    public string Namespace { get; set; } = "WowUI.Generated";
    public WowSourceSpan NamespaceSpan { get; set; }
    public string? BaseType { get; set; }
    public WowSourceSpan BaseTypeSpan { get; set; }
    public string? StyleKeyName { get; set; }
    public List<WowTypeParamDirective> TypeParams { get; } = new List<WowTypeParamDirective>();
    public bool CodeBehindHooks { get; set; }
    public List<string> Usings { get; } = new List<string>();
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
    public List<WowCssRule> CssRules { get; } = new List<WowCssRule>();
    public List<WowDiagnostic> Diagnostics { get; } = new List<WowDiagnostic>();

    public WowUiDocument(string filePath, string componentName)
    {
        FilePath = filePath;
        ComponentName = componentName;
    }
}
