using System.Globalization;
using System.Text.Json;
using WowUI.Core;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Semantic JSON value classification used by <see cref="ArcJsonViewer"/>.</summary>
public enum ArcJsonValueKind : byte
{
    JsonObject = 0,
    Array = 1,
    JsonString = 2,
    Number = 3,
    Boolean = 4,
    Null = 5
}

/// <summary>
/// Zero-reflection collapsible JSON tree viewer (<c>ArcJsonViewer.wowui</c> + <c>ArcJsonViewer.wowui.cs</c>)
/// powered by <see cref="JsonDocument"/> with safe parse-error reporting, depth expansion control, and type badges.
/// </summary>
public partial class ArcJsonViewer
{
    internal sealed record ParsedJsonNode(
        string Path,
        string PropertyName,
        ArcJsonValueKind Kind,
        string DisplayValue,
        string TypeLabel,
        IReadOnlyList<ParsedJsonNode> Children);

    internal sealed record FlatJsonRow(
        string Path,
        string PropertyName,
        ArcJsonValueKind Kind,
        string DisplayValue,
        string TypeLabel,
        bool IsContainer,
        bool IsExpanded,
        EdgeInsets IndentPadding);

    private readonly ArcScopedState<int> _toggleRevision = new(0);
    private readonly Dictionary<string, bool> _overrides = new(StringComparer.Ordinal);
    private string? _cachedJson;
    private ParsedJsonNode? _cachedRoot;
    private string? _cachedError;

    /// <summary>Parse error message if <see cref="Json"/> is invalid; otherwise <see langword="null"/>.</summary>
    public string? ParseError
    {
        get
        {
            EnsureParsed(Json);
            return _cachedError;
        }
    }

    /// <summary>True when <see cref="Json"/> parsed successfully without error.</summary>
    public bool IsValid => string.IsNullOrEmpty(ParseError);

    internal IReadOnlyList<FlatJsonRow> VisibleRows
    {
        get
        {
            _ = _toggleRevision.Value;
            var json = Json;
            var defaultDepth = ExpandDepth;
            var isCompact = Compact;
            EnsureParsed(json);
            if (_cachedRoot is null || !string.IsNullOrEmpty(_cachedError))
            {
                return Array.Empty<FlatJsonRow>();
            }

            var rows = new List<FlatJsonRow>(16);
            Flatten(_cachedRoot, 0, defaultDepth, isCompact, _overrides, rows);
            return rows;
        }
    }

    /// <summary>Toggles expansion state for the JSON container at <paramref name="path"/>.</summary>
    public void TogglePath(string path)
    {
        if (string.IsNullOrEmpty(path)) return;
        var currentlyExpanded = IsPathExpanded(path);
        _overrides[path] = !currentlyExpanded;
        _toggleRevision.Value = _toggleRevision.Peek() + 1;
    }

    /// <summary>Expands all JSON object and array nodes in the document.</summary>
    public void ExpandAll()
    {
        EnsureParsed(Json);
        if (_cachedRoot is null) return;
        SetAllExpanded(_cachedRoot, true, _overrides);
        _toggleRevision.Value = _toggleRevision.Peek() + 1;
    }

    /// <summary>Collapses all JSON object and array nodes in the document.</summary>
    public void CollapseAll()
    {
        EnsureParsed(Json);
        if (_cachedRoot is null) return;
        SetAllExpanded(_cachedRoot, false, _overrides);
        _toggleRevision.Value = _toggleRevision.Peek() + 1;
    }

    /// <summary>Returns whether the container at <paramref name="path"/> is currently expanded.</summary>
    public bool IsPathExpanded(string path)
    {
        if (_overrides.TryGetValue(path, out var explicitState))
        {
            return explicitState;
        }
        var depth = ComputePathDepth(path);
        return depth < ExpandDepth;
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _toggleRevision.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        ApplyRootSemantics(ctx.Arena, rootNode, role: SemanticsRole.List, name: "JSON Viewer");
        BindConfigThemeIfPresent(ctx.Arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var global = ResolveArcToken(in theme, config, out var patchHash);
        var token = ArcTableToken.FromGlobal(in global);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    private void EnsureParsed(string? json)
    {
        var raw = json ?? string.Empty;
        if (string.Equals(_cachedJson, raw, StringComparison.Ordinal))
        {
            return;
        }

        _cachedJson = raw;
        _overrides.Clear();

        if (string.IsNullOrWhiteSpace(raw))
        {
            _cachedRoot = null;
            _cachedError = "Empty JSON input";
            return;
        }

        try
        {
            using var doc = JsonDocument.Parse(raw);
            _cachedRoot = BuildTree(doc.RootElement, "$", string.Empty);
            _cachedError = null;
        }
        catch (JsonException ex)
        {
            _cachedRoot = null;
            _cachedError = $"Invalid JSON: {ex.Message}";
        }
    }

    private static ParsedJsonNode BuildTree(JsonElement element, string path, string propName)
    {
        var inv = CultureInfo.InvariantCulture;
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
            {
                var children = new List<ParsedJsonNode>();
                var seen = new Dictionary<string, int>(StringComparer.Ordinal);
                foreach (var prop in element.EnumerateObject())
                {
                    var keyPath = $"{path}.{prop.Name}";
                    if (seen.TryGetValue(prop.Name, out var dupCount))
                    {
                        seen[prop.Name] = dupCount + 1;
                        keyPath = string.Create(inv, $"{path}.{prop.Name}#{dupCount}");
                    }
                    else
                    {
                        seen[prop.Name] = 1;
                    }
                    children.Add(BuildTree(prop.Value, keyPath, prop.Name));
                }
                return new ParsedJsonNode(
                    path,
                    propName,
                    ArcJsonValueKind.JsonObject,
                    string.Create(inv, $"{{{children.Count}}}"),
                    "object",
                    children);
            }
            case JsonValueKind.Array:
            {
                var children = new List<ParsedJsonNode>();
                var idx = 0;
                foreach (var item in element.EnumerateArray())
                {
                    var indexText = idx.ToString(inv);
                    children.Add(BuildTree(item, $"{path}[{indexText}]", $"[{indexText}]"));
                    idx++;
                }
                return new ParsedJsonNode(
                    path,
                    propName,
                    ArcJsonValueKind.Array,
                    string.Create(inv, $"[{children.Count}]"),
                    "array",
                    children);
            }
            case JsonValueKind.String:
                return new ParsedJsonNode(
                    path,
                    propName,
                    ArcJsonValueKind.JsonString,
                    $"\"{element.GetString()}\"",
                    "string",
                    Array.Empty<ParsedJsonNode>());
            case JsonValueKind.Number:
                return new ParsedJsonNode(
                    path,
                    propName,
                    ArcJsonValueKind.Number,
                    element.GetRawText(),
                    "number",
                    Array.Empty<ParsedJsonNode>());
            case JsonValueKind.True:
            case JsonValueKind.False:
                return new ParsedJsonNode(
                    path,
                    propName,
                    ArcJsonValueKind.Boolean,
                    element.ValueKind == JsonValueKind.True ? "true" : "false",
                    "boolean",
                    Array.Empty<ParsedJsonNode>());
            default:
                return new ParsedJsonNode(
                    path,
                    propName,
                    ArcJsonValueKind.Null,
                    "null",
                    "null",
                    Array.Empty<ParsedJsonNode>());
        }
    }

    private static void Flatten(
        ParsedJsonNode node,
        int depth,
        int expandDepth,
        bool compact,
        Dictionary<string, bool> overrides,
        List<FlatJsonRow> dest)
    {
        var isContainer = node.Kind is ArcJsonValueKind.JsonObject or ArcJsonValueKind.Array;
        var isExpanded = isContainer
            && node.Children.Count > 0
            && (overrides.TryGetValue(node.Path, out var explicitState) ? explicitState : depth < expandDepth);

        var step = compact ? 12f : 16f;
        dest.Add(new FlatJsonRow(
            node.Path,
            node.PropertyName,
            node.Kind,
            node.DisplayValue,
            node.TypeLabel,
            isContainer && node.Children.Count > 0,
            isExpanded,
            new EdgeInsets(0f, 4f, 0f, depth * step)));

        if (isExpanded)
        {
            for (var i = 0; i < node.Children.Count; i++)
            {
                Flatten(node.Children[i], depth + 1, expandDepth, compact, overrides, dest);
            }
        }
    }

    private static void SetAllExpanded(ParsedJsonNode node, bool expanded, Dictionary<string, bool> overrides)
    {
        if (node.Children.Count > 0)
        {
            overrides[node.Path] = expanded;
            for (var i = 0; i < node.Children.Count; i++)
            {
                SetAllExpanded(node.Children[i], expanded, overrides);
            }
        }
    }

    private static int ComputePathDepth(string path)
    {
        var depth = 0;
        for (var i = 0; i < path.Length; i++)
        {
            if (path[i] is '.' or '[') depth++;
        }
        return depth;
    }
}
