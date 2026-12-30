using WowUI.Core;
using WowUI.Style;

namespace WowUI.Demo.Desktop;

/// <summary>Content for the native GPU renderer comparison window.</summary>
public static class RendererComparisonScene
{
    /// <summary>Mounts the comparison panels and their labels under the desktop root.</summary>
    public static void Mount(NodeArena arena, NodeId root, string backendName)
    {
        arena.GetLayoutSpec(root) = new NodeLayoutSpec
        {
            Padding = EdgeInsets.All(24f),
            Gap = 14f
        };
        arena.GetVisualStyle(root).BackgroundRgba = ColorRgba.FromHex("#141414").Packed;

        var header = arena.CreateNode(ElementTag.Div, "RendererCompareHeader");
        arena.GetLayoutSpec(header) = new NodeLayoutSpec
        {
            HasExplicitHeight = true,
            Height = 112f,
            Padding = EdgeInsets.All(18f),
            Border = EdgeInsets.All(1f),
            Gap = 8f
        };
        arena.GetVisualStyle(header).BackgroundRgba = ColorRgba.FromHex("#1F1F1F").Packed;
        arena.GetVisualStyle(header).BorderColorRgba = ColorRgba.FromHex("#1677FF").Packed;
        arena.GetVisualStyle(header).BorderRadius = 10f;
        arena.AppendChild(root, header);

        AddLabel(header, "RendererCompareTitle", 24f, "#FFFFFF",
            "WowUI Renderer Comparison");

        AddLabel(header, "RendererCompareSubtitle", 14f, "#91CAFF",
            $"Active engine: {backendName} · use --renderer impeller or --renderer gpu to compare");

        var card = arena.CreateNode(ElementTag.Div, "RendererCompareCard");
        arena.GetLayoutSpec(card) = new NodeLayoutSpec
        {
            HasExplicitHeight = true,
            Height = 220f,
            Padding = EdgeInsets.All(18f),
            Border = EdgeInsets.All(1f),
            Gap = 10f
        };
        arena.GetVisualStyle(card).BackgroundRgba = ColorRgba.FromHex("#1F1F1F").Packed;
        arena.GetVisualStyle(card).BorderColorRgba = ColorRgba.FromHex("#303030").Packed;
        arena.GetVisualStyle(card).BorderRadius = 10f;
        arena.AppendChild(root, card);

        AddLabel(card, "RendererCompareStatus", 18f, "#95DE64",
            "Same WowUI layout pipeline · alternate backend selected at process start");

        AddLabel(card, "RendererCompareDetail", 14f, "#D9D9D9",
            "This path keeps the default WowUI.Gpu backend visible without relying on Impeller-only diagnostics.");

        void AddLabel(NodeId parent, string name, float size, string color, string text)
        {
            var node = arena.CreateNode(ElementTag.Text, name);
            // Inherited properties are recomputed on the first style pass.
            StyleResolver.SetInlineStyle(arena, node, new StyleDeclaration
            {
                FontSize = size,
                Color = ColorRgba.FromHex(color)
            });
            arena.SetText(node, text);
            arena.AppendChild(parent, node);
        }
    }
}
