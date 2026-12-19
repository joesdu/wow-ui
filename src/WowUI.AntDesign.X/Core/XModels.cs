namespace WowUI.AntDesign.X;

/// <summary>Horizontal alignment of an <see cref="XBubble"/> message inside a conversation.</summary>
public enum XBubblePlacement : byte
{
    /// <summary>Aligned to the inline start edge (typically AI assistant messages).</summary>
    Start = 0,
    /// <summary>Aligned to the inline end edge (typically human user messages).</summary>
    End = 1
}

/// <summary>Visual surface variant of an <see cref="XBubble"/>.</summary>
public enum XBubbleVariant : byte
{
    /// <summary>Filled background surface.</summary>
    Filled = 0,
    /// <summary>Outlined border with transparent or container surface.</summary>
    Outlined = 1,
    /// <summary>Elevated card-like shadow surface.</summary>
    Shadow = 2,
    /// <summary>Minimal borderless transparent surface.</summary>
    Borderless = 3
}

/// <summary>Corner geometry preset of an <see cref="XBubble"/>.</summary>
public enum XBubbleShape : byte
{
    /// <summary>Standard uniform rounded rectangle.</summary>
    Default = 0,
    /// <summary>Pill-like extra-rounded bubble corners.</summary>
    Round = 1,
    /// <summary>Speech-bubble corner accent near the avatar side.</summary>
    Corner = 2
}

/// <summary>Conversation participant role for an <see cref="XChatMessage"/>.</summary>
public enum XMessageRole : byte
{
    /// <summary>System prompt or control message.</summary>
    System = 0,
    /// <summary>End-user input message.</summary>
    User = 1,
    /// <summary>AI assistant response message.</summary>
    Assistant = 2,
    /// <summary>Tool or function-call output message.</summary>
    Tool = 3
}

/// <summary>Lifecycle status of an <see cref="XChatMessage"/>.</summary>
public enum XMessageStatus : byte
{
    /// <summary>Waiting for the first token from the model.</summary>
    Loading = 0,
    /// <summary>Actively receiving incremental streamed chunks.</summary>
    Streaming = 1,
    /// <summary>Completed normally.</summary>
    Success = 2,
    /// <summary>Terminated with an error.</summary>
    Error = 3,
    /// <summary>Aborted by user cancellation.</summary>
    Aborted = 4
}

/// <summary>Execution status of a step in <see cref="XThoughtChain"/>.</summary>
public enum XThoughtStatus : byte
{
    /// <summary>Reasoning step is currently executing or pending.</summary>
    Pending = 0,
    /// <summary>Reasoning step succeeded.</summary>
    Success = 1,
    /// <summary>Reasoning step failed.</summary>
    Error = 2
}

/// <summary>Upload/processing status of an <see cref="XAttachmentItem"/>.</summary>
public enum XAttachmentStatus : byte
{
    /// <summary>Attachment is currently uploading or indexing.</summary>
    Uploading = 0,
    /// <summary>Attachment is ready to send.</summary>
    Done = 1,
    /// <summary>Attachment upload or validation failed.</summary>
    Error = 2
}

/// <summary>Visual severity status of an <see cref="XNotification"/> banner.</summary>
public enum XNotificationStatus : byte
{
    /// <summary>Informational status notice.</summary>
    Info = 0,
    /// <summary>Success confirmation notice.</summary>
    Success = 1,
    /// <summary>Warning notice.</summary>
    Warning = 2,
    /// <summary>Error notice.</summary>
    Error = 3,
    /// <summary>Ongoing async activity notice.</summary>
    Loading = 4
}

/// <summary>Display mode of <see cref="XMermaid"/>.</summary>
public enum XMermaidViewMode : byte
{
    /// <summary>Native GPU <see cref="WowUI.Style.VectorPath"/> diagram canvas.</summary>
    Diagram = 0,
    /// <summary>Raw Mermaid source code view.</summary>
    Code = 1
}

/// <summary>Surface style variant of <see cref="XWelcome"/>.</summary>
public enum XWelcomeVariant : byte
{
    /// <summary>Filled onboarding banner card.</summary>
    Filled = 0,
    /// <summary>Borderless transparent welcome header.</summary>
    Borderless = 1
}

/// <summary>Surface style variant of <see cref="XActions"/> buttons.</summary>
public enum XActionVariant : byte
{
    /// <summary>Standard outlined/ghost action buttons.</summary>
    Default = 0,
    /// <summary>Subtle filled action pills.</summary>
    Filled = 1,
    /// <summary>Minimal borderless icon/text buttons.</summary>
    Borderless = 2
}

/// <summary>Size density of <see cref="XThoughtChain"/>.</summary>
public enum XThoughtChainSize : byte
{
    /// <summary>Compact step spacing.</summary>
    Small = 0,
    /// <summary>Standard step spacing.</summary>
    Middle = 1,
    /// <summary>Expanded step spacing.</summary>
    Large = 2
}

/// <summary>Size preset of <see cref="XFileCard"/>.</summary>
public enum XFileCardSize : byte
{
    /// <summary>Standard file preview card.</summary>
    Default = 0,
    /// <summary>Compact inline file chip.</summary>
    Small = 1
}

/// <summary>Overflow layout behavior of <see cref="XAttachments"/>.</summary>
public enum XAttachmentOverflow : byte
{
    /// <summary>Wrap attachment cards onto multiple lines.</summary>
    Wrap = 0,
    /// <summary>Single horizontal scrollable strip.</summary>
    ScrollX = 1,
    /// <summary>Vertical scrollable list.</summary>
    ScrollY = 2
}

/// <summary>Keyboard shortcut preset used by <see cref="XProvider"/> and <see cref="XSender"/> for message submission.</summary>
public enum XShortcutKey : byte
{
    /// <summary>Pressing Enter submits the prompt.</summary>
    Enter = 0,
    /// <summary>Pressing Ctrl+Enter submits the prompt.</summary>
    CtrlEnter = 1,
    /// <summary>Pressing Meta/Cmd+Enter submits the prompt.</summary>
    MetaEnter = 2
}

/// <summary>Streaming wire protocol decoded by <see cref="XRequest"/>.</summary>
public enum XStreamProtocol : byte
{
    /// <summary>Server-Sent Events (SSE, e.g. OpenAI / Anthropic / compatible APIs).</summary>
    Sse = 0,
    /// <summary>Newline-delimited JSON (NDJSON, e.g. Ollama).</summary>
    Ndjson = 1
}

/// <summary>Localization bundle for Ant Design X AI components configured via <see cref="XProvider"/>.</summary>
public sealed record XLocale(
    string LocaleCode,
    string SendText,
    string StopText,
    string InputPlaceholder,
    string NewConversationText,
    string ThinkingText,
    string ThoughtDoneText,
    string SourcesTitle,
    string CopyText,
    string CopiedText,
    string RegenerateText,
    string LikeText,
    string DislikeText,
    string AudioText,
    string DiagramModeText,
    string CodeModeText,
    string DropFilesTitle,
    string DropFilesDescription,
    string PinnedGroupText,
    string DefaultGroupText)
{
    /// <summary>English (en-US) Ant Design X locale.</summary>
    public static readonly XLocale EnUS = new(
        LocaleCode: "en-US",
        SendText: "Send",
        StopText: "Stop",
        InputPlaceholder: "Ask anything...",
        NewConversationText: "+ New Conversation",
        ThinkingText: "Thinking...",
        ThoughtDoneText: "Thought process",
        SourcesTitle: "Sources",
        CopyText: "Copy",
        CopiedText: "Copied",
        RegenerateText: "Regenerate",
        LikeText: "Like",
        DislikeText: "Dislike",
        AudioText: "Read aloud",
        DiagramModeText: "Diagram",
        CodeModeText: "Code",
        DropFilesTitle: "Attach files",
        DropFilesDescription: "Click or drop files to attach context",
        PinnedGroupText: "Pinned",
        DefaultGroupText: "Conversations");

    /// <summary>Simplified Chinese (zh-CN) Ant Design X locale.</summary>
    public static readonly XLocale ZhCN = new(
        LocaleCode: "zh-CN",
        SendText: "发送",
        StopText: "停止",
        InputPlaceholder: "请输入问题...",
        NewConversationText: "+ 新建对话",
        ThinkingText: "思考中...",
        ThoughtDoneText: "思考过程",
        SourcesTitle: "参考来源",
        CopyText: "复制",
        CopiedText: "已复制",
        RegenerateText: "重新生成",
        LikeText: "点赞",
        DislikeText: "点踩",
        AudioText: "语音朗读",
        DiagramModeText: "图表",
        CodeModeText: "代码",
        DropFilesTitle: "添加附件",
        DropFilesDescription: "点击或拖拽文件作为上下文附件",
        PinnedGroupText: "置顶对话",
        DefaultGroupText: "历史对话");

    /// <summary>Resolves the closest built-in <see cref="XLocale"/> preset for a BCP-47 <paramref name="culture"/> tag.</summary>
    public static XLocale FromCulture(string? culture)
    {
        if (string.IsNullOrWhiteSpace(culture))
        {
            return EnUS;
        }

        var span = culture.AsSpan().Trim();
        var sep = span.IndexOfAny('-', '_');
        var primary = sep >= 0 ? span[..sep] : span;
        return primary.Equals("zh", StringComparison.OrdinalIgnoreCase) ? ZhCN : EnUS;
    }
}

/// <summary>Represents a single conversation session entry in <see cref="XConversations"/>.</summary>
public sealed record XConversationItem(
    string Key,
    string Label,
    string? Group = null,
    bool Disabled = false,
    bool Pinned = false,
    string? Timestamp = null);

/// <summary>Represents a starter prompt suggestion card (with optional nested child prompts) in <see cref="XPrompts"/>.</summary>
public sealed record XPromptItem(
    string Key,
    string Label,
    string? Description = null,
    string? IconGlyph = null,
    IReadOnlyList<XPromptItem>? Children = null,
    bool Disabled = false);

/// <summary>Represents a single reasoning step inside <see cref="XThoughtChain"/>.</summary>
public sealed record XThoughtChainItem(
    string Key,
    string Title,
    string? Description = null,
    XThoughtStatus Status = XThoughtStatus.Pending,
    string? Extra = null,
    string? Content = null);

/// <summary>Represents a file attachment entry rendered by <see cref="XFileCard"/> and <see cref="XAttachments"/>.</summary>
public sealed record XAttachmentItem(
    string Uid,
    string Name,
    long SizeBytes = 0,
    string? ContentType = null,
    XAttachmentStatus Status = XAttachmentStatus.Done,
    float Percent = 100f,
    string? Description = null);

/// <summary>Represents a slash-command or mention suggestion item in <see cref="XSuggestion"/>.</summary>
public sealed record XSuggestionItem(
    string Value,
    string Label,
    string? Extra = null,
    IReadOnlyList<XSuggestionItem>? Children = null);

/// <summary>Represents an interactive message feedback action item in <see cref="XActions"/>.</summary>
public sealed record XActionItem(
    string Key,
    string Label,
    string? IconGlyph = null,
    bool Active = false,
    bool Danger = false,
    bool Disabled = false);

/// <summary>Represents a RAG citation or web reference item in <see cref="XSources"/>.</summary>
public sealed record XSourceItem(
    string Key,
    string Title,
    string? Url = null,
    string? Description = null,
    string? Badge = null);

/// <summary>Immutable chat message record managed by <see cref="XChatController"/> and rendered by <see cref="XBubbleList"/>.</summary>
public sealed record XChatMessage(
    string Id,
    XMessageRole Role,
    string Content,
    XMessageStatus Status = XMessageStatus.Success,
    DateTimeOffset Timestamp = default,
    IReadOnlyList<XThoughtChainItem>? Thoughts = null,
    IReadOnlyList<XSourceItem>? Sources = null,
    IReadOnlyList<XAttachmentItem>? Attachments = null);
