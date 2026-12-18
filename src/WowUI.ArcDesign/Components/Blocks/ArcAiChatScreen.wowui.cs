using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Full AI chat screen (<c>ArcAiChatScreen.wowui</c> + <c>ArcAiChatScreen.wowui.cs</c>)
/// combining a conversation sidebar, starter prompt launcher, <see cref="ArcChatThread"/> message viewport,
/// and <see cref="ArcChatComposer"/> input bar with generation stop controls.
/// </summary>
public partial class ArcAiChatScreen
{
    internal sealed record IndexedSession(ArcChatSessionSummary Session, bool IsActive);
    internal sealed record IndexedStarter(int Index, string Prompt);

    private static readonly string[] DefaultStarterPrompts =
    [
        "Summarize the latest quarterly metrics",
        "Draft a concise release announcement",
        "Review this API schema for edge cases",
        "Compare SQL indexing options for high write throughput"
    ];

    private readonly ArcScopedState<string> _draft = new(string.Empty);

    private IReadOnlyList<ArcChatSessionSummary> SafeConversations => Conversations ?? Array.Empty<ArcChatSessionSummary>();

    private string DraftText => _draft.Value;

    private string? ResolvedActiveConversationId
    {
        get
        {
            if (!string.IsNullOrEmpty(ActiveConversationId)) return ActiveConversationId;
            var list = SafeConversations;
            return list.Count > 0 ? list[0].Id : null;
        }
    }

    private string ActiveConversationTitle
    {
        get
        {
            var activeId = ResolvedActiveConversationId;
            var list = SafeConversations;
            if (activeId is not null)
            {
                for (var i = 0; i < list.Count; i++)
                {
                    if (string.Equals(list[i].Id, activeId, StringComparison.Ordinal))
                    {
                        return list[i].Title;
                    }
                }
            }
            return "New Conversation";
        }
    }

    private bool ShowStarterPrompts => !Generating && (Messages is null || Messages.Count == 0);

    private string MessageCountLabel
    {
        get
        {
            var count = Messages?.Count ?? 0;
            return count == 1
                ? "1 message"
                : string.Create(CultureInfo.InvariantCulture, $"{count} messages");
        }
    }

    internal IndexedSession[] IndexedConversations
    {
        get
        {
            var list = SafeConversations;
            var activeId = ResolvedActiveConversationId;
            var result = new IndexedSession[list.Count];
            for (var i = 0; i < list.Count; i++)
            {
                var item = list[i];
                result[i] = new IndexedSession(item, string.Equals(item.Id, activeId, StringComparison.Ordinal));
            }
            return result;
        }
    }

    internal IndexedStarter[] IndexedStarterPrompts
    {
        get
        {
            var prompts = StarterPrompts is { Count: > 0 } ? StarterPrompts : DefaultStarterPrompts;
            var result = new IndexedStarter[prompts.Count];
            for (var i = 0; i < prompts.Count; i++)
            {
                result[i] = new IndexedStarter(i, prompts[i]);
            }
            return result;
        }
    }

    /// <summary>Selects conversation <paramref name="conversationId"/> and invokes <see cref="OnSelectConversation"/>.</summary>
    public void SelectConversation(string conversationId)
    {
        if (string.IsNullOrEmpty(conversationId)) return;
        ActiveConversationId = conversationId;
        OnSelectConversation?.Invoke(conversationId);
    }

    /// <summary>Requests creating a new conversation via <see cref="OnNewConversation"/>.</summary>
    public void CreateNewConversation()
    {
        OnNewConversation?.Invoke();
    }

    /// <summary>Submits starter prompt <paramref name="prompt"/> via <see cref="OnSendMessage"/>.</summary>
    public void SendStarterPrompt(string prompt)
    {
        if (Generating || string.IsNullOrWhiteSpace(prompt)) return;
        OnSendMessage?.Invoke(prompt);
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _draft.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = ActiveConversationTitle;
            _ = Generating;
            SyncSemantics(arena, rootNode);
        }, scheduler));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: "AI Chat Screen",
            value: ActiveConversationTitle,
            helpText: Generating ? "Generating response" : MessageCountLabel);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var token = ArcBlockToken.FromTheme(in theme, config, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    private void HandleDraftChange(string next) => _draft.Value = next;

    private void HandleSendMessage(string message)
    {
        if (Generating || string.IsNullOrWhiteSpace(message)) return;
        _draft.Value = string.Empty;
        OnSendMessage?.Invoke(message);
    }

    private void HandleStopGeneration()
    {
        if (!Generating) return;
        OnStopGeneration?.Invoke();
    }
}
