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

                var linePos = new LinePosition(Math.Max(0, diag.Line - 1), Math.Max(0, diag.Column - 1));
                var span = new LinePositionSpan(linePos, new LinePosition(linePos.Line, linePos.Character + Math.Max(1, diag.Length)));
                var location = Location.Create(doc.FilePath, new TextSpan(0, 0), span);
                spc.ReportDiagnostic(Diagnostic.Create(descriptor, location));
            }

            if (doc.TemplateRoot == null) return;

            var generated = WowUiCodeEmitter.EmitComponentCode(doc);
            spc.AddSource($"{doc.ComponentName}.wowui.g.cs", SourceText.From(generated, Encoding.UTF8));
        });
    }
}
