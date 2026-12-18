using System;
using System.Text;
using Microsoft.CodeAnalysis;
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
    public const string SourceInput = "WowUiSourceInput";
    public const string EmittedOutput = "WowUiEmittedOutput";
}

/// <summary>
/// Roslyn Incremental Source Generator compiling .wowui single-file components
/// into zero-reflection, Native AOT compatible C# partial classes + Token CSS-in-C# factories.
/// Uses pure value-equatable pipeline models so modifying unrelated C# files hits Roslyn's
/// incremental cache (<c>IncrementalStepRunReason.Cached</c>) without re-parsing or re-emitting.
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed class WowUiSourceGenerator : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var buildOptions = context.AnalyzerConfigOptionsProvider
            .Select(static (provider, _) => ResolveBuildOptions(provider.GlobalOptions));

        var wowuiInputs = context.AdditionalTextsProvider
            .Where(static file => file.Path.EndsWith(".wowui", StringComparison.OrdinalIgnoreCase))
            .Select(static (file, ct) => new WowUiSourceInput(file.Path, file.GetText(ct)?.ToString() ?? string.Empty))
            .WithTrackingName(WowUiGeneratorSteps.SourceInput);

        var emittedOutputs = wowuiInputs
            .Combine(buildOptions)
            .Select(static (pair, _) => CompileInput(pair.Left, pair.Right))
            .WithTrackingName(WowUiGeneratorSteps.EmittedOutput);

        context.RegisterSourceOutput(emittedOutputs, static (spc, output) =>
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
                    diag.Message,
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

                var location = Location.Create(output.FilePath, textSpan, lineSpan);
                spc.ReportDiagnostic(Diagnostic.Create(descriptor, location));
            }

            if (output.GeneratedCode is null) return;

            spc.AddSource(output.HintName, SourceText.From(output.GeneratedCode, Encoding.UTF8));
        });
    }

    private static WowUiBuildOptions ResolveBuildOptions(AnalyzerConfigOptions globalOptions)
    {
        if (globalOptions.TryGetValue("build_property.WowUIResolvedCompilationMode", out var resolved)
            && !string.IsNullOrWhiteSpace(resolved))
        {
            return new WowUiBuildOptions(NormalizeModeName(resolved));
        }

        if (globalOptions.TryGetValue("build_property.WowUICompilationMode", out var configured)
            && !string.IsNullOrWhiteSpace(configured)
            && !configured.Trim().Equals("Auto", StringComparison.OrdinalIgnoreCase))
        {
            return new WowUiBuildOptions(NormalizeModeName(configured));
        }

        if (globalOptions.TryGetValue("build_property.PublishAot", out var pubAot)
            && pubAot.Trim().Equals("true", StringComparison.OrdinalIgnoreCase))
        {
            return new WowUiBuildOptions("Aot");
        }

        if (globalOptions.TryGetValue("build_property.PublishTrimmed", out var pubTrim)
            && pubTrim.Trim().Equals("true", StringComparison.OrdinalIgnoreCase))
        {
            return new WowUiBuildOptions("TrimmedJit");
        }

        return new WowUiBuildOptions("Jit");
    }

    private static string NormalizeModeName(string raw)
    {
        var trimmed = raw.Trim();
        if (trimmed.Equals("Aot", StringComparison.OrdinalIgnoreCase)) return "Aot";
        if (trimmed.Equals("TrimmedJit", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("Trimmed", StringComparison.OrdinalIgnoreCase)) return "TrimmedJit";
        return "Jit";
    }

    private static WowUiEmittedOutput CompileInput(WowUiSourceInput input, WowUiBuildOptions buildOptions)
    {
        var doc = WowUiParser.Parse(input.FilePath, input.SourceText);
        var diags = doc.Diagnostics.Count == 0
            ? Array.Empty<WowUiDiagnosticItem>()
            : new WowUiDiagnosticItem[doc.Diagnostics.Count];

        for (var i = 0; i < doc.Diagnostics.Count; i++)
        {
            var d = doc.Diagnostics[i];
            var clampedStart = Math.Max(0, Math.Min(d.StartOffset, doc.SourceLength));
            var clampedLength = Math.Max(0, Math.Min(d.Length, doc.SourceLength - clampedStart));
            diags[i] = new WowUiDiagnosticItem(
                d.Code,
                d.Message,
                d.Severity,
                clampedStart,
                clampedLength,
                d.Line,
                d.Column,
                d.EndLine,
                d.EndColumn);
        }

        var generatedCode = doc.TemplateRoot is not null
            ? WowUiCodeEmitter.EmitComponentCode(doc, buildOptions.ModeName)
            : null;

        return new WowUiEmittedOutput(
            doc.FilePath,
            BuildUniqueHintName(doc),
            generatedCode,
            diags);
    }

    private static string BuildUniqueHintName(WowUiDocument doc)
    {
        var nsPrefix = string.IsNullOrEmpty(doc.Namespace) ? string.Empty : doc.Namespace + ".";
        var hash = ComputePathHash(doc.FilePath);
        return $"{nsPrefix}{doc.ComponentName}_{hash:x8}.wowui.g.cs";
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

    private readonly struct WowUiBuildOptions : IEquatable<WowUiBuildOptions>
    {
        public string ModeName { get; }

        public WowUiBuildOptions(string modeName)
        {
            ModeName = modeName ?? "Jit";
        }

        public bool Equals(WowUiBuildOptions other)
            => string.Equals(ModeName, other.ModeName, StringComparison.Ordinal);

        public override bool Equals(object? obj) => obj is WowUiBuildOptions other && Equals(other);

        public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(ModeName);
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

    private readonly struct WowUiDiagnosticItem : IEquatable<WowUiDiagnosticItem>
    {
        public string Code { get; }
        public string Message { get; }
        public WowDiagnosticSeverity Severity { get; }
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
            int startOffset,
            int length,
            int line,
            int column,
            int endLine,
            int endColumn)
        {
            Code = code;
            Message = message;
            Severity = severity;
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
        public WowUiDiagnosticItem[] Diagnostics { get; }

        public WowUiEmittedOutput(
            string filePath,
            string hintName,
            string? generatedCode,
            WowUiDiagnosticItem[] diagnostics)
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
            if (!string.Equals(FilePath, other.FilePath, StringComparison.Ordinal) ||
                !string.Equals(HintName, other.HintName, StringComparison.Ordinal) ||
                !string.Equals(GeneratedCode, other.GeneratedCode, StringComparison.Ordinal) ||
                Diagnostics.Length != other.Diagnostics.Length)
            {
                return false;
            }

            for (var i = 0; i < Diagnostics.Length; i++)
            {
                if (!Diagnostics[i].Equals(other.Diagnostics[i])) return false;
            }

            return true;
        }

        public override bool Equals(object? obj) => Equals(obj as WowUiEmittedOutput);

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = StringComparer.Ordinal.GetHashCode(FilePath);
                hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(HintName);
                hash = (hash * 397) ^ (GeneratedCode is not null ? StringComparer.Ordinal.GetHashCode(GeneratedCode) : 0);
                hash = (hash * 397) ^ Diagnostics.Length;
                for (var i = 0; i < Diagnostics.Length; i++)
                {
                    hash = (hash * 397) ^ Diagnostics[i].GetHashCode();
                }
                return hash;
            }
        }
    }
}
