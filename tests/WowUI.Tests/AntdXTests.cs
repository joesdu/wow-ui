using System.Text;
using WowUI.AntDesign;
using WowUI.AntDesign.X;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;
using Xunit;

namespace WowUI.Tests;

public sealed class AntdXTests
{
    private sealed class FakeClock : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);
        private readonly List<FakeTimer> _timers = new();

        public int ActiveTimers => _timers.Count(static t => !t.Disposed);

        public override DateTimeOffset GetUtcNow() => _now;
        public override long GetTimestamp() => _now.Ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new FakeTimer(this, callback, state);
            _timers.Add(timer);
            _ = timer.Change(dueTime, period);
            return timer;
        }

        public void Advance(TimeSpan delta)
        {
            var target = _now + delta;
            while (true)
            {
                FakeTimer? next = null;
                var earliest = DateTimeOffset.MaxValue;
                for (var i = 0; i < _timers.Count; i++)
                {
                    var t = _timers[i];
                    if (!t.Disposed && t.NextDue <= target && t.NextDue < earliest)
                    {
                        earliest = t.NextDue;
                        next = t;
                    }
                }
                if (next is null)
                {
                    break;
                }
                _now = earliest;
                next.Fire();
            }
            _now = target;
        }

        private sealed class FakeTimer(FakeClock owner, TimerCallback callback, object? state) : ITimer
        {
            private TimeSpan _period = Timeout.InfiniteTimeSpan;
            public DateTimeOffset NextDue { get; private set; } = DateTimeOffset.MaxValue;
            public bool Disposed { get; private set; }

            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                if (Disposed)
                {
                    return false;
                }
                _period = period;
                NextDue = dueTime == Timeout.InfiniteTimeSpan ? DateTimeOffset.MaxValue : owner._now + dueTime;
                return true;
            }

            public void Fire()
            {
                if (Disposed)
                {
                    return;
                }
                NextDue = _period == Timeout.InfiniteTimeSpan ? DateTimeOffset.MaxValue : owner._now + _period;
                callback(state);
            }

            public void Dispose()
            {
                Disposed = true;
                NextDue = DateTimeOffset.MaxValue;
            }

            public ValueTask DisposeAsync()
            {
                Dispose();
                return ValueTask.CompletedTask;
            }
        }
    }

    private sealed class ChunkedByteStream(byte[] bytes, int maxBytesPerRead) : Stream
    {
        private int _offset;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => bytes.Length;
        public override long Position { get => _offset; set => throw new NotSupportedException(); }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            var remaining = bytes.Length - _offset;
            if (remaining <= 0)
            {
                return 0;
            }
            var toCopy = Math.Min(Math.Min(count, maxBytesPerRead), remaining);
            Array.Copy(bytes, _offset, buffer, offset, toCopy);
            _offset += toCopy;
            return toCopy;
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var remaining = bytes.Length - _offset;
            if (remaining <= 0)
            {
                return ValueTask.FromResult(0);
            }
            var toCopy = Math.Min(Math.Min(buffer.Length, maxBytesPerRead), remaining);
            bytes.AsSpan(_offset, toCopy).CopyTo(buffer.Span);
            _offset += toCopy;
            return ValueTask.FromResult(toCopy);
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class ScriptedSseTransport(Func<XRequestPayload, CancellationToken, Task<Stream>> handler) : IXRequestTransport
    {
        public List<XRequestPayload> CapturedPayloads { get; } = new();

        public Task<Stream> SendAsync(XRequestPayload payload, CancellationToken cancellationToken = default)
        {
            CapturedPayloads.Add(payload);
            return handler(payload, cancellationToken);
        }
    }

    private static NodeId FindNode(NodeArena arena, NodeId root, Func<NodeId, bool> predicate)
    {
        if (root.IsNone || !arena.IsAlive(root))
        {
            return NodeId.None;
        }
        if (predicate(root))
        {
            return root;
        }
        var child = arena.GetTopology(root).FirstChild;
        while (!child.IsNone)
        {
            var found = FindNode(arena, child, predicate);
            if (!found.IsNone)
            {
                return found;
            }
            child = arena.GetTopology(child).NextSibling;
        }
        return NodeId.None;
    }

    private static List<NodeId> CollectNodes(NodeArena arena, NodeId root, Func<NodeId, bool> predicate)
    {
        var list = new List<NodeId>();
        CollectInto(arena, root, predicate, list);
        return list;
    }

    private static void CollectInto(NodeArena arena, NodeId node, Func<NodeId, bool> predicate, List<NodeId> output)
    {
        if (node.IsNone || !arena.IsAlive(node))
        {
            return;
        }
        if (predicate(node))
        {
            output.Add(node);
        }
        var child = arena.GetTopology(node).FirstChild;
        while (!child.IsNone)
        {
            CollectInto(arena, child, predicate, output);
            child = arena.GetTopology(child).NextSibling;
        }
    }

    private static NodeId FindNodeByText(NodeArena arena, NodeId root, string text)
        => FindNode(arena, root, id => string.Equals(arena.GetText(id), text, StringComparison.Ordinal));

    private static NodeId FindNodeByData(NodeArena arena, NodeId root, string attr, string value)
        => FindNode(arena, root, id => string.Equals(StyleResolver.GetDataAttribute(arena, id, attr), value, StringComparison.Ordinal));

    [Fact]
    public async Task XStream_ParseSseAndNdjson_HandlesChunkedUtf8MultiLineDataAndOpenAiDeltas()
    {
        var ssePayload =
            ": keep-alive comment\r\n" +
            "id: evt-1\r\n" +
            "event: greeting\r\n" +
            "data: line1\r\n" +
            "data: 你好🚀\r\n" +
            "\r\n" +
            "id: evt-2\n" +
            "data: {\"choices\":[{\"delta\":{\"content\":\"Hello \"}}]}\n" +
            "\n" +
            "data: {\"choices\":[{\"delta\":{\"content\":\"世界\"}}]}\r\n" +
            "\r\n" +
            "data: [DONE]\n\n" +
            "data: trailing-ignored\n\n";

        // 2-byte chunks split 3-byte CJK chars, 4-byte emoji, and CRLF line breaks across read boundaries.
        await using var sseStream = new ChunkedByteStream(Encoding.UTF8.GetBytes(ssePayload), maxBytesPerRead: 2);
        var chunks = new List<XStreamChunk>();
        await foreach (var chunk in XStream.ParseSseAsync(sseStream))
        {
            chunks.Add(chunk);
        }

        Assert.Equal(3, chunks.Count);
        Assert.Equal("greeting", chunks[0].Event);
        Assert.Equal("evt-1", chunks[0].Id);
        Assert.Equal("line1\n你好🚀", chunks[0].Data);
        Assert.Equal("evt-2", chunks[1].Id);
        Assert.Equal("Hello ", XStream.ExtractOpenAiDeltaContent(chunks[1].Data));
        Assert.Equal("世界", XStream.ExtractOpenAiDeltaContent(chunks[2].Data));

        // OpenAI message.content fallback, [DONE], and malformed JSON safety
        Assert.Equal(
            "Complete reply",
            XStream.ExtractOpenAiDeltaContent("{\"choices\":[{\"message\":{\"content\":\"Complete reply\"}}]}"));
        Assert.Null(XStream.ExtractOpenAiDeltaContent("[DONE]"));
        Assert.Null(XStream.ExtractOpenAiDeltaContent("{not-valid-json"));
        Assert.Null(XStream.ExtractOpenAiDeltaContent(""));

        // NDJSON across 3-byte UTF-8 chunks
        var ndjson =
            "\r\n" +
            "{\"choices\":[{\"delta\":{\"content\":\"Alpha\"}}]}\n" +
            "   \n" +
            "{\"message\":{\"content\":\"中文流\"}}\r\n";
        await using var ndjsonStream = new ChunkedByteStream(Encoding.UTF8.GetBytes(ndjson), maxBytesPerRead: 3);
        var ndLines = new List<string>();
        await foreach (var line in XStream.ParseNdjsonAsync(ndjsonStream))
        {
            ndLines.Add(line);
        }

        Assert.Equal(2, ndLines.Count);
        Assert.Equal("Alpha", XStream.ExtractOpenAiDeltaContent(ndLines[0]));
        Assert.Equal("中文流", XStream.ExtractOpenAiDeltaContent(ndLines[1]));

        // Source-generated JSON serialization via XSdkJsonContext (zero reflection)
        var serialized = XHttpRequestTransport.SerializePayload(new XRequestPayload(
            Messages: [new XRequestMessage("user", "Hi")],
            Model: "gpt-4o-mini",
            Stream: true,
            MaxTokens: 256));
        Assert.Contains("\"model\":\"gpt-4o-mini\"", serialized, StringComparison.Ordinal);
        Assert.Contains("\"stream\":true", serialized, StringComparison.Ordinal);
        Assert.Contains("\"max_tokens\":256", serialized, StringComparison.Ordinal);
    }

    [Fact]
    public async Task XRequestAndXChatController_StreamsTokensHandlesAbortRegenerateAndErrors()
    {
        var scheduler = new ReactiveScheduler();
        var clock = new FakeClock();

        var turnIndex = 0;
        var transport = new ScriptedSseTransport((_, _) =>
        {
            turnIndex++;
            var body = turnIndex == 1
                ? "data: {\"choices\":[{\"delta\":{\"content\":\"Flutter \"}}]}\n\n" +
                  "data: {\"choices\":[{\"delta\":{\"content\":\"Impeller \"}}]}\n\n" +
                  "data: {\"choices\":[{\"delta\":{\"content\":\"GPU\"}}]}\n\n" +
                  "data: [DONE]\n\n"
                : "data: {\"choices\":[{\"delta\":{\"content\":\"Regenerated \"}}]}\n\n" +
                  "data: {\"choices\":[{\"delta\":{\"content\":\"Reply\"}}]}\n\n" +
                  "data: [DONE]\n\n";
            Stream stream = new ChunkedByteStream(Encoding.UTF8.GetBytes(body), maxBytesPerRead: 5);
            return Task.FromResult(stream);
        });

        using var request = new XRequest
        {
            Model = "wow-ai-1",
            Transport = transport
        };
        using var sseAgent = new XAgent(request, scheduler);
        using var chat = new XChatController(sseAgent, timeProvider: clock, scheduler: scheduler);

        // 1. Streaming send via XRequest -> XAgent -> XChatController
        await chat.SendAsync("Explain rendering");
        Assert.False(chat.IsRequesting.Value);
        Assert.Null(chat.LastError.Value);
        Assert.Equal(2, chat.Messages.Value.Count);
        Assert.Equal(XMessageRole.User, chat.Messages.Value[0].Role);
        Assert.Equal("Explain rendering", chat.Messages.Value[0].Content);
        Assert.Equal(XMessageRole.Assistant, chat.Messages.Value[1].Role);
        Assert.Equal("Flutter Impeller GPU", chat.Messages.Value[1].Content);
        Assert.Equal(XMessageStatus.Success, chat.Messages.Value[1].Status);
        Assert.Single(transport.CapturedPayloads);
        Assert.Equal("wow-ai-1", transport.CapturedPayloads[0].Model);

        // 2. RegenerateLastAsync replays the last user turn and replaces trailing assistant response
        await chat.RegenerateLastAsync();
        Assert.Equal(2, chat.Messages.Value.Count);
        Assert.Equal("Regenerated Reply", chat.Messages.Value[1].Content);
        Assert.Equal(XMessageStatus.Success, chat.Messages.Value[1].Status);
        Assert.Equal(2, transport.CapturedPayloads.Count);

        // 3. Deterministic mid-stream Abort() preserves partial content and sets Aborted status (zero real sleeps)
        var gate = new TaskCompletionSource();
        using var abortAgent = new XAgent(async (_, onUpdate, ct) =>
        {
            onUpdate("Partial ");
            onUpdate("tokens");
            using var reg = ct.Register(() => gate.TrySetCanceled(ct));
            await gate.Task;
            return "never-reached";
        }, scheduler);
        using var abortChat = new XChatController(abortAgent, timeProvider: clock, scheduler: scheduler);

        var inFlight = abortChat.SendAsync("Long task");
        Assert.True(abortChat.IsRequesting.Value);
        Assert.Equal(XMessageStatus.Streaming, abortChat.Messages.Value[1].Status);
        Assert.Equal("Partial tokens", abortChat.Messages.Value[1].Content);

        abortChat.Abort();
        await inFlight;
        scheduler.FlushFrame();

        Assert.False(abortChat.IsRequesting.Value);
        Assert.Null(abortChat.LastError.Value);
        Assert.Equal(XMessageStatus.Aborted, abortChat.Messages.Value[1].Status);
        Assert.Equal("Partial tokens", abortChat.Messages.Value[1].Content);

        // 4. Error propagation sets LastError and marks assistant message as Error
        using var errorAgent = new XAgent((_, _, _) =>
            Task.FromException<string>(new InvalidOperationException("Rate limit exceeded")), scheduler);
        using var errorChat = new XChatController(errorAgent, timeProvider: clock, scheduler: scheduler);

        await errorChat.SendAsync("Trigger error");
        scheduler.FlushFrame();

        Assert.False(errorChat.IsRequesting.Value);
        Assert.Equal("Rate limit exceeded", errorChat.LastError.Value);
        Assert.Equal(XMessageStatus.Error, errorChat.Messages.Value[1].Status);

        // 5. Clear() resets history and error state
        errorChat.Clear();
        Assert.Empty(errorChat.Messages.Value);
        Assert.Null(errorChat.LastError.Value);
    }

    [Fact]
    public void XBubbleAndXBubbleList_RenderRolesStreamingUpdatesSlotsAndZeroLeakUnmount()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var clock = new FakeClock();
        var root = arena.CreateNode(ElementTag.Root, "Root");

        var baselineNodes = arena.ActiveCount;
        var baselineEffects = scheduler.ActiveEffectsCount;

        // 1. Standalone XBubble with progressive typing via FakeClock + Header/Footer slots
        var typingCompletedCount = 0;
        using (var bubble = new XBubble
        {
            Placement = XBubblePlacement.Start,
            Variant = XBubbleVariant.Shadow,
            Shape = XBubbleShape.Round,
            Avatar = "AI",
            Content = "Hello!",
            Typing = true,
            TypingStep = 3,
            TypingIntervalMs = 20,
            TimeProvider = clock,
            OnTypingComplete = () => typingCompletedCount++,
            HeaderSlot = (ref ComponentMountContext c, NodeId p, NodeId b, ref DisposableBag d) =>
                _ = c.CreateTextBefore(p, b, "Model v2", "header-slot-text"),
            FooterSlot = (ref ComponentMountContext c, NodeId p, NodeId b, ref DisposableBag d) =>
                _ = c.CreateTextBefore(p, b, "12 tokens/s", "footer-slot-text")
        })
        {
            bubble.Mount(arena, root);
            scheduler.FlushFrame();

            Assert.Equal("", bubble.DisplayedContent);
            Assert.False(bubble.IsTypingComplete);
            Assert.Equal(1, clock.ActiveTimers);
            Assert.False(FindNodeByText(arena, bubble.RootNode, "Model v2").IsNone);
            Assert.False(FindNodeByText(arena, bubble.RootNode, "12 tokens/s").IsNone);

            clock.Advance(TimeSpan.FromMilliseconds(20));
            scheduler.FlushFrame();
            Assert.Equal("Hel", bubble.DisplayedContent);
            Assert.Equal("Hel", arena.GetText(bubble.TextNode));

            Assert.True(bubble.AdvanceTyping(3));
            scheduler.FlushFrame();
            Assert.Equal("Hello!", bubble.DisplayedContent);
            Assert.True(bubble.IsTypingComplete);
            Assert.Equal(1, typingCompletedCount);
            Assert.Equal(0, clock.ActiveTimers);

            bubble.Unmount(arena);
        }

        Assert.Equal(baselineNodes, arena.ActiveCount);
        Assert.Equal(baselineEffects, scheduler.ActiveEffectsCount);

        // 2. XBubble with DefaultSlot overrides plain text content
        using (var slottedBubble = new XBubble
        {
            Placement = XBubblePlacement.End,
            Content = "ignored-when-slotted",
            DefaultSlot = (ref ComponentMountContext c, NodeId p, NodeId b, ref DisposableBag d) =>
                _ = c.CreateTextBefore(p, b, "Rich custom slot body", "custom-body")
        })
        {
            slottedBubble.Mount(arena, root);
            Assert.False(FindNodeByText(arena, slottedBubble.RootNode, "Rich custom slot body").IsNone);
            Assert.True(FindNodeByText(arena, slottedBubble.RootNode, "ignored-when-slotted").IsNone);
            slottedBubble.Unmount(arena);
        }

        // 3. XBubbleList with Ui.ForReactive preserves node identity across streaming token updates & cleans up with zero leaks
        using var dummyAgent = new XAgent((_, _, _) => Task.FromResult(string.Empty), scheduler);
        using var chat = new XChatController(dummyAgent, scheduler: scheduler);
        chat.SetMessages(
        [
            new XChatMessage("m-user", XMessageRole.User, "Hi AI", XMessageStatus.Success),
            new XChatMessage(
                "m-ai",
                XMessageRole.Assistant,
                "Thinking",
                XMessageStatus.Streaming,
                Thoughts: [new XThoughtChainItem("t1", "Plan", Status: XThoughtStatus.Success)],
                Sources: [new XSourceItem("s1", "Impeller Docs", "https://docs.flutter.dev")],
                Attachments: [new XAttachmentItem("f1", "spec.md", 2048)])
        ]);

        using (var list = new XBubbleList(scheduler) { Controller = chat })
        {
            list.Mount(arena, root);
            scheduler.FlushFrame();

            var userRow = FindNodeByData(arena, list.RootNode, "data-message-id", "m-user");
            var aiRow = FindNodeByData(arena, list.RootNode, "data-message-id", "m-ai");
            Assert.False(userRow.IsNone);
            Assert.False(aiRow.IsNone);
            Assert.Equal("user", StyleResolver.GetDataAttribute(arena, userRow, "data-message-role"));
            Assert.Equal("assistant", StyleResolver.GetDataAttribute(arena, aiRow, "data-message-role"));
            Assert.False(list.AutoScrollAnchorNode.IsNone);
            var anchorVersionBefore = list.ScrollAnchorVersion;

            // Stream token update onto same message ID: row node must be retained in place (zero remount churn)
            chat.SetMessages(
            [
                chat.Messages.Value[0],
                chat.Messages.Value[1] with { Content = "Thinking complete!", Status = XMessageStatus.Success }
            ]);
            scheduler.FlushFrame();

            var aiRowAfter = FindNodeByData(arena, list.RootNode, "data-message-id", "m-ai");
            Assert.Equal(aiRow, aiRowAfter);
            Assert.False(FindNodeByText(arena, aiRowAfter, "Thinking complete!").IsNone);
            Assert.True(list.ScrollAnchorVersion > anchorVersionBefore);

            list.Unmount(arena);
        }

        Assert.Equal(baselineNodes, arena.ActiveCount);
        Assert.Equal(baselineEffects, scheduler.ActiveEffectsCount);
        Assert.Equal(0, clock.ActiveTimers);
    }

    [Fact]
    public void XSenderAndXSuggestion_SubmitStopStreamingSlashTriggerAndAttachmentsFlow()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var root = arena.CreateNode(ElementTag.Root, "Root");

        var submitted = new List<string>();
        var cancelCount = 0;
        var speechStates = new List<bool>();
        var selectedSuggestions = new List<XSuggestionItem>();
        var addedAttachments = new List<XAttachmentItem>();
        var removedAttachments = new List<XAttachmentItem>();
        var clickedAttachments = new List<XAttachmentItem>();

        var attachments = new XAttachments(scheduler)
        {
            Overflow = XAttachmentOverflow.Wrap,
            PlaceholderTitle = "Add context file",
            AttachmentFactory = () => new XAttachmentItem("att-1", "architecture.pdf", 2_621_440, "application/pdf"),
            OnAdd = item => addedAttachments.Add(item),
            OnRemove = item => removedAttachments.Add(item),
            OnItemClick = item => clickedAttachments.Add(item)
        };

        XSuggestion? suggestion = null;
        var sender = new XSender
        {
            Placeholder = "Type / for commands...",
            AllowSpeech = true,
            OnChange = text => _ = suggestion?.EvaluateInput(text),
            OnSubmit = text => submitted.Add(text),
            OnCancel = () => cancelCount++,
            OnSpeechToggle = rec => speechStates.Add(rec),
            HeaderSlot = (ref ComponentMountContext c, NodeId p, NodeId b, ref DisposableBag d) =>
                c.MountChild(attachments, p, ref d, b)
        };

        suggestion = new XSuggestion(scheduler)
        {
            TriggerChars = ['/', '@'],
            Items =
            [
                new XSuggestionItem("plan", "Create Plan", "/plan"),
                new XSuggestionItem("diagram", "Draw Mermaid", "/diagram"),
                new XSuggestionItem("docs", "Search Docs", "@docs")
            ],
            OnSelect = item => selectedSuggestions.Add(item),
            DefaultSlot = (ref ComponentMountContext c, NodeId p, NodeId b, ref DisposableBag d) =>
                c.MountChild(sender, p, ref d, b)
        };

        suggestion.Mount(arena, root);
        scheduler.FlushFrame();

        // 1. Typing "/d" triggers slash suggestion popup and filters items
        arena.DispatchEvent(new RoutedEvent(EventKind.TextInput, sender.InputNode) { Text = "/d" });
        scheduler.FlushFrame();

        Assert.True(suggestion.IsOpen);
        Assert.Equal('/', suggestion.ActiveTriggerChar);
        Assert.Equal(2, suggestion.FilteredItems.Count); // diagram + docs

        // ArrowDown -> Enter selects second item ("docs") and closes popup
        Assert.True(suggestion.HandleKeyDown(new RoutedEvent(EventKind.KeyDown, sender.InputNode) { KeyCode = (ushort)VirtualKey.Down }));
        scheduler.FlushFrame();
        Assert.Equal(1, suggestion.ActiveIndex);
        Assert.True(suggestion.HandleKeyDown(new RoutedEvent(EventKind.KeyDown, sender.InputNode) { KeyCode = (ushort)VirtualKey.Enter }));
        scheduler.FlushFrame();

        Assert.False(suggestion.IsOpen);
        Assert.Single(selectedSuggestions);
        Assert.Equal("docs", selectedSuggestions[0].Value);

        // 2. Typing prompt and pressing Enter submits cleanly
        sender.TextValue = "Summarize attached spec";
        scheduler.FlushFrame();
        arena.DispatchEvent(new RoutedEvent(EventKind.KeyDown, sender.InputNode) { KeyCode = (ushort)VirtualKey.Enter });
        Assert.Single(submitted, "Summarize attached spec");

        // 3. Loading switches Submit button to Stop button; clicking Stop fires OnCancel
        sender.Loading = true;
        scheduler.FlushFrame();
        Assert.Equal("cancel", StyleResolver.GetDataAttribute(arena, sender.ActionButtonNode, "data-action"));
        arena.DispatchEvent(new RoutedEvent(EventKind.Click, sender.ActionButtonNode));
        Assert.Equal(1, cancelCount);

        // 4. Speech button toggles recording
        arena.DispatchEvent(new RoutedEvent(EventKind.Click, sender.SpeechButtonNode));
        scheduler.FlushFrame();
        Assert.True(sender.IsRecording);
        Assert.Single(speechStates, true);

        // 5. Attachments dropzone adds item -> renders XFileCard with MB size -> remove stops propagation
        arena.DispatchEvent(new RoutedEvent(EventKind.Click, attachments.DropzoneButtonNode));
        Assert.Single(addedAttachments);
        attachments.Items = [addedAttachments[0]];
        scheduler.FlushFrame();

        Assert.Equal("2.5 MB", XFileCard.FormatFileSize(2_621_440));
        Assert.Equal("512 B", XFileCard.FormatFileSize(512));
        Assert.Equal("1.5 KB", XFileCard.FormatFileSize(1536));
        Assert.Equal("1.5 GB", XFileCard.FormatFileSize(1_610_612_736));

        var removeBtn = FindNodeByData(arena, attachments.RootNode, "data-action", "remove");
        Assert.False(removeBtn.IsNone);
        arena.DispatchEvent(new RoutedEvent(EventKind.Click, removeBtn));
        Assert.Single(removedAttachments);
        Assert.Equal("att-1", removedAttachments[0].Uid);
        Assert.Empty(clickedAttachments);

        suggestion.Unmount(arena);
        suggestion.Dispose();
    }

    [Fact]
    public void XConversationsPromptsWelcomeThinkThoughtChainSourcesActions_InteractiveRoundTrip()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var root = arena.CreateNode(ElementTag.Root, "Root");

        // 1. XConversations: grouping, selection, disabled guard, pin/delete, + New Conversation
        string? activeConv = null;
        string? pinnedConv = null;
        string? deletedConv = null;
        var newConvCount = 0;

        using var conversations = new XConversations(scheduler)
        {
            Groupable = true,
            Items =
            [
                new XConversationItem("c1", "Pinned Strategy", Group: "Today", Pinned: true, Timestamp: "09:00"),
                new XConversationItem("c2", "Impeller Shader Debug", Group: "Today"),
                new XConversationItem("c3", "Archived Session", Group: "Yesterday", Disabled: true)
            ],
            OnActiveChange = k => activeConv = k,
            OnPinToggle = k => pinnedConv = k,
            OnDelete = k => deletedConv = k,
            OnNewConversation = () => newConvCount++
        };
        conversations.Mount(arena, root);
        scheduler.FlushFrame();

        Assert.False(FindNodeByData(arena, conversations.RootNode, "data-group", "Pinned").IsNone);
        Assert.False(FindNodeByData(arena, conversations.RootNode, "data-group", "Today").IsNone);

        var c2Row = FindNodeByData(arena, conversations.RootNode, "data-conversation-key", "c2");
        arena.DispatchEvent(new RoutedEvent(EventKind.Click, c2Row));
        Assert.Equal("c2", activeConv);
        Assert.Equal("c2", conversations.CurrentActiveKey);

        Assert.False(conversations.Select("c3")); // disabled
        Assert.Equal("c2", conversations.CurrentActiveKey);

        var pinBtn = FindNode(arena, c2Row, id => string.Equals(StyleResolver.GetDataAttribute(arena, id, "data-action"), "pin", StringComparison.Ordinal));
        var delBtn = FindNode(arena, c2Row, id => string.Equals(StyleResolver.GetDataAttribute(arena, id, "data-action"), "delete", StringComparison.Ordinal));
        arena.DispatchEvent(new RoutedEvent(EventKind.Click, pinBtn));
        arena.DispatchEvent(new RoutedEvent(EventKind.Click, delBtn));
        arena.DispatchEvent(new RoutedEvent(EventKind.Click, conversations.NewButtonNode));
        Assert.Equal("c2", pinnedConv);
        Assert.Equal("c2", deletedConv);
        Assert.Equal(1, newConvCount);

        // 2. XPrompts: parent + nested child prompts + disabled guard
        var clickedPrompts = new List<string>();
        using var prompts = new XPrompts(scheduler)
        {
            Title = "Starter Prompts",
            Wrap = true,
            Items =
            [
                new XPromptItem(
                    "p1",
                    "Code Review",
                    Description: "Inspect diffs",
                    IconGlyph: "*",
                    Children: [new XPromptItem("p1-sub", "Check AOT Safety")]),
                new XPromptItem("p2", "Disabled Prompt", Disabled: true)
            ],
            OnItemClick = item => clickedPrompts.Add(item.Key)
        };
        prompts.Mount(arena, root);
        scheduler.FlushFrame();

        var subPromptBtn = FindNodeByData(arena, prompts.RootNode, "data-prompt-key", "p1-sub");
        var disabledPrompt = FindNodeByData(arena, prompts.RootNode, "data-prompt-key", "p2");
        arena.DispatchEvent(new RoutedEvent(EventKind.Click, subPromptBtn));
        arena.DispatchEvent(new RoutedEvent(EventKind.Click, disabledPrompt));
        Assert.Single(clickedPrompts, "p1-sub");

        // 3. XWelcome with ExtraSlot
        using var welcome = new XWelcome
        {
            Variant = XWelcomeVariant.Filled,
            IconGlyph = "X",
            Title = "Welcome to WowUI AI",
            Description = "Native GPU RICH AI interface",
            ExtraSlot = (ref ComponentMountContext c, NodeId p, NodeId b, ref DisposableBag d) =>
                _ = c.CreateTextBefore(p, b, "v1.0", "welcome-extra")
        };
        welcome.Mount(arena, root);
        Assert.False(FindNodeByText(arena, welcome.RootNode, "Welcome to WowUI AI").IsNone);
        Assert.False(FindNodeByText(arena, welcome.RootNode, "v1.0").IsNone);

        // 4. XThink collapsible pill
        var thinkToggles = new List<bool>();
        using var think = new XThink
        {
            Title = "Deep Reasoning",
            Content = "Analyzing token cascade...",
            Loading = true,
            Blink = true,
            OnExpandedChange = v => thinkToggles.Add(v)
        };
        think.Mount(arena, root);
        scheduler.FlushFrame();
        Assert.True(think.IsExpanded);
        arena.DispatchEvent(new RoutedEvent(EventKind.Click, think.ToggleButtonNode));
        scheduler.FlushFrame();
        Assert.False(think.IsExpanded);
        Assert.Single(thinkToggles, false);

        // 5. XThoughtChain multi-step timeline
        IReadOnlyList<string>? expandedKeys = null;
        string? clickedStep = null;
        using var chain = new XThoughtChain(scheduler)
        {
            Collapsible = true,
            Size = XThoughtChainSize.Middle,
            Items =
            [
                new XThoughtChainItem("s1", "Retrieve Context", "3 docs", XThoughtStatus.Success, "120ms", "Vector DB hits: 3"),
                new XThoughtChainItem("s2", "Synthesize Answer", null, XThoughtStatus.Pending),
                new XThoughtChainItem("s3", "Fallback Check", null, XThoughtStatus.Error)
            ],
            OnExpandedKeysChange = keys => expandedKeys = keys,
            OnItemClick = item => clickedStep = item.Key
        };
        chain.Mount(arena, root);
        scheduler.FlushFrame();

        var step1Header = FindNode(
            arena,
            chain.RootNode,
            id => arena.GetTag(id) == ElementTag.Button
                  && string.Equals(StyleResolver.GetDataAttribute(arena, id, "data-thought-key"), "s1", StringComparison.Ordinal));
        arena.DispatchEvent(new RoutedEvent(EventKind.Click, step1Header));
        scheduler.FlushFrame();

        Assert.Equal("s1", clickedStep);
        Assert.NotNull(expandedKeys);
        Assert.Contains("s1", expandedKeys!);
        Assert.False(FindNodeByText(arena, chain.RootNode, "Vector DB hits: 3").IsNone);

        // 6. XSources RAG citation strip + expandable reference popover
        string? activeSourceKey = null;
        XSourceItem? clickedSource = null;
        using var sources = new XSources(scheduler)
        {
            Items =
            [
                new XSourceItem("doc1", "Ant Design X", "https://x.ant.design", "RICH AI Paradigm"),
                new XSourceItem("doc2", "WowUI Architecture", "https://wowui.dev", "Native GPU UI")
            ],
            OnActiveChange = k => activeSourceKey = k,
            OnClick = s => clickedSource = s
        };
        sources.Mount(arena, root);
        scheduler.FlushFrame();

        var doc1Chip = FindNodeByData(arena, sources.RootNode, "data-source-key", "doc1");
        arena.DispatchEvent(new RoutedEvent(EventKind.Click, doc1Chip));
        scheduler.FlushFrame();
        Assert.Equal("doc1", activeSourceKey);
        Assert.Equal("Ant Design X", clickedSource?.Title);
        Assert.False(FindNodeByText(arena, sources.RootNode, "https://x.ant.design").IsNone);

        // 7. XActions preset toolbar + XNotification dismissible banner
        var clickedActions = new List<string>();
        using var actions = new XActions
        {
            Items = XActions.CreateDefaultPresets(),
            Variant = XActionVariant.Filled,
            OnClick = (key, _) => clickedActions.Add(key)
        };
        actions.Mount(arena, root);
        scheduler.FlushFrame();

        var copyActionBtn = FindNodeByData(arena, actions.RootNode, "data-action-key", XActions.CopyKey);
        var likeActionBtn = FindNodeByData(arena, actions.RootNode, "data-action-key", XActions.LikeKey);
        arena.DispatchEvent(new RoutedEvent(EventKind.Click, copyActionBtn));
        arena.DispatchEvent(new RoutedEvent(EventKind.Click, likeActionBtn));
        Assert.Equal(2, clickedActions.Count);
        Assert.Equal(XActions.CopyKey, clickedActions[0]);
        Assert.Equal(XActions.LikeKey, clickedActions[1]);

        var closedNotif = false;
        using var notif = new XNotification
        {
            Title = "Model Switched",
            Description = "Using streaming SSE backend",
            Status = XNotificationStatus.Warning,
            Closeable = true,
            OnClose = () => closedNotif = true
        };
        notif.Mount(arena, root);
        scheduler.FlushFrame();
        arena.DispatchEvent(new RoutedEvent(EventKind.Click, notif.CloseButtonNode));
        scheduler.FlushFrame();
        Assert.True(notif.IsClosed);
        Assert.True(closedNotif);
    }

    [Fact]
    public void XCodeHighlighterAndXMermaid_TokenizesCodeRendersGpuVectorDiagramTogglesCodeAndZooms()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var root = arena.CreateNode(ElementTag.Root, "Root");

        // 1. Multi-language zero-reflection lexical tokenizer verification
        var csCode = "// greet\npublic sealed class Demo { int count = 42; string s = \"hi\"; }";
        var csLines = XCodeLexer.Tokenize(csCode, "csharp");
        Assert.Equal(2, csLines.Count);
        Assert.Contains(csLines[0].Tokens, static t => t.Kind == XCodeTokenKind.Comment && t.Text == "// greet");
        Assert.Contains(csLines[1].Tokens, static t => t.Kind == XCodeTokenKind.Keyword && t.Text == "public");
        Assert.Contains(csLines[1].Tokens, static t => t.Kind == XCodeTokenKind.Type && t.Text == "Demo");
        Assert.Contains(csLines[1].Tokens, static t => t.Kind == XCodeTokenKind.Number && t.Text == "42");
        Assert.Contains(csLines[1].Tokens, static t => t.Kind == XCodeTokenKind.StringLiteral && t.Text == "\"hi\"");

        var jsonLines = XCodeLexer.Tokenize("{\"enabled\": true, \"count\": 7}", "json");
        Assert.Contains(jsonLines[0].Tokens, static t => t.Kind == XCodeTokenKind.Property && t.Text == "\"enabled\"");
        Assert.Contains(jsonLines[0].Tokens, static t => t.Kind == XCodeTokenKind.Keyword && t.Text == "true");
        Assert.Contains(jsonLines[0].Tokens, static t => t.Kind == XCodeTokenKind.Number && t.Text == "7");

        var sqlLines = XCodeLexer.Tokenize("SELECT name FROM users -- all", "sql");
        Assert.Contains(sqlLines[0].Tokens, static t => t.Kind == XCodeTokenKind.Keyword && t.Text == "SELECT");
        Assert.Contains(sqlLines[0].Tokens, static t => t.Kind == XCodeTokenKind.Comment);

        var bashLines = XCodeLexer.Tokenize("export MODE=\"aot\" # prod", "bash");
        Assert.Contains(bashLines[0].Tokens, static t => t.Kind == XCodeTokenKind.Keyword && t.Text == "export");
        Assert.Contains(bashLines[0].Tokens, static t => t.Kind == XCodeTokenKind.Comment);

        // Mount XCodeHighlighter and verify rendered token nodes & copy workflow
        string? copiedPayload = null;
        using var highlighter = new XCodeHighlighter(scheduler)
        {
            Language = "csharp",
            Code = csCode,
            ShowLineNumbers = true,
            ShowCopyButton = true,
            OnCopy = payload => copiedPayload = payload
        };
        highlighter.Mount(arena, root);
        scheduler.FlushFrame();

        var keywordNodes = CollectNodes(arena, highlighter.RootNode, id =>
            string.Equals(StyleResolver.GetDataAttribute(arena, id, "data-token-kind"), "keyword", StringComparison.Ordinal));
        Assert.NotEmpty(keywordNodes);
        arena.DispatchEvent(new RoutedEvent(EventKind.Click, highlighter.CopyButtonNode));
        scheduler.FlushFrame();
        Assert.Equal(csCode, copiedPayload);
        Assert.True(highlighter.IsCopied);

        // 2. XMermaid flowchart parsing + native GPU VectorPath rendering + zoom + Diagram/Code toggle
        var flowchartDsl =
            "flowchart TD\n" +
            "  A[User Prompt] --> B(AI Agent)\n" +
            "  B -->|Tool| C{Search?}\n" +
            "  C -.->|Yes| D((Docs))";

        var modeChanges = new List<XMermaidViewMode>();
        var zoomChanges = new List<float>();

        using var mermaid = new XMermaid(scheduler)
        {
            HeaderTitle = "Agent Flow",
            Content = flowchartDsl,
            OnViewModeChange = m => modeChanges.Add(m),
            OnZoomChange = z => zoomChanges.Add(z)
        };
        mermaid.Mount(arena, root);
        scheduler.FlushFrame();

        Assert.Equal(XMermaidDiagramKind.Flowchart, mermaid.ParsedDiagram.Kind);
        Assert.Equal(XMermaidDirection.TopDown, mermaid.ParsedDiagram.Direction);
        Assert.Equal(4, mermaid.ParsedDiagram.Nodes.Count);
        Assert.Equal(3, mermaid.ParsedDiagram.Edges.Count);
        Assert.Equal("Tool", mermaid.ParsedDiagram.Edges[1].Label);
        Assert.True(mermaid.ParsedDiagram.Edges[2].Dashed);

        Assert.False(mermaid.CanvasNode.IsNone);
        Assert.Equal(ElementTag.Path, arena.GetTag(mermaid.CanvasNode));
        Assert.True(VectorPathTable.TryGetFor(arena)!.TryGet(arena, mermaid.CanvasNode, out var vectorSpec));
        Assert.NotNull(vectorSpec);
        Assert.True(vectorSpec!.Layers.Length >= 3);
        Assert.True(vectorSpec.Layers[0].Path.VerbCount > 0);
        Assert.True(vectorSpec.Layers[1].Path.VerbCount > 0);
        Assert.True(vectorSpec.Layers[2].Path.VerbCount > 0);

        var baseWidth = mermaid.CanvasWidth;
        var baseHeight = mermaid.CanvasHeight;

        // Zoom In via toolbar button scales canvas dimensions cleanly
        arena.DispatchEvent(new RoutedEvent(EventKind.Click, mermaid.ZoomInButtonNode));
        scheduler.FlushFrame();
        Assert.Equal(1.25f, mermaid.Zoom);
        Assert.True(mermaid.CanvasWidth > baseWidth);
        Assert.True(mermaid.CanvasHeight > baseHeight);
        Assert.Single(zoomChanges, 1.25f);

        // Toggle to Code mode renders XCodeHighlighter, then toggle back restores GPU VectorPath canvas
        arena.DispatchEvent(new RoutedEvent(EventKind.Click, mermaid.CodeModeButtonNode));
        scheduler.FlushFrame();
        Assert.Equal(XMermaidViewMode.Code, mermaid.ViewMode);
        Assert.False(FindNodeByData(arena, mermaid.RootNode, "data-language", "mermaid").IsNone);

        arena.DispatchEvent(new RoutedEvent(EventKind.Click, mermaid.DiagramModeButtonNode));
        scheduler.FlushFrame();
        Assert.Equal(XMermaidViewMode.Diagram, mermaid.ViewMode);
        Assert.Equal(2, modeChanges.Count);
        Assert.Equal(XMermaidViewMode.Code, modeChanges[0]);
        Assert.Equal(XMermaidViewMode.Diagram, modeChanges[1]);
        Assert.True(VectorPathTable.TryGetFor(arena)!.TryGet(arena, mermaid.CanvasNode, out var restoredSpec));
        Assert.NotNull(restoredSpec);
        Assert.True(restoredSpec!.Layers.Length >= 3);

        // 3. sequenceDiagram parsing and native GPU vector generation
        var sequenceDsl =
            "sequenceDiagram\n" +
            "  participant U as User\n" +
            "  participant A as Assistant\n" +
            "  U->>A: Send prompt\n" +
            "  A-->>U: Stream SSE tokens";
        var seqDiagram = XMermaidParser.Parse(sequenceDsl);
        Assert.Equal(XMermaidDiagramKind.Sequence, seqDiagram.Kind);
        Assert.Equal(2, seqDiagram.Nodes.Count);
        Assert.Equal("User", seqDiagram.Nodes[0].Label);
        Assert.Equal(2, seqDiagram.Edges.Count);
        Assert.True(seqDiagram.Edges[1].Dashed);

        var xToken = XThemeToken.FromAlias(ThemeEngine.Resolve().Alias);
        var seqRender = XMermaidVectorBuilder.Build(seqDiagram, in xToken, zoom: 1f);
        Assert.True(seqRender.Spec.Layers.Length >= 3);
        Assert.True(seqRender.Width > 0f && seqRender.Height > 0f);
    }

    [Fact]
    public void XProvider_IsolatesSiblingContextsSwitchesLightDarkThemeAndAppliesXTokens()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var root = arena.CreateNode(ElementTag.Root, "Root");

        var lightTheme = new ThemeConfig { Algorithms = [ThemeAlgorithm.Default] };
        var darkTheme = new ThemeConfig { Algorithms = [ThemeAlgorithm.Dark] };

        var leftBubble = new XBubble { Placement = XBubblePlacement.Start, Content = "Light assistant" };
        var rightBubble = new XBubble { Placement = XBubblePlacement.Start, Content = "Dark assistant" };

        using var leftProvider = new XProvider
        {
            Theme = lightTheme,
            Locale = XLocale.EnUS,
            Direction = AntDirection.Ltr,
            DefaultBubbleAvatar = "EN",
            ShortcutKey = XShortcutKey.Enter,
            XToken = new XThemeTokenPatch { BubbleRadius = 20f },
            DefaultSlot = (ref ComponentMountContext c, NodeId p, NodeId b, ref DisposableBag d) =>
                c.MountChild(leftBubble, p, ref d, b)
        };

        using var rightProvider = new XProvider
        {
            Theme = darkTheme,
            Locale = XLocale.ZhCN,
            Direction = AntDirection.Rtl,
            DefaultBubbleAvatar = "ZH",
            ShortcutKey = XShortcutKey.CtrlEnter,
            XToken = new XThemeTokenPatch { BubbleRadius = 8f },
            DefaultSlot = (ref ComponentMountContext c, NodeId p, NodeId b, ref DisposableBag d) =>
                c.MountChild(rightBubble, p, ref d, b)
        };

        leftProvider.Mount(arena, root);
        rightProvider.Mount(arena, root);
        scheduler.FlushFrame();

        // 1. Sibling XProvider subtrees are strictly isolated via ConditionalWeakTable and never leak to root
        Assert.Null(XConfigContext.TryGetForNode(arena, root));

        var leftCtx = XConfigContext.TryGetForNode(arena, leftBubble.RootNode);
        var rightCtx = XConfigContext.TryGetForNode(arena, rightBubble.RootNode);
        Assert.NotNull(leftCtx);
        Assert.NotNull(rightCtx);
        Assert.NotSame(leftCtx, rightCtx);

        Assert.Equal(XLocale.EnUS, leftCtx!.Locale);
        Assert.Equal(AntDirection.Ltr, leftCtx.Direction);
        Assert.Equal("EN", leftCtx.DefaultBubbleAvatar);
        Assert.Equal(XShortcutKey.Enter, leftCtx.ShortcutKey);

        Assert.Equal(XLocale.ZhCN, rightCtx!.Locale);
        Assert.Equal(AntDirection.Rtl, rightCtx.Direction);
        Assert.Equal("ZH", rightCtx.DefaultBubbleAvatar);
        Assert.Equal(XShortcutKey.CtrlEnter, rightCtx.ShortcutKey);

        var leftXToken = leftCtx.ResolveXToken();
        var rightXToken = rightCtx.ResolveXToken();
        Assert.False(leftXToken.Alias.Map.IsDark);
        Assert.True(rightXToken.Alias.Map.IsDark);
        Assert.Equal(20f, leftXToken.BubbleRadius);
        Assert.Equal(8f, rightXToken.BubbleRadius);
        Assert.NotEqual(leftXToken.CodeBlockBg, rightXToken.CodeBlockBg);
        Assert.NotEqual(leftXToken.BubbleBgUser, rightXToken.BubbleBgUser);
        Assert.NotEqual(leftXToken.MermaidNodeBg, rightXToken.MermaidNodeBg);

        // Verify computed styles reflect each provider's XThemeToken on mount
        Assert.Equal(20f, arena.GetVisualStyle(leftBubble.BodyNode).BorderRadius);
        Assert.Equal(8f, arena.GetVisualStyle(rightBubble.BodyNode).BorderRadius);

        // 2. Dynamic Light -> Dark theme switch on leftProvider updates leftBubble without clobbering rightProvider
        leftProvider.UpdateTheme(darkTheme, new XThemeTokenPatch { BubbleRadius = 14f });
        scheduler.FlushFrame();

        var updatedLeftToken = leftCtx.ResolveXToken();
        Assert.True(updatedLeftToken.Alias.Map.IsDark);
        Assert.Equal(14f, updatedLeftToken.BubbleRadius);
        Assert.Equal(14f, arena.GetVisualStyle(leftBubble.BodyNode).BorderRadius);
        Assert.Equal(updatedLeftToken.BubbleBgAssistant.Packed, arena.GetVisualStyle(leftBubble.BodyNode).BackgroundRgba);

        // Right sibling context remains untouched
        Assert.Equal(8f, rightCtx.ResolveXToken().BubbleRadius);
        Assert.Equal(XLocale.ZhCN, rightCtx.Locale);

        // 3. XThemeRegistry zero-reflection registration and bulk theme apply
        var coordinator = new ThemeSwitchCoordinator();
        XThemeRegistry.RegisterAllComponents(coordinator);
        Assert.Equal(8, coordinator.RegisteredComponentTypeCount);
        var resolvedDark = ThemeEngine.Resolve(darkTheme);
        _ = XThemeRegistry.ApplyTheme(arena, leftProvider.RootNode, in resolvedDark, new StyleSheetCache());
    }

    [Fact]
    public void AntdXAuditRegressions_XMermaidInCanvasOverlayLabelsAndCircleEdge_XSenderInitialTextValue()
    {
        var arena = new NodeArena();
        var scheduler = new ReactiveScheduler();
        using var scope = scheduler.EnterScope();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var baseNodes = arena.ActiveCount;

        // 1. P1-2: XSender preserves TextValue set before Mount() instead of wiping it with DefaultValue
        using (var sender = new XSender { Placeholder = "Type /...", TextValue = "/diagram" })
        {
            sender.Mount(arena, root);
            scheduler.FlushFrame();
            Assert.Equal("/diagram", sender.TextValue);
            Assert.Equal("/diagram", arena.GetText(sender.InputNode));
            Assert.False(sender.IsShowingPlaceholder);
            sender.Unmount(arena);
            scheduler.FlushFrame();
        }

        // 2. P1-1: XMermaid overlays positioned node/edge labels inside the canvas & connects LR circle edges cleanly
        using (var mm = new XMermaid(scheduler)
        {
            HeaderTitle = "LR Flow",
            Content = "flowchart LR\n  A[Start] -->|Go| B((End))"
        })
        {
            mm.Mount(arena, root);
            scheduler.FlushFrame();

            var labelNode = FindNodeByText(arena, mm.RootNode, "Start");
            Assert.False(labelNode.IsNone);
            var labelWrap = arena.GetTopology(labelNode).Parent;
            Assert.Equal(WowUI.Layout.PositionType.Absolute, WowUI.Layout.LayoutStyleTable.For(arena).Get(arena, labelWrap).Position);

            var edgeLabel = FindNodeByText(arena, mm.RootNode, "Go");
            Assert.False(edgeLabel.IsNone);

            mm.Unmount(arena);
            scheduler.FlushFrame();
        }

        Assert.Equal(0, VectorPathTable.TryGetFor(arena)?.Count ?? 0);
        Assert.Equal(baseNodes, arena.ActiveCount);
    }
}
