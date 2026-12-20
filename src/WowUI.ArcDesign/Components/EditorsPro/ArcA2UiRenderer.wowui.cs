using System.Globalization;
using System.Text.Json;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Supported declarative A2UI 1.0 node kinds rendered by <see cref="ArcA2UiRenderer"/>.</summary>
public enum ArcA2UiNodeKind : byte
{
    Column = 0,
    Row = 1,
    Card = 2,
    Text = 3,
    Heading = 4,
    Badge = 5,
    Button = 6,
    Divider = 7,
    Progress = 8,
    Alert = 9,
    Unknown = 10
}

/// <summary>
/// Zero-reflection A2UI 1.0 declarative JSON protocol renderer (<c>ArcA2UiRenderer.wowui</c> + <c>ArcA2UiRenderer.wowui.cs</c>)
/// powered by <see cref="JsonDocument"/> supporting <c>column</c>, <c>row</c>, <c>card</c>, <c>text</c>,
/// <c>heading</c>, <c>badge</c>, <c>button</c>, <c>divider</c>, <c>progress</c>, and <c>alert</c> nodes with
/// interactive <see cref="OnAction"/> dispatch and safe error reporting.
/// </summary>
public partial class ArcA2UiRenderer
{
    private const int MaxParseDepth = 32;
    private const int MaxNodeBudget = 2048;

    private sealed record ParsedA2UiNode(
        ArcA2UiNodeKind Kind,
        string RawType,
        string Text,
        string Title,
        string Subtitle,
        string ActionId,
        string? Payload,
        string Variant,
        ArcStatus Tone,
        int Level,
        float Value,
        float Max,
        bool HasExplicitMax,
        bool Muted,
        bool Disabled,
        float? Gap,
        IReadOnlyList<ParsedA2UiNode> Children);

    private sealed record ParseResult(
        string SourceJson,
        IReadOnlyList<ParsedA2UiNode> Roots,
        int NodeCount,
        string? Error);

    private NodeId _hostNode = NodeId.None;
    private ParseResult? _cachedParse;

    /// <summary>Mounted host container node containing materialized A2UI child nodes.</summary>
    public NodeId HostNode => _hostNode;

    /// <summary>Parse error message when <see cref="ProtocolJson"/> is malformed, or <see langword="null"/> when valid.</summary>
    public string? ParseError => EnsureParsed(ProtocolJson).Error;

    /// <summary>True when <see cref="ProtocolJson"/> parsed without errors.</summary>
    public bool IsValid => string.IsNullOrEmpty(ParseError);

    /// <summary>Total number of A2UI protocol nodes parsed and rendered from <see cref="ProtocolJson"/>.</summary>
    public int RenderedNodeCount => EnsureParsed(ProtocolJson).NodeCount;

    /// <summary>Dispatches an A2UI button/interactive action via <see cref="OnAction"/>.</summary>
    public void TriggerAction(string actionId, string? payload = null)
    {
        if (string.IsNullOrEmpty(actionId)) return;
        OnAction?.Invoke(actionId, payload);
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var host = _hostNode;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            var json = ProtocolJson;
            _ = Compact;
            var parsed = EnsureParsed(json);
            MaterializeTree(arena, host, parsed);
            SyncSemantics(arena, rootNode);
        }, scheduler));

        disposables.Add(new ActionDisposable(() =>
        {
            if (!host.IsNone && arena.IsAlive(host))
            {
                ClearHostChildren(arena, host);
            }
        }));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var token = ResolveArcToken(in theme, config, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
        if (!_hostNode.IsNone && arena.IsAlive(_hostNode))
        {
            StyleResolver.ResolveTree(arena, _hostNode);
        }
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        var inv = CultureInfo.InvariantCulture;
        var status = IsValid
            ? string.Create(inv, $"{RenderedNodeCount} nodes")
            : "Parse error";
        ApplyRootSemantics(arena, rootNode, role: SemanticsRole.Group, name: "A2UI Surface", value: status);
    }

    private ParseResult EnsureParsed(string? json)
    {
        var raw = json ?? string.Empty;
        if (_cachedParse is { } cached && string.Equals(cached.SourceJson, raw, StringComparison.Ordinal))
        {
            return cached;
        }

        if (string.IsNullOrWhiteSpace(raw))
        {
            _cachedParse = new ParseResult(raw, Array.Empty<ParsedA2UiNode>(), 0, "Empty A2UI protocol JSON.");
            return _cachedParse;
        }

        try
        {
            using var doc = JsonDocument.Parse(raw);
            var rootEl = doc.RootElement;
            var budget = MaxNodeBudget;
            var roots = new List<ParsedA2UiNode>(4);

            if (rootEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in rootEl.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.Object && budget > 0)
                    {
                        var parsed = ParseNode(item, 0, ref budget, out var err);
                        if (err is not null)
                        {
                            _cachedParse = new ParseResult(raw, Array.Empty<ParsedA2UiNode>(), 0, err);
                            return _cachedParse;
                        }
                        if (parsed is not null) roots.Add(parsed);
                    }
                }
            }
            else if (rootEl.ValueKind == JsonValueKind.Object)
            {
                if (TryParseDocumentWrapper(rootEl, roots, ref budget, out var err))
                {
                    if (err is not null)
                    {
                        _cachedParse = new ParseResult(raw, Array.Empty<ParsedA2UiNode>(), 0, err);
                        return _cachedParse;
                    }
                }
                else
                {
                    var hasAnyProps = false;
                    foreach (var _ in rootEl.EnumerateObject())
                    {
                        hasAnyProps = true;
                        break;
                    }

                    if (hasAnyProps)
                    {
                        var parsed = ParseNode(rootEl, 0, ref budget, out var nodeErr);
                        if (nodeErr is not null)
                        {
                            _cachedParse = new ParseResult(raw, Array.Empty<ParsedA2UiNode>(), 0, nodeErr);
                            return _cachedParse;
                        }
                        if (parsed is not null) roots.Add(parsed);
                    }
                }
            }
            else
            {
                _cachedParse = new ParseResult(raw, Array.Empty<ParsedA2UiNode>(), 0, "A2UI root JSON must be an object or array.");
                return _cachedParse;
            }

            var totalCount = MaxNodeBudget - budget;
            _cachedParse = new ParseResult(raw, roots, totalCount, null);
            return _cachedParse;
        }
        catch (JsonException ex)
        {
            _cachedParse = new ParseResult(raw, Array.Empty<ParsedA2UiNode>(), 0, $"Invalid A2UI JSON: {ex.Message}");
            return _cachedParse;
        }
    }

    private static bool TryParseDocumentWrapper(
        JsonElement obj,
        List<ParsedA2UiNode> roots,
        ref int budget,
        out string? error)
    {
        error = null;
        if (obj.TryGetProperty("type", out _))
        {
            return false;
        }

        if (obj.TryGetProperty("root", out var rootProp) && rootProp.ValueKind == JsonValueKind.Object)
        {
            var parsed = ParseNode(rootProp, 0, ref budget, out error);
            if (parsed is not null) roots.Add(parsed);
            return true;
        }

        if (obj.TryGetProperty("surface", out var surfaceProp) && surfaceProp.ValueKind == JsonValueKind.Object)
        {
            if (surfaceProp.TryGetProperty("root", out var innerRoot) && innerRoot.ValueKind == JsonValueKind.Object)
            {
                var parsed = ParseNode(innerRoot, 0, ref budget, out error);
                if (parsed is not null) roots.Add(parsed);
                return true;
            }
            if (surfaceProp.TryGetProperty("type", out _))
            {
                var parsed = ParseNode(surfaceProp, 0, ref budget, out error);
                if (parsed is not null) roots.Add(parsed);
                return true;
            }
        }

        if ((obj.TryGetProperty("nodes", out var listProp) || obj.TryGetProperty("children", out listProp))
            && listProp.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in listProp.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.Object && budget > 0)
                {
                    var parsed = ParseNode(item, 0, ref budget, out error);
                    if (error is not null) return true;
                    if (parsed is not null) roots.Add(parsed);
                }
            }
            return true;
        }

        return false;
    }

    private static ParsedA2UiNode? ParseNode(JsonElement el, int depth, ref int budget, out string? error)
    {
        error = null;
        if (depth > MaxParseDepth)
        {
            error = "A2UI document exceeds maximum nesting depth.";
            return null;
        }
        if (budget <= 0)
        {
            return null;
        }

        var rawType = ReadString(el, "type");
        if (string.IsNullOrWhiteSpace(rawType))
        {
            error = "A2UI node is missing a string 'type' field.";
            return null;
        }

        budget--;

        var kind = MapNodeKind(rawType);
        var text = FirstNonEmpty(
            ReadString(el, "text"),
            ReadString(el, "content"),
            ReadString(el, "label"),
            ReadString(el, "message"));
        var title = ReadString(el, "title");
        var subtitle = ReadString(el, "subtitle");
        var actionId = FirstNonEmpty(
            ReadString(el, "action"),
            ReadString(el, "actionId"),
            ReadString(el, "id"),
            text);
        var payload = ReadPayload(el, "payload");
        var variant = ReadString(el, "variant");
        var tone = ParseTone(FirstNonEmpty(ReadString(el, "tone"), ReadString(el, "status"), ReadString(el, "severity")));
        var level = Math.Clamp(ReadInt(el, "level", 2), 1, 3);
        var val = ReadFloat(el, "value", 0f);
        var hasMax = TryReadFloat(el, "max", out var maxVal) && maxVal > 0f;
        var muted = ReadBool(el, "muted", false);
        var disabled = ReadBool(el, "disabled", false);
        float? gap = TryReadFloat(el, "gap", out var parsedGap) && parsedGap >= 0f ? parsedGap : null;

        List<ParsedA2UiNode>? children = null;
        if (el.TryGetProperty("children", out var childrenEl) && childrenEl.ValueKind == JsonValueKind.Array)
        {
            children = new List<ParsedA2UiNode>(4);
            foreach (var childEl in childrenEl.EnumerateArray())
            {
                if (childEl.ValueKind != JsonValueKind.Object) continue;
                if (budget <= 0) break;
                var childNode = ParseNode(childEl, depth + 1, ref budget, out error);
                if (error is not null) return null;
                if (childNode is not null) children.Add(childNode);
            }
        }

        return new ParsedA2UiNode(
            kind,
            rawType,
            text,
            title,
            subtitle,
            actionId,
            payload,
            variant,
            tone,
            level,
            val,
            hasMax ? maxVal : 100f,
            hasMax,
            muted,
            disabled,
            gap,
            children is not null ? children : Array.Empty<ParsedA2UiNode>());
    }

    private void MaterializeTree(NodeArena arena, NodeId host, ParseResult parsed)
    {
        if (host.IsNone || !arena.IsAlive(host))
        {
            return;
        }

        ClearHostChildren(arena, host);

        if (!string.IsNullOrEmpty(parsed.Error) || parsed.Roots.Count == 0)
        {
            StyleResolver.ResolveTree(arena, host);
            return;
        }

        for (var i = 0; i < parsed.Roots.Count; i++)
        {
            var child = MaterializeNode(arena, parsed.Roots[i]);
            arena.AppendChild(host, child);
        }

        var resolvedTheme = CurrentTheme;
        var resolvedToken = ResolveArcToken(in resolvedTheme, ResolveActiveConfigProvider(), out _);
        ApplyExtendedLayoutTree(arena, host, in resolvedToken);
        StyleResolver.ResolveTree(arena, host);
    }

    private NodeId MaterializeNode(NodeArena arena, ParsedA2UiNode node)
    {
        switch (node.Kind)
        {
            case ArcA2UiNodeKind.Column:
            {
                var div = CreateScoped(arena, ElementTag.Div, "a2ui-column", "arc-a2ui-column");
                ApplyOptionalGap(arena, div, node.Gap);
                AppendChildren(arena, div, node.Children);
                return div;
            }
            case ArcA2UiNodeKind.Row:
            {
                var div = CreateScoped(arena, ElementTag.Div, "a2ui-row", "arc-a2ui-row");
                ApplyOptionalGap(arena, div, node.Gap);
                AppendChildren(arena, div, node.Children);
                return div;
            }
            case ArcA2UiNodeKind.Card:
            {
                var card = CreateScoped(arena, ElementTag.Div, "a2ui-card", "arc-a2ui-card");
                if (!string.IsNullOrEmpty(node.Title))
                {
                    var titleEl = CreateScoped(arena, ElementTag.Text, "a2ui-card-title", "arc-a2ui-card-title");
                    arena.SetText(titleEl, node.Title);
                    arena.AppendChild(card, titleEl);
                }
                if (!string.IsNullOrEmpty(node.Subtitle))
                {
                    var subEl = CreateScoped(arena, ElementTag.Text, "a2ui-card-subtitle", "arc-a2ui-card-subtitle");
                    arena.SetText(subEl, node.Subtitle);
                    arena.AppendChild(card, subEl);
                }
                AppendChildren(arena, card, node.Children);
                return card;
            }
            case ArcA2UiNodeKind.Heading:
            {
                var levelClass = node.Level switch
                {
                    1 => "arc-a2ui-h1",
                    3 => "arc-a2ui-h3",
                    _ => "arc-a2ui-h2"
                };
                var heading = CreateScoped(arena, ElementTag.Text, "a2ui-heading", "arc-a2ui-heading", levelClass);
                arena.SetText(heading, string.IsNullOrEmpty(node.Text) ? node.Title : node.Text);
                return heading;
            }
            case ArcA2UiNodeKind.Badge:
            {
                var badge = CreateScoped(arena, ElementTag.Div, "a2ui-badge", "arc-a2ui-badge", ToneClass(node.Tone));
                var textEl = CreateScoped(arena, ElementTag.Text, "a2ui-badge-text", "arc-a2ui-badge-text");
                arena.SetText(textEl, node.Text);
                arena.AppendChild(badge, textEl);
                return badge;
            }
            case ArcA2UiNodeKind.Button:
            {
                var variantClass = node.Variant.Equals("primary", StringComparison.OrdinalIgnoreCase)
                    ? "arc-a2ui-btn-primary"
                    : node.Variant.Equals("danger", StringComparison.OrdinalIgnoreCase)
                        ? "arc-a2ui-btn-danger"
                        : null;
                var btn = CreateScoped(arena, ElementTag.Button, "a2ui-button", "arc-a2ui-btn", variantClass);
                arena.SetTabIndex(btn, node.Disabled ? -1 : 0);
                arena.SetStateFlag(btn, ElementStateFlags.Disabled, node.Disabled);
                var labelText = string.IsNullOrEmpty(node.Text) ? node.ActionId : node.Text;
                var labelEl = CreateScoped(arena, ElementTag.Text, "a2ui-btn-label", "arc-a2ui-btn-label");
                arena.SetText(labelEl, labelText);
                arena.AppendChild(btn, labelEl);
                SemanticsTree.SetSemantics(
                    arena,
                    btn,
                    role: SemanticsRole.Button,
                    name: labelText,
                    isEnabled: !node.Disabled,
                    isFocusable: !node.Disabled);
                if (!node.Disabled)
                {
                    var action = node.ActionId;
                    var payload = node.Payload;
                    arena.BindEvent(btn, EventKind.Click, () => TriggerAction(action, payload));
                }
                return btn;
            }
            case ArcA2UiNodeKind.Divider:
                return CreateScoped(arena, ElementTag.Div, "a2ui-divider", "arc-a2ui-divider");
            case ArcA2UiNodeKind.Progress:
            {
                var pct = ComputeProgressPercent(node.Value, node.Max, node.HasExplicitMax);
                var wrap = CreateScoped(arena, ElementTag.Div, "a2ui-progress", "arc-a2ui-progress");
                var header = CreateScoped(arena, ElementTag.Div, "a2ui-progress-header", "arc-a2ui-progress-header");
                var lbl = CreateScoped(arena, ElementTag.Text, "a2ui-progress-label", "arc-a2ui-progress-label");
                arena.SetText(lbl, string.IsNullOrEmpty(node.Text) ? (string.IsNullOrEmpty(node.Title) ? "Progress" : node.Title) : node.Text);
                var pctEl = CreateScoped(arena, ElementTag.Text, "a2ui-progress-pct", "arc-a2ui-progress-pct");
                arena.SetText(pctEl, string.Create(CultureInfo.InvariantCulture, $"{MathF.Round(pct):0}%"));
                arena.AppendChild(header, lbl);
                arena.AppendChild(header, pctEl);
                arena.AppendChild(wrap, header);

                var track = CreateScoped(arena, ElementTag.Div, "a2ui-progress-track", "arc-a2ui-progress-track");
                var fill = CreateScoped(arena, ElementTag.Div, "a2ui-progress-fill", "arc-a2ui-progress-fill", ToneClass(node.Tone));
                StyleResolver.SetInlineStyle(arena, fill, new StyleDeclaration { WidthLength = CssLength.Percent(pct) });
                arena.AppendChild(track, fill);
                arena.AppendChild(wrap, track);
                return wrap;
            }
            case ArcA2UiNodeKind.Alert:
            {
                var alert = CreateScoped(arena, ElementTag.Div, "a2ui-alert", "arc-a2ui-alert", ToneClass(node.Tone));
                if (!string.IsNullOrEmpty(node.Title))
                {
                    var titleEl = CreateScoped(arena, ElementTag.Text, "a2ui-alert-title", "arc-a2ui-alert-title");
                    arena.SetText(titleEl, node.Title);
                    arena.AppendChild(alert, titleEl);
                }
                if (!string.IsNullOrEmpty(node.Text))
                {
                    var msgEl = CreateScoped(arena, ElementTag.Text, "a2ui-alert-msg", "arc-a2ui-alert-msg");
                    arena.SetText(msgEl, node.Text);
                    arena.AppendChild(alert, msgEl);
                }
                return alert;
            }
            case ArcA2UiNodeKind.Text:
            {
                var txt = CreateScoped(arena, ElementTag.Text, "a2ui-text", "arc-a2ui-text", node.Muted ? "arc-a2ui-text-muted" : null);
                arena.SetText(txt, node.Text);
                return txt;
            }
            default:
            {
                var fallback = CreateScoped(arena, ElementTag.Text, "a2ui-unknown", "arc-a2ui-text", "arc-a2ui-text-muted");
                arena.SetText(fallback, string.IsNullOrEmpty(node.Text) ? $"[{node.RawType}]" : node.Text);
                return fallback;
            }
        }
    }

    private void AppendChildren(NodeArena arena, NodeId parent, IReadOnlyList<ParsedA2UiNode> children)
    {
        for (var i = 0; i < children.Count; i++)
        {
            var childNode = MaterializeNode(arena, children[i]);
            arena.AppendChild(parent, childNode);
        }
    }

    private static NodeId CreateScoped(NodeArena arena, ElementTag tag, string debugName, string cls1, string? cls2 = null)
    {
        var node = arena.CreateNode(tag, debugName);
        StyleResolver.SetNodeScope(arena, node, StyleKey.ScopeId);
        arena.ToggleClass(node, CssAtomRegistry.Intern(cls1), true);
        if (!string.IsNullOrEmpty(cls2))
        {
            arena.ToggleClass(node, CssAtomRegistry.Intern(cls2), true);
        }
        return node;
    }

    private static void ApplyOptionalGap(NodeArena arena, NodeId node, float? gap)
    {
        if (gap.HasValue && float.IsFinite(gap.Value) && gap.Value >= 0f)
        {
            StyleResolver.SetInlineStyle(arena, node, new StyleDeclaration { Gap = gap.Value });
        }
    }

    private static void ClearHostChildren(NodeArena arena, NodeId host)
    {
        var child = arena.GetTopology(host).FirstChild;
        while (!child.IsNone)
        {
            var next = arena.GetTopology(child).NextSibling;
            arena.DestroySubtree(child);
            child = next;
        }
    }

    private static ArcA2UiNodeKind MapNodeKind(string rawType)
    {
        if (string.Equals(rawType, "column", StringComparison.OrdinalIgnoreCase)
            || string.Equals(rawType, "vbox", StringComparison.OrdinalIgnoreCase)
            || string.Equals(rawType, "stack", StringComparison.OrdinalIgnoreCase))
        {
            return ArcA2UiNodeKind.Column;
        }
        if (string.Equals(rawType, "row", StringComparison.OrdinalIgnoreCase)
            || string.Equals(rawType, "hbox", StringComparison.OrdinalIgnoreCase))
        {
            return ArcA2UiNodeKind.Row;
        }
        if (string.Equals(rawType, "card", StringComparison.OrdinalIgnoreCase))
        {
            return ArcA2UiNodeKind.Card;
        }
        if (string.Equals(rawType, "text", StringComparison.OrdinalIgnoreCase)
            || string.Equals(rawType, "paragraph", StringComparison.OrdinalIgnoreCase))
        {
            return ArcA2UiNodeKind.Text;
        }
        if (string.Equals(rawType, "heading", StringComparison.OrdinalIgnoreCase)
            || string.Equals(rawType, "header", StringComparison.OrdinalIgnoreCase))
        {
            return ArcA2UiNodeKind.Heading;
        }
        if (string.Equals(rawType, "badge", StringComparison.OrdinalIgnoreCase)
            || string.Equals(rawType, "tag", StringComparison.OrdinalIgnoreCase))
        {
            return ArcA2UiNodeKind.Badge;
        }
        if (string.Equals(rawType, "button", StringComparison.OrdinalIgnoreCase))
        {
            return ArcA2UiNodeKind.Button;
        }
        if (string.Equals(rawType, "divider", StringComparison.OrdinalIgnoreCase)
            || string.Equals(rawType, "separator", StringComparison.OrdinalIgnoreCase))
        {
            return ArcA2UiNodeKind.Divider;
        }
        if (string.Equals(rawType, "progress", StringComparison.OrdinalIgnoreCase))
        {
            return ArcA2UiNodeKind.Progress;
        }
        if (string.Equals(rawType, "alert", StringComparison.OrdinalIgnoreCase)
            || string.Equals(rawType, "callout", StringComparison.OrdinalIgnoreCase))
        {
            return ArcA2UiNodeKind.Alert;
        }
        return ArcA2UiNodeKind.Unknown;
    }

    private static ArcStatus ParseTone(string raw)
    {
        if (string.Equals(raw, "info", StringComparison.OrdinalIgnoreCase)) return ArcStatus.Info;
        if (string.Equals(raw, "success", StringComparison.OrdinalIgnoreCase)
            || string.Equals(raw, "ok", StringComparison.OrdinalIgnoreCase))
        {
            return ArcStatus.Success;
        }
        if (string.Equals(raw, "warning", StringComparison.OrdinalIgnoreCase)
            || string.Equals(raw, "warn", StringComparison.OrdinalIgnoreCase))
        {
            return ArcStatus.Warning;
        }
        if (string.Equals(raw, "danger", StringComparison.OrdinalIgnoreCase)
            || string.Equals(raw, "error", StringComparison.OrdinalIgnoreCase))
        {
            return ArcStatus.Danger;
        }
        return ArcStatus.Default;
    }

    private static string? ToneClass(ArcStatus tone) => tone switch
    {
        ArcStatus.Info => "arc-a2ui-tone-info",
        ArcStatus.Success => "arc-a2ui-tone-success",
        ArcStatus.Warning => "arc-a2ui-tone-warning",
        ArcStatus.Danger => "arc-a2ui-tone-danger",
        _ => null
    };

    private static float ComputeProgressPercent(float value, float max, bool hasExplicitMax)
    {
        if (!float.IsFinite(value) || value <= 0f) return 0f;
        if (hasExplicitMax && max > 0f)
        {
            return Math.Clamp(value / max * 100f, 0f, 100f);
        }
        if (value > 0f && value < 1f)
        {
            return Math.Clamp(value * 100f, 0f, 100f);
        }
        return Math.Clamp(value, 0f, 100f);
    }

    private static string ReadString(JsonElement el, string prop)
    {
        if (el.TryGetProperty(prop, out var val))
        {
            return val.ValueKind == JsonValueKind.String ? (val.GetString() ?? string.Empty) : string.Empty;
        }
        return string.Empty;
    }

    private static string? ReadPayload(JsonElement el, string prop)
    {
        if (!el.TryGetProperty(prop, out var val)) return null;
        return val.ValueKind switch
        {
            JsonValueKind.Null or JsonValueKind.Undefined => null,
            JsonValueKind.String => val.GetString(),
            _ => val.GetRawText()
        };
    }

    private static int ReadInt(JsonElement el, string prop, int fallback)
    {
        if (el.TryGetProperty(prop, out var val) && val.ValueKind == JsonValueKind.Number && val.TryGetInt32(out var num))
        {
            return num;
        }
        return fallback;
    }

    private static float ReadFloat(JsonElement el, string prop, float fallback)
        => TryReadFloat(el, prop, out var num) ? num : fallback;

    private static bool TryReadFloat(JsonElement el, string prop, out float result)
    {
        result = 0f;
        if (el.TryGetProperty(prop, out var val) && val.ValueKind == JsonValueKind.Number && val.TryGetSingle(out var num))
        {
            result = num;
            return true;
        }
        return false;
    }

    private static bool ReadBool(JsonElement el, string prop, bool fallback)
    {
        if (el.TryGetProperty(prop, out var val))
        {
            if (val.ValueKind == JsonValueKind.True) return true;
            if (val.ValueKind == JsonValueKind.False) return false;
        }
        return fallback;
    }

    private static string FirstNonEmpty(string a, string b, string c = "", string d = "")
    {
        if (!string.IsNullOrEmpty(a)) return a;
        if (!string.IsNullOrEmpty(b)) return b;
        if (!string.IsNullOrEmpty(c)) return c;
        return d;
    }
}
