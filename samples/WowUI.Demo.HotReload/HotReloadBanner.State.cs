using WowUI.Core;

namespace WowUI.Demo.HotReload;

public partial class HotReloadBanner : IHotReloadState
{
    private const string StatusKey = "HotReloadBanner.StatusLine";
    private const string ClicksKey = "HotReloadBanner.BannerClicks";

    /// <inheritdoc />
    public void CaptureHotReloadState(HotReloadStateBag state)
    {
        ArgumentNullException.ThrowIfNull(state);
        state.Set(StatusKey, StatusLine.Peek());
        state.Set(ClicksKey, BannerClicks.Peek());
    }

    /// <inheritdoc />
    public void RestoreHotReloadState(HotReloadStateBag state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.TryGet<string>(StatusKey, out var status))
        {
            StatusLine.Value = status;
        }
        if (state.TryGet<int>(ClicksKey, out var clicks))
        {
            BannerClicks.Value = clicks;
        }
    }
}
