using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>Single colored metric row displayed inside an Arc Design floating chart hover tooltip.</summary>
public readonly record struct ArcChartTooltipItem(
    string Label,
    string ValueText,
    ColorRgba SwatchColor);

/// <summary>Structured floating hover tooltip payload produced by Arc Design charts on pointer hover.</summary>
public sealed record ArcChartTooltipInfo(
    string Title,
    string? Subtitle,
    IReadOnlyList<ArcChartTooltipItem> Items,
    float ViewportX,
    float ViewportY);

/// <summary>
/// Zero-reflection, <see cref="NodeBoundaryFlags.IgnoreHitTest"/> floating hover tooltip host shared across all
/// Arc Design charts. Renders into the window's ambient <see cref="PortalOverlayManager"/> when present so
/// tooltips never clip inside compact chart cards, and falls back to a fixed-position node in standalone arenas.
/// </summary>
internal sealed class ArcChartHoverTooltipHost : IDisposable
{
    private const float PointerOffsetX = 14f;
    private const float PointerOffsetY = 14f;
    private const float ViewportPadding = 16f;

    private NodeArena? _arena;
    private NodeId _ownerRoot = NodeId.None;
    private PortalOverlayManager? _portalHost;
    private OverlayEntry? _portalEntry;
    private NodeId _fallbackRoot = NodeId.None;
    private NodeId _cardNode = NodeId.None;
    private NodeId _titleNode = NodeId.None;
    private NodeId _subtitleNode = NodeId.None;
    private NodeId _rowsNode = NodeId.None;
    private readonly List<RowHandles> _rowPool = new(6);
    private string _lastSignature = string.Empty;
    private uint _lastThemeKey;
    private ArcChartTooltipInfo? _current;

    private readonly record struct RowHandles(NodeId Row, NodeId Swatch, NodeId Label, NodeId Value);

    /// <summary>Most recently displayed hover tooltip payload, or <see langword="null"/> when hidden.</summary>
    public ArcChartTooltipInfo? Current => _current;

    /// <summary>True while the floating tooltip overlay is currently mounted and visible.</summary>
    public bool IsVisible => _current is not null && !_cardNode.IsNone && _arena is not null && _arena.IsAlive(_cardNode);

    /// <summary>Displays or updates the floating tooltip near (<paramref name="info"/>.ViewportX, ViewportY).</summary>
    public void Show(NodeArena arena, NodeId ownerRoot, in ArcChartToken token, ArcChartTooltipInfo info)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(info);
        if (ownerRoot.IsNone || !arena.IsAlive(ownerRoot)) return;

        _arena = arena;
        _ownerRoot = ownerRoot;

        var themeKey = unchecked((token.SurfaceRaised.Packed * 397u) ^ token.Foreground.Packed ^ (token.IsDark ? 1u : 0u));
        EnsureMounted(arena, ownerRoot, in token);
        _current = info;
        if (_cardNode.IsNone || !arena.IsAlive(_cardNode)) return;

        var sig = BuildSignature(info);
        if (_lastThemeKey != themeKey)
        {
            ApplyCardTheme(arena, in token);
            _lastThemeKey = themeKey;
            _lastSignature = string.Empty;
        }

        if (!string.Equals(_lastSignature, sig, StringComparison.Ordinal))
        {
            SyncContent(arena, in token, info);
            _lastSignature = sig;
        }

        PositionNearPointer(arena, ownerRoot, info);
    }

    /// <summary>Hides and tears down the floating tooltip without leaking any arena nodes.</summary>
    public void Hide()
    {
        _current = null;
        _lastSignature = string.Empty;
        _lastThemeKey = 0u;
        _rowPool.Clear();

        if (_portalEntry is { IsOpen: true } entry && _portalHost is not null)
        {
            _portalHost.Close(entry, OverlayDismissReason.Programmatic);
        }
        _portalEntry = null;
        _portalHost = null;

        if (_arena is { } arena && !_fallbackRoot.IsNone && arena.IsAlive(_fallbackRoot))
        {
            arena.DestroySubtree(_fallbackRoot);
        }
        _fallbackRoot = NodeId.None;
        _cardNode = NodeId.None;
        _titleNode = NodeId.None;
        _subtitleNode = NodeId.None;
        _rowsNode = NodeId.None;
    }

    public void Dispose() => Hide();

    /// <summary>
    /// Maps a pointer <see cref="RoutedEvent"/> from viewport coordinates into a vector canvas's viewBox space.
    /// </summary>
    public static bool TryGetCanvasLocalPoint(
        NodeArena arena,
        NodeId canvasNode,
        float viewBoxWidth,
        float viewBoxHeight,
        RoutedEvent evt,
        out float localX,
        out float localY)
    {
        localX = 0f;
        localY = 0f;
        if (canvasNode.IsNone || !arena.IsAlive(canvasNode)) return false;

        var box = OverlayPositioner.ComputeNodeViewportRect(arena, canvasNode);
        var w = box.Width > 1f ? box.Width : viewBoxWidth;
        var h = box.Height > 1f ? box.Height : viewBoxHeight;
        if (w <= 0.5f || h <= 0.5f) return false;

        localX = (evt.PointerX - box.X) * (viewBoxWidth / w);
        localY = (evt.PointerY - box.Y) * (viewBoxHeight / h);
        return float.IsFinite(localX) && float.IsFinite(localY);
    }

    /// <summary>
    /// Converts a vector <c>(dx, dy)</c> from a polar chart center into clockwise degrees in <c>[-90, 270)</c>
    /// where <c>-90°</c> points straight up (12 o'clock), matching <see cref="VectorPath.CreateCircleArc"/>.
    /// </summary>
    public static float NormalizePolarDegreesFromTop(float dx, float dy)
    {
        var deg = MathF.Atan2(dy, dx) * (180f / MathF.PI);
        if (deg < -90f) deg += 360f;
        return deg;
    }

    /// <summary>Computes squared distance from point <c>(px, py)</c> to segment <c>(ax, ay)-(bx, by)</c>.</summary>
    public static float DistanceToSegmentSquared(float px, float py, float ax, float ay, float bx, float by)
    {
        var dx = bx - ax;
        var dy = by - ay;
        var lenSq = dx * dx + dy * dy;
        if (lenSq <= 1e-6f)
        {
            var ex = px - ax;
            var ey = py - ay;
            return ex * ex + ey * ey;
        }
        var t = Math.Clamp(((px - ax) * dx + (py - ay) * dy) / lenSq, 0f, 1f);
        var projX = ax + t * dx;
        var projY = ay + t * dy;
        var rx = px - projX;
        var ry = py - projY;
        return rx * rx + ry * ry;
    }

    private void EnsureMounted(NodeArena arena, NodeId ownerRoot, in ArcChartToken token)
    {
        if (!_cardNode.IsNone && arena.IsAlive(_cardNode))
        {
            return;
        }

        Hide();
        _arena = arena;
        _ownerRoot = ownerRoot;

        var ambient = PortalOverlayManager.TryGetForArena(arena);
        if (ambient is not null)
        {
            _portalHost = ambient;
            var resolvedToken = token;
            var options = new OverlayOptions
            {
                Kind = OverlayKind.Tooltip,
                DebugName = "ArcChartHoverTooltip",
                ShowBackdrop = false,
                DismissOnClickOutside = false,
                DismissOnEscape = false,
                BlockUnderlyingPointerEvents = false,
                RestoreFocusOnClose = false,
                AutoFocusFirstTabbable = false,
                OnClosed = (entry, _) =>
                {
                    if (ReferenceEquals(_portalEntry, entry))
                    {
                        _portalEntry = null;
                        _cardNode = NodeId.None;
                        _titleNode = NodeId.None;
                        _subtitleNode = NodeId.None;
                        _rowsNode = NodeId.None;
                        _rowPool.Clear();
                    }
                }
            };

            _portalEntry = ambient.Open(options, (ref ComponentMountContext _, NodeId host, NodeId before, ref DisposableBag _) =>
            {
                arena.SetBoundaries(host, arena.GetBoundaries(host) | NodeBoundaryFlags.IgnoreHitTest);
                MountCard(arena, host, before, in resolvedToken);
            });
            return;
        }

        var container = arena.CreateNode(ElementTag.Portal, "ArcChartHoverTooltipFallback");
        arena.SetBoundaries(container, NodeBoundaryFlags.IgnoreHitTest | NodeBoundaryFlags.RepaintBoundary);
        ref var ext = ref LayoutStyleTable.Edit(arena, container);
        ext.Position = PositionType.Fixed;
        ext.SetZIndex(1250);
        arena.AppendChild(ownerRoot, container);
        _fallbackRoot = container;
        MountCard(arena, container, NodeId.None, in token);
    }

    private void MountCard(NodeArena arena, NodeId host, NodeId before, in ArcChartToken token)
    {
        var card = arena.CreateNode(ElementTag.Div, "arc-chart-hover-tooltip");
        arena.SetBoundaries(card, NodeBoundaryFlags.IgnoreHitTest);
        if (before.IsNone) arena.AppendChild(host, card);
        else arena.InsertBefore(host, card, before);

        ref var cardExt = ref LayoutStyleTable.Edit(arena, card);
        cardExt.Display = LayoutDisplayMode.Flex;
        cardExt.HasFlexDirection = true;
        cardExt.FlexDirection = FlexDirection.Column;
        cardExt.SetGap(3f);

        var title = arena.CreateNode(ElementTag.Text, "arc-chart-tooltip-title");
        arena.SetBoundaries(title, NodeBoundaryFlags.IgnoreHitTest);
        arena.AppendChild(card, title);

        var rows = arena.CreateNode(ElementTag.Div, "arc-chart-tooltip-rows");
        arena.SetBoundaries(rows, NodeBoundaryFlags.IgnoreHitTest);
        arena.AppendChild(card, rows);
        ref var rowsExt = ref LayoutStyleTable.Edit(arena, rows);
        rowsExt.Display = LayoutDisplayMode.Flex;
        rowsExt.HasFlexDirection = true;
        rowsExt.FlexDirection = FlexDirection.Column;
        rowsExt.SetGap(2f);

        _cardNode = card;
        _titleNode = title;
        _subtitleNode = NodeId.None;
        _rowsNode = rows;

        ApplyCardTheme(arena, in token);
    }

    private void ApplyCardTheme(NodeArena arena, in ArcChartToken token)
    {
        if (_cardNode.IsNone || !arena.IsAlive(_cardNode)) return;

        var bg = token.IsDark ? ColorRgba.FromHex("#1F1F24") : ColorRgba.FromHex("#FFFFFF");
        var border = token.IsDark ? ColorRgba.FromHex("#3A3A44") : token.BorderStrong;
        var fg = token.Foreground;
        var muted = token.TextSecondary;

        StyleResolver.SetInlineStyle(arena, _cardNode, new StyleDeclaration
        {
            Background = bg,
            BorderColor = border,
            Border = EdgeInsets.All(1f),
            BorderRadius = MathF.Max(4f, token.RadiusControl),
            Padding = new EdgeInsets(7f, 10f, 7f, 10f),
            Color = fg,
            BoxShadow = token.ShadowRaised
        });

        StyleResolver.SetInlineStyle(arena, _titleNode, new StyleDeclaration
        {
            Color = fg,
            FontSize = 12f,
            FontWeight = 600,
            LineHeight = 1.25f
        });

        if (!_subtitleNode.IsNone && arena.IsAlive(_subtitleNode))
        {
            StyleResolver.SetInlineStyle(arena, _subtitleNode, new StyleDeclaration
            {
                Color = muted,
                FontSize = 11f,
                FontWeight = 400,
                LineHeight = 1.2f
            });
        }

        for (var i = 0; i < _rowPool.Count; i++)
        {
            var r = _rowPool[i];
            if (arena.IsAlive(r.Label))
            {
                StyleResolver.SetInlineStyle(arena, r.Label, new StyleDeclaration { Color = muted, FontSize = 11.5f, FontWeight = 500 });
            }
            if (arena.IsAlive(r.Value))
            {
                StyleResolver.SetInlineStyle(arena, r.Value, new StyleDeclaration { Color = fg, FontSize = 11.5f, FontWeight = 600 });
            }
        }
    }

    private void SyncContent(NodeArena arena, in ArcChartToken token, ArcChartTooltipInfo info)
    {
        if (_titleNode.IsNone || !arena.IsAlive(_titleNode)) return;

        arena.SetText(_titleNode, info.Title ?? string.Empty);

        var hasSub = !string.IsNullOrWhiteSpace(info.Subtitle);
        if (hasSub)
        {
            if (_subtitleNode.IsNone || !arena.IsAlive(_subtitleNode))
            {
                var subtitle = arena.CreateNode(ElementTag.Text, "arc-chart-tooltip-subtitle");
                arena.SetBoundaries(subtitle, NodeBoundaryFlags.IgnoreHitTest);
                arena.InsertBefore(_cardNode, subtitle, _rowsNode);
                StyleResolver.SetInlineStyle(arena, subtitle, new StyleDeclaration
                {
                    Color = token.TextSecondary,
                    FontSize = 11f,
                    FontWeight = 400,
                    LineHeight = 1.2f
                });
                _subtitleNode = subtitle;
            }
            arena.SetText(_subtitleNode, info.Subtitle!);
        }
        else if (!_subtitleNode.IsNone && arena.IsAlive(_subtitleNode))
        {
            arena.DestroySubtree(_subtitleNode);
            _subtitleNode = NodeId.None;
        }

        // Rebuild rows cleanly so there are no hidden gap artifacts or stale swatches.
        for (var i = 0; i < _rowPool.Count; i++)
        {
            var oldRow = _rowPool[i].Row;
            if (!oldRow.IsNone && arena.IsAlive(oldRow))
            {
                arena.DestroySubtree(oldRow);
            }
        }
        _rowPool.Clear();

        var items = info.Items;
        var count = items?.Count ?? 0;
        for (var i = 0; i < count; i++)
        {
            var item = items![i];
            var row = arena.CreateNode(ElementTag.Div, "arc-chart-tooltip-row");
            arena.SetBoundaries(row, NodeBoundaryFlags.IgnoreHitTest);
            arena.AppendChild(_rowsNode, row);
            ref var rowExt = ref LayoutStyleTable.Edit(arena, row);
            rowExt.Display = LayoutDisplayMode.Flex;
            rowExt.HasFlexDirection = true;
            rowExt.FlexDirection = FlexDirection.Row;
            rowExt.HasAlignItems = true;
            rowExt.AlignItems = AlignItems.Center;
            rowExt.SetGap(6f);

            var swatch = NodeId.None;
            if (item.SwatchColor.A > 0)
            {
                swatch = arena.CreateNode(ElementTag.Div, "arc-chart-tooltip-swatch");
                arena.SetBoundaries(swatch, NodeBoundaryFlags.IgnoreHitTest);
                arena.AppendChild(row, swatch);
                ref var swExt = ref LayoutStyleTable.Edit(arena, swatch);
                swExt.HasFlexShrink = true;
                swExt.FlexShrink = 0f;
                StyleResolver.SetInlineStyle(arena, swatch, new StyleDeclaration
                {
                    Width = 8f,
                    Height = 8f,
                    BorderRadius = 4f,
                    Background = item.SwatchColor
                });
            }

            var label = arena.CreateNode(ElementTag.Text, "arc-chart-tooltip-row-label");
            arena.SetBoundaries(label, NodeBoundaryFlags.IgnoreHitTest);
            arena.AppendChild(row, label);
            arena.SetText(label, item.Label);
            StyleResolver.SetInlineStyle(arena, label, new StyleDeclaration
            {
                Color = token.TextSecondary,
                FontSize = 11.5f,
                FontWeight = 500
            });

            var value = arena.CreateNode(ElementTag.Text, "arc-chart-tooltip-row-val");
            arena.SetBoundaries(value, NodeBoundaryFlags.IgnoreHitTest);
            arena.AppendChild(row, value);
            arena.SetText(value, item.ValueText);
            StyleResolver.SetInlineStyle(arena, value, new StyleDeclaration
            {
                Color = token.Foreground,
                FontSize = 11.5f,
                FontWeight = 600
            });

            _rowPool.Add(new RowHandles(row, swatch, label, value));
        }

        StyleResolver.ResolveTree(arena, _cardNode);
        arena.MarkDirty(_cardNode, DirtyFlags.Layout | DirtyFlags.Paint);
    }

    private void PositionNearPointer(NodeArena arena, NodeId ownerRoot, ArcChartTooltipInfo info)
    {
        var hostNode = _portalEntry is { IsOpen: true } entry ? entry.ContentNode : _fallbackRoot;
        if (hostNode.IsNone || !arena.IsAlive(hostNode)) return;

        var vp = ResolveViewport(arena, ownerRoot);
        EstimateDimensions(info, out var estW, out var estH);

        var x = info.ViewportX + PointerOffsetX;
        var y = info.ViewportY + PointerOffsetY;

        if (x + estW + ViewportPadding > vp.Right)
        {
            x = info.ViewportX - estW - PointerOffsetX;
        }
        if (y + estH + ViewportPadding > vp.Bottom)
        {
            y = info.ViewportY - estH - PointerOffsetY;
        }

        x = Math.Clamp(x, vp.X + ViewportPadding, MathF.Max(vp.X + ViewportPadding, vp.Right - estW - ViewportPadding));
        y = Math.Clamp(y, vp.Y + ViewportPadding, MathF.Max(vp.Y + ViewportPadding, vp.Bottom - estH - ViewportPadding));

        ref var hostExt = ref LayoutStyleTable.Edit(arena, hostNode);
        hostExt.Position = PositionType.Fixed;
        hostExt.InsetLeft = LayoutLength.Px(x);
        hostExt.InsetTop = LayoutLength.Px(y);
        arena.MarkDirty(hostNode, DirtyFlags.Layout | DirtyFlags.Paint);
    }

    private static LayoutRect ResolveViewport(NodeArena arena, NodeId node)
    {
        var cur = node;
        while (!cur.IsNone && arena.IsAlive(cur))
        {
            var parent = arena.GetTopology(cur).Parent;
            if (parent.IsNone || !arena.IsAlive(parent)) break;
            cur = parent;
        }
        if (!cur.IsNone && arena.IsAlive(cur))
        {
            var box = arena.GetBoxModel(cur).BorderBox;
            if (box.Width > 1f && box.Height > 1f) return new LayoutRect(0f, 0f, box.Width, box.Height);
            ref var spec = ref arena.GetLayoutSpec(cur);
            if (spec.HasExplicitWidth && spec.Width > 1f && spec.HasExplicitHeight && spec.Height > 1f)
            {
                return new LayoutRect(0f, 0f, spec.Width, spec.Height);
            }
        }
        return new LayoutRect(0f, 0f, 1280f, 820f);
    }

    private static void EstimateDimensions(ArcChartTooltipInfo info, out float width, out float height)
    {
        var maxChars = info.Title?.Length ?? 0;
        if (!string.IsNullOrWhiteSpace(info.Subtitle))
        {
            maxChars = Math.Max(maxChars, info.Subtitle.Length);
        }
        var rowCount = info.Items?.Count ?? 0;
        for (var i = 0; i < rowCount; i++)
        {
            var item = info.Items![i];
            var chars = (item.Label?.Length ?? 0) + (item.ValueText?.Length ?? 0) + 4;
            if (chars > maxChars) maxChars = chars;
        }

        width = Math.Clamp(maxChars * 7.2f + 36f, 120f, 300f);
        var hasSub = !string.IsNullOrWhiteSpace(info.Subtitle);
        height = 24f + 18f + (hasSub ? 17f : 0f) + rowCount * 20f;
    }

    private static string BuildSignature(ArcChartTooltipInfo info)
    {
        var sb = new System.Text.StringBuilder(64);
        sb.Append(info.Title).Append('|').Append(info.Subtitle ?? string.Empty);
        if (info.Items is not null)
        {
            for (var i = 0; i < info.Items.Count; i++)
            {
                var item = info.Items[i];
                sb.Append('|').Append(item.Label).Append('=').Append(item.ValueText).Append('#').Append(item.SwatchColor.Packed.ToString(CultureInfo.InvariantCulture));
            }
        }
        return sb.ToString();
    }
}
