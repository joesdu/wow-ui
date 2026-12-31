using System.Text;
using WowUI.Core;

namespace WowUI.Controls;

/// <summary>Origin modality of a completed barcode scan.</summary>
public enum BarcodeScanSource : byte
{
    KeyboardWedge = 0,
    ManualInput = 1,
    Camera = 2
}

/// <summary>Immutable history record emitted when a barcode scan succeeds.</summary>
public sealed record BarcodeScanRecord(
    string Payload,
    string RawInput,
    BarcodeScanSource Source,
    DateTimeOffset TimestampUtc);

/// <summary>Optional host-injected camera barcode decoding backend (zero native camera library dependency in WowUI).</summary>
public interface IBarcodeCameraProvider
{
    /// <summary>True when a physical or virtual camera scanner backend is available.</summary>
    bool IsAvailable { get; }

    /// <summary>Human-readable diagnostic when <see cref="IsAvailable"/> is <see langword="false"/>.</summary>
    string? UnavailableReason { get; }

    /// <summary>Captures and decodes one barcode from the camera asynchronously, returning <see langword="null"/> if cancelled.</summary>
    Task<string?> ScanOnceAsync(CancellationToken cancellationToken = default);
}

/// <summary>Default camera provider reporting a clear unavailable state when no host decoder is registered.</summary>
public sealed class UnsupportedBarcodeCameraProvider(string? reason = null) : IBarcodeCameraProvider
{
    public static readonly UnsupportedBarcodeCameraProvider Instance = new();

    public bool IsAvailable => false;

    public string? UnavailableReason { get; } = reason
        ?? "Camera barcode scanning is unavailable because no IBarcodeCameraProvider is configured on this host.";

    public Task<string?> ScanOnceAsync(CancellationToken cancellationToken = default)
        => Task.FromResult<string?>(null);
}

/// <summary>Configuration rules for keyboard-wedge (HID barcode scanner) burst capture.</summary>
public sealed class BarcodeWedgeOptions
{
    public bool Enabled { get; set; } = true;

    /// <summary>Maximum allowed milliseconds between consecutive keystrokes in a hardware scanner burst (default <c>50</c> ms).</summary>
    public double MaxInterKeyIntervalMs { get; set; } = 50.0;

    /// <summary>Minimum payload length after prefix/suffix stripping (default <c>3</c>).</summary>
    public int MinLength { get; set; } = 3;

    /// <summary>Maximum payload length (default <c>256</c>).</summary>
    public int MaxLength { get; set; } = 256;

    /// <summary>Optional prefix required on wedge bursts (stripped from final <see cref="BarcodeScanRecord.Payload"/>).</summary>
    public string? RequiredPrefix { get; set; }

    /// <summary>Optional suffix required before terminator key (stripped from final <see cref="BarcodeScanRecord.Payload"/>).</summary>
    public string? RequiredSuffix { get; set; }

    /// <summary>Terminator keys finalizing a wedge burst (defaults to <see cref="VirtualKey.Enter"/> and <see cref="VirtualKey.Tab"/>).</summary>
    public IReadOnlyList<VirtualKey> TerminatorKeys { get; set; } = [VirtualKey.Enter, VirtualKey.Tab];

    /// <summary>Collapses consecutive identical characters within a burst when hardware key-bounce deduplication is enabled.</summary>
    public bool DeduplicateConsecutiveChars { get; set; }

    /// <summary>Optional cooldown window in milliseconds suppressing duplicate scans of the exact same barcode.</summary>
    public double DuplicateScanDebounceMs { get; set; }

    /// <summary>Rejects scans containing non-ASCII-digit characters when <see langword="true"/>.</summary>
    public bool RequireDigitsOnly { get; set; }

    /// <summary>Verifies GS1 Modulo-10 check digit (EAN-8/13, UPC-A, GTIN-14) when <see langword="true"/>.</summary>
    public bool ValidateGs1Mod10Checksum { get; set; }

    /// <summary>Strips ASCII control / non-printable noise characters before validation (default <see langword="true"/>).</summary>
    public bool StripControlNoise { get; set; } = true;

    /// <summary>Maximum retained scan records in <see cref="BarcodeWedgeScannerController.History"/> (default <c>50</c>).</summary>
    public int MaxHistoryCount { get; set; } = 50;
}

/// <summary>
/// Deterministic, <see cref="TimeProvider"/>-driven keyboard-wedge barcode capture controller.
/// Distinguishes high-speed hardware scanner keystroke bursts from normal human typing without blocking ordinary input.
/// </summary>
public sealed class BarcodeWedgeScannerController
{
    private readonly TimeProvider _timeProvider;
    private readonly StringBuilder _burstBuffer = new(64);
    private readonly List<BarcodeScanRecord> _history = [];
    private long _lastKeystrokeTimestamp;
    private bool _hasActiveBurst;
    private int _burstCharCount;
    private string? _lastAcceptedPayload;
    private long _lastAcceptedTimestamp;

    public BarcodeWedgeScannerController(BarcodeWedgeOptions? options = null, TimeProvider? timeProvider = null)
    {
        Options = options ?? new BarcodeWedgeOptions();
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public BarcodeWedgeOptions Options { get; }

    /// <summary>Chronological scan history (newest last, bounded to <see cref="BarcodeWedgeOptions.MaxHistoryCount"/>).</summary>
    public IReadOnlyList<BarcodeScanRecord> History => _history;

    /// <summary>Most recently accepted scan record, or <see langword="null"/>.</summary>
    public BarcodeScanRecord? LastScan => _history.Count > 0 ? _history[^1] : null;

    /// <summary>Diagnostic reason when the most recent candidate scan was rejected, or <see langword="null"/>.</summary>
    public string? LastRejectionReason { get; private set; }

    /// <summary>True when multiple rapid characters are currently buffered within <see cref="BarcodeWedgeOptions.MaxInterKeyIntervalMs"/>.</summary>
    public bool IsInRapidBurst => _hasActiveBurst && _burstCharCount >= 2 && WillContinueBurstOnNextChar();

    /// <summary>Returns <see langword="true"/> when an active keystroke burst is still within <see cref="BarcodeWedgeOptions.MaxInterKeyIntervalMs"/>.</summary>
    public bool WillContinueBurstOnNextChar()
        => _hasActiveBurst
           && _timeProvider.GetElapsedTime(_lastKeystrokeTimestamp, _timeProvider.GetTimestamp()).TotalMilliseconds <= Options.MaxInterKeyIntervalMs;

    public event Action<BarcodeScanRecord>? ScanCompleted;
    public event Action<string>? ScanRejected;

    /// <summary>Feeds incremental text characters into the burst detector without interfering with normal slow typing.</summary>
    public void FeedText(ReadOnlySpan<char> text)
    {
        if (!Options.Enabled || text.IsEmpty) return;

        var now = _timeProvider.GetTimestamp();
        if (_hasActiveBurst)
        {
            var elapsedMs = _timeProvider.GetElapsedTime(_lastKeystrokeTimestamp, now).TotalMilliseconds;
            if (elapsedMs > Options.MaxInterKeyIntervalMs)
            {
                // Previous characters were slow human typing; start fresh from this keystroke
                _burstBuffer.Clear();
                _burstCharCount = 0;
            }
        }

        _hasActiveBurst = true;
        _lastKeystrokeTimestamp = now;

        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (Options.StripControlNoise && char.IsControl(ch))
            {
                continue;
            }
            if (Options.DeduplicateConsecutiveChars && _burstBuffer.Length > 0 && _burstBuffer[^1] == ch)
            {
                continue;
            }
            if (_burstBuffer.Length < Options.MaxLength * 2)
            {
                _burstBuffer.Append(ch);
                _burstCharCount++;
            }
        }
    }

    /// <summary>
    /// Processes a <see cref="EventKind.KeyDown"/> key. When <paramref name="key"/> is a configured terminator
    /// arriving within <see cref="BarcodeWedgeOptions.MaxInterKeyIntervalMs"/> of a valid multi-keystroke burst,
    /// finalizes the scan and returns <see langword="true"/> (indicating the terminator belonged to the scanner).
    /// Slow human typing followed by Enter returns <see langword="false"/> so normal input handling is untouched.
    /// </summary>
    public bool ProcessKeyDown(VirtualKey key, out BarcodeScanRecord? completedRecord)
    {
        completedRecord = null;
        if (!Options.Enabled || !_hasActiveBurst || !IsTerminator(key))
        {
            return false;
        }

        var now = _timeProvider.GetTimestamp();
        var elapsedMs = _timeProvider.GetElapsedTime(_lastKeystrokeTimestamp, now).TotalMilliseconds;
        var rawCandidate = _burstBuffer.ToString();
        var count = _burstCharCount;
        ResetBurst();

        // Require at least 2 rapid characters arriving within MaxInterKeyIntervalMs of the terminator to qualify as a wedge burst
        if (count < 2 || elapsedMs > Options.MaxInterKeyIntervalMs)
        {
            return false;
        }

        return TryAcceptCandidate(rawCandidate, BarcodeScanSource.KeyboardWedge, now, out completedRecord);
    }

    /// <summary>Explicitly validates and submits <paramref name="rawText"/> (e.g. from manual input submit or camera provider).</summary>
    public bool TrySubmitExplicit(string? rawText, BarcodeScanSource source, out BarcodeScanRecord? completedRecord)
    {
        completedRecord = null;
        if (!Options.Enabled || string.IsNullOrEmpty(rawText))
        {
            return false;
        }

        var sb = new StringBuilder(rawText.Length);
        for (var i = 0; i < rawText.Length; i++)
        {
            var ch = rawText[i];
            if (Options.StripControlNoise && char.IsControl(ch)) continue;
            if (Options.DeduplicateConsecutiveChars && sb.Length > 0 && sb[^1] == ch) continue;
            sb.Append(ch);
        }

        return TryAcceptCandidate(sb.ToString(), source, _timeProvider.GetTimestamp(), out completedRecord);
    }

    /// <summary>Invokes <paramref name="cameraProvider"/> and records the decoded result if non-empty.</summary>
    public async Task<(bool Succeeded, BarcodeScanRecord? Record, string? ErrorMessage)> ScanFromCameraAsync(
        IBarcodeCameraProvider? cameraProvider,
        CancellationToken cancellationToken = default)
    {
        var provider = cameraProvider ?? UnsupportedBarcodeCameraProvider.Instance;
        if (!provider.IsAvailable)
        {
            var reason = provider.UnavailableReason ?? "Camera scanner is unavailable.";
            LastRejectionReason = reason;
            ScanRejected?.Invoke(reason);
            return (false, null, reason);
        }

        var scanned = await provider.ScanOnceAsync(cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrEmpty(scanned))
        {
            return (false, null, "Camera scan cancelled or returned no barcode.");
        }

        var ok = TrySubmitExplicit(scanned, BarcodeScanSource.Camera, out var rec);
        return (ok, rec, ok ? null : LastRejectionReason);
    }

    public void ClearHistory()
    {
        _history.Clear();
        _lastAcceptedPayload = null;
    }

    public void ResetBurst()
    {
        _burstBuffer.Clear();
        _burstCharCount = 0;
        _hasActiveBurst = false;
    }

    private bool TryAcceptCandidate(
        string rawCandidate,
        BarcodeScanSource source,
        long nowTimestamp,
        out BarcodeScanRecord? record)
    {
        record = null;
        var span = rawCandidate.AsSpan();

        if (!string.IsNullOrEmpty(Options.RequiredPrefix))
        {
            if (!span.StartsWith(Options.RequiredPrefix, StringComparison.Ordinal))
            {
                return Reject($"Missing required prefix '{Options.RequiredPrefix}'.");
            }
            span = span[Options.RequiredPrefix.Length..];
        }

        if (!string.IsNullOrEmpty(Options.RequiredSuffix))
        {
            if (!span.EndsWith(Options.RequiredSuffix, StringComparison.Ordinal))
            {
                return Reject($"Missing required suffix '{Options.RequiredSuffix}'.");
            }
            span = span[..^Options.RequiredSuffix.Length];
        }

        if (span.Length < Options.MinLength || span.Length > Options.MaxLength)
        {
            return Reject($"Payload length {span.Length} is outside [{Options.MinLength}, {Options.MaxLength}].");
        }

        if (Options.RequireDigitsOnly)
        {
            for (var i = 0; i < span.Length; i++)
            {
                if (span[i] is < '0' or > '9')
                {
                    return Reject("Non-digit character rejected by RequireDigitsOnly.");
                }
            }
        }

        if (Options.ValidateGs1Mod10Checksum && !LinearBarcodeEncoder.VerifyGs1Mod10(span))
        {
            return Reject("GS1 Modulo-10 check digit validation failed.");
        }

        var payload = span.ToString();
        if (Options.DuplicateScanDebounceMs > 0
            && string.Equals(_lastAcceptedPayload, payload, StringComparison.Ordinal)
            && _timeProvider.GetElapsedTime(_lastAcceptedTimestamp, nowTimestamp).TotalMilliseconds < Options.DuplicateScanDebounceMs)
        {
            return Reject("Duplicate scan suppressed within debounce window.");
        }

        _lastAcceptedPayload = payload;
        _lastAcceptedTimestamp = nowTimestamp;
        LastRejectionReason = null;

        var entry = new BarcodeScanRecord(payload, rawCandidate, source, _timeProvider.GetUtcNow());
        if (_history.Count >= Math.Max(1, Options.MaxHistoryCount))
        {
            _history.RemoveAt(0);
        }
        _history.Add(entry);
        record = entry;
        ScanCompleted?.Invoke(entry);
        return true;
    }

    private bool Reject(string reason)
    {
        LastRejectionReason = reason;
        ScanRejected?.Invoke(reason);
        return false;
    }

    private bool IsTerminator(VirtualKey key)
    {
        var keys = Options.TerminatorKeys;
        for (var i = 0; i < keys.Count; i++)
        {
            if (keys[i] == key) return true;
        }
        return false;
    }
}
