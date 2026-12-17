using System.Globalization;
using WowUI.Core;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Ant Design v5 Input.TextArea (<c>AntTextArea.wowui</c> + <c>AntTextArea.wowui.cs</c>).</summary>
public partial class AntTextArea
{
    private readonly ScopedState<string> _uncontrolled = new(string.Empty);

    public string TextValue
    {
        get => Value ?? _uncontrolled.Value;
        set
        {
            if (Disabled || ReadOnly) return;
            var next = value ?? string.Empty;
            if (MaxLength.HasValue && MaxLength.Value >= 0 && next.Length > MaxLength.Value)
            {
                next = next[..MaxLength.Value];
            }
            if (string.Equals(TextValue, next, StringComparison.Ordinal)) return;
            if (Value is null) _uncontrolled.Value = next;
            OnChange?.Invoke(next);
        }
    }

    private float EffectiveHeight => Math.Max(1, Rows) * 22f + 12f;

    public string CountLabel => MaxLength.HasValue
        ? $"{TextValue.Length} / {MaxLength.Value}"
        : TextValue.Length.ToString(CultureInfo.InvariantCulture);

    public void Clear() => TextValue = string.Empty;

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _uncontrolled.Value = DefaultValue ?? string.Empty;
        _uncontrolled.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables) => BindConfigThemeIfPresent(ctx.Arena, rootNode, ref disposables);

    protected override void RegisterOwnStyleSheet(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config)
    {
        var patch = config?.ComponentOverrides.Input ?? default;
        var token = InputToken.FromAlias(theme.Alias, in patch);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patch.GetHash());
    }
}
