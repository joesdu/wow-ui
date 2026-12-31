using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Json;
using WowUI.Core;
using WowUI.Rendering.Abstractions;

namespace WowUI.Platform.Abstractions;

/// <summary>Presentation region of a mobile Dynamic Island / Live Activity surface.</summary>
public enum LiveActivityRegion : byte
{
    /// <summary>Compact horizontal pill astride the TrueDepth sensor / status bar.</summary>
    Compact = 0,

    /// <summary>Minimal circular/oval badge when multiple Live Activities compete.</summary>
    Minimal = 1,

    /// <summary>Expanded interactive card revealed on long-press / tap.</summary>
    Expanded = 2,

    /// <summary>Lock Screen / Notification Center banner presentation.</summary>
    LockScreen = 3
}

/// <summary>
/// Cross-platform state specification for starting or updating an iOS Dynamic Island (<c>ActivityKit</c>)
/// or Android Live Update / Promoted Ongoing capsule. Can be constructed directly or extracted automatically
/// with zero reflection from any <c>@liveActivity</c> <c>.wowui</c> component (<see cref="IWowLiveActivityComponent"/>).
/// </summary>
public sealed record MobileLiveActivitySpec
{
    /// <summary>Application-unique instance key for this activity (for example <c>"order-1024"</c>).</summary>
    public required string ActivityId { get; init; }

    /// <summary>Logical Live Activity widget type identifier (defaults to <c>"Default"</c> or component name).</summary>
    public string ActivityType { get; init; } = "Default";

    /// <summary>Primary headline shown in expanded and Lock Screen presentations.</summary>
    public string Title { get; init; } = string.Empty;

    /// <summary>Secondary status description shown in expanded and notification banner views.</summary>
    public string? Subtitle { get; init; }

    /// <summary>Short label or status badge shown on the leading side of the compact pill.</summary>
    public string? CompactLeading { get; init; }

    /// <summary>Short metric/ETA text shown on the trailing side of the compact pill (and Android 16+ status-bar chip).</summary>
    public string? CompactTrailing { get; init; }

    /// <summary>Ultra-short 1–3 character glyph or metric shown in the minimal Dynamic Island slot.</summary>
    public string? MinimalText { get; init; }

    /// <summary>Optional normalized progress value in <c>[0.0, 1.0]</c>.</summary>
    public float? Progress01 { get; init; }

    /// <summary>Optional remaining countdown duration in seconds for OS-driven zero-wake countdown timers.</summary>
    public int? CountdownSeconds { get; init; }

    /// <summary>Optional deep-link URI opened when the user taps the Dynamic Island or Live Update banner (e.g. <c>"wowui://detail/order"</c>).</summary>
    public string? DeepLinkUri { get; init; }

    /// <summary>Optional Apple App Group container identifier for sharing offscreen PNG snapshots.</summary>
    public string? AppGroupId { get; init; }

    /// <summary>Optional hex accent color (e.g. <c>"#1677FF"</c>) tinting progress bars and status indicators.</summary>
    public string? AccentColorHex { get; init; }

    /// <summary>
    /// Optional offscreen CPU-rasterized <see cref="DecodedImage"/> bitmaps keyed by slot name (matching <c>data-snapshot-slot="..."</c>
    /// in <c>@liveActivity</c> <c>.wowui</c> templates). Persisted as PNG files inside the shared App Group directory so rich charts/sparklines
    /// never count against Apple ActivityKit's 4 KB state payload budget.
    /// </summary>
    public IReadOnlyDictionary<string, DecodedImage>? OffscreenSnapshots { get; init; }

    /// <summary>Optional factory mounting the live <c>.wowui</c> component inside in-app <c>AdmDynamicIsland</c> previews.</summary>
    public Func<WowComponent>? InAppComponentFactory { get; init; }
}

/// <summary>Outcome returned by <see cref="IMobileLiveActivityService"/> start/update/end operations.</summary>
public readonly record struct MobileLiveActivityResult(
    bool Success,
    string ActivityId,
    int PayloadBytes,
    bool DispatchedToNativeOs,
    string Message);

/// <summary>Immutable runtime snapshot of an active Live Activity / Dynamic Island session.</summary>
public sealed record MobileLiveActivityRecord(
    string ActivityId,
    string ActivityType,
    string Title,
    string? Subtitle,
    string CompactLeading,
    string CompactTrailing,
    string MinimalText,
    float? Progress01,
    int? CountdownSeconds,
    string? DeepLinkUri,
    string? AccentColorHex,
    string JsonPayload,
    int PayloadByteCount,
    IReadOnlyDictionary<string, string> PersistedSnapshotPaths,
    IReadOnlyDictionary<string, DecodedImage> SnapshotImages,
    Func<WowComponent>? InAppComponentFactory,
    long UpdatedAtUnixMillis);

/// <summary>
/// Cross-platform Dynamic Island (iOS 16.2+ <c>ActivityKit</c>) and Android Live Updates (Android 16+ Promoted Ongoing
/// status-bar chip + API 24+ ongoing progress notification) service, with zero-reflection <c>@liveActivity</c> <c>.wowui</c> component support.
/// </summary>
public interface IMobileLiveActivityService : IDisposable
{
    /// <summary>Hard UTF-8 JSON byte ceiling enforced by Apple <c>ActivityKit</c> (<c>4,096</c> bytes).</summary>
    const int MaxActivityKitPayloadBytes = 4096;

    /// <summary>True when backed by a live mobile OS bridge (iOS ActivityKit or Android NotificationManager).</summary>
    bool IsNativeRuntime { get; }

    /// <summary>True when the host OS supports system-level Dynamic Island or promoted status-bar Live Updates.</summary>
    bool IsOsLiveSurfaceAvailable { get; }

    /// <summary>Snapshot of all currently active Live Activities ordered from newest to oldest.</summary>
    IReadOnlyList<MobileLiveActivityRecord> ActiveActivities { get; }

    /// <summary>Most recently updated active Live Activity, or <see langword="null"/> when none are active.</summary>
    MobileLiveActivityRecord? PrimaryActivity { get; }

    /// <summary>Raised on the UI/caller thread whenever active Live Activities are started, updated, or ended.</summary>
    event Action<MobileLiveActivityRecord?>? ActivityChanged;

    /// <summary>Starts a new Live Activity or updates an existing one with the same <see cref="MobileLiveActivitySpec.ActivityId"/>.</summary>
    ValueTask<MobileLiveActivityResult> StartOrUpdateAsync(
        MobileLiveActivitySpec spec,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Extracts strongly-typed <c>@param</c> state from a <c>@liveActivity</c> <c>.wowui</c> <paramref name="component"/> with zero reflection,
    /// persists any <paramref name="offscreenSnapshots"/> to the App Group container, validates the 4 KB ActivityKit budget,
    /// and starts or updates the Dynamic Island / Live Update session.
    /// </summary>
    ValueTask<MobileLiveActivityResult> StartOrUpdateComponentAsync<TComponent>(
        string activityId,
        TComponent component,
        IReadOnlyDictionary<string, DecodedImage>? offscreenSnapshots = null,
        string? deepLinkUri = null,
        Func<WowComponent>? inAppPreviewFactory = null,
        CancellationToken cancellationToken = default)
        where TComponent : WowComponent, IWowLiveActivityComponent;

    /// <summary>Ends the Live Activity identified by <paramref name="activityId"/>.</summary>
    ValueTask<bool> EndAsync(string activityId, bool dismissImmediately = true, CancellationToken cancellationToken = default);

    /// <summary>Ends all currently active Live Activities.</summary>
    ValueTask EndAllAsync(bool dismissImmediately = true, CancellationToken cancellationToken = default);
}

/// <summary>
/// Zero-reflection UTF-8 JSON state serializer and App Group PNG snapshot writer shared across iOS, Android, and Headless
/// <see cref="IMobileLiveActivityService"/> implementations. Produces flat JSON objects matching compiler-emitted Swift <c>Codable ContentState</c>.
/// </summary>
public static class LiveActivityPayloadSerializer
{
    /// <summary>Canonical subdirectory inside an App Group or cache container holding offscreen PNG snapshots.</summary>
    public const string SnapshotSubdirectoryName = "wowui-live-snapshots";

    private static readonly Dictionary<string, string> s_emptyPaths = [];
    private static readonly Dictionary<string, DecodedImage> s_emptyImages = [];

    /// <summary>
    /// Serializes a <c>@liveActivity</c> <c>.wowui</c> component's state and persists optional offscreen PNG snapshots into
    /// <paramref name="containerBaseDirectory"/>, returning both the UTF-8 JSON string and normalized <see cref="MobileLiveActivityRecord"/>.
    /// </summary>
    public static bool TryBuildFromComponent(
        string activityId,
        IWowLiveActivityComponent component,
        IReadOnlyDictionary<string, DecodedImage>? offscreenSnapshots,
        string? deepLinkUri,
        string containerBaseDirectory,
        Func<WowComponent>? inAppFactory,
        out MobileLiveActivityRecord? record,
        out byte[] utf8Json,
        out string? budgetError)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(activityId);
        ArgumentNullException.ThrowIfNull(component);

        var collector = new ComponentFieldCollector();
        component.WriteLiveActivityState(collector);

        var persistedFiles = PersistSnapshots(activityId, offscreenSnapshots, containerBaseDirectory, out var persistedFullPaths);
        var buffer = new ArrayBufferWriter<byte>(512);
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            foreach (var kv in collector.Strings)
            {
                writer.WriteString(kv.Key, kv.Value ?? string.Empty);
            }
            foreach (var kv in collector.Doubles)
            {
                writer.WriteNumber(kv.Key, kv.Value);
            }
            foreach (var kv in collector.Ints)
            {
                writer.WriteNumber(kv.Key, kv.Value);
            }
            foreach (var kv in collector.Bools)
            {
                writer.WriteBoolean(kv.Key, kv.Value);
            }
            if (persistedFiles.Count > 0)
            {
                writer.WriteStartObject("__snapshots");
                foreach (var kv in persistedFiles)
                {
                    writer.WriteString(kv.Key, kv.Value);
                }
                writer.WriteEndObject();
            }
            if (!string.IsNullOrWhiteSpace(deepLinkUri))
            {
                writer.WriteString("__deepLink", deepLinkUri);
            }
            writer.WriteEndObject();
        }

        utf8Json = buffer.WrittenSpan.ToArray();
        if (utf8Json.Length > IMobileLiveActivityService.MaxActivityKitPayloadBytes)
        {
            record = null;
            budgetError = string.Create(
                CultureInfo.InvariantCulture,
                $"Live Activity JSON payload ({utf8Json.Length} bytes) exceeds Apple ActivityKit's {IMobileLiveActivityService.MaxActivityKitPayloadBytes}-byte ceiling. Move large visuals into OffscreenSnapshots.");
            return false;
        }

        budgetError = null;
        var title = collector.ResolveFirstString(["Title", "Headline", "Name"], fallback: component.LiveActivityTypeId);
        var subtitle = collector.ResolveOptionalString(["Subtitle", "Description", "Detail", "StatusText"]);
        var leading = collector.ResolveFirstString(["CompactLeading", "Leading", "Badge"], fallback: "LIVE");
        var trailing = collector.ResolveFirstString(["CompactTrailing", "Trailing", "Eta", "EtaText", "Status"], fallback: string.Empty);
        var minimal = collector.ResolveFirstString(["MinimalText", "Minimal", "ShortText"], fallback: trailing.Length > 0 ? trailing : "●");
        var accent = collector.ResolveOptionalString(["AccentColorHex", "AccentColor"]);
        var progress = collector.ResolveOptionalFloat(["Progress", "Progress01", "Completion"]);
        var countdown = collector.ResolveOptionalInt(["CountdownSeconds", "RemainingSeconds", "EtaSeconds"]);

        record = new MobileLiveActivityRecord(
            ActivityId: activityId,
            ActivityType: component.LiveActivityTypeId,
            Title: title,
            Subtitle: subtitle,
            CompactLeading: leading,
            CompactTrailing: trailing,
            MinimalText: minimal,
            Progress01: progress.HasValue ? Math.Clamp(progress.Value, 0f, 1f) : null,
            CountdownSeconds: countdown,
            DeepLinkUri: deepLinkUri,
            AccentColorHex: accent,
            JsonPayload: Encoding.UTF8.GetString(utf8Json),
            PayloadByteCount: utf8Json.Length,
            PersistedSnapshotPaths: persistedFullPaths,
            SnapshotImages: CopyImageMap(offscreenSnapshots),
            InAppComponentFactory: inAppFactory,
            UpdatedAtUnixMillis: DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        return true;
    }

    /// <summary>Serializes a declarative <see cref="MobileLiveActivitySpec"/> and persists any offscreen PNG snapshots.</summary>
    public static bool TryBuildFromSpec(
        MobileLiveActivitySpec spec,
        string containerBaseDirectory,
        out MobileLiveActivityRecord? record,
        out byte[] utf8Json,
        out string? budgetError)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentException.ThrowIfNullOrWhiteSpace(spec.ActivityId);

        var persistedFiles = PersistSnapshots(spec.ActivityId, spec.OffscreenSnapshots, containerBaseDirectory, out var persistedFullPaths);
        var buffer = new ArrayBufferWriter<byte>(512);
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("Title", spec.Title ?? string.Empty);
            if (!string.IsNullOrEmpty(spec.Subtitle)) writer.WriteString("Subtitle", spec.Subtitle);
            if (!string.IsNullOrEmpty(spec.CompactLeading)) writer.WriteString("CompactLeading", spec.CompactLeading);
            if (!string.IsNullOrEmpty(spec.CompactTrailing)) writer.WriteString("CompactTrailing", spec.CompactTrailing);
            if (!string.IsNullOrEmpty(spec.MinimalText)) writer.WriteString("MinimalText", spec.MinimalText);
            if (spec.Progress01 is { } p) writer.WriteNumber("Progress", Math.Clamp(p, 0f, 1f));
            if (spec.CountdownSeconds is { } sec) writer.WriteNumber("CountdownSeconds", sec);
            if (!string.IsNullOrEmpty(spec.AccentColorHex)) writer.WriteString("AccentColorHex", spec.AccentColorHex);
            if (persistedFiles.Count > 0)
            {
                writer.WriteStartObject("__snapshots");
                foreach (var kv in persistedFiles)
                {
                    writer.WriteString(kv.Key, kv.Value);
                }
                writer.WriteEndObject();
            }
            if (!string.IsNullOrWhiteSpace(spec.DeepLinkUri))
            {
                writer.WriteString("__deepLink", spec.DeepLinkUri);
            }
            writer.WriteEndObject();
        }

        utf8Json = buffer.WrittenSpan.ToArray();
        if (utf8Json.Length > IMobileLiveActivityService.MaxActivityKitPayloadBytes)
        {
            record = null;
            budgetError = string.Create(
                CultureInfo.InvariantCulture,
                $"Live Activity JSON payload ({utf8Json.Length} bytes) exceeds Apple ActivityKit's {IMobileLiveActivityService.MaxActivityKitPayloadBytes}-byte ceiling.");
            return false;
        }

        budgetError = null;
        var leading = !string.IsNullOrWhiteSpace(spec.CompactLeading) ? spec.CompactLeading! : "LIVE";
        var trailing = spec.CompactTrailing ?? (spec.Progress01 is { } pr ? string.Create(CultureInfo.InvariantCulture, $"{pr * 100f:F0}%") : string.Empty);
        var minimal = !string.IsNullOrWhiteSpace(spec.MinimalText) ? spec.MinimalText! : (trailing.Length > 0 ? trailing : "●");

        record = new MobileLiveActivityRecord(
            ActivityId: spec.ActivityId,
            ActivityType: spec.ActivityType,
            Title: spec.Title ?? string.Empty,
            Subtitle: spec.Subtitle,
            CompactLeading: leading,
            CompactTrailing: trailing,
            MinimalText: minimal,
            Progress01: spec.Progress01.HasValue ? Math.Clamp(spec.Progress01.Value, 0f, 1f) : null,
            CountdownSeconds: spec.CountdownSeconds,
            DeepLinkUri: spec.DeepLinkUri,
            AccentColorHex: spec.AccentColorHex,
            JsonPayload: Encoding.UTF8.GetString(utf8Json),
            PayloadByteCount: utf8Json.Length,
            PersistedSnapshotPaths: persistedFullPaths,
            SnapshotImages: CopyImageMap(spec.OffscreenSnapshots),
            InAppComponentFactory: spec.InAppComponentFactory,
            UpdatedAtUnixMillis: DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        return true;
    }

    private static Dictionary<string, string> PersistSnapshots(
        string activityId,
        IReadOnlyDictionary<string, DecodedImage>? snapshots,
        string containerBaseDir,
        out IReadOnlyDictionary<string, string> fullPaths)
    {
        if (snapshots is null || snapshots.Count == 0)
        {
            fullPaths = s_emptyPaths;
            return [];
        }

        var shortNames = new Dictionary<string, string>(snapshots.Count, StringComparer.Ordinal);
        var resolvedPaths = new Dictionary<string, string>(snapshots.Count, StringComparer.Ordinal);
        var snapDir = Path.Combine(containerBaseDir, SnapshotSubdirectoryName);
        Directory.CreateDirectory(snapDir);

        var safeId = SanitizeFileToken(activityId);
        foreach (var kv in snapshots)
        {
            if (string.IsNullOrWhiteSpace(kv.Key) || kv.Value is null)
            {
                continue;
            }

            var fileName = string.Concat(safeId, "_", SanitizeFileToken(kv.Key), ".png");
            var fullPath = Path.Combine(snapDir, fileName);
            PngImageEncoder.SaveToFile(kv.Value, fullPath);
            shortNames[kv.Key] = fileName;
            resolvedPaths[kv.Key] = fullPath;
        }

        fullPaths = resolvedPaths;
        return shortNames;
    }

    private static Dictionary<string, DecodedImage> CopyImageMap(IReadOnlyDictionary<string, DecodedImage>? src)
    {
        if (src is null || src.Count == 0)
        {
            return s_emptyImages;
        }

        var copy = new Dictionary<string, DecodedImage>(src.Count, StringComparer.Ordinal);
        foreach (var kv in src)
        {
            if (!string.IsNullOrWhiteSpace(kv.Key) && kv.Value is not null)
            {
                copy[kv.Key] = kv.Value;
            }
        }
        return copy;
    }

    private static string SanitizeFileToken(string raw)
    {
        var sb = new StringBuilder(raw.Length);
        for (var i = 0; i < raw.Length; i++)
        {
            var c = raw[i];
            sb.Append(char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_');
        }
        return sb.Length > 0 ? sb.ToString() : "slot";
    }

    private sealed class ComponentFieldCollector : IWowLiveActivityStateSink
    {
        public Dictionary<string, string?> Strings { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, double> Doubles { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, long> Ints { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, bool> Bools { get; } = new(StringComparer.Ordinal);

        public void WriteString(string name, string? value) => Strings[name] = value;

        public void WriteDouble(string name, double value)
        {
            if (double.IsFinite(value))
            {
                Doubles[name] = value;
            }
        }

        public void WriteInt64(string name, long value) => Ints[name] = value;

        public void WriteBoolean(string name, bool value) => Bools[name] = value;

        public string ResolveFirstString(ReadOnlySpan<string> candidates, string fallback)
        {
            for (var i = 0; i < candidates.Length; i++)
            {
                foreach (var kv in Strings)
                {
                    if (string.Equals(kv.Key, candidates[i], StringComparison.OrdinalIgnoreCase)
                        && !string.IsNullOrWhiteSpace(kv.Value))
                    {
                        return kv.Value!;
                    }
                }
            }
            return fallback;
        }

        public string? ResolveOptionalString(ReadOnlySpan<string> candidates)
        {
            for (var i = 0; i < candidates.Length; i++)
            {
                foreach (var kv in Strings)
                {
                    if (string.Equals(kv.Key, candidates[i], StringComparison.OrdinalIgnoreCase)
                        && !string.IsNullOrWhiteSpace(kv.Value))
                    {
                        return kv.Value;
                    }
                }
            }
            return null;
        }

        public float? ResolveOptionalFloat(ReadOnlySpan<string> candidates)
        {
            for (var i = 0; i < candidates.Length; i++)
            {
                foreach (var kv in Doubles)
                {
                    if (string.Equals(kv.Key, candidates[i], StringComparison.OrdinalIgnoreCase))
                    {
                        return (float)kv.Value;
                    }
                }
            }
            return null;
        }

        public int? ResolveOptionalInt(ReadOnlySpan<string> candidates)
        {
            for (var i = 0; i < candidates.Length; i++)
            {
                foreach (var kv in Ints)
                {
                    if (string.Equals(kv.Key, candidates[i], StringComparison.OrdinalIgnoreCase))
                    {
                        return (int)Math.Clamp(kv.Value, int.MinValue, int.MaxValue);
                    }
                }
                foreach (var kv in Doubles)
                {
                    if (string.Equals(kv.Key, candidates[i], StringComparison.OrdinalIgnoreCase))
                    {
                        return (int)Math.Round(kv.Value);
                    }
                }
            }
            return null;
        }
    }
}

/// <summary>
/// Pure-CPU anti-aliased mini sparkline / area chart rasterizer safe to invoke from iOS background tasks
/// (zero Metal / OpenGL GPU calls, preventing iOS background GPU termination) for Dynamic Island <c>data-snapshot-slot</c> visuals.
/// </summary>
public static class LiveActivityMiniChartRasterizer
{
    /// <summary>
    /// Renders a smooth anti-aliased area sparkline of <paramref name="samples"/> into a compact premultiplied RGBA8888 <see cref="DecodedImage"/>.
    /// </summary>
    public static DecodedImage RenderSparkline(
        ReadOnlySpan<float> samples,
        int width = 160,
        int height = 48,
        byte accentR = 56,
        byte accentG = 189,
        byte accentB = 248)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);

        var pixels = new byte[checked(width * height * 4)];
        if (samples.IsEmpty)
        {
            return DecodedImage.CreateFromOwnedBuffer(width, height, pixels, isPremultiplied: true);
        }

        var min = float.MaxValue;
        var max = float.MinValue;
        for (var i = 0; i < samples.Length; i++)
        {
            var v = float.IsFinite(samples[i]) ? samples[i] : 0f;
            if (v < min) min = v;
            if (v > max) max = v;
        }

        var range = MathF.Max(1e-4f, max - min);
        var padY = MathF.Max(3f, height * 0.14f);
        var plotH = MathF.Max(2f, height - (padY * 2f));

        for (var x = 0; x < width; x++)
        {
            var normX = samples.Length == 1 ? 0f : (x / (float)Math.Max(1, width - 1)) * (samples.Length - 1);
            var idx0 = Math.Clamp((int)MathF.Floor(normX), 0, samples.Length - 1);
            var idx1 = Math.Clamp(idx0 + 1, 0, samples.Length - 1);
            var frac = normX - idx0;
            var val = samples[idx0] + ((samples[idx1] - samples[idx0]) * frac);
            var normY = (val - min) / range;
            var lineY = (height - padY) - (normY * plotH);

            for (var y = 0; y < height; y++)
            {
                var dist = y - lineY;
                float alpha01;
                if (MathF.Abs(dist) <= 1.35f)
                {
                    // Crisp anti-aliased stroke crest
                    alpha01 = Math.Clamp(1.35f - MathF.Abs(dist), 0f, 1f);
                }
                else if (dist > 1.35f)
                {
                    // Soft vertical gradient fill below curve
                    var fillT = 1f - Math.Clamp((y - lineY) / MathF.Max(1f, height - lineY), 0f, 1f);
                    alpha01 = 0.36f * fillT * fillT;
                }
                else
                {
                    continue;
                }

                var a = (byte)Math.Clamp((int)MathF.Round(alpha01 * 255f), 0, 255);
                if (a == 0) continue;

                var p = ((y * width) + x) * 4;
                pixels[p] = (byte)(((accentR * a) + 127) / 255);
                pixels[p + 1] = (byte)(((accentG * a) + 127) / 255);
                pixels[p + 2] = (byte)(((accentB * a) + 127) / 255);
                pixels[p + 3] = a;
            }
        }

        return DecodedImage.CreateFromOwnedBuffer(width, height, pixels, isPremultiplied: true);
    }
}

/// <summary>
/// Deterministic headless <see cref="IMobileLiveActivityService"/> validating ActivityKit 4 KB payload budgets,
/// App Group PNG snapshot persistence, and in-app <c>AdmDynamicIsland</c> synchronization off-device.
/// </summary>
public sealed class HeadlessMobileLiveActivityService : IMobileLiveActivityService
{
    private readonly List<MobileLiveActivityRecord> _activities = [];
    private readonly string _snapshotContainerDir;
    private bool _disposed;

    /// <summary>Creates a deterministic headless Live Activity service storing offscreen snapshots under <paramref name="snapshotDirectory"/>.</summary>
    public HeadlessMobileLiveActivityService(string? snapshotDirectory = null)
    {
        _snapshotContainerDir = string.IsNullOrWhiteSpace(snapshotDirectory)
            ? Path.Combine(Path.GetTempPath(), "wowui-headless-live-activities")
            : snapshotDirectory;
    }

    /// <inheritdoc />
    public bool IsNativeRuntime => false;

    /// <inheritdoc />
    public bool IsOsLiveSurfaceAvailable => false;

    /// <inheritdoc />
    public IReadOnlyList<MobileLiveActivityRecord> ActiveActivities => _activities;

    /// <inheritdoc />
    public MobileLiveActivityRecord? PrimaryActivity => _activities.Count > 0 ? _activities[0] : null;

    /// <inheritdoc />
    public event Action<MobileLiveActivityRecord?>? ActivityChanged;

    /// <inheritdoc />
    public ValueTask<MobileLiveActivityResult> StartOrUpdateAsync(
        MobileLiveActivitySpec spec,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(spec);
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(new MobileLiveActivityResult(false, spec.ActivityId, 0, false, "Canceled."));
        }

        if (!LiveActivityPayloadSerializer.TryBuildFromSpec(
                spec,
                _snapshotContainerDir,
                out var record,
                out var utf8,
                out var budgetError)
            || record is null)
        {
            return ValueTask.FromResult(new MobileLiveActivityResult(
                false,
                spec.ActivityId,
                utf8.Length,
                false,
                budgetError ?? "Failed serializing Live Activity payload."));
        }

        UpsertRecord(record);
        return ValueTask.FromResult(new MobileLiveActivityResult(
            true,
            record.ActivityId,
            record.PayloadByteCount,
            false,
            string.Create(CultureInfo.InvariantCulture, $"Active ({record.PayloadByteCount} B JSON)")));
    }

    /// <inheritdoc />
    public ValueTask<MobileLiveActivityResult> StartOrUpdateComponentAsync<TComponent>(
        string activityId,
        TComponent component,
        IReadOnlyDictionary<string, DecodedImage>? offscreenSnapshots = null,
        string? deepLinkUri = null,
        Func<WowComponent>? inAppPreviewFactory = null,
        CancellationToken cancellationToken = default)
        where TComponent : WowComponent, IWowLiveActivityComponent
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(activityId);
        ArgumentNullException.ThrowIfNull(component);

        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromResult(new MobileLiveActivityResult(false, activityId, 0, false, "Canceled."));
        }

        if (!LiveActivityPayloadSerializer.TryBuildFromComponent(
                activityId,
                component,
                offscreenSnapshots,
                deepLinkUri,
                _snapshotContainerDir,
                inAppPreviewFactory,
                out var record,
                out var utf8,
                out var budgetError)
            || record is null)
        {
            return ValueTask.FromResult(new MobileLiveActivityResult(
                false,
                activityId,
                utf8.Length,
                false,
                budgetError ?? "Failed serializing component Live Activity state."));
        }

        UpsertRecord(record);
        return ValueTask.FromResult(new MobileLiveActivityResult(
            true,
            record.ActivityId,
            record.PayloadByteCount,
            false,
            string.Create(CultureInfo.InvariantCulture, $"Active ({record.ActivityType} · {record.PayloadByteCount} B)")));
    }

    /// <inheritdoc />
    public ValueTask<bool> EndAsync(string activityId, bool dismissImmediately = true, CancellationToken cancellationToken = default)
    {
        _ = dismissImmediately;
        _ = cancellationToken;
        if (_disposed || string.IsNullOrWhiteSpace(activityId))
        {
            return ValueTask.FromResult(false);
        }

        for (var i = 0; i < _activities.Count; i++)
        {
            if (string.Equals(_activities[i].ActivityId, activityId, StringComparison.Ordinal))
            {
                _activities.RemoveAt(i);
                ActivityChanged?.Invoke(PrimaryActivity);
                return ValueTask.FromResult(true);
            }
        }

        return ValueTask.FromResult(false);
    }

    /// <inheritdoc />
    public ValueTask EndAllAsync(bool dismissImmediately = true, CancellationToken cancellationToken = default)
    {
        _ = dismissImmediately;
        _ = cancellationToken;
        if (_activities.Count > 0)
        {
            _activities.Clear();
            ActivityChanged?.Invoke(null);
        }
        return ValueTask.CompletedTask;
    }

    private void UpsertRecord(MobileLiveActivityRecord record)
    {
        for (var i = 0; i < _activities.Count; i++)
        {
            if (string.Equals(_activities[i].ActivityId, record.ActivityId, StringComparison.Ordinal))
            {
                _activities.RemoveAt(i);
                break;
            }
        }

        _activities.Insert(0, record);
        ActivityChanged?.Invoke(PrimaryActivity);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _disposed = true;
        _activities.Clear();
    }
}

/// <summary>Arena-scoped ambient Dynamic Island / Live Activity service registry.</summary>
public static class MobileLiveActivityAmbient
{
    /// <summary>Associates <paramref name="service"/> with <paramref name="arena"/> until the returned handle is disposed.</summary>
    public static IDisposable Register(NodeArena arena, IMobileLiveActivityService service)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(service);

        var slot = ArenaPlatformAmbientTable.GetOrCreate(arena);
        slot.LiveActivities = service;
        return new ActionDisposable(() =>
        {
            if (ReferenceEquals(slot.LiveActivities, service))
            {
                slot.LiveActivities = null;
            }
        });
    }

    /// <summary>Returns the ambient <see cref="IMobileLiveActivityService"/> registered for <paramref name="arena"/>, or <see langword="null"/>.</summary>
    public static IMobileLiveActivityService? TryGet(NodeArena? arena)
        => ArenaPlatformAmbientTable.TryGet(arena)?.LiveActivities;
}
