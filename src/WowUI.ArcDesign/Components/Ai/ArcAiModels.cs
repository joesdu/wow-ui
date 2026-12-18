using System.Globalization;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Execution status shared by AI agent plan steps, tool invocations, handoffs, and pipeline stages.</summary>
public enum ArcAgentStepStatus : byte
{
    Pending = 0,
    Running = 1,
    Done = 2,
    Failed = 3
}

/// <summary>Live lifecycle phase of an AI agent displayed by <see cref="ArcAgentStatus"/>.</summary>
public enum ArcAgentPhase : byte
{
    Idle = 0,
    Thinking = 1,
    Running = 2,
    Waiting = 3,
    Done = 4,
    Error = 5
}

/// <summary>Trace event category displayed in <see cref="ArcAgentTimeline"/>.</summary>
public enum ArcAgentTraceKind : byte
{
    Thought = 0,
    ToolCall = 1,
    ToolResult = 2,
    Handoff = 3,
    Message = 4,
    Error = 5
}

/// <summary>Sentiment rating state for <see cref="ArcResponseFeedback"/>.</summary>
public enum ArcFeedbackRating : byte
{
    None = 0,
    Up = 1,
    Down = 2
}

/// <summary>Operational health status reported for an AI model provider in <see cref="ArcProviderStatus"/>.</summary>
public enum ArcProviderHealthStatus : byte
{
    Operational = 0,
    Degraded = 1,
    Outage = 2,
    Unknown = 3
}

/// <summary>Writing tone preset selectable in <see cref="ArcToneTuner"/>.</summary>
public enum ArcWritingTone : byte
{
    Professional = 0,
    Casual = 1,
    Concise = 2,
    Technical = 3,
    Friendly = 4
}

/// <summary>Writing length preset selectable in <see cref="ArcToneTuner"/> (Brief = short, Medium, Detailed = long).</summary>
public enum ArcWritingLength : byte
{
    Brief = 0,
    Medium = 1,
    Detailed = 2
}

/// <summary>Single searchable action entry displayed inside <see cref="ArcAiCommandPalette"/>.</summary>
public sealed record ArcAiCommandItem(
    string Id,
    string Title,
    string Group = "Commands",
    string? Description = null,
    string? Shortcut = null,
    ArcIconName Icon = ArcIconName.Sparkles,
    bool Disabled = false);

/// <summary>Single execution step displayed inside <see cref="ArcAgentPlan"/>.</summary>
public sealed record ArcAgentPlanStep(
    string Id,
    string Title,
    ArcAgentStepStatus Status = ArcAgentStepStatus.Pending,
    string? Detail = null,
    string? ToolName = null,
    int? DurationMs = null);

/// <summary>Single chronological trace event displayed inside <see cref="ArcAgentTimeline"/>.</summary>
public sealed record ArcAgentTraceEvent(
    string Id,
    ArcAgentTraceKind Kind,
    string Title,
    string? Detail = null,
    string? Timestamp = null,
    int? DurationMs = null,
    ArcAgentStepStatus Status = ArcAgentStepStatus.Done,
    string? ToolName = null);

/// <summary>Grounding citation source card rendered inside <see cref="ArcSourceCards"/>.</summary>
public sealed record ArcCitationSource(
    string Id,
    string Title,
    string Domain,
    string? Snippet = null,
    string? Url = null,
    int CitationIndex = 0,
    string? PublishedAt = null);

/// <summary>Clickable starter prompt suggestion rendered inside <see cref="ArcStarterPrompts"/>.</summary>
public sealed record ArcStarterPrompt(
    string Id,
    string Title,
    string Prompt,
    string? Category = null,
    ArcIconName Icon = ArcIconName.Sparkles);

/// <summary>Inline text or redacted entity span rendered inside <see cref="ArcPiiRedaction"/>.</summary>
public sealed record ArcPiiSegment(
    string Id,
    string Text,
    bool IsRedacted = false,
    string? EntityType = null);

/// <summary>API key entry managed inside <see cref="ArcProviderKeys"/>.</summary>
public sealed record ArcProviderKeyItem(
    string Id,
    string Provider,
    string Label,
    string KeyPrefix,
    string KeySuffix,
    string MaskedValue,
    string? FullValue = null,
    string? LastUsed = null,
    bool Active = true);

/// <summary>Provider operational telemetry entry displayed inside <see cref="ArcProviderStatus"/>.</summary>
public sealed record ArcProviderHealth(
    string Id,
    string Provider,
    string? Region = null,
    ArcProviderHealthStatus Status = ArcProviderHealthStatus.Operational,
    int LatencyMs = 0,
    double UptimePercent = 99.9,
    string? ActiveModel = null);

/// <summary>Checkable meeting follow-up item rendered inside <see cref="ArcMeetingSummary"/>.</summary>
public sealed record ArcMeetingActionItem(
    string Id,
    string Text,
    string? Owner = null,
    string? DueLabel = null,
    bool Completed = false);

/// <summary>Single pipeline stage rendered inside <see cref="ArcAiWorkflow"/>.</summary>
public sealed record ArcAiWorkflowStage(
    string Id,
    string Title,
    ArcAgentStepStatus Status = ArcAgentStepStatus.Pending,
    string? Subtitle = null,
    int? DurationMs = null,
    ArcIconName Icon = ArcIconName.Sparkles);

/// <summary>Zero-reflection formatting and GPU vector helpers shared across AI &amp; Agent components.</summary>
internal static class ArcAiHelper
{
    private const float Kappa = 0.55228475f;

    public static string FormatTokenCount(int tokens)
    {
        var safe = Math.Max(0, tokens);
        if (safe >= 1_000_000)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{safe / 1_000_000.0:0.##}M");
        }
        if (safe >= 1_000)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{safe / 1_000.0:0.#}K");
        }
        return safe.ToString("0", CultureInfo.InvariantCulture);
    }

    public static string FormatDurationMs(int ms)
    {
        var safe = Math.Max(0, ms);
        if (safe < 1000)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{safe}ms");
        }
        var seconds = safe / 1000.0;
        if (seconds < 60.0)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{seconds:0.0}s");
        }
        var mins = (int)(seconds / 60.0);
        var rem = (int)Math.Round(seconds - mins * 60.0);
        return string.Create(CultureInfo.InvariantCulture, $"{mins}m {rem:00}s");
    }

    public static string FormatDurationSeconds(double seconds)
    {
        if (!double.IsFinite(seconds) || seconds <= 0.0) return "0.0s";
        if (seconds < 60.0)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{seconds:0.0}s");
        }
        var mins = (int)(seconds / 60.0);
        var rem = (int)Math.Round(seconds - mins * 60.0);
        return string.Create(CultureInfo.InvariantCulture, $"{mins}m {rem:00}s");
    }

    public static string FormatTimerClock(double seconds)
    {
        if (!double.IsFinite(seconds) || seconds <= 0.0) return "0:00";
        var total = (int)Math.Floor(seconds);
        var mins = total / 60;
        var secs = total % 60;
        return string.Create(CultureInfo.InvariantCulture, $"{mins}:{secs:00}");
    }

    public static string FormatUsd(double usd)
    {
        if (!double.IsFinite(usd) || usd <= 0.0) return "$0.00";
        if (usd < 0.01)
        {
            return string.Create(CultureInfo.InvariantCulture, $"${usd:0.0000}");
        }
        if (usd < 100.0)
        {
            return string.Create(CultureInfo.InvariantCulture, $"${usd:0.00}");
        }
        return string.Create(CultureInfo.InvariantCulture, $"${usd:#,##0.00}");
    }

    public static ArcIconName StepStatusIcon(ArcAgentStepStatus status) => status switch
    {
        ArcAgentStepStatus.Running => ArcIconName.LoaderCircle,
        ArcAgentStepStatus.Done => ArcIconName.CircleCheck,
        ArcAgentStepStatus.Failed => ArcIconName.CircleX,
        _ => ArcIconName.Circle
    };

    public static string StepStatusLabel(ArcAgentStepStatus status) => status switch
    {
        ArcAgentStepStatus.Running => "Running",
        ArcAgentStepStatus.Done => "Done",
        ArcAgentStepStatus.Failed => "Failed",
        _ => "Pending"
    };

    public static string PhaseLabel(ArcAgentPhase phase) => phase switch
    {
        ArcAgentPhase.Thinking => "Thinking",
        ArcAgentPhase.Running => "Running",
        ArcAgentPhase.Waiting => "Waiting",
        ArcAgentPhase.Done => "Done",
        ArcAgentPhase.Error => "Error",
        _ => "Idle"
    };

    public static ArcIconName PhaseIcon(ArcAgentPhase phase) => phase switch
    {
        ArcAgentPhase.Thinking => ArcIconName.Brain,
        ArcAgentPhase.Running => ArcIconName.LoaderCircle,
        ArcAgentPhase.Waiting => ArcIconName.Clock,
        ArcAgentPhase.Done => ArcIconName.CircleCheck,
        ArcAgentPhase.Error => ArcIconName.CircleAlert,
        _ => ArcIconName.CircleDot
    };

    public static ArcIconName TraceKindIcon(ArcAgentTraceKind kind) => kind switch
    {
        ArcAgentTraceKind.Thought => ArcIconName.Brain,
        ArcAgentTraceKind.ToolCall => ArcIconName.Wrench,
        ArcAgentTraceKind.ToolResult => ArcIconName.Terminal,
        ArcAgentTraceKind.Handoff => ArcIconName.GitCompareArrows,
        ArcAgentTraceKind.Error => ArcIconName.CircleAlert,
        _ => ArcIconName.MessageSquare
    };

    public static string TraceKindLabel(ArcAgentTraceKind kind) => kind switch
    {
        ArcAgentTraceKind.Thought => "Thought",
        ArcAgentTraceKind.ToolCall => "Tool Call",
        ArcAgentTraceKind.ToolResult => "Result",
        ArcAgentTraceKind.Handoff => "Handoff",
        ArcAgentTraceKind.Error => "Error",
        _ => "Message"
    };

    public static string HealthStatusLabel(ArcProviderHealthStatus status) => status switch
    {
        ArcProviderHealthStatus.Operational => "Operational",
        ArcProviderHealthStatus.Degraded => "Degraded",
        ArcProviderHealthStatus.Outage => "Outage",
        _ => "Unknown"
    };

    public static string WritingToneLabel(ArcWritingTone tone) => tone switch
    {
        ArcWritingTone.Casual => "Casual",
        ArcWritingTone.Concise => "Concise",
        ArcWritingTone.Technical => "Technical",
        ArcWritingTone.Friendly => "Friendly",
        _ => "Professional"
    };

    public static string WritingLengthLabel(ArcWritingLength length) => length switch
    {
        ArcWritingLength.Brief => "Short",
        ArcWritingLength.Detailed => "Long",
        _ => "Medium"
    };

    public static string MaskProviderKey(ArcProviderKeyItem item)
    {
        if (!string.IsNullOrEmpty(item.MaskedValue))
        {
            return item.MaskedValue;
        }
        var prefix = item.KeyPrefix ?? string.Empty;
        var suffix = item.KeySuffix ?? string.Empty;
        return $"{prefix}••••••••{suffix}";
    }

    public static VectorPathLayer CreateFillLayer(
        VectorPath path,
        float viewBoxWidth,
        float viewBoxHeight,
        ColorRgba fillColor,
        float opacity = 1f)
        => new(
            path,
            ViewBoxWidth: viewBoxWidth,
            ViewBoxHeight: viewBoxHeight,
            FillRgba: fillColor.Packed,
            UseCurrentColorForFill: false,
            StrokeRgba: 0u,
            UseCurrentColorForStroke: false,
            StrokeWidth: 0f,
            FillRule: VectorFillRule.NonZero,
            StrokeCap: VectorStrokeCap.Round,
            StrokeJoin: VectorStrokeJoin.Round,
            Opacity: Math.Clamp(opacity, 0f, 1f));

    public static void AppendRoundedRect(VectorPathBuilder builder, float x, float y, float width, float height, float radius)
    {
        if (width <= 0.01f || height <= 0.01f) return;

        var r = Math.Clamp(radius, 0f, MathF.Min(width, height) * 0.5f);
        var x2 = x + width;
        var y2 = y + height;
        if (r <= 0.05f)
        {
            builder.MoveTo(x, y)
                .LineTo(x2, y)
                .LineTo(x2, y2)
                .LineTo(x, y2)
                .Close();
            return;
        }

        var k = r * Kappa;
        builder.MoveTo(x + r, y)
            .LineTo(x2 - r, y)
            .CubicTo(x2 - r + k, y, x2, y + r - k, x2, y + r)
            .LineTo(x2, y2 - r)
            .CubicTo(x2, y2 - r + k, x2 - r + k, y2, x2 - r, y2)
            .LineTo(x + r, y2)
            .CubicTo(x + r - k, y2, x, y2 - r + k, x, y2 - r)
            .LineTo(x, y + r)
            .CubicTo(x, y + r - k, x + r - k, y, x + r, y)
            .Close();
    }

    public static void AppendSelectiveRoundedRect(
        VectorPathBuilder builder,
        float x,
        float y,
        float width,
        float height,
        float leftRadius,
        float rightRadius)
    {
        if (width <= 0.01f || height <= 0.01f) return;

        var maxR = MathF.Min(width * 0.5f, height * 0.5f);
        var rl = Math.Clamp(leftRadius, 0f, maxR);
        var rr = Math.Clamp(rightRadius, 0f, maxR);
        var x2 = x + width;
        var y2 = y + height;

        if (rl <= 0.05f && rr <= 0.05f)
        {
            builder.MoveTo(x, y)
                .LineTo(x2, y)
                .LineTo(x2, y2)
                .LineTo(x, y2)
                .Close();
            return;
        }

        var kl = rl * Kappa;
        var kr = rr * Kappa;

        builder.MoveTo(x + rl, y)
            .LineTo(x2 - rr, y);
        if (rr > 0.05f)
        {
            builder.CubicTo(x2 - rr + kr, y, x2, y + rr - kr, x2, y + rr)
                .LineTo(x2, y2 - rr)
                .CubicTo(x2, y2 - rr + kr, x2 - rr + kr, y2, x2 - rr, y2);
        }
        else
        {
            builder.LineTo(x2, y2);
        }

        builder.LineTo(x + rl, y2);
        if (rl > 0.05f)
        {
            builder.CubicTo(x + rl - kl, y2, x, y2 - rl + kl, x, y2 - rl)
                .LineTo(x, y + rl)
                .CubicTo(x, y + rl - kl, x + rl - kl, y, x + rl, y);
        }
        else
        {
            builder.LineTo(x, y);
        }
        builder.Close();
    }
}
