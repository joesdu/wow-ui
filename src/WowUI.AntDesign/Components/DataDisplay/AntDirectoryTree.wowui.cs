using WowUI.Core;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Ant Design v5 Tree.DirectoryTree (<c>AntDirectoryTree.wowui</c> + <c>AntDirectoryTree.wowui.cs</c>).</summary>
public partial class AntDirectoryTree
{
    private readonly ScopedState<IReadOnlyList<AntTreeNode>> _treeData = new([]);

    /// <summary>Underlying directory tree nodes.</summary>
    public IReadOnlyList<AntTreeNode> TreeData
    {
        get => _treeData.Value;
        set
        {
            var next = value ?? [];
            _treeData.Value = next;
            if (InnerTree is not null) InnerTree.TreeData = next;
        }
    }

    /// <summary>Inner <see cref="AntTree"/> reference.</summary>
    public AntTree? InnerTree { get; private set; }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
        _treeData.Attach(ref disposables);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        if (InnerTree is not null) InnerTree.TreeData = _treeData.Peek();
        BindConfigThemeIfPresent(ctx.Arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config)
    {
        var token = TreeToken.FromAlias(theme.Alias);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, 0u);
    }
}
