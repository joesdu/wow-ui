using System.Collections.Immutable;
using System.Text;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Rendering.Abstractions;
using WowUI.Style;

namespace WowUI.LiveMarkdown;

/// <summary>Structured AST node parsed from a LaTeX math expression.</summary>
public abstract record LatexMathExpr;

/// <summary>Symbol, operator, Greek glyph, or text run inside a LaTeX math expression.</summary>
public sealed record LatexSymbolExpr(string Text, bool IsOperator = false, bool IsItalic = false) : LatexMathExpr;

/// <summary>Sequential group of LaTeX expressions.</summary>
public sealed record LatexSequenceExpr(IReadOnlyList<LatexMathExpr> Items) : LatexMathExpr;

/// <summary>Fraction expression (<c>\frac{num}{den}</c>).</summary>
public sealed record LatexFractionExpr(LatexMathExpr Numerator, LatexMathExpr Denominator) : LatexMathExpr;

/// <summary>Square or nth root expression (<c>\sqrt[index]{radicand}</c>).</summary>
public sealed record LatexRootExpr(LatexMathExpr Radicand, LatexMathExpr? Degree = null) : LatexMathExpr;

/// <summary>Scripted base expression (<c>base_{sub}^{sup}</c>).</summary>
public sealed record LatexScriptExpr(LatexMathExpr Base, LatexMathExpr? Subscript, LatexMathExpr? Superscript) : LatexMathExpr;

/// <summary>Matrix or cases environment (<c>\begin{pmatrix} ... \end{pmatrix}</c>).</summary>
public sealed record LatexMatrixExpr(
    string LeftDelimiter,
    string RightDelimiter,
    IReadOnlyList<IReadOnlyList<LatexMathExpr>> Rows) : LatexMathExpr;

/// <summary>
/// Pure C#, zero-reflection LaTeX mathematical expression parser and Unicode/structural formatter
/// powering <see cref="MathInlineNode"/> and <see cref="MathBlockNode"/>.
/// </summary>
public static class LatexMathFormatter
{
    private static readonly Dictionary<string, string> Symbols = new(StringComparer.Ordinal)
    {
        // Lowercase Greek
        ["alpha"] = "α", ["beta"] = "β", ["gamma"] = "γ", ["delta"] = "δ", ["epsilon"] = "ε",
        ["varepsilon"] = "ε", ["zeta"] = "ζ", ["eta"] = "η", ["theta"] = "θ", ["vartheta"] = "ϑ",
        ["iota"] = "ι", ["kappa"] = "κ", ["lambda"] = "λ", ["mu"] = "μ", ["nu"] = "ν",
        ["xi"] = "ξ", ["pi"] = "π", ["varpi"] = "ϖ", ["rho"] = "ρ", ["sigma"] = "σ",
        ["varsigma"] = "ς", ["tau"] = "τ", ["upsilon"] = "υ", ["phi"] = "φ", ["varphi"] = "ϕ",
        ["chi"] = "χ", ["psi"] = "ψ", ["omega"] = "ω",
        // Uppercase Greek
        ["Gamma"] = "Γ", ["Delta"] = "Δ", ["Theta"] = "Θ", ["Lambda"] = "Λ", ["Xi"] = "Ξ",
        ["Pi"] = "Π", ["Sigma"] = "Σ", ["Upsilon"] = "Υ", ["Phi"] = "Φ", ["Psi"] = "Ψ", ["Omega"] = "Ω",
        // Big operators & calculus
        ["sum"] = "∑", ["prod"] = "∏", ["coprod"] = "∐", ["int"] = "∫", ["iint"] = "∬",
        ["iiint"] = "∭", ["oint"] = "∮", ["partial"] = "∂", ["nabla"] = "∇", ["infty"] = "∞",
        ["lim"] = "lim", ["sin"] = "sin", ["cos"] = "cos", ["tan"] = "tan", ["log"] = "log",
        ["ln"] = "ln", ["exp"] = "exp", ["min"] = "min", ["max"] = "max", ["det"] = "det",
        // Binary operators & relations
        ["pm"] = "±", ["mp"] = "∓", ["times"] = "×", ["div"] = "÷", ["cdot"] = "·", ["ast"] = "∗",
        ["star"] = "⋆", ["circ"] = "∘", ["bullet"] = "•", ["oplus"] = "⊕", ["otimes"] = "⊗",
        ["leq"] = "≤", ["le"] = "≤", ["geq"] = "≥", ["ge"] = "≥", ["neq"] = "≠", ["ne"] = "≠",
        ["approx"] = "≈", ["equiv"] = "≡", ["sim"] = "∼", ["simeq"] = "≃", ["cong"] = "≅",
        ["propto"] = "∝", ["ll"] = "≪", ["gg"] = "≫", ["perp"] = "⊥", ["parallel"] = "∥",
        // Set theory & logic
        ["in"] = "∈", ["notin"] = "∉", ["ni"] = "∋", ["subset"] = "⊂", ["subseteq"] = "⊆",
        ["supset"] = "⊃", ["supseteq"] = "⊇", ["cup"] = "∪", ["cap"] = "∩", ["setminus"] = "∖",
        ["emptyset"] = "∅", ["varnothing"] = "∅", ["forall"] = "∀", ["exists"] = "∃",
        ["nexists"] = "∄", ["neg"] = "¬", ["lnot"] = "¬", ["land"] = "∧", ["lor"] = "∨",
        ["therefore"] = "∴", ["because"] = "∵",
        // Arrows
        ["to"] = "→", ["rightarrow"] = "→", ["leftarrow"] = "←", ["leftrightarrow"] = "↔",
        ["Rightarrow"] = "⇒", ["Leftarrow"] = "⇐", ["Leftrightarrow"] = "⇔", ["iff"] = "⇔",
        ["implies"] = "⇒", ["mapsto"] = "↦", ["uparrow"] = "↑", ["downarrow"] = "↓",
        // Punctuation, dots, misc
        ["dots"] = "…", ["ldots"] = "…", ["cdots"] = "⋯", ["vdots"] = "⋮", ["ddots"] = "⋱",
        ["prime"] = "′", ["degree"] = "°", ["angle"] = "∠", ["hbar"] = "ℏ", ["ell"] = "ℓ",
        ["Re"] = "ℜ", ["Im"] = "ℑ", ["aleph"] = "ℵ", ["quad"] = "  ", ["qquad"] = "    ",
        [","] = " ", [";"] = " ", ["!"] = "", [" "] = " ", ["%"] = "%", ["$"] = "$",
        ["{"] = "{", ["}"] = "}", ["_"] = "_", ["&"] = "&", ["#"] = "#",
        ["langle"] = "⟨", ["rangle"] = "⟩", ["lfloor"] = "⌊", ["rfloor"] = "⌋",
        ["lceil"] = "⌈", ["rceil"] = "⌉", ["vert"] = "|", ["Vert"] = "‖",
        ["mathbbR"] = "ℝ", ["mathbbN"] = "ℕ", ["mathbbZ"] = "ℤ", ["mathbbQ"] = "ℚ", ["mathbbC"] = "ℂ"
    };

    private static readonly Dictionary<char, char> Superscripts = new()
    {
        ['0'] = '⁰', ['1'] = '¹', ['2'] = '²', ['3'] = '³', ['4'] = '⁴',
        ['5'] = '⁵', ['6'] = '⁶', ['7'] = '⁷', ['8'] = '⁸', ['9'] = '⁹',
        ['+'] = '⁺', ['-'] = '⁻', ['='] = '⁼', ['('] = '⁽', [')'] = '⁾',
        ['n'] = 'ⁿ', ['i'] = 'ⁱ', ['x'] = 'ˣ', ['y'] = 'ʸ', ['a'] = 'ᵃ',
        ['b'] = 'ᵇ', ['c'] = 'ᶜ', ['d'] = 'ᵈ', ['e'] = 'ᵉ', ['f'] = 'ᶠ',
        ['g'] = 'ᵍ', ['h'] = 'ʰ', ['j'] = 'ʲ', ['k'] = 'ᵏ', ['l'] = 'ˡ',
        ['m'] = 'ᵐ', ['o'] = 'ᵒ', ['p'] = 'ᵖ', ['r'] = 'ʳ', ['s'] = 'ˢ',
        ['t'] = 'ᵗ', ['u'] = 'ᵘ', ['v'] = 'ᵛ', ['w'] = 'ʷ', ['z'] = 'ᶻ'
    };

    private static readonly Dictionary<char, char> Subscripts = new()
    {
        ['0'] = '₀', ['1'] = '₁', ['2'] = '₂', ['3'] = '₃', ['4'] = '₄',
        ['5'] = '₅', ['6'] = '₆', ['7'] = '₇', ['8'] = '₈', ['9'] = '₉',
        ['+'] = '₊', ['-'] = '₋', ['='] = '₌', ['('] = '₍', [')'] = '₎',
        ['a'] = 'ₐ', ['e'] = 'ₑ', ['h'] = 'ₕ', ['i'] = 'ᵢ', ['j'] = 'ⱼ',
        ['k'] = 'ₖ', ['l'] = 'ₗ', ['m'] = 'ₘ', ['n'] = 'ₙ', ['o'] = 'ₒ',
        ['p'] = 'ₚ', ['r'] = 'ᵣ', ['s'] = 'ₛ', ['t'] = 'ₜ', ['u'] = 'ᵤ',
        ['v'] = 'ᵥ', ['x'] = 'ₓ'
    };

    /// <summary>Parses a LaTeX math expression into a structured <see cref="LatexMathExpr"/> AST.</summary>
    public static LatexMathExpr Parse(string? latex)
    {
        if (string.IsNullOrWhiteSpace(latex))
        {
            return new LatexSequenceExpr(ImmutableArray<LatexMathExpr>.Empty);
        }

        var pos = 0;
        return ParseSequence(latex, ref pos, stopAt: '\0');
    }

    /// <summary>Converts a LaTeX math expression into clean, copyable Unicode mathematical typography.</summary>
    public static string ToUnicodeText(string? latex)
    {
        if (string.IsNullOrWhiteSpace(latex))
        {
            return string.Empty;
        }
        var expr = Parse(latex);
        var sb = new StringBuilder(latex.Length);
        FormatExpr(expr, sb);
        return sb.ToString();
    }

    private static LatexMathExpr ParseSequence(string src, ref int pos, char stopAt)
    {
        var items = new List<LatexMathExpr>();
        while (pos < src.Length)
        {
            var c = src[pos];
            if (stopAt != '\0' && c == stopAt)
            {
                pos++;
                break;
            }
            if (char.IsWhiteSpace(c))
            {
                pos++;
                continue;
            }
            if (src.AsSpan(pos).StartsWith(@"\end{", StringComparison.Ordinal))
            {
                break;
            }

            var atom = ParseAtom(src, ref pos);
            LatexMathExpr? sub = null;
            LatexMathExpr? sup = null;

            while (pos < src.Length)
            {
                SkipWhitespace(src, ref pos);
                if (pos >= src.Length) break;
                if (src[pos] == '_')
                {
                    pos++;
                    sub = ParseGroupOrSingle(src, ref pos);
                }
                else if (src[pos] == '^')
                {
                    pos++;
                    sup = ParseGroupOrSingle(src, ref pos);
                }
                else
                {
                    break;
                }
            }

            items.Add(sub is not null || sup is not null ? new LatexScriptExpr(atom, sub, sup) : atom);
        }

        return items.Count == 1 ? items[0] : new LatexSequenceExpr(items.ToImmutableArray());
    }

    private static LatexMathExpr ParseGroupOrSingle(string src, ref int pos)
    {
        SkipWhitespace(src, ref pos);
        if (pos >= src.Length)
        {
            return new LatexSymbolExpr(string.Empty);
        }
        if (src[pos] == '{')
        {
            pos++;
            return ParseSequence(src, ref pos, stopAt: '}');
        }
        return ParseAtom(src, ref pos);
    }

    private static LatexMathExpr ParseAtom(string src, ref int pos)
    {
        var c = src[pos];
        if (c == '{')
        {
            pos++;
            return ParseSequence(src, ref pos, stopAt: '}');
        }

        if (c == '\\')
        {
            pos++;
            if (pos >= src.Length) return new LatexSymbolExpr("\\");

            if (!char.IsAsciiLetter(src[pos]))
            {
                var esc = src[pos++].ToString();
                if (esc == "\\") return new LatexSymbolExpr("\n", IsOperator: true);
                return new LatexSymbolExpr(Symbols.TryGetValue(esc, out var mapped) ? mapped : esc);
            }

            var cmdStart = pos;
            while (pos < src.Length && char.IsAsciiLetter(src[pos])) pos++;
            var cmd = src[cmdStart..pos];

            if (cmd is "frac" or "dfrac" or "tfrac")
            {
                var num = ParseGroupOrSingle(src, ref pos);
                var den = ParseGroupOrSingle(src, ref pos);
                return new LatexFractionExpr(num, den);
            }

            if (cmd == "sqrt")
            {
                SkipWhitespace(src, ref pos);
                LatexMathExpr? degree = null;
                if (pos < src.Length && src[pos] == '[')
                {
                    pos++;
                    degree = ParseSequence(src, ref pos, stopAt: ']');
                }
                var rad = ParseGroupOrSingle(src, ref pos);
                return new LatexRootExpr(rad, degree);
            }

            if (cmd == "begin")
            {
                return ParseEnvironment(src, ref pos);
            }

            if (cmd is "left" or "right")
            {
                SkipWhitespace(src, ref pos);
                if (pos < src.Length)
                {
                    if (src[pos] == '.') { pos++; return new LatexSymbolExpr(string.Empty); }
                    if (src[pos] == '\\') return ParseAtom(src, ref pos);
                    return new LatexSymbolExpr(src[pos++].ToString());
                }
                return new LatexSymbolExpr(string.Empty);
            }

            if (cmd is "text" or "textrm" or "mathrm" or "operatorname" or "mathbf" or "mathit")
            {
                return ParseGroupOrSingle(src, ref pos);
            }

            if (cmd == "mathbb")
            {
                var arg = ParseGroupOrSingle(src, ref pos);
                var sb = new StringBuilder();
                FormatExpr(arg, sb);
                var key = "mathbb" + sb.ToString().Trim();
                return new LatexSymbolExpr(Symbols.TryGetValue(key, out var bb) ? bb : sb.ToString());
            }

            if (cmd is "hat" or "bar" or "vec" or "tilde" or "dot" or "overline")
            {
                var arg = ParseGroupOrSingle(src, ref pos);
                var sb = new StringBuilder();
                FormatExpr(arg, sb);
                var accent = cmd switch
                {
                    "hat" => "\u0302",
                    "bar" or "overline" => "\u0304",
                    "vec" => "\u20D7",
                    "tilde" => "\u0303",
                    "dot" => "\u0307",
                    _ => string.Empty
                };
                return new LatexSymbolExpr(sb.Append(accent).ToString());
            }

            if (Symbols.TryGetValue(cmd, out var sym))
            {
                var isOp = cmd is "sum" or "prod" or "int" or "iint" or "iiint" or "oint" or "pm" or "mp"
                    or "times" or "div" or "cdot" or "leq" or "le" or "geq" or "ge" or "neq" or "ne"
                    or "approx" or "equiv" or "to" or "rightarrow" or "leftarrow" or "Rightarrow" or "in" or "notin";
                return new LatexSymbolExpr(sym, IsOperator: isOp);
            }

            return new LatexSymbolExpr(cmd);
        }

        pos++;
        var isBinaryOp = c is '+' or '-' or '=' or '<' or '>' or ',';
        return new LatexSymbolExpr(c.ToString(), IsOperator: isBinaryOp, IsItalic: char.IsAsciiLetter(c));
    }

    private static LatexMatrixExpr ParseEnvironment(string src, ref int pos)
    {
        var envName = ReadBraceRaw(src, ref pos);
        var (leftDelim, rightDelim) = envName switch
        {
            "pmatrix" => ("(", ")"),
            "bmatrix" => ("[", "]"),
            "Bmatrix" => ("{", "}"),
            "vmatrix" => ("|", "|"),
            "Vmatrix" => ("‖", "‖"),
            "cases" => ("{", ""),
            _ => ("", "")
        };

        var endTag = @"\end{" + envName + "}";
        var endIdx = src.IndexOf(endTag, pos, StringComparison.Ordinal);
        var body = endIdx >= 0 ? src[pos..endIdx] : src[pos..];
        pos = endIdx >= 0 ? endIdx + endTag.Length : src.Length;

        var rawRows = body.Split(@"\\", StringSplitOptions.RemoveEmptyEntries);
        var rows = ImmutableArray.CreateBuilder<IReadOnlyList<LatexMathExpr>>(rawRows.Length);
        for (var r = 0; r < rawRows.Length; r++)
        {
            var rawCols = rawRows[r].Split('&');
            var cols = ImmutableArray.CreateBuilder<LatexMathExpr>(rawCols.Length);
            for (var c = 0; c < rawCols.Length; c++)
            {
                cols.Add(Parse(rawCols[c].Trim()));
            }
            rows.Add(cols.MoveToImmutable());
        }

        return new LatexMatrixExpr(leftDelim, rightDelim, rows.MoveToImmutable());
    }

    private static string ReadBraceRaw(string src, ref int pos)
    {
        SkipWhitespace(src, ref pos);
        if (pos >= src.Length || src[pos] != '{') return string.Empty;
        pos++;
        var start = pos;
        while (pos < src.Length && src[pos] != '}') pos++;
        var val = src[start..pos].Trim();
        if (pos < src.Length && src[pos] == '}') pos++;
        return val;
    }

    private static void SkipWhitespace(string src, ref int pos)
    {
        while (pos < src.Length && char.IsWhiteSpace(src[pos])) pos++;
    }

    private static void FormatExpr(LatexMathExpr expr, StringBuilder sb)
    {
        switch (expr)
        {
            case LatexSymbolExpr sym:
                if (sym.IsOperator && sym.Text is "=" or "+" or "-" or "<" or ">" or "≤" or "≥" or "≠" or "≈" or "→" or "⇒" or "∈" or "±")
                {
                    if (sb.Length > 0 && sb[^1] != ' ' && sb[^1] != '(' && sb[^1] != '[' && sb[^1] != '{')
                    {
                        sb.Append(' ');
                    }
                    sb.Append(sym.Text).Append(' ');
                }
                else
                {
                    sb.Append(sym.Text);
                }
                break;

            case LatexSequenceExpr seq:
                for (var i = 0; i < seq.Items.Count; i++)
                {
                    FormatExpr(seq.Items[i], sb);
                }
                break;

            case LatexFractionExpr frac:
                var numSb = new StringBuilder();
                var denSb = new StringBuilder();
                FormatExpr(frac.Numerator, numSb);
                FormatExpr(frac.Denominator, denSb);
                var numText = numSb.ToString().Trim();
                var denText = denSb.ToString().Trim();
                sb.Append(NeedsParens(numText) ? $"({numText})" : numText);
                sb.Append('/');
                sb.Append(NeedsParens(denText) ? $"({denText})" : denText);
                break;

            case LatexRootExpr root:
                if (root.Degree is not null)
                {
                    var degSb = new StringBuilder();
                    FormatExpr(root.Degree, degSb);
                    AppendMappedScript(degSb.ToString().Trim(), Superscripts, "^", sb);
                }
                sb.Append('√');
                var radSb = new StringBuilder();
                FormatExpr(root.Radicand, radSb);
                var radText = radSb.ToString().Trim();
                sb.Append(radText.Length > 1 ? $"({radText})" : radText);
                break;

            case LatexScriptExpr script:
                FormatExpr(script.Base, sb);
                if (script.Subscript is not null)
                {
                    var subSb = new StringBuilder();
                    FormatExpr(script.Subscript, subSb);
                    AppendMappedScript(subSb.ToString().Trim(), Subscripts, "_", sb);
                }
                if (script.Superscript is not null)
                {
                    var supSb = new StringBuilder();
                    FormatExpr(script.Superscript, supSb);
                    AppendMappedScript(supSb.ToString().Trim(), Superscripts, "^", sb);
                }
                break;

            case LatexMatrixExpr matrix:
                if (!string.IsNullOrEmpty(matrix.LeftDelimiter)) sb.Append(matrix.LeftDelimiter);
                for (var r = 0; r < matrix.Rows.Count; r++)
                {
                    if (r > 0) sb.Append("; ");
                    var row = matrix.Rows[r];
                    for (var c = 0; c < row.Count; c++)
                    {
                        if (c > 0) sb.Append(", ");
                        FormatExpr(row[c], sb);
                    }
                }
                if (!string.IsNullOrEmpty(matrix.RightDelimiter)) sb.Append(matrix.RightDelimiter);
                break;
        }
    }

    private static bool NeedsParens(string s) => s.Contains(' ') || s.Contains('+') || s.Contains('-');

    private static void AppendMappedScript(string raw, Dictionary<char, char> map, string fallbackPrefix, StringBuilder sb)
    {
        if (string.IsNullOrEmpty(raw)) return;
        var allMapped = true;
        for (var i = 0; i < raw.Length; i++)
        {
            if (!map.ContainsKey(raw[i]))
            {
                allMapped = false;
                break;
            }
        }

        if (allMapped)
        {
            for (var i = 0; i < raw.Length; i++) sb.Append(map[raw[i]]);
        }
        else
        {
            sb.Append(fallbackPrefix);
            sb.Append(raw.Length > 1 ? $"({raw})" : raw);
        }
    }
}

/// <summary>
/// Inline LaTeX math node (<c>$E=mc^2$</c>) aligned with <c>LiveMarkdown.Avalonia.Math.MathInlineNode</c>.
/// Register or unregister via <see cref="MarkdownNode.Register{TNode}"/> or <see cref="MarkdownNode.Edit"/>.
/// </summary>
public sealed class MathInlineNode : InlineNode<MarkdownMathInline>
{
    private string? _lastLatex;
    private InlineMath? _mathInline;

    /// <summary>Parsed LaTeX expression AST for custom visualizers.</summary>
    public LatexMathExpr? ParsedExpression { get; private set; }

    /// <inheritdoc />
    protected override NodeUpdateResult UpdateCore(MarkdownMathInline syntax, MarkdownNodeUpdateContext context)
    {
        if (string.Equals(_lastLatex, syntax.Latex, StringComparison.Ordinal) && _mathInline is not null)
        {
            return NodeUpdateResult.Unchanged;
        }

        _lastLatex = syntax.Latex;
        ParsedExpression = LatexMathFormatter.Parse(syntax.Latex);
        var formatted = LatexMathFormatter.ToUnicodeText(syntax.Latex);
        if (_mathInline is null)
        {
            _mathInline = new InlineMath(syntax.Latex, formatted) { SourceSpan = syntax.Span };
            SetInline(_mathInline);
        }
        else
        {
            _mathInline.Latex = syntax.Latex;
            _mathInline.FormattedText = formatted;
            _mathInline.SourceSpan = syntax.Span;
        }

        return NodeUpdateResult.Applied;
    }
}

/// <summary>
/// Display-level LaTeX math block node (<c>$$...$$</c>) aligned with <c>LiveMarkdown.Avalonia.Math.MathBlockNode</c>.
/// Renders stacked fractions, matrices, and mathematical typography onto WowUI's <see cref="NodeArena"/> while
/// keeping a searchable/selectable <see cref="MarkdownTextBlock"/>.
/// </summary>
public sealed class MathBlockNode : BlockNode<MarkdownMathBlock>
{
    private readonly MarkdownTextBlock _textBlock;
    private string? _lastLatex;
    private NodeId _fractionContainer = NodeId.None;

    /// <summary>Creates a new <see cref="MathBlockNode"/>.</summary>
    public MathBlockNode()
        : base(new MarkdownVisualControl(ElementTag.Div, "MathBlock"))
    {
        Control.Classes.Add("md-math-block");
        _textBlock = new MarkdownTextBlock("MathBlockText")
        {
            TextAlignment = TextAlignment.Center
        };
        _textBlock.Classes.Add("md-math-text");
    }

    /// <summary>Parsed LaTeX expression AST.</summary>
    public LatexMathExpr? ParsedExpression { get; private set; }

    /// <summary>Formatted Unicode text representation.</summary>
    public string FormattedText => _textBlock.Text;

    /// <inheritdoc />
    public override IEnumerable<MarkdownTextBlock> EnumerateTextBlocks()
    {
        yield return _textBlock;
    }

    /// <inheritdoc />
    protected override NodeUpdateResult UpdateCore(MarkdownMathBlock syntax, MarkdownNodeUpdateContext context)
    {
        if (string.Equals(_lastLatex, syntax.Latex, StringComparison.Ordinal))
        {
            if (context.Arena is not null)
            {
                SyncArena(context);
            }
            return NodeUpdateResult.Unchanged;
        }

        _lastLatex = syntax.Latex;
        ParsedExpression = LatexMathFormatter.Parse(syntax.Latex);
        var formatted = LatexMathFormatter.ToUnicodeText(syntax.Latex);
        _textBlock.SetPlainText(formatted, syntax.Span);
        _textBlock.FontSize = context.Theme.BaseFontSize * 1.15f;

        if (context.Arena is not null)
        {
            SyncArena(context);
        }

        return NodeUpdateResult.Applied;
    }

    /// <inheritdoc />
    protected override void SyncArenaCore(MarkdownNodeUpdateContext context)
    {
        var arena = context.Arena;
        if (arena is null || Control.NodeId.IsNone || !arena.IsAlive(Control.NodeId))
        {
            return;
        }

        StyleResolver.SetInlineStyle(arena, Control.NodeId, new StyleDeclaration
        {
            IsFlexRow = false,
            AlignItems = (byte)AlignItems.Center,
            WidthLength = CssLength.Percent(100f),
            Padding = EdgeInsets.Symmetric(10f, 16f),
            Background = context.Theme.QuoteBackground,
            BorderRadius = 6f
        });

        if (_textBlock.NodeId.IsNone || !arena.IsAlive(_textBlock.NodeId))
        {
            var textNode = arena.CreateNode(ElementTag.Text, "MathBlockText");
            arena.AppendChild(Control.NodeId, textNode);
            _textBlock.AttachNode(arena, textNode);
        }

        // If the top-level expression is a single fraction, also attach a clean stacked visual divider hint
        if (ParsedExpression is LatexFractionExpr && (_fractionContainer.IsNone || !arena.IsAlive(_fractionContainer)))
        {
            _fractionContainer = arena.CreateNode(ElementTag.Div, "MathFractionHint");
            arena.AppendChild(Control.NodeId, _fractionContainer);
            StyleResolver.SetInlineStyle(arena, _fractionContainer, new StyleDeclaration
            {
                WidthLength = CssLength.Percent(100f),
                Height = 1f,
                Background = context.Theme.DividerColor
            });
        }

        _textBlock.SyncToArena(arena, context.Pipeline, context.Theme);
    }
}
