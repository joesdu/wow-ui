using WowUI.Core;
using WowUI.Style;

namespace WowUI.AntDesign;

/// <summary>Ant Design v5 Upload.Dragger drop-zone component (<c>AntUploadDragger.wowui</c> + <c>AntUploadDragger.wowui.cs</c>).</summary>
public partial class AntUploadDragger
{
    private AntUpload? _uploadRef;

    /// <summary>Underlying <see cref="AntUpload"/> instance.</summary>
    public AntUpload? UploadRef => _uploadRef;

    private string EffectiveTitle => !string.IsNullOrEmpty(Title)
        ? Title!
        : AntConfigContext.GetLocale(MountedArena).UploadText;

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables) => AttachArena(ctx.Arena);
    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables) => BindConfigThemeIfPresent(ctx.Arena, rootNode, ref disposables);

    protected override void RegisterOwnStyleSheet(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache, ConfigProvider? config)
    {
        var token = UploadToken.FromAlias(theme.Alias);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, 0u);
    }
}
