using WowUI.Core;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Ant Design v5 Tree.DirectoryTree (<c>AntDirectoryTree.wowui</c> + <c>AntDirectoryTree.wowui.cs</c>).</summary>
public partial class AntDirectoryTree
{
    private AntTree? _innerTree;
    private IReadOnlyList<AntTreeNode> _treeData = Array.Empty<AntTreeNode>();

    /// <summary>Underlying directory tree nodes.</summary>
    public IReadOnlyList<AntTreeNode> TreeData
    {
        get => _innerTree?.TreeData ?? _treeData;
        set
        {
            _treeData = value ?? Array.Empty<AntTreeNode>();
            if (_innerTree is not null) _innerTree.TreeData = _treeData;
        }
    }

    /// <summary>Inner <see cref="AntTree"/> reference.</summary>
    public AntTree? InnerTree => _innerTree;

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables) => AttachArena(ctx.Arena);

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        if (_innerTree is not null) _innerTree.TreeData = _treeData;
        BindConfigThemeIfPresent(ctx.Arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config)
    {
        var token = TreeToken.FromAlias(theme.Alias);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, 0u);
    }
}
