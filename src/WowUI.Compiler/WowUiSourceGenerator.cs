using System;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using WowUI.Compiler.Core;

namespace WowUI.Compiler;

/// <summary>
/// Roslyn Incremental Source Generator compiling .wowui single-file components
/// into zero-reflection, Native AOT compatible C# 15 partial classes + Token CSS-in-C# factories.
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed class WowUiSourceGenerator : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var wowuiFiles = context.AdditionalTextsProvider
            .Where(static file => file.Path.EndsWith(".wowui", StringComparison.OrdinalIgnoreCase))
            .Select(static (file, ct) =>
            {
                var text = file.GetText(ct)?.ToString() ?? string.Empty;
                return WowUiParser.Parse(file.Path, text);
            });

        context.RegisterSourceOutput(wowuiFiles, static (spc, doc) =>
        {
            foreach (var diag in doc.Diagnostics)
            {
                var severity = diag.Severity switch
                {
                    WowDiagnosticSeverity.Error => DiagnosticSeverity.Error,
                    WowDiagnosticSeverity.Warning => DiagnosticSeverity.Warning,
                    _ => DiagnosticSeverity.Info
                };

                var descriptor = new DiagnosticDescriptor(
                    diag.Code,
                    "WowUI Compiler",
                    diag.Message,
                    "WowUI.Compiler",
                    severity,
                    isEnabledByDefault: true);

                var clampedStart = Math.Max(0, Math.Min(diag.StartOffset, doc.SourceLength));
                var clampedLength = Math.Max(0, Math.Min(diag.Length, doc.SourceLength - clampedStart));
                var textSpan = new TextSpan(clampedStart, clampedLength);

                var startPos = new LinePosition(Math.Max(0, diag.Line - 1), Math.Max(0, diag.Column - 1));
                var endLine = Math.Max(startPos.Line, diag.EndLine - 1);
                var endCol = endLine == startPos.Line
                    ? Math.Max(startPos.Character, diag.EndColumn - 1)
                    : Math.Max(0, diag.EndColumn - 1);
                var lineSpan = new LinePositionSpan(startPos, new LinePosition(endLine, endCol));

                var location = Location.Create(doc.FilePath, textSpan, lineSpan);
                spc.ReportDiagnostic(Diagnostic.Create(descriptor, location));
            }

            if (doc.TemplateRoot == null) return;

            var generated = WowUiCodeEmitter.EmitComponentCode(doc);
            spc.AddSource($"{doc.ComponentName}.wowui.g.cs", SourceText.From(generated, Encoding.UTF8));
        });
    }
}
