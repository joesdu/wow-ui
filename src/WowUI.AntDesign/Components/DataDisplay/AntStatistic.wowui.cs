using System.Globalization;
using WowUI.Core;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Ant Design v5 Statistic (<c>AntStatistic.wowui</c> + <c>AntStatistic.wowui.cs</c>).</summary>
public partial class AntStatistic
{
    private NodeId _contentNode = NodeId.None;

    /// <summary>Formatted numeric or string value honoring <see cref="Precision"/>, <see cref="GroupSeparator"/>, and <see cref="DecimalSeparator"/>.</summary>
    public string FormattedValue
    {
        get
        {
            if (TextValue is not null) return TextValue;
            var nfi = (NumberFormatInfo)CultureInfo.InvariantCulture.NumberFormat.Clone();
            nfi.NumberGroupSeparator = GroupSeparator;
            nfi.NumberDecimalSeparator = DecimalSeparator;
            if (Precision.HasValue && Precision.Value >= 0)
            {
                nfi.NumberDecimalDigits = Precision.Value;
                return Value.ToString("N", nfi);
            }
            var raw = Value.ToString("0.##############################", CultureInfo.InvariantCulture);
            var dot = raw.IndexOf('.');
            var decimals = dot >= 0 ? Math.Min(15, raw.Length - dot - 1) : 0;
            nfi.NumberDecimalDigits = decimals;
            return Value.ToString("N", nfi);
        }
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables) => AttachArena(ctx.Arena);
    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        if (ValueColor.HasValue && !_contentNode.IsNone && arena.IsAlive(_contentNode))
        {
            StyleResolver.SetInlineStyle(arena, _contentNode, new StyleDeclaration { Color = ValueColor.Value });
        }
        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config)
    {
        var token = StatisticToken.FromAlias(theme.Alias);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, 0u);
    }
}
