using WowUI.Core;
using WowUI.Platform.Abstractions;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Participant role for a message in <see cref="ArcChatThread"/>.</summary>
public enum ArcChatMessageRole : byte
{
    User = 0,
    Assistant = 1,
    System = 2
}

/// <summary>Immutable conversation message rendered inside <see cref="ArcChatThread"/>.</summary>
public sealed record ArcChatMessage(
    string Id,
    ArcChatMessageRole Role,
    string Content,
    string? Author = null,
    string? Timestamp = null,
    bool IsError = false);

/// <summary>
/// Conversation message thread (<c>ArcChatThread.wowui</c> + <c>ArcChatThread.wowui.cs</c>)
/// rendering user, assistant, and system bubbles with streaming cursor indicator, timestamps,
/// and per-message clipboard copy actions.
/// </summary>
public partial class ArcChatThread
{
    internal sealed record DisplayChatMessage(
        ArcChatMessage Message,
        string DisplayAuthor,
        bool IsCopied,
        bool ShowStreamCursor);

    private readonly ArcScopedState<string?> _copiedMessageId = new(null);
    private IClipboard? _explicitClipboard;

    /// <summary>Clipboard integration invoked by <see cref="CopyMessage"/> (defaults to ambient OS clipboard when hosted).</summary>
    public IClipboard Clipboard
    {
        get => _explicitClipboard ?? InputServicesAmbient.TryGetClipboard(MountedArena) ?? ArcTablesContentShared.DefaultClipboard;
        set => _explicitClipboard = value;
    }

    /// <summary>Identifier of the most recently copied message, if any.</summary>
    public string? LastCopiedMessageId => _copiedMessageId.Value;

    internal IReadOnlyList<DisplayChatMessage> DisplayMessages
    {
        get
        {
            var src = Messages ?? [];
            var copiedId = _copiedMessageId.Value;
            var isStreaming = Streaming;
            var result = new DisplayChatMessage[src.Count];
            for (var i = 0; i < src.Count; i++)
            {
                var msg = src[i];
                var isLastAssistant = isStreaming && i == src.Count - 1 && msg.Role == ArcChatMessageRole.Assistant;
                var author = !string.IsNullOrEmpty(msg.Author)
                    ? msg.Author!
                    : msg.Role switch
                    {
                        ArcChatMessageRole.User => "You",
                        ArcChatMessageRole.Assistant => "Assistant",
                        _ => "System"
                    };
                result[i] = new DisplayChatMessage(
                    msg,
                    author,
                    string.Equals(copiedId, msg.Id, StringComparison.Ordinal),
                    isLastAssistant);
            }
            return result;
        }
    }

    internal bool ShowStandaloneStreamingIndicator
    {
        get
        {
            if (!Streaming) return false;
            var src = Messages;
            return src is null || src.Count == 0 || src[^1].Role != ArcChatMessageRole.Assistant;
        }
    }

    /// <summary>Copies <paramref name="message"/>'s content to <see cref="Clipboard"/> and invokes <see cref="OnCopyMessage"/>.</summary>
    public void CopyMessage(ArcChatMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        Clipboard.SetText(message.Content ?? string.Empty);
        _copiedMessageId.Value = message.Id;
        OnCopyMessage?.Invoke(message);
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _copiedMessageId.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        ApplyRootSemantics(ctx.Arena, rootNode, role: SemanticsRole.List, name: "Chat Thread");
        BindConfigThemeIfPresent(ctx.Arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var token = ResolveArcToken(in theme, config, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }
}
