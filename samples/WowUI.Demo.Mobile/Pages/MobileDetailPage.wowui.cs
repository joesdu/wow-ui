using System.Globalization;
using WowUI.AntDesign.Mobile;
using WowUI.Core;
using WowUI.Style;

namespace WowUI.Demo.Mobile.Pages;

/// <summary>
/// Pushable second-level mobile detail page bound to <c>/detail/:topic</c> via <c>WowUI.Router</c>,
/// displaying live architecture/telemetry details, native clipboard export, and router back pop.
/// </summary>
public partial class MobileDetailPage : IThemeableComponent
{
    private static readonly AdmSegmentedOption[] s_topicOptions =
    [
        new("impeller", "Impeller"),
        new("device", "Device"),
        new("router", "Router")
    ];

    private MobileShowcaseApp Host => App ?? throw new InvalidOperationException("MobileDetailPage requires App host.");

    /// <summary>Selectable topic presets rendered by the top segmented control.</summary>
    public IReadOnlyList<AdmSegmentedOption> TopicOptions => s_topicOptions;

    /// <inheritdoc />
    public void ApplyTheme(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);

        var alias = theme.Alias;
        var token = AdmThemeToken.FromAlias(in alias);
        ApplyTheme(arena, in theme, in token, cache, 0u);
        var children = MountedChildren;
        for (var i = 0; i < children.Count; i++)
        {
            AdmThemeRegistry.ApplyThemeTree(children[i], arena, in theme, cache);
        }
    }

    private string NormalizedTopic()
        => string.IsNullOrWhiteSpace(Topic) ? "impeller" : Topic.Trim().ToLowerInvariant();

    private string TopicBadgeText() => NormalizedTopic() switch
    {
        "device" => "MOB-07b",
        "router" => "MOB-07c",
        "impeller" => "GPU 1.3",
        var custom => custom.ToUpperInvariant()
    };

    private string TopicTitle() => NormalizedTopic() switch
    {
        "device" => "Framework Mobile Device Services",
        "router" => "Declarative Mobile Router & Back Stack",
        "impeller" => "Native Impeller GPU Pipeline",
        var custom => $"Detail Topic: {custom}"
    };

    private string TopicSummary() => NormalizedTopic() switch
    {
        "device" => "Notifications, PCM AudioTrack synthesis, Camera2 capture, dynamic launcher aliases, and native OS Clipboard are provided directly by WowUI.Platform.Mobile and WowUI.Mobile.",
        "router" => "WowUI.Router integrates with WowUIContext's decoupled back channel so Android Predictive Back, iOS left-edge swipe back, and AdmNavBar unwind history automatically.",
        "impeller" => "Pure C# Flexbox layout + 6-stage DisplayList IR rendered natively via Flutter Impeller (Vulkan on Android, Metal on iOS) with VSync-paced fling momentum and auto-fading scrollbars.",
        var custom => $"Inspecting live WowUI mobile telemetry for route topic '{custom}'."
    };

    private string PrimaryHighlight() => NormalizedTopic() switch
    {
        "device" => "AndroidMobileDeviceService + IClipboard",
        "router" => "RouterDesignSystem + Transition 200ms",
        "impeller" => "6-Stage On-Demand DisplayList IR",
        _ => "Unified WowUIMobileSession"
    };

    private string SecondaryHighlight() => NormalizedTopic() switch
    {
        "device" => "Zero-reflection DI & Auto OnActivityResult",
        "router" => "Predictive Back + Edge Swipe Pop",
        "impeller" => "AChoreographer / CADisplayLink VSync",
        _ => "Ant Design Mobile v5 Token Theme"
    };

    private void HandleTopicSwitch(string nextTopic)
    {
        if (!string.Equals(NormalizedTopic(), nextTopic, StringComparison.OrdinalIgnoreCase))
        {
            Host.OpenDetail(nextTopic);
        }
    }

    private void HandleCopyDetail()
    {
        var summary = string.Create(
            CultureInfo.InvariantCulture,
            $"[{TopicTitle()}] {Host.CurrentRoutePath.Value} | {Host.TelemetryLine.Value} | Clicks={Host.ClickCount.Value}");
        Host.CopyTextToClipboard(summary);
    }

    private void HandleNavigateBack() => _ = Host.NavigateBack();
}
