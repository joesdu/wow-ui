using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Interactive AI writing tone and length tuner (<c>ArcToneTuner.wowui</c> + <c>ArcToneTuner.wowui.cs</c>)
/// letting users combine tone presets (<see cref="ArcWritingTone"/>) with length levels (<see cref="ArcWritingLength"/>)
/// and preview the resulting text output.
/// </summary>
public partial class ArcToneTuner
{
    internal readonly record struct ToneOption(ArcWritingTone Value, string Label);
    internal readonly record struct LengthOption(ArcWritingLength Value, string Label);

    internal static readonly ToneOption[] ToneOptions =
    [
        new ToneOption(ArcWritingTone.Professional, "Professional"),
        new ToneOption(ArcWritingTone.Casual, "Casual"),
        new ToneOption(ArcWritingTone.Concise, "Concise"),
        new ToneOption(ArcWritingTone.Technical, "Technical"),
        new ToneOption(ArcWritingTone.Friendly, "Friendly")
    ];

    internal static readonly LengthOption[] LengthOptions =
    [
        new LengthOption(ArcWritingLength.Brief, "Short"),
        new LengthOption(ArcWritingLength.Medium, "Medium"),
        new LengthOption(ArcWritingLength.Detailed, "Long")
    ];

    private string ActiveSummaryLabel =>
        $"{ArcAiHelper.WritingToneLabel(Tone)} · {ArcAiHelper.WritingLengthLabel(Length)}";

    /// <summary>Selects a new writing <paramref name="tone"/> and raises <see cref="OnToneChange"/> when changed.</summary>
    public void SelectTone(ArcWritingTone tone)
    {
        if (Tone == tone) return;
        Tone = tone;
        OnToneChange?.Invoke(tone);
    }

    /// <summary>Selects a new writing <paramref name="length"/> and raises <see cref="OnLengthChange"/> when changed.</summary>
    public void SelectLength(ArcWritingLength length)
    {
        if (Length == length) return;
        Length = length;
        OnLengthChange?.Invoke(length);
    }

    partial void OnBuilding(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        AttachArena(ctx.Arena);
    }

    partial void OnBuilt(ref ComponentMountContext ctx, NodeId rootNode, ref DisposableBag disposables)
    {
        var arena = ctx.Arena;
        var scheduler = ReactiveScheduler.Current;

        disposables.Add(new ReactiveEffect(() =>
        {
            _ = Tone;
            _ = Length;
            _ = PreviewText;
            SyncSemantics(arena, rootNode);
        }, scheduler));

        BindConfigThemeIfPresent(arena, rootNode, ref disposables);
    }

    protected override void RegisterOwnStyleSheet(
        NodeArena arena,
        in ResolvedTheme theme,
        StyleSheetCache cache,
        ArcConfigProvider? config)
    {
        var token = ArcAiToken.FromTheme(in theme, config, out var patchHash);
        ActiveStyleSheet = RegisterGeneratedStyleSheet(arena, in theme, in token, cache, patchHash);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: !string.IsNullOrEmpty(Title) ? Title : "Tone tuner",
            value: ActiveSummaryLabel);
    }

    private void HandleToneKeyDown(RoutedEvent evt, ArcWritingTone tone)
    {
        var vk = (VirtualKey)evt.KeyCode;
        if (vk is VirtualKey.Enter or VirtualKey.Space)
        {
            evt.PreventDefault();
            SelectTone(tone);
        }
    }

    private void HandleLengthKeyDown(RoutedEvent evt, ArcWritingLength length)
    {
        var vk = (VirtualKey)evt.KeyCode;
        if (vk is VirtualKey.Enter or VirtualKey.Space)
        {
            evt.PreventDefault();
            SelectLength(length);
        }
    }
}
