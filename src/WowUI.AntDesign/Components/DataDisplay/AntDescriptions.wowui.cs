using WowUI.Core;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Density preset for <see cref="AntDescriptions"/>.</summary>
public enum AntDescriptionsSize : byte
{
    Default = 0,
    Middle = 1,
    Small = 2
}

/// <summary>Label/content orientation inside <see cref="AntDescriptions"/>.</summary>
public enum AntDescriptionsLayout : byte
{
    Horizontal = 0,
    Vertical = 1
}

/// <summary>Single key-value entry in <see cref="AntDescriptions"/>.</summary>
public sealed record AntDescriptionItem(string Key, string Label, string Content, int Span = 1);

/// <summary>Ant Design v5 Descriptions (<c>AntDescriptions.wowui</c> + <c>AntDescriptions.wowui.cs</c>).</summary>
public partial class AntDescriptions
{
    internal sealed record DescriptionCell(string Key, AntDescriptionItem Item);
    internal sealed record DescriptionRow(int RowIndex, IReadOnlyList<DescriptionCell> Cells);

    private readonly ScopedState<IReadOnlyList<AntDescriptionItem>> _items = new(Array.Empty<AntDescriptionItem>());

    /// <summary>Key-value entries displayed in the descriptions grid.</summary>
    public IReadOnlyList<AntDescriptionItem> Items
    {
        get => _items.Value;
        set => _items.Value = value ?? Array.Empty<AntDescriptionItem>();
    }

    internal IReadOnlyList<DescriptionRow> Rows
    {
        get
        {
            var src = _items.Value;
            var maxCols = Math.Max(1, Column);
            var rows = new List<DescriptionRow>();
            var current = new List<DescriptionCell>();
            var used = 0;

            for (var i = 0; i < src.Count; i++)
            {
                var item = src[i];
                var span = Math.Clamp(item.Span, 1, maxCols);
                if (used + span > maxCols && current.Count > 0)
                {
                    rows.Add(new DescriptionRow(rows.Count, current.ToArray()));
                    current.Clear();
                    used = 0;
                }
                current.Add(new DescriptionCell(item.Key, item));
                used += span;
            }

            if (current.Count > 0)
            {
                rows.Add(new DescriptionRow(rows.Count, current.ToArray()));
            }
            return rows;
        }
    }

    /// <summary>Number of packed display rows given the active <see cref="Column"/> and item spans.</summary>
    public int RowCount => Rows.Count;

    private string FormatLabel(string label) => Colon && !Bordered ? $"{label}:" : label;

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _items.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables) => BindConfigThemeIfPresent(ctx.Arena, rootNode, ref disposables);

    protected override void RegisterOwnStyleSheet(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config)
    {
        var token = DescriptionsToken.FromAlias(theme.Alias);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, 0u);
    }
}
