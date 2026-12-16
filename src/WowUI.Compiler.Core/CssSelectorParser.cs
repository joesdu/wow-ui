using System;
using System.Collections.Generic;

namespace WowUI.Compiler.Core;

/// <summary>
/// Combinator linking a compound selector segment to the segment immediately to its left.
/// </summary>
public enum ParsedSelectorCombinator
{
    None = 0,
    Descendant = 1,
    Child = 2
}

/// <summary>
/// Attribute match operator in a CSS attribute selector such as <c>[data-state="open"]</c>.
/// </summary>
public enum ParsedAttributeMatchKind
{
    Exists = 0,
    Equals = 1,
    Prefix = 2,
    Suffix = 3,
    Substring = 4,
    IncludesWord = 5,
    DashMatch = 6
}

/// <summary>
/// Parsed attribute selector (e.g. <c>[data-size="large"]</c>).
/// </summary>
public sealed class ParsedAttributeSelector
{
    public string Name { get; }
    public ParsedAttributeMatchKind MatchKind { get; }
    public string? Value { get; }

    public ParsedAttributeSelector(string name, ParsedAttributeMatchKind matchKind, string? value)
    {
        Name = name;
        MatchKind = matchKind;
        Value = value;
    }
}

/// <summary>
/// Parsed compound selector segment (optional tag, 0+ classes, 0+ attributes, 0+ pseudo-classes).
/// </summary>
public sealed class ParsedCompoundSelector
{
    public string? TagName { get; }
    public IReadOnlyList<string> Classes { get; }
    public IReadOnlyList<string> PseudoClasses { get; }
    public IReadOnlyList<ParsedAttributeSelector> Attributes { get; }
    public ParsedSelectorCombinator CombinatorFromLeft { get; }

    public ParsedCompoundSelector(
        string? tagName,
        IReadOnlyList<string> classes,
        IReadOnlyList<string> pseudoClasses,
        IReadOnlyList<ParsedAttributeSelector> attributes,
        ParsedSelectorCombinator combinatorFromLeft)
    {
        TagName = tagName;
        Classes = classes;
        PseudoClasses = pseudoClasses;
        Attributes = attributes;
        CombinatorFromLeft = combinatorFromLeft;
    }
}

/// <summary>
/// Parsed complex selector consisting of one or more compound segments joined by combinators.
/// </summary>
public sealed class ParsedComplexSelector
{
    public IReadOnlyList<ParsedCompoundSelector> Segments { get; }

    public ParsedComplexSelector(IReadOnlyList<ParsedCompoundSelector> segments)
    {
        Segments = segments;
    }
}

/// <summary>
/// Zero-dependency CSS selector parser shared by the Roslyn source generator (netstandard2.0) and LSP/HotReload tools (net11.0).
/// Supports class, compound class, descendant (' '), child ('&gt;'), multi pseudo-classes,
/// <c>[data-*]</c> attribute selectors, type/universal selectors, and comma-separated selector lists.
/// </summary>
public static class CssSelectorParser
{
    public static bool TryParseSelectorList(
        string selectorList,
        out List<ParsedComplexSelector> selectors,
        out string? errorMessage)
    {
        selectors = new List<ParsedComplexSelector>();
        errorMessage = null;

        if (string.IsNullOrWhiteSpace(selectorList))
        {
            errorMessage = "CSS selector cannot be empty.";
            return false;
        }

        var parts = SplitTopLevelComma(selectorList);
        for (var i = 0; i < parts.Count; i++)
        {
            var part = parts[i].Trim();
            if (part.Length == 0)
            {
                errorMessage = $"Empty selector in selector list '{selectorList}'.";
                return false;
            }

            if (!TryParseComplex(part, out var complex, out errorMessage))
            {
                return false;
            }

            selectors.Add(complex!);
        }

        return selectors.Count > 0;
    }

    public static bool TryParseComplex(
        string text,
        out ParsedComplexSelector? selector,
        out string? errorMessage)
    {
        selector = null;
        errorMessage = null;

        if (string.IsNullOrWhiteSpace(text))
        {
            errorMessage = "CSS selector cannot be empty.";
            return false;
        }

        var segments = new List<ParsedCompoundSelector>();
        var pos = 0;
        var len = text.Length;
        SkipWhitespace(text, ref pos);

        var nextCombinator = ParsedSelectorCombinator.None;

        while (pos < len)
        {
            if (segments.Count > 0)
            {
                var sawWhitespace = SkipWhitespace(text, ref pos);
                if (pos >= len) break;

                if (text[pos] == '>')
                {
                    pos++;
                    SkipWhitespace(text, ref pos);
                    if (pos >= len)
                    {
                        errorMessage = $"Selector '{text}' cannot end with child combinator '>'.";
                        return false;
                    }
                    nextCombinator = ParsedSelectorCombinator.Child;
                }
                else if (sawWhitespace)
                {
                    nextCombinator = ParsedSelectorCombinator.Descendant;
                }
                else
                {
                    errorMessage = $"Unexpected character '{text[pos]}' in selector '{text}' at offset {pos}.";
                    return false;
                }
            }
            else if (text[pos] == '>')
            {
                errorMessage = $"Selector '{text}' cannot start with child combinator '>'.";
                return false;
            }

            if (!TryParseCompound(text, ref pos, nextCombinator, out var compound, out errorMessage))
            {
                return false;
            }

            segments.Add(compound!);
        }

        if (segments.Count == 0)
        {
            errorMessage = $"Selector '{text}' contains no compound segments.";
            return false;
        }

        selector = new ParsedComplexSelector(segments);
        return true;
    }

    internal static List<string> SplitTopLevelComma(string text)
    {
        var result = new List<string>();
        var bracketDepth = 0;
        var parenDepth = 0;
        var quote = '\0';
        var start = 0;

        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quote != '\0')
            {
                if (c == '\\' && i + 1 < text.Length) { i++; continue; }
                if (c == quote) quote = '\0';
                continue;
            }

            if (c == '"' || c == '\'') quote = c;
            else if (c == '[') bracketDepth++;
            else if (c == ']' && bracketDepth > 0) bracketDepth--;
            else if (c == '(') parenDepth++;
            else if (c == ')' && parenDepth > 0) parenDepth--;
            else if (c == ',' && bracketDepth == 0 && parenDepth == 0)
            {
                result.Add(text.Substring(start, i - start));
                start = i + 1;
            }
        }

        result.Add(text.Substring(start));
        return result;
    }

    private static bool TryParseCompound(
        string text,
        ref int pos,
        ParsedSelectorCombinator combinator,
        out ParsedCompoundSelector? compound,
        out string? errorMessage)
    {
        compound = null;
        errorMessage = null;

        string? tagName = null;
        var isUniversal = false;
        var classes = new List<string>();
        var pseudos = new List<string>();
        var attributes = new List<ParsedAttributeSelector>();

        var len = text.Length;
        var startPos = pos;

        // Optional leading type or universal selector
        if (pos < len && text[pos] == '*')
        {
            isUniversal = true;
            pos++;
        }
        else if (pos < len && IsIdentStart(text[pos]))
        {
            tagName = ReadIdent(text, ref pos).ToLowerInvariant();
        }

        while (pos < len)
        {
            var c = text[pos];
            if (c == '.')
            {
                pos++;
                var cls = ReadIdent(text, ref pos);
                if (cls.Length == 0)
                {
                    errorMessage = $"Expected class name after '.' in selector '{text}' at offset {pos}.";
                    return false;
                }
                classes.Add(cls);
            }
            else if (c == ':')
            {
                pos++;
                if (pos < len && text[pos] == ':')
                {
                    errorMessage = $"Pseudo-elements ('::') are not supported in selector '{text}'.";
                    return false;
                }
                var pseudo = ReadIdent(text, ref pos).ToLowerInvariant();
                if (pseudo.Length == 0)
                {
                    errorMessage = $"Expected pseudo-class name after ':' in selector '{text}' at offset {pos}.";
                    return false;
                }
                pseudos.Add(pseudo);
            }
            else if (c == '[')
            {
                if (!TryParseAttributeSelector(text, ref pos, out var attr, out errorMessage))
                {
                    return false;
                }
                attributes.Add(attr!);
            }
            else if (char.IsWhiteSpace(c) || c == '>')
            {
                break;
            }
            else
            {
                errorMessage = $"Unexpected token '{c}' in selector '{text}' at offset {pos}.";
                return false;
            }
        }

        if (pos == startPos && !isUniversal)
        {
            errorMessage = $"Expected compound selector in '{text}' at offset {pos}.";
            return false;
        }

        compound = new ParsedCompoundSelector(tagName, classes, pseudos, attributes, combinator);
        return true;
    }

    private static bool TryParseAttributeSelector(
        string text,
        ref int pos,
        out ParsedAttributeSelector? attr,
        out string? errorMessage)
    {
        attr = null;
        errorMessage = null;

        pos++; // consume '['
        SkipWhitespace(text, ref pos);

        var name = ReadIdent(text, ref pos).ToLowerInvariant();
        if (name.Length == 0)
        {
            errorMessage = $"Expected attribute name inside '[...]' in selector '{text}'.";
            return false;
        }

        SkipWhitespace(text, ref pos);
        if (pos >= text.Length)
        {
            errorMessage = $"Unclosed attribute selector '[' in '{text}'.";
            return false;
        }

        if (text[pos] == ']')
        {
            pos++;
            attr = new ParsedAttributeSelector(name, ParsedAttributeMatchKind.Exists, null);
            return true;
        }

        ParsedAttributeMatchKind matchKind;
        var c = text[pos];
        if (c == '=')
        {
            matchKind = ParsedAttributeMatchKind.Equals;
            pos++;
        }
        else if (pos + 1 < text.Length && text[pos + 1] == '=')
        {
            if (c == '^') matchKind = ParsedAttributeMatchKind.Prefix;
            else if (c == '$') matchKind = ParsedAttributeMatchKind.Suffix;
            else if (c == '*') matchKind = ParsedAttributeMatchKind.Substring;
            else if (c == '~') matchKind = ParsedAttributeMatchKind.IncludesWord;
            else if (c == '|') matchKind = ParsedAttributeMatchKind.DashMatch;
            else
            {
                errorMessage = $"Unsupported attribute operator '{c}=' in selector '{text}'.";
                return false;
            }
            pos += 2;
        }
        else
        {
            errorMessage = $"Expected attribute operator or ']' in selector '{text}' at offset {pos}.";
            return false;
        }

        SkipWhitespace(text, ref pos);
        if (pos >= text.Length)
        {
            errorMessage = $"Expected attribute value before end of selector '{text}'.";
            return false;
        }

        string value;
        if (text[pos] == '"' || text[pos] == '\'')
        {
            var quote = text[pos++];
            var valStart = pos;
            var sb = new System.Text.StringBuilder();
            var closed = false;
            while (pos < text.Length)
            {
                if (text[pos] == '\\' && pos + 1 < text.Length)
                {
                    sb.Append(text[pos + 1]);
                    pos += 2;
                    continue;
                }
                if (text[pos] == quote)
                {
                    pos++;
                    closed = true;
                    break;
                }
                sb.Append(text[pos++]);
            }

            if (!closed)
            {
                errorMessage = $"Unterminated quoted attribute value starting at offset {valStart} in '{text}'.";
                return false;
            }
            value = sb.ToString();
        }
        else
        {
            var valStart = pos;
            while (pos < text.Length && text[pos] != ']' && !char.IsWhiteSpace(text[pos]))
            {
                pos++;
            }
            value = text.Substring(valStart, pos - valStart);
            if (value.Length == 0)
            {
                errorMessage = $"Expected attribute value in selector '{text}'.";
                return false;
            }
        }

        SkipWhitespace(text, ref pos);
        if (pos >= text.Length || text[pos] != ']')
        {
            errorMessage = $"Expected closing ']' in attribute selector '{text}'.";
            return false;
        }

        pos++; // consume ']'
        attr = new ParsedAttributeSelector(name, matchKind, value);
        return true;
    }

    private static bool SkipWhitespace(string text, ref int pos)
    {
        var start = pos;
        while (pos < text.Length && char.IsWhiteSpace(text[pos])) pos++;
        return pos > start;
    }

    private static bool IsIdentStart(char c)
        => (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || c == '_' || c == '-';

    private static bool IsIdentChar(char c)
        => IsIdentStart(c) || (c >= '0' && c <= '9');

    private static string ReadIdent(string text, ref int pos)
    {
        var start = pos;
        while (pos < text.Length && IsIdentChar(text[pos])) pos++;
        return text.Substring(start, pos - start);
    }
}
