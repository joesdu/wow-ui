using System.Globalization;
using WowUI.AntDesign.Mobile;
using WowUI.Core;
using WowUI.Style;

namespace WowUI.Demo.Mobile.Pages;

/// <summary>Interactive Controls page showcasing Segmented, ProgressCircle, Slider, Stepper, Rate, Checkboxes, and Toast.</summary>
public partial class MobileControlsPage : IThemeableComponent
{
    private static readonly AdmSegmentedOption[] s_componentFilterOptions =
    [
        new("all", "All"),
        new("inputs", "Inputs"),
        new("visual", "Visual")
    ];

    private MobileShowcaseApp Host => App ?? throw new InvalidOperationException("MobileControlsPage requires App host.");

    public IReadOnlyList<AdmSegmentedOption> ComponentFilterOptions => s_componentFilterOptions;

    /// <inheritdoc />
    public void ApplyTheme(NodeArena arena, in ResolvedTheme theme, StyleSheetCache cache)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cache);

        var alias = theme.Alias;
        var token = AdmThemeToken.FromAlias(in alias);
        ApplyTheme(arena, in theme, in token, cache, 0u);
        var children = MountedChildren;
        for (var i = 0; i < children.Count; i++)
        {
            AdmThemeRegistry.ApplyThemeTree(children[i], arena, in theme, cache);
        }
    }

    private string SliderBadgeText()
        => string.Create(CultureInfo.InvariantCulture, $"{Host.SliderValue.Value:F0}%");

    private string SliderHintText()
        => string.Create(CultureInfo.InvariantCulture, $"Cubic-Bezier arc synced with Slider ({Host.SliderValue.Value:F0}%)");

    private string RatingLabelText()
        => string.Create(CultureInfo.InvariantCulture, $"Star Rating ({Host.RatingValue.Value:F1})");

    private void HandleFilterChange(string value) => Host.ComponentFilter.Value = value;
    private void HandleSliderChange(float value) => Host.SliderValue.Value = value;
    private void HandleStepperChange(double value) => Host.StepperValue.Value = value;
    private void HandleRatingChange(float value) => Host.RatingValue.Value = value;
    private void HandleCheckVulkan(bool value) => Host.CheckVulkan.Value = value;
    private void HandleCheckEdgeToEdge(bool value) => Host.CheckEdgeToEdge.Value = value;
    private void HandleCheckTouchScroll(bool value) => Host.CheckTouchScroll.Value = value;
    private void HandleToggleToast() => Host.ToggleControlsToast();
    private void HandleImeInputChange(string value) => Host.UpdateImeInput(value);
    private void HandleImeInputSubmit() => Host.SubmitImeInput();
}
