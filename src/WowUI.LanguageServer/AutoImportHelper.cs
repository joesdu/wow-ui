using WowUI.Compiler.Core;

namespace WowUI.LanguageServer;

/// <summary>
/// Computes deduplicated, formatting-preserving <see cref="LspTextEdit"/> edits to insert
/// <c>@using &lt;Namespace&gt;;</c> or project-relative <c>@import Alias = "./...";</c> directives
/// into a <c>.wowui</c> document header for both Completion auto-import (<c>additionalTextEdits</c>)
/// and Quick Fix Code Actions (<c>textDocument/codeAction</c>).
/// </summary>
internal static class AutoImportHelper
{
    /// <summary>Returns true when <paramref name="targetNamespace"/> is already visible in <paramref name="indexed"/>.</summary>
    public static bool IsNamespaceVisible(IndexedWowDocument indexed, string? targetNamespace)
    {
        if (string.IsNullOrWhiteSpace(targetNamespace)) return true;
        var ns = targetNamespace!.Trim();
        if (string.Equals(indexed.Namespace, ns, StringComparison.Ordinal)) return true;

        var ast = indexed.Ast;
        for (var i = 0; i < ast.UsingDirectives.Count; i++)
        {
            var ud = ast.UsingDirectives[i];
            if (!ud.IsAlias && !ud.IsStatic && string.Equals(ud.Target.Trim(), ns, StringComparison.Ordinal))
            {
                return true;
            }
        }

        for (var i = 0; i < ast.Usings.Count; i++)
        {
            var u = ast.Usings[i].Trim();
            if (string.Equals(u, ns, StringComparison.Ordinal)) return true;
        }

        for (var i = 0; i < ast.Imports.Count; i++)
        {
            var imp = ast.Imports[i];
            if (imp.Kind == WowImportKind.NamespaceOrType &&
                !imp.IsAlias &&
                string.Equals(imp.Target.Trim(), ns, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Creates an <see cref="LspTextEdit"/> inserting <c>@using &lt;targetNamespace&gt;;</c> at the
    /// idiomatic position in the <c>.wowui</c> directive header (after the last <c>@using</c>,
    /// or after <c>@namespace</c>, or at line 0), or returns <c>null</c> if already imported.
    /// </summary>
    public static LspTextEdit? CreateAddUsingEdit(IndexedWowDocument indexed, string? targetNamespace)
    {
        if (string.IsNullOrWhiteSpace(targetNamespace)) return null;
        var ns = targetNamespace!.Trim();
        if (IsNamespaceVisible(indexed, ns)) return null;

        var ast = indexed.Ast;
        var insertLine = 0;
        if (ast.UsingDirectives.Count > 0)
        {
            var maxLine = 0;
            for (var i = 0; i < ast.UsingDirectives.Count; i++)
            {
                var line = ast.UsingDirectives[i].Line;
                if (line > maxLine) maxLine = line;
            }
            insertLine = maxLine; // 1-based line number == 0-based line immediately after it
        }
        else if (!ast.NamespaceSpan.IsEmpty)
        {
            insertLine = Math.Max(1, ast.NamespaceSpan.EndLine);
        }

        var eol = indexed.SourceText.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var pos = new LspPosition(insertLine, 0);
        return new LspTextEdit(new LspRange(pos, pos), $"@using {ns};{eol}");
    }

    /// <summary>
    /// Creates an <see cref="LspTextEdit"/> inserting <c>@import &lt;alias&gt; = "&lt;relativePath&gt;";</c>
    /// after existing <c>@import</c>/<c>@using</c>/<c>@namespace</c> directives.
    /// </summary>
    public static LspTextEdit? CreateAddPathImportEdit(
        IndexedWowDocument indexed,
        string alias,
        string targetFilePath)
    {
        if (string.IsNullOrWhiteSpace(alias) || string.IsNullOrWhiteSpace(targetFilePath) || string.IsNullOrWhiteSpace(indexed.FilePath))
        {
            return null;
        }

        var fromDir = Path.GetDirectoryName(indexed.FilePath);
        if (string.IsNullOrEmpty(fromDir)) return null;

        string relPath;
        try
        {
            relPath = Path.GetRelativePath(fromDir, targetFilePath).Replace('\\', '/');
        }
        catch
        {
            return null;
        }

        if (string.IsNullOrEmpty(relPath) || Path.IsPathRooted(relPath)) return null;
        if (!relPath.StartsWith("./", StringComparison.Ordinal) && !relPath.StartsWith("../", StringComparison.Ordinal))
        {
            relPath = "./" + relPath;
        }

        var ast = indexed.Ast;
        var insertLine = 0;
        if (ast.Imports.Count > 0)
        {
            for (var i = 0; i < ast.Imports.Count; i++)
            {
                if (ast.Imports[i].Line > insertLine) insertLine = ast.Imports[i].Line;
            }
        }
        else if (ast.UsingDirectives.Count > 0)
        {
            for (var i = 0; i < ast.UsingDirectives.Count; i++)
            {
                if (ast.UsingDirectives[i].Line > insertLine) insertLine = ast.UsingDirectives[i].Line;
            }
        }
        else if (!ast.NamespaceSpan.IsEmpty)
        {
            insertLine = Math.Max(1, ast.NamespaceSpan.EndLine);
        }

        var eol = indexed.SourceText.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var pos = new LspPosition(insertLine, 0);
        return new LspTextEdit(new LspRange(pos, pos), $"@import {alias} = \"{relPath}\";{eol}");
    }
}
