using System.Diagnostics;
using System.Globalization;
using System.Text;
using WowUI.Platform.Abstractions;

namespace WowUI.Platform.Desktop.Linux;

/// <summary>Resolved Linux Desktop Notifications transport backend.</summary>
public enum LinuxNotificationBackend : byte
{
    None = 0,
    FreedesktopDbusGdbus = 1,
    NotifySendCli = 2
}

/// <summary>Testable driver contract abstracting freedesktop.org <c>org.freedesktop.Notifications</c> calls.</summary>
public interface ILinuxNotificationDriver : IDisposable
{
    LinuxNotificationBackend Backend { get; }
    bool Notify(string appName, uint replaceId, NotificationRequest request, out uint assignedNativeId, out string? error);
    bool CloseNotification(uint nativeId);
}

/// <summary>
/// Pure Native AOT Linux Desktop Notifications (<c>org.freedesktop.Notifications</c> v1.2) implementation of
/// <see cref="INotificationCenter"/> supporting <c>gdbus</c> D-Bus calls (with live <c>replace_id</c> &amp;
/// <c>CloseNotification</c>) and <c>notify-send</c> CLI fallback, plus injectable <see cref="ILinuxNotificationDriver"/>.
/// </summary>
public sealed class LinuxNotificationCenter : INotificationCenter
{
    private readonly ILinuxNotificationDriver? _driver;
    private readonly string _appName;
    private readonly Dictionary<string, uint> _idToNativeId = new(StringComparer.Ordinal);
    private int _badgeCount;
    private bool _disposed;

    public LinuxNotificationCenter(string appName = "WowUI", ILinuxNotificationDriver? driver = null)
    {
        _appName = string.IsNullOrWhiteSpace(appName) ? "WowUI" : appName;
        _driver = driver ?? (OperatingSystem.IsLinux() ? new FreedesktopLinuxNotificationDriver() : null);
    }

    public bool IsSupported => _driver is { Backend: not LinuxNotificationBackend.None };
    public LinuxNotificationBackend Backend => _driver?.Backend ?? LinuxNotificationBackend.None;
    public NotificationPermissionStatus PermissionStatus => IsSupported ? NotificationPermissionStatus.Granted : NotificationPermissionStatus.Unsupported;
    public int BadgeCount => _badgeCount;

    public event Action<NotificationActivatedEvent>? Activated;
    public event Action<NotificationDismissedEvent>? Dismissed;

    public ValueTask<NotificationPermissionStatus> RequestPermissionAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(PermissionStatus);
    }

    public ValueTask<NotificationResult> ShowAsync(NotificationRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        var id = request.ResolveId();
        if (_disposed || _driver is null || _driver.Backend == LinuxNotificationBackend.None)
        {
            return ValueTask.FromResult(new NotificationResult(false, id, "Linux notification daemon is unavailable."));
        }

        _ = _idToNativeId.TryGetValue(id, out var replaceId);
        if (_driver.Notify(_appName, replaceId, request, out var assignedId, out var error))
        {
            _idToNativeId[id] = assignedId;
            if (request.BadgeCount.HasValue)
            {
                _ = SetBadgeCount(request.BadgeCount.Value);
            }
            return ValueTask.FromResult(new NotificationResult(true, id));
        }

        return ValueTask.FromResult(new NotificationResult(false, id, error ?? "Failed to send freedesktop notification."));
    }

    public bool Dismiss(string notificationId)
    {
        if (_disposed || _driver is null || string.IsNullOrWhiteSpace(notificationId)) return false;
        if (!_idToNativeId.Remove(notificationId, out var nativeId)) return false;
        if (nativeId != 0)
        {
            _ = _driver.CloseNotification(nativeId);
        }
        Dismissed?.Invoke(new NotificationDismissedEvent(notificationId, NotificationDismissReason.ApplicationHidden));
        return true;
    }

    public void ClearAll()
    {
        if (_disposed || _driver is null || _idToNativeId.Count == 0) return;
        var entries = new List<KeyValuePair<string, uint>>(_idToNativeId);
        _idToNativeId.Clear();
        for (var i = 0; i < entries.Count; i++)
        {
            if (entries[i].Value != 0)
            {
                _ = _driver.CloseNotification(entries[i].Value);
            }
            Dismissed?.Invoke(new NotificationDismissedEvent(entries[i].Key, NotificationDismissReason.ApplicationHidden));
        }
    }

    public bool SetBadgeCount(int count)
    {
        if (_disposed) return false;
        _badgeCount = Math.Max(0, count);
        return true;
    }

    /// <summary>Raises <see cref="Activated"/> when a D-Bus <c>ActionInvoked</c> signal arrives.</summary>
    public void NotifyActionInvoked(uint nativeId, string? actionKey)
    {
        if (_disposed) return;
        foreach (var kv in _idToNativeId)
        {
            if (kv.Value == nativeId)
            {
                var resolvedAction = string.Equals(actionKey, "default", StringComparison.Ordinal) ? null : actionKey;
                Activated?.Invoke(new NotificationActivatedEvent(kv.Key, resolvedAction));
                return;
            }
        }
    }

    /// <summary>Resolves the preferred Linux notification backend given tool availability (unit-testable on any OS).</summary>
    public static LinuxNotificationBackend ResolveBackend(Func<string, bool> commandExists)
    {
        ArgumentNullException.ThrowIfNull(commandExists);
        if (commandExists("gdbus")) return LinuxNotificationBackend.FreedesktopDbusGdbus;
        if (commandExists("notify-send")) return LinuxNotificationBackend.NotifySendCli;
        return LinuxNotificationBackend.None;
    }

    /// <summary>Formats freedesktop.org <c>org.freedesktop.Notifications.Notify</c> arguments for <c>gdbus call</c>.</summary>
    public static IReadOnlyList<string> BuildGdbusNotifyArguments(string appName, uint replaceId, NotificationRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var urgencyByte = request.Urgency switch
        {
            NotificationUrgency.Low => 0,
            NotificationUrgency.Critical => 2,
            _ => 1
        };

        var actionsVariant = BuildGdbusActionsArray(request.Actions);
        var hintsVariant = new StringBuilder(64);
        hintsVariant.Append("{'urgency': <byte ").Append(urgencyByte.ToString(CultureInfo.InvariantCulture)).Append('>');
        if (request.Silent)
        {
            hintsVariant.Append(", 'suppress-sound': <true>");
        }
        if (!string.IsNullOrWhiteSpace(request.ChannelId))
        {
            hintsVariant.Append(", 'category': <'").Append(EscapeGVariantSingleQuoted(request.ChannelId)).Append("'>");
        }
        hintsVariant.Append('}');

        var timeoutMs = request.ExpirationMs ?? -1;
        return
        [
            "call",
            "--session",
            "--dest", "org.freedesktop.Notifications",
            "--object-path", "/org/freedesktop/Notifications",
            "--method", "org.freedesktop.Notifications.Notify",
            "--",
            FormatGVariantString(appName),
            replaceId.ToString(CultureInfo.InvariantCulture),
            FormatGVariantString(request.IconPath ?? string.Empty),
            FormatGVariantString(request.Title),
            FormatGVariantString(request.Body),
            actionsVariant,
            hintsVariant.ToString(),
            timeoutMs.ToString(CultureInfo.InvariantCulture)
        ];
    }

    private static string FormatGVariantString(string value)
        => "'" + EscapeGVariantSingleQuoted(value ?? string.Empty) + "'";

    /// <summary>Formats <c>notify-send</c> CLI arguments from <paramref name="request"/>.</summary>
    public static IReadOnlyList<string> BuildNotifySendArguments(string appName, uint replaceId, NotificationRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var args = new List<string>(14)
        {
            "--app-name", appName,
            "--urgency", request.Urgency switch
            {
                NotificationUrgency.Low => "low",
                NotificationUrgency.Critical => "critical",
                _ => "normal"
            }
        };

        if (replaceId > 0)
        {
            args.Add("--replace-id");
            args.Add(replaceId.ToString(CultureInfo.InvariantCulture));
        }

        if (!string.IsNullOrWhiteSpace(request.IconPath))
        {
            args.Add("--icon");
            args.Add(request.IconPath);
        }

        if (request.ExpirationMs is { } expMs)
        {
            args.Add("--expire-time");
            args.Add(expMs.ToString(CultureInfo.InvariantCulture));
        }

        if (!string.IsNullOrWhiteSpace(request.ChannelId))
        {
            args.Add("--category");
            args.Add(request.ChannelId);
        }

        args.Add("--");
        args.Add(request.Title);
        if (!string.IsNullOrEmpty(request.Body))
        {
            args.Add(request.Body);
        }
        return args;
    }

    /// <summary>Parses the <c>(uint32 42,)</c> notification ID returned by <c>gdbus call ... Notify</c>.</summary>
    public static bool TryParseGdbusNotifyId(string stdout, out uint id)
    {
        id = 0;
        if (string.IsNullOrWhiteSpace(stdout)) return false;
        var span = stdout.AsSpan();
        var start = -1;
        var end = -1;
        for (var i = 0; i < span.Length; i++)
        {
            if (char.IsAsciiDigit(span[i]))
            {
                if (start < 0) start = i;
                end = i + 1;
            }
            else if (start >= 0)
            {
                // Skip the "32" in "uint32"
                var prevIsUint = start >= 4
                    && span[(start - 4)..start].SequenceEqual("uint");
                if (prevIsUint)
                {
                    start = -1;
                    end = -1;
                    continue;
                }
                break;
            }
        }

        return start >= 0 && end > start && uint.TryParse(span[start..end], NumberStyles.None, CultureInfo.InvariantCulture, out id);
    }

    private static string BuildGdbusActionsArray(IReadOnlyList<NotificationAction>? actions)
    {
        if (actions is not { Count: > 0 }) return "[]";
        var sb = new StringBuilder(64);
        sb.Append('[');
        for (var i = 0; i < actions.Count; i++)
        {
            if (i > 0) sb.Append(", ");
            sb.Append('\'').Append(EscapeGVariantSingleQuoted(actions[i].Id)).Append("', '")
              .Append(EscapeGVariantSingleQuoted(actions[i].Label)).Append('\'');
        }
        sb.Append(']');
        return sb.ToString();
    }

    private static string EscapeGVariantSingleQuoted(string value)
        => value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("'", "\\'", StringComparison.Ordinal);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _idToNativeId.Clear();
        _driver?.Dispose();
    }

    private sealed class FreedesktopLinuxNotificationDriver : ILinuxNotificationDriver
    {
        private const int TimeoutMs = 2000;

        public FreedesktopLinuxNotificationDriver()
        {
            Backend = ResolveBackend(CommandExistsInPath);
        }

        public LinuxNotificationBackend Backend { get; }

        public bool Notify(string appName, uint replaceId, NotificationRequest request, out uint assignedNativeId, out string? error)
        {
            assignedNativeId = replaceId;
            error = null;
            if (!OperatingSystem.IsLinux() || Backend == LinuxNotificationBackend.None)
            {
                error = "No Linux notification backend available.";
                return false;
            }

            if (Backend == LinuxNotificationBackend.FreedesktopDbusGdbus)
            {
                var args = BuildGdbusNotifyArguments(appName, replaceId, request);
                if (TryRun("gdbus", args, out var stdout, out error))
                {
                    _ = TryParseGdbusNotifyId(stdout, out assignedNativeId);
                    return true;
                }
                return false;
            }

            var nsArgs = BuildNotifySendArguments(appName, replaceId, request);
            return TryRun("notify-send", nsArgs, out _, out error);
        }

        public bool CloseNotification(uint nativeId)
        {
            if (!OperatingSystem.IsLinux() || nativeId == 0 || Backend != LinuxNotificationBackend.FreedesktopDbusGdbus)
            {
                return false;
            }

            string[] args =
            [
                "call", "--session",
                "--dest", "org.freedesktop.Notifications",
                "--object-path", "/org/freedesktop/Notifications",
                "--method", "org.freedesktop.Notifications.CloseNotification",
                nativeId.ToString(CultureInfo.InvariantCulture)
            ];
            return TryRun("gdbus", args, out _, out _);
        }

        private static bool CommandExistsInPath(string tool)
        {
            var pathEnv = Environment.GetEnvironmentVariable("PATH");
            if (string.IsNullOrEmpty(pathEnv)) return false;
            var start = 0;
            while (start <= pathEnv.Length)
            {
                var sep = pathEnv.IndexOf(Path.PathSeparator, start);
                var dir = sep < 0 ? pathEnv[start..] : pathEnv[start..sep];
                start = sep < 0 ? pathEnv.Length + 1 : sep + 1;
                if (!string.IsNullOrEmpty(dir) && File.Exists(Path.Combine(dir, tool)))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool TryRun(string fileName, IReadOnlyList<string> args, out string stdout, out string? error)
        {
            stdout = string.Empty;
            error = null;
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = fileName,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    StandardOutputEncoding = Encoding.UTF8
                };
                for (var i = 0; i < args.Count; i++) psi.ArgumentList.Add(args[i]);

                using var proc = Process.Start(psi);
                if (proc is null)
                {
                    error = $"Failed to launch {fileName}.";
                    return false;
                }

                // Drain stdout and stderr concurrently so neither pipe can deadlock, while enforcing TimeoutMs.
                var stdoutTask = proc.StandardOutput.ReadToEndAsync();
                var stderrTask = proc.StandardError.ReadToEndAsync();
                if (!proc.WaitForExit(TimeoutMs))
                {
                    try { proc.Kill(); } catch { /* best effort */ }
                    error = $"{fileName} timed out.";
                    return false;
                }

                stdout = stdoutTask.Wait(250) ? stdoutTask.Result : string.Empty;
                var stderr = stderrTask.Wait(250) ? stderrTask.Result : string.Empty;
                if (proc.ExitCode != 0)
                {
                    error = stderr.Trim();
                    return false;
                }
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        public void Dispose() { }
    }
}
