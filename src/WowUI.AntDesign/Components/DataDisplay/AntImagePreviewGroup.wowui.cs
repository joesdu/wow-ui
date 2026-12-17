using WowUI.Core;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Ant Design v5 Image.PreviewGroup (<c>AntImagePreviewGroup.wowui</c> + <c>AntImagePreviewGroup.wowui.cs</c>).</summary>
public partial class AntImagePreviewGroup
{
    internal sealed record IndexedImageItem(string Key, int Index, string Src, string Alt);

    private readonly ScopedState<IReadOnlyList<string>> _items = new(Array.Empty<string>());
    private readonly ScopedState<int> _current = new(0);

    /// <summary>Ordered image sources in this preview gallery.</summary>
    public IReadOnlyList<string> Items
    {
        get => _items.Value;
        set => _items.Value = value ?? Array.Empty<string>();
    }

    /// <summary>Current zero-based active image index.</summary>
    public int CurrentIndex => _current.Value;

    internal IReadOnlyList<IndexedImageItem> IndexedSources
    {
        get
        {
            var src = _items.Value;
            var res = new IndexedImageItem[src.Count];
            for (var i = 0; i < src.Count; i++) res[i] = new IndexedImageItem($"{i}:{src[i]}", i, src[i], $"Image {i + 1}");
            return res;
        }
    }

    public void GoTo(int index)
    {
        var count = _items.Peek().Count;
        if (count == 0) return;
        var next = Math.Clamp(index, 0, count - 1);
        if (next == _current.Peek()) return;
        _current.Value = next;
        OnChange?.Invoke(next);
    }

    public void Next() => GoTo(_current.Peek() + 1);
    public void Prev() => GoTo(_current.Peek() - 1);

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _items.Attach(ref disposables);
        _current.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables) => BindConfigThemeIfPresent(ctx.Arena, rootNode, ref disposables);

    protected override void RegisterOwnStyleSheet(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config)
    {
        var token = ImageToken.FromAlias(theme.Alias);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, 0u);
    }
}
