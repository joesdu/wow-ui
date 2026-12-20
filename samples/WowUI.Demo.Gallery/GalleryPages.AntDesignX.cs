using System.Globalization;
using WowUI.AntDesign;
using WowUI.AntDesign.X;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Style;

namespace WowUI.Demo.Gallery;

public sealed partial class GalleryApp
{
    private const string SampleCSharpCode =
        "// Zero-reflection WowUI signal counter\n" +
        "public sealed class Counter {\n" +
        "    private readonly Signal<int> _count = new(0);\n" +
        "    public void Increment() => _count.Value++;\n" +
        "}";

    private const string SampleTypeScriptCode =
        "// Ant Design X streaming client\n" +
        "export async function streamReply(prompt: string): Promise<number> {\n" +
        "    const tokens = [\"Impeller\", \"NativeAOT\", \"Signals\"];\n" +
        "    return tokens.length + prompt.length;\n" +
        "}";

    private const string SampleJsonCode =
        "{\n" +
        "  \"framework\": \"WowUI\",\n" +
        "  \"runtime\": \".NET 11 Native AOT\",\n" +
        "  \"ilWarnings\": 0,\n" +
        "  \"gpuBackend\": \"Avalonia.NImpeller\"\n" +
        "}";

    private const string SampleSqlCode =
        "-- Query active GPU frame telemetry\n" +
        "SELECT component_name, COUNT(*) AS frames\n" +
        "FROM render_metrics\n" +
        "WHERE il_warnings = 0\n" +
        "GROUP BY component_name;";

    private const string SampleFlowchartTd =
        "flowchart TD\n" +
        "  A[User Prompt] --> B(XAgent SSE)\n" +
        "  B -->|RAG| C{Sources?}\n" +
        "  C -.->|Yes| D((XBubbleList))";

    private const string SampleFlowchartLr =
        "flowchart LR\n" +
        "  S[XSender] -->|Submit| A(XChatController)\n" +
        "  A -->|Stream| B(XBubble)\n" +
        "  B --> C((GPU Frame))";

    private const string SampleSequenceDsl =
        "sequenceDiagram\n" +
        "  participant U as User\n" +
        "  participant A as XAgent\n" +
        "  U->>A: Send prompt\n" +
        "  A-->>U: Stream SSE deltas";

    // =========================================================================
    // Page 10: Ant Design X (XProvider + All 16 RICH AI Components + Live SDK)
    // =========================================================================
    private void MountAntDesignXPage(NodeId host)
    {
        MountPageBanner(
            host,
            "Ant Design X · RICH AI Interface",
            "XProvider + 16 AI Components · XConversations, XWelcome, XPrompts, XBubble/List, XSender, XSuggestion, XAttachments, XFileCard, XThink, XThoughtChain, XSources, XActions, XNotification, XCodeHighlighter & XMermaid",
            "16 Components + Provider");

        // Live local streaming XAgent + XChatController wired to this page's ReactiveScheduler
        var turnCounter = 0;
        var agent = TrackDisposable(new XAgent((request, onUpdate, _) =>
        {
            turnCounter++;
            var prompt = request.Message ?? string.Empty;
            var reply = prompt.Trim() switch
            {
                string p when p.Contains("aot", StringComparison.OrdinalIgnoreCase) =>
                    "WowUI compiles every .wowui template and [DesignToken] patch at build time with zero reflection and 0 IL2xxx/IL3xxx Native AOT warnings.",
                string p when p.Contains("diagram", StringComparison.OrdinalIgnoreCase) || p.Contains("mermaid", StringComparison.OrdinalIgnoreCase) =>
                    "XMermaid parses flowcharts and sequence diagrams in pure C# and emits hardware-accelerated VectorPath geometry with live Zoom & Diagram/Code toggling.",
                string p when p.Contains("plan", StringComparison.OrdinalIgnoreCase) =>
                    "Plan created: (1) Bind XChatController to XBubbleList; (2) Stream SSE chunks via XStream; (3) Render citations in XSources.",
                _ =>
                    $"[Turn #{turnCounter}] Processed \"{prompt.Trim()}\" via XAgent -> XChatController on .NET 11 + Vulkan Impeller."
            };
            onUpdate(reply);
            return Task.FromResult(reply);
        }, _scheduler));

        XChatMessage[] seedMessages =
        [
            new XChatMessage(
                Id: "seed-user-1",
                Role: XMessageRole.User,
                Content: "How does WowUI achieve zero-reflection Native AOT for Ant Design X?",
                Status: XMessageStatus.Success,
                Timestamp: _clock.GetUtcNow()),
            new XChatMessage(
                Id: "seed-ai-1",
                Role: XMessageRole.Assistant,
                Content: "Ant Design X compiles .wowui templates and source-generated XThemeTokenPatch structs directly into static C#, while XBubbleList uses Ui.ForReactive so streaming deltas update bubbles in place with zero node churn.",
                Status: XMessageStatus.Success,
                Timestamp: _clock.GetUtcNow(),
                Thoughts:
                [
                    new XThoughtChainItem("th-1", "Inspect XThemeToken & .wowui compiler", "0 reflection paths", XThoughtStatus.Success, "12ms"),
                    new XThoughtChainItem("th-2", "Verify XStream UTF-8 SSE chunk parser", "System.Text.Json source-gen", XThoughtStatus.Success, "8ms")
                ],
                Sources:
                [
                    new XSourceItem("src-1", "WowUI Architecture", "https://wowui.dev/architecture", "Native AOT & Signal Graph"),
                    new XSourceItem("src-2", "Ant Design X RICH", "https://x.ant.design", "AI Interface Design System")
                ],
                Attachments:
                [
                    new XAttachmentItem("att-seed", "wowui-x-spec.md", 4096, "text/markdown")
                ])
        ];

        _xChatController = TrackDisposable(new XChatController(agent, seedMessages, _clock, _scheduler));

        var conversationsData = new List<XConversationItem>
        {
            new("conv-arch", "AOT Architecture", Group: "Pinned", Pinned: true, Timestamp: "09:15"),
            new("conv-gpu", "Vulkan Pipeline", Group: "Today", Timestamp: "11:40"),
            new("conv-rag", "RAG Citations", Group: "Today", Timestamp: "14:20"),
            new("conv-old", "Sprint Archive", Group: "Yesterday", Disabled: true, Timestamp: "Mon")
        };
        var nextConvId = 1;
        var nextAttachmentId = 2;
        var attachmentItems = new List<XAttachmentItem>
        {
            new("att-init-1", "design-tokens.json", 18432, "application/json")
        };

        void SendPromptToChat(string prompt)
        {
            if (string.IsNullOrWhiteSpace(prompt) || _xChatController is null) return;
            var attached = attachmentItems.Count > 0 ? attachmentItems.ToArray() : null;
            using (_scheduler.EnterScope())
            {
                _ = _xChatController.SendAsync(prompt, attached);
                _scheduler.FlushFrame();
            }
            if (_xSenderDemo is not null)
            {
                _xSenderDemo.Clear();
            }
            ThemeChanged?.Invoke();
        }

        // Wrap entire Ant Design X showcase inside XProvider sharing Gallery's live ConfigProvider
        _xProviderDemo = Track(new XProvider
        {
            Provider = _config,
            Locale = XLocale.EnUS,
            Direction = AntDirection.Ltr,
            DefaultBubbleAvatar = "AI",
            ShortcutKey = XShortcutKey.Enter,
            DefaultSlot = (ref ComponentMountContext pctx, NodeId pparent, NodeId pbefore, ref DisposableBag pdisp) =>
            {
                // Top XNotification banner
                _xNotificationDemo = Track(new XNotification
                {
                    Title = "Ant Design X Streaming Runtime Active",
                    Description = "XProvider inherits live Light / Dark / Compact theme switches from Gallery ConfigProvider. Type / or @ in XSender to trigger XSuggestion.",
                    Status = XNotificationStatus.Info,
                    Closeable = true,
                    OnClose = () =>
                    {
                        _messageApi?.Info("XNotification dismissed");
                        ThemeChanged?.Invoke();
                    }
                });

                // Row 1: Complete Interactive AI Chat Workspace (XConversations + XWelcome + XPrompts + XBubbleList + XActions + XSuggestion + XSender + XAttachments)
                var workspaceRow = Track(new AntRow
                {
                    GutterHorizontal = 14f,
                    Wrap = false,
                    Children =
                    [
                        Track(new AntCol
                        {
                            Span = 8,
                            Children =
                            [
                                Track(new AntCard
                                {
                                    Title = "XConversations · Sessions",
                                    Bordered = true,
                                    Size = AntCardSize.Small,
                                    DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
                                    {
                                        _xConversationsDemo = Track(new XConversations(_scheduler)
                                        {
                                            Groupable = true,
                                            ActiveKey = "conv-arch",
                                            Items = conversationsData.ToArray(),
                                            OnActiveChange = key =>
                                            {
                                                _messageApi?.Info($"Switched session: {key}");
                                                ThemeChanged?.Invoke();
                                            },
                                            OnPinToggle = key =>
                                            {
                                                for (var i = 0; i < conversationsData.Count; i++)
                                                {
                                                    if (string.Equals(conversationsData[i].Key, key, StringComparison.Ordinal))
                                                    {
                                                        var cur = conversationsData[i];
                                                        conversationsData[i] = cur with { Pinned = !cur.Pinned };
                                                        break;
                                                    }
                                                }
                                                if (_xConversationsDemo is not null)
                                                {
                                                    using (_scheduler.EnterScope())
                                                    {
                                                        _xConversationsDemo.Items = conversationsData.ToArray();
                                                        _scheduler.FlushFrame();
                                                    }
                                                }
                                                ThemeChanged?.Invoke();
                                            },
                                            OnDelete = key =>
                                            {
                                                conversationsData.RemoveAll(c => string.Equals(c.Key, key, StringComparison.Ordinal));
                                                if (_xConversationsDemo is not null)
                                                {
                                                    using (_scheduler.EnterScope())
                                                    {
                                                        _xConversationsDemo.Items = conversationsData.ToArray();
                                                        _scheduler.FlushFrame();
                                                    }
                                                }
                                                _messageApi?.Warning($"Deleted conversation: {key}");
                                                ThemeChanged?.Invoke();
                                            },
                                            OnNewConversation = () =>
                                            {
                                                var id = $"conv-new-{nextConvId++}";
                                                conversationsData.Insert(0, new XConversationItem(id, $"New AI Chat #{nextConvId - 1}", Group: "Today", Timestamp: "Now"));
                                                if (_xConversationsDemo is not null)
                                                {
                                                    using (_scheduler.EnterScope())
                                                    {
                                                        _xConversationsDemo.Items = conversationsData.ToArray();
                                                        _xConversationsDemo.ActiveKey = id;
                                                        _scheduler.FlushFrame();
                                                    }
                                                }
                                                _messageApi?.Success($"Created {id}");
                                                ThemeChanged?.Invoke();
                                            }
                                        });
                                        _xConversationsDemo.Mount(ctx.Arena, parent, before);
                                    }
                                })
                            ]
                        }),
                        Track(new AntCol
                        {
                            Span = 16,
                            Children =
                            [
                                Track(new AntCard
                                {
                                    Title = "Live AI Chat Workspace",
                                    Bordered = true,
                                    Size = AntCardSize.Small,
                                    Extra = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag edisp) =>
                                    {
                                        var btns = Track(new AntSpace
                                        {
                                            Size = AntSpaceSize.Small,
                                            Children =
                                            [
                                                Track(new AntButton
                                                {
                                                    Text = "Regenerate",
                                                    Size = AntButtonSize.Small,
                                                    OnClick = () =>
                                                    {
                                                        using (_scheduler.EnterScope())
                                                        {
                                                            _ = _xChatController.RegenerateLastAsync();
                                                            _scheduler.FlushFrame();
                                                        }
                                                        _messageApi?.Info("Regenerated last assistant turn");
                                                        ThemeChanged?.Invoke();
                                                    }
                                                }),
                                                Track(new AntButton
                                                {
                                                    Text = "Clear Chat",
                                                    Size = AntButtonSize.Small,
                                                    OnClick = () =>
                                                    {
                                                        using (_scheduler.EnterScope())
                                                        {
                                                            _xChatController.Clear();
                                                            _scheduler.FlushFrame();
                                                        }
                                                        _messageApi?.Info("Chat history cleared");
                                                        ThemeChanged?.Invoke();
                                                    }
                                                })
                                            ]
                                        });
                                        btns.Mount(ctx.Arena, parent, before);
                                    },
                                    DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag cdisp) =>
                                    {
                                        var welcome = Track(new XWelcome
                                        {
                                            Variant = XWelcomeVariant.Filled,
                                            IconGlyph = "X",
                                            Title = "Hello, I am WowUI AI Assistant",
                                            Description = "Built with Ant Design X on .NET 11 Native AOT & Vulkan GPU. Click any starter prompt or type / for slash commands.",
                                            ExtraSlot = (ref ComponentMountContext wctx, NodeId wparent, NodeId wbefore, ref DisposableBag _) =>
                                            {
                                                Track(new AntTag { Text = "RICH AI v1", Color = AntTagColor.Primary }).Mount(wctx.Arena, wparent, wbefore);
                                            }
                                        });

                                        var prompts = Track(new XPrompts(_scheduler)
                                        {
                                            Title = "Starter Prompts",
                                            Wrap = true,
                                            Items =
                                            [
                                                new XPromptItem(
                                                    "p-aot",
                                                    "Explain Native AOT",
                                                    Description: "Zero-reflection build pipeline",
                                                    IconGlyph: "*",
                                                    Children: [new XPromptItem("p-aot-sub", "Check AOT IL Warnings")]),
                                                new XPromptItem("p-mermaid", "Draw Mermaid Diagram", Description: "GPU VectorPath flowcharts", IconGlyph: "#"),
                                                new XPromptItem("p-plan", "Create Architecture Plan", Description: "Step-by-step AI breakdown", IconGlyph: ">")
                                            ],
                                            OnItemClick = item => SendPromptToChat(item.Label)
                                        });

                                        _xBubbleListDemo = Track(new XBubbleList(_scheduler)
                                        {
                                            Controller = _xChatController,
                                            AutoScroll = true,
                                            OnSourceClick = src => _messageApi?.Info($"Citation: {src.Title} ({src.Url})")
                                        });

                                        _xActionsDemo = Track(new XActions
                                        {
                                            Items = XActions.CreateDefaultPresets(),
                                            Variant = XActionVariant.Filled,
                                            OnClick = (key, item) =>
                                            {
                                                if (string.Equals(key, XActions.CopyKey, StringComparison.Ordinal))
                                                {
                                                    var msgs = _xChatController.Messages.Peek();
                                                    if (msgs.Count > 0)
                                                    {
                                                        _clipboard.SetText(msgs[msgs.Count - 1].Content);
                                                    }
                                                    _messageApi?.Success("Copied latest assistant message");
                                                }
                                                else if (string.Equals(key, XActions.RegenerateKey, StringComparison.Ordinal))
                                                {
                                                    using (_scheduler.EnterScope())
                                                    {
                                                        _ = _xChatController.RegenerateLastAsync();
                                                        _scheduler.FlushFrame();
                                                    }
                                                    _messageApi?.Info("Retried assistant response");
                                                }
                                                else
                                                {
                                                    _messageApi?.Info($"XActions: {item.Label ?? key}");
                                                }
                                                ThemeChanged?.Invoke();
                                            }
                                        });

                                        _xSuggestionDemo = Track(new XSuggestion(_scheduler)
                                        {
                                            TriggerChars = ['/', '@'],
                                            Items =
                                            [
                                                new XSuggestionItem("plan", "Create Plan", "/plan"),
                                                new XSuggestionItem("diagram", "Draw Mermaid", "/diagram"),
                                                new XSuggestionItem("aot", "Audit AOT Safety", "/aot"),
                                                new XSuggestionItem("docs", "Search WowUI Docs", "@docs")
                                            ],
                                            OnSelect = item =>
                                            {
                                                if (_xSenderDemo is not null)
                                                {
                                                    _xSenderDemo.TextValue = $"{item.Extra ?? item.Label} ";
                                                }
                                                _messageApi?.Info($"Command inserted: {item.Label}");
                                                ThemeChanged?.Invoke();
                                            },
                                            DefaultSlot = (ref ComponentMountContext sctx, NodeId sparent, NodeId sbefore, ref DisposableBag sdisp) =>
                                            {
                                                _xSenderDemo = Track(new XSender
                                                {
                                                    Clipboard = _clipboard,
                                                    Placeholder = "Ask WowUI AI or type /plan, /diagram, @docs...",
                                                    AllowSpeech = true,
                                                    OnChange = text =>
                                                    {
                                                        _ = _xSuggestionDemo?.EvaluateInput(text);
                                                        ThemeChanged?.Invoke();
                                                    },
                                                    OnSubmit = SendPromptToChat,
                                                    OnCancel = () =>
                                                    {
                                                        _xChatController.Abort();
                                                        if (_xSenderDemo is not null) _xSenderDemo.Loading = false;
                                                        _messageApi?.Warning("Streaming aborted");
                                                        ThemeChanged?.Invoke();
                                                    },
                                                    OnSpeechToggle = rec => _messageApi?.Info(rec ? "Voice capture started" : "Voice capture stopped"),
                                                    HeaderSlot = (ref ComponentMountContext hctx, NodeId hparent, NodeId hbefore, ref DisposableBag hdisp) =>
                                                    {
                                                        _xAttachmentsDemo = Track(new XAttachments(_scheduler)
                                                        {
                                                            Overflow = XAttachmentOverflow.Wrap,
                                                            PlaceholderTitle = "Attach Context File",
                                                            Items = attachmentItems.ToArray(),
                                                            AttachmentFactory = () => new XAttachmentItem(
                                                                $"att-{nextAttachmentId++}",
                                                                $"context-doc-{nextAttachmentId - 1}.pdf",
                                                                1_572_864,
                                                                "application/pdf"),
                                                            OnAdd = item =>
                                                            {
                                                                attachmentItems.Add(item);
                                                                if (_xAttachmentsDemo is not null)
                                                                {
                                                                    using (_scheduler.EnterScope())
                                                                    {
                                                                        _xAttachmentsDemo.Items = attachmentItems.ToArray();
                                                                        _scheduler.FlushFrame();
                                                                    }
                                                                }
                                                                _messageApi?.Success($"Attached {item.Name}");
                                                                ThemeChanged?.Invoke();
                                                            },
                                                            OnRemove = item =>
                                                            {
                                                                attachmentItems.RemoveAll(a => string.Equals(a.Uid, item.Uid, StringComparison.Ordinal));
                                                                if (_xAttachmentsDemo is not null)
                                                                {
                                                                    using (_scheduler.EnterScope())
                                                                    {
                                                                        _xAttachmentsDemo.Items = attachmentItems.ToArray();
                                                                        _scheduler.FlushFrame();
                                                                    }
                                                                }
                                                                _messageApi?.Info($"Removed {item.Name}");
                                                                ThemeChanged?.Invoke();
                                                            },
                                                            OnItemClick = item => _messageApi?.Info($"Attachment: {item.Name} ({XFileCard.FormatFileSize(item.SizeBytes)})")
                                                        });
                                                        _xAttachmentsDemo.Mount(hctx.Arena, hparent, hbefore);
                                                    }
                                                });
                                                _xSenderDemo.Mount(sctx.Arena, sparent, sbefore);
                                            }
                                        });

                                        var chatCol = Track(new AntSpace
                                        {
                                            Direction = AntSpaceDirection.Vertical,
                                            Size = AntSpaceSize.Small,
                                            Children =
                                            [
                                                welcome,
                                                prompts,
                                                _xBubbleListDemo,
                                                _xActionsDemo,
                                                _xSuggestionDemo
                                            ]
                                        });
                                        chatCol.Mount(ctx.Arena, parent, before);
                                    }
                                })
                            ]
                        })
                    ]
                });

                // Row 2: Reasoning & Citations (XThink, XThoughtChain, XSources) + Bubble & FileCard Variants
                var row2 = Track(new AntRow
                {
                    GutterHorizontal = 14f,
                    Wrap = false,
                    Children =
                    [
                        Track(new AntCol
                        {
                            Span = 12,
                            Children =
                            [
                                Track(new AntCard
                                {
                                    Title = "Reasoning & RAG · XThink, XThoughtChain & XSources",
                                    Bordered = true,
                                    Size = AntCardSize.Small,
                                    DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
                                    {
                                        _xThinkDemo = Track(new XThink
                                        {
                                            Title = "Deep Reasoning (Click pill to collapse)",
                                            Content = "Evaluating Signal dependency graph, confirming zero heap allocations in StyleResolver hot path, and validating GPU DrawPath tessellation.",
                                            Loading = true,
                                            Blink = true,
                                            DefaultExpanded = true,
                                            OnExpandedChange = expanded =>
                                            {
                                                _messageApi?.Info(expanded ? "XThink expanded" : "XThink collapsed");
                                                ThemeChanged?.Invoke();
                                            }
                                        });

                                        _xThoughtChainDemo = Track(new XThoughtChain(_scheduler)
                                        {
                                            Collapsible = true,
                                            Size = XThoughtChainSize.Middle,
                                            Items =
                                            [
                                                new XThoughtChainItem("step-1", "Retrieve Context", "3 docs matched", XThoughtStatus.Success, "118ms", "Indexed docs/ARCHITECTURE.md, docs/COMPONENTS.md, and AntdXTests.cs."),
                                                new XThoughtChainItem("step-2", "Synthesize GPU Vector Plan", "Impeller DrawPath", XThoughtStatus.Pending, "42ms", "Compiling Bezier curves and text overlays."),
                                                new XThoughtChainItem("step-3", "Fallback Lint Probe", "Optional warning check", XThoughtStatus.Error, "6ms", "Simulated error step demonstrating error icon & styling.")
                                            ],
                                            OnItemClick = item =>
                                            {
                                                _messageApi?.Info($"Thought step: {item.Title}");
                                                ThemeChanged?.Invoke();
                                            }
                                        });

                                        _xSourcesDemo = Track(new XSources(_scheduler)
                                        {
                                            Items =
                                            [
                                                new XSourceItem("rag-1", "Ant Design X", "https://x.ant.design", "RICH AI Interaction Paradigm"),
                                                new XSourceItem("rag-2", "WowUI Architecture", "https://wowui.dev/docs", "Fine-grained Signals + NImpeller GPU"),
                                                new XSourceItem("rag-3", "Native AOT Guide", "https://learn.microsoft.com/dotnet", "Zero-reflection trim-safe compilation")
                                            ],
                                            OnClick = src =>
                                            {
                                                _messageApi?.Info($"Opened source: {src.Title}");
                                                ThemeChanged?.Invoke();
                                            }
                                        });

                                        var stack = Track(new AntSpace
                                        {
                                            Direction = AntSpaceDirection.Vertical,
                                            Size = AntSpaceSize.Small,
                                            Children =
                                            [
                                                _xThinkDemo,
                                                _xThoughtChainDemo,
                                                Track(new AntDivider { Text = "XSources · Click citations to expand preview", Orientation = AntDividerOrientation.Left, Plain = true }),
                                                _xSourcesDemo
                                            ]
                                        });
                                        stack.Mount(ctx.Arena, parent, before);
                                    }
                                })
                            ]
                        }),
                        Track(new AntCol
                        {
                            Span = 12,
                            Children =
                            [
                                Track(new AntCard
                                {
                                    Title = "XBubble Variants (Typing · Shapes · Variants) & XFileCard Suite",
                                    Bordered = true,
                                    Size = AntCardSize.Small,
                                    Extra = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
                                    {
                                        Track(new AntButton
                                        {
                                            Text = "Replay Typing",
                                            Type = AntButtonType.Link,
                                            Size = AntButtonSize.Small,
                                            OnClick = () =>
                                            {
                                                if (_xTypingBubbleDemo is null) return;
                                                using (_scheduler.EnterScope())
                                                {
                                                    _xTypingBubbleDemo.Typing = true;
                                                    _xTypingBubbleDemo.Content = "Progressive typing stream rendered natively on Vulkan GPU!";
                                                    _scheduler.FlushFrame();
                                                }
                                                ThemeChanged?.Invoke();
                                            }
                                        }).Mount(ctx.Arena, parent, before);
                                    },
                                    DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
                                    {
                                        _xTypingBubbleDemo = Track(new XBubble
                                        {
                                            Placement = XBubblePlacement.Start,
                                            Variant = XBubbleVariant.Shadow,
                                            Shape = XBubbleShape.Round,
                                            Avatar = "AI",
                                            Header = "Assistant · Shadow + Round",
                                            Footer = "128 tokens/s",
                                            Content = "Progressive typing bubble with Header, Footer, Shadow elevation & Round pill shape.",
                                            Typing = false,
                                            TypingStep = 2,
                                            TypingIntervalMs = 24,
                                            TimeProvider = _clock,
                                            OnTypingComplete = () => _messageApi?.Success("XBubble typing complete!")
                                        });

                                        var userBubble = Track(new XBubble
                                        {
                                            Placement = XBubblePlacement.End,
                                            Variant = XBubbleVariant.Filled,
                                            Shape = XBubbleShape.Corner,
                                            Avatar = "U",
                                            Content = "Show user bubble aligned End with Corner shape."
                                        });

                                        var fileCards = Track(new AntSpace
                                        {
                                            Size = AntSpaceSize.Small,
                                            Wrap = true,
                                            Children =
                                            [
                                                Track(new XFileCard
                                                {
                                                    Item = new XAttachmentItem("fc-1", "architecture.pdf", 2_621_440, "application/pdf", XAttachmentStatus.Done),
                                                    Removable = true,
                                                    OnClick = f => _messageApi?.Info($"Preview {f.Name}"),
                                                    OnRemove = f => _messageApi?.Warning($"Remove clicked on {f.Name}")
                                                }),
                                                Track(new XFileCard
                                                {
                                                    Item = new XAttachmentItem("fc-2", "metrics.csv", 1536, "text/csv", XAttachmentStatus.Uploading, 68f),
                                                    Size = XFileCardSize.Small,
                                                    Removable = false
                                                }),
                                                Track(new XFileCard
                                                {
                                                    Item = new XAttachmentItem("fc-3", "shader.spv", 512, "application/octet-stream", XAttachmentStatus.Error),
                                                    Size = XFileCardSize.Small,
                                                    Removable = true,
                                                    OnRemove = f => _messageApi?.Error($"Failed file: {f.Name}")
                                                })
                                            ]
                                        });

                                        var stack = Track(new AntSpace
                                        {
                                            Direction = AntSpaceDirection.Vertical,
                                            Size = AntSpaceSize.Small,
                                            Children =
                                            [
                                                _xTypingBubbleDemo,
                                                userBubble,
                                                Track(new AntDivider { Text = "XFileCard States (Done · Uploading · Error)", Orientation = AntDividerOrientation.Left, Plain = true }),
                                                fileCards
                                            ]
                                        });
                                        stack.Mount(ctx.Arena, parent, before);
                                    }
                                })
                            ]
                        })
                    ]
                });

                // Row 3: Developer AI Renderers (XCodeHighlighter + XMermaid GPU VectorPath)
                var row3 = Track(new AntRow
                {
                    GutterHorizontal = 14f,
                    Wrap = false,
                    Children =
                    [
                        Track(new AntCol
                        {
                            Span = 12,
                            Children =
                            [
                                Track(new AntCard
                                {
                                    Title = "XCodeHighlighter · Multi-Lang Lexer",
                                    Bordered = true,
                                    Size = AntCardSize.Small,
                                    Extra = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
                                    {
                                        var langSeg = Track(new AntSegmented
                                        {
                                            DefaultValue = "csharp",
                                            Options =
                                            [
                                                new AntSegmentedOption("csharp", "C#"),
                                                new AntSegmentedOption("typescript", "TS"),
                                                new AntSegmentedOption("json", "JSON"),
                                                new AntSegmentedOption("sql", "SQL")
                                            ],
                                            OnChange = lang =>
                                            {
                                                if (_xCodeHighlighterDemo is null) return;
                                                using (_scheduler.EnterScope())
                                                {
                                                    _xCodeHighlighterDemo.Language = lang;
                                                    _xCodeHighlighterDemo.Code = lang switch
                                                    {
                                                        "typescript" => SampleTypeScriptCode,
                                                        "json" => SampleJsonCode,
                                                        "sql" => SampleSqlCode,
                                                        _ => SampleCSharpCode
                                                    };
                                                    _scheduler.FlushFrame();
                                                }
                                                ThemeChanged?.Invoke();
                                            }
                                        });
                                        langSeg.Mount(ctx.Arena, parent, before);
                                    },
                                    DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
                                    {
                                        _xCodeHighlighterDemo = Track(new XCodeHighlighter(_scheduler)
                                        {
                                            Language = "csharp",
                                            Code = SampleCSharpCode,
                                            ShowLineNumbers = true,
                                            ShowCopyButton = true,
                                            OnCopy = payload =>
                                            {
                                                _clipboard.SetText(payload);
                                                _messageApi?.Success($"Copied {_xCodeHighlighterDemo?.Language} snippet");
                                                ThemeChanged?.Invoke();
                                            }
                                        });
                                        _xCodeHighlighterDemo.Mount(ctx.Arena, parent, before);
                                    }
                                })
                            ]
                        }),
                        Track(new AntCol
                        {
                            Span = 12,
                            Children =
                            [
                                Track(new AntCard
                                {
                                    Title = "XMermaid · GPU Vector Diagram",
                                    Bordered = true,
                                    Size = AntCardSize.Small,
                                    Extra = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
                                    {
                                        var diagramSeg = Track(new AntSegmented
                                        {
                                            DefaultValue = "td",
                                            Options =
                                            [
                                                new AntSegmentedOption("td", "Flow TD"),
                                                new AntSegmentedOption("lr", "Flow LR"),
                                                new AntSegmentedOption("seq", "Sequence")
                                            ],
                                            OnChange = key =>
                                            {
                                                if (_xMermaidDemo is null) return;
                                                using (_scheduler.EnterScope())
                                                {
                                                    _xMermaidDemo.HeaderTitle = key switch
                                                    {
                                                        "lr" => "Chat Pipeline (LR)",
                                                        "seq" => "SSE Sequence",
                                                        _ => "Agent Flow (TD)"
                                                    };
                                                    _xMermaidDemo.Content = key switch
                                                    {
                                                        "lr" => SampleFlowchartLr,
                                                        "seq" => SampleSequenceDsl,
                                                        _ => SampleFlowchartTd
                                                    };
                                                    _scheduler.FlushFrame();
                                                }
                                                ThemeChanged?.Invoke();
                                            }
                                        });
                                        diagramSeg.Mount(ctx.Arena, parent, before);
                                    },
                                    DefaultSlot = (ref ComponentMountContext ctx, NodeId parent, NodeId before, ref DisposableBag _) =>
                                    {
                                        _xMermaidDemo = Track(new XMermaid(_scheduler)
                                        {
                                            HeaderTitle = "Agent Flow (TD)",
                                            Content = SampleFlowchartTd,
                                            OnViewModeChange = mode =>
                                            {
                                                _messageApi?.Info($"Mermaid view: {mode}");
                                                ThemeChanged?.Invoke();
                                            },
                                            OnZoomChange = z =>
                                            {
                                                _messageApi?.Info(string.Create(CultureInfo.InvariantCulture, $"Mermaid zoom: {MathF.Round(z * 100f):0}%"));
                                                ThemeChanged?.Invoke();
                                            }
                                        });
                                        _xMermaidDemo.Mount(ctx.Arena, parent, before);
                                    }
                                })
                            ]
                        })
                    ]
                });

                var pageStack = Track(new AntSpace
                {
                    Direction = AntSpaceDirection.Vertical,
                    Size = AntSpaceSize.Middle,
                    Children = [_xNotificationDemo, workspaceRow, row2, row3]
                });
                pageStack.Mount(pctx.Arena, pparent, pbefore);
            }
        });
        _xProviderDemo.Mount(_arena, host);
    }
}
