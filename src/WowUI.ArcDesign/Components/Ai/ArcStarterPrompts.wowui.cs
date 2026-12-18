using System.Globalization;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Clickable starter prompt suggestion grid (<c>ArcStarterPrompts.wowui</c> + <c>ArcStarterPrompts.wowui.cs</c>)
/// featuring adaptive multi-column CSS Grid cards with category labels, icons, and prompt previews.
/// </summary>
public partial class ArcStarterPrompts
{
    internal readonly record struct StarterPromptRow(string RowKey, ArcStarterPrompt Prompt);

    internal StarterPromptRow[] PromptRows
    {
        get
        {
            var src = Prompts;
            if (src is null || src.Count == 0) return Array.Empty<StarterPromptRow>();
            var rows = new StarterPromptRow[src.Count];
            for (var i = 0; i < src.Count; i++)
            {
                rows[i] = new StarterPromptRow($"{i}:{src[i].Id}", src[i]);
            }
            return rows;
        }
    }

    /// <summary>Triggers <see cref="OnSelectPrompt"/> for <paramref name="prompt"/>.</summary>
    public void SelectPrompt(ArcStarterPrompt prompt)
    {
        ArgumentNullException.ThrowIfNull(prompt);
        OnSelectPrompt?.Invoke(prompt);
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
            _ = Title;
            _ = Prompts;
            _ = Compact;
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
        var count = Prompts?.Count ?? 0;
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.List,
            name: !string.IsNullOrEmpty(Title) ? Title : "Starter prompts",
            value: string.Create(CultureInfo.InvariantCulture, $"{count} prompts"));
    }

    private void HandlePromptKeyDown(RoutedEvent evt, ArcStarterPrompt prompt)
    {
        var vk = (VirtualKey)evt.KeyCode;
        if (vk is VirtualKey.Enter or VirtualKey.Space)
        {
            evt.PreventDefault();
            SelectPrompt(prompt);
        }
    }
}
