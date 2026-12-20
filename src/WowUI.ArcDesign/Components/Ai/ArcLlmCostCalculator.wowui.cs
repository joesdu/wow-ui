using System.Globalization;
using WowUI.Controls;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.ArcDesign;

/// <summary>
/// Interactive LLM token cost estimator (<c>ArcLlmCostCalculator.wowui</c> + <c>ArcLlmCostCalculator.wowui.cs</c>)
/// with clickable slider bars, +/- step controls, per-million pricing rates, and single-request/daily/monthly readouts.
/// </summary>
public partial class ArcLlmCostCalculator
{
    private const int MaxRequestsPerDay = 10000;
    private const int InputStep = 1000;
    private const int OutputStep = 500;
    private const int RequestStep = 50;

    private NodeId _inputRailNode = NodeId.None;
    private NodeId _inputFillNode = NodeId.None;
    private NodeId _outputRailNode = NodeId.None;
    private NodeId _outputFillNode = NodeId.None;
    private NodeId _requestsRailNode = NodeId.None;
    private NodeId _requestsFillNode = NodeId.None;
    private int _draggingRail; // 0=none, 1=input, 2=output, 3=requests
    private int _capturedPointerId = -1;

    /// <summary>Estimated USD cost of a single LLM request.</summary>
    public double SingleRequestCostUsd
    {
        get
        {
            var inRate = double.IsFinite(InputPricePerMillion) && InputPricePerMillion > 0.0 ? InputPricePerMillion : 0.0;
            var outRate = double.IsFinite(OutputPricePerMillion) && OutputPricePerMillion > 0.0 ? OutputPricePerMillion : 0.0;
            var inCost = (Math.Max(0, InputTokens) / 1_000_000.0) * inRate;
            var outCost = (Math.Max(0, OutputTokens) / 1_000_000.0) * outRate;
            return inCost + outCost;
        }
    }

    /// <summary>Estimated daily USD spend at <see cref="RequestsPerDay"/>.</summary>
    public double DailyCostUsd => SingleRequestCostUsd * Math.Max(0, RequestsPerDay);

    /// <summary>Estimated 30-day monthly USD spend.</summary>
    public double MonthlyCostUsd => DailyCostUsd * 30.0;

    private string InputRateLabel =>
        string.Create(CultureInfo.InvariantCulture, $"${Math.Max(0.0, InputPricePerMillion):0.##}/1M in");

    private string OutputRateLabel =>
        string.Create(CultureInfo.InvariantCulture, $"${Math.Max(0.0, OutputPricePerMillion):0.##}/1M out");

    private string InputTokensLabel => ArcAiHelper.FormatTokenCount(InputTokens);
    private string OutputTokensLabel => ArcAiHelper.FormatTokenCount(OutputTokens);
    private string RequestsLabel => ArcAiHelper.FormatTokenCount(RequestsPerDay);
    private string SingleCostLabel => ArcAiHelper.FormatUsd(SingleRequestCostUsd);
    private string DailyCostLabel => ArcAiHelper.FormatUsd(DailyCostUsd);
    private string MonthlyCostLabel => ArcAiHelper.FormatUsd(MonthlyCostUsd);

    /// <summary>Sets <see cref="InputTokens"/> (clamped) and notifies <see cref="OnChange"/>.</summary>
    public void SetInputTokens(int tokens)
    {
        var max = Math.Max(1000, MaxInputTokens);
        var clamped = Math.Clamp(tokens, 0, max);
        if (clamped == InputTokens) return;
        InputTokens = clamped;
        OnChange?.Invoke(SingleRequestCostUsd, MonthlyCostUsd);
    }

    /// <summary>Sets <see cref="OutputTokens"/> (clamped) and notifies <see cref="OnChange"/>.</summary>
    public void SetOutputTokens(int tokens)
    {
        var max = Math.Max(500, MaxOutputTokens);
        var clamped = Math.Clamp(tokens, 0, max);
        if (clamped == OutputTokens) return;
        OutputTokens = clamped;
        OnChange?.Invoke(SingleRequestCostUsd, MonthlyCostUsd);
    }

    /// <summary>Sets <see cref="RequestsPerDay"/> (clamped) and notifies <see cref="OnChange"/>.</summary>
    public void SetRequestsPerDay(int requests)
    {
        var clamped = Math.Clamp(requests, 0, MaxRequestsPerDay);
        if (clamped == RequestsPerDay) return;
        RequestsPerDay = clamped;
        OnChange?.Invoke(SingleRequestCostUsd, MonthlyCostUsd);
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
            _ = InputTokens;
            _ = OutputTokens;
            _ = InputPricePerMillion;
            _ = OutputPricePerMillion;
            _ = RequestsPerDay;
            _ = MaxInputTokens;
            _ = MaxOutputTokens;
            SyncBars(arena);
            SyncSemantics(arena, rootNode);
        }, scheduler));

        disposables.Add(new ActionDisposable(() =>
        {
            _inputRailNode = NodeId.None;
            _inputFillNode = NodeId.None;
            _outputRailNode = NodeId.None;
            _outputFillNode = NodeId.None;
            _requestsRailNode = NodeId.None;
            _requestsFillNode = NodeId.None;
        }));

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
        SyncBars(arena);
    }

    protected override void SyncSemantics(NodeArena arena, NodeId rootNode)
    {
        ApplyRootSemantics(
            arena,
            rootNode,
            role: SemanticsRole.Group,
            name: !string.IsNullOrEmpty(Title) ? Title : "LLM cost calculator",
            value: $"Single {SingleCostLabel}, Monthly {MonthlyCostLabel}");
    }

    private void SyncBars(NodeArena arena)
    {
        SetPercentFill(arena, _inputFillNode, InputTokens, Math.Max(1000, MaxInputTokens));
        SetPercentFill(arena, _outputFillNode, OutputTokens, Math.Max(500, MaxOutputTokens));
        SetPercentFill(arena, _requestsFillNode, RequestsPerDay, MaxRequestsPerDay);
    }

    private static void SetPercentFill(NodeArena arena, NodeId fillNode, int value, int max)
    {
        if (fillNode.IsNone || !arena.IsAlive(fillNode)) return;
        var pct = (float)Math.Clamp(value * 100.0 / Math.Max(1, max), 0.0, 100.0);
        LayoutStyleTable.Edit(arena, fillNode).Width = LayoutLength.Percent(pct);
        arena.MarkDirty(fillNode, DirtyFlags.Layout | DirtyFlags.Paint);
    }

    private void AdjustInputTokens(int delta) => SetInputTokens(InputTokens + delta);

    private void AdjustOutputTokens(int delta) => SetOutputTokens(OutputTokens + delta);

    private void AdjustRequestsPerDay(int delta) => SetRequestsPerDay(RequestsPerDay + delta);

    private void HandleInputRailDown(RoutedEvent evt)
    {
        if (evt.PointerButton != 0) return;
        BeginRailDrag(1, _inputRailNode, evt);
        ApplyInputRailPointer(evt);
    }

    private void HandleInputRailMove(RoutedEvent evt)
    {
        if (_draggingRail == 1) ApplyInputRailPointer(evt);
    }

    private void HandleOutputRailDown(RoutedEvent evt)
    {
        if (evt.PointerButton != 0) return;
        BeginRailDrag(2, _outputRailNode, evt);
        ApplyOutputRailPointer(evt);
    }

    private void HandleOutputRailMove(RoutedEvent evt)
    {
        if (_draggingRail == 2) ApplyOutputRailPointer(evt);
    }

    private void HandleRequestsRailDown(RoutedEvent evt)
    {
        if (evt.PointerButton != 0) return;
        BeginRailDrag(3, _requestsRailNode, evt);
        ApplyRequestsRailPointer(evt);
    }

    private void HandleRequestsRailMove(RoutedEvent evt)
    {
        if (_draggingRail == 3) ApplyRequestsRailPointer(evt);
    }

    private void BeginRailDrag(int railId, NodeId railNode, RoutedEvent evt)
    {
        _draggingRail = railId;
        if (MountedArena is { } arena && !railNode.IsNone && arena.IsAlive(railNode))
        {
            _capturedPointerId = evt.PointerId;
            arena.SetPointerCapture(railNode, evt.PointerId);
        }
    }

    private void HandleRailPointerUp(RoutedEvent _) => EndRailDrag();
    private void HandleRailPointerCancel(RoutedEvent _) => EndRailDrag();

    private void EndRailDrag()
    {
        if (_capturedPointerId >= 0 && MountedArena is { } arena)
        {
            var node = _draggingRail switch { 1 => _inputRailNode, 2 => _outputRailNode, 3 => _requestsRailNode, _ => NodeId.None };
            if (!node.IsNone && arena.IsAlive(node))
            {
                arena.ReleasePointerCapture(node, _capturedPointerId);
            }
        }
        _capturedPointerId = -1;
        _draggingRail = 0;
    }

    private void ApplyInputRailPointer(RoutedEvent evt)
    {
        if (TryComputeRailRatio(_inputRailNode, evt, out var ratio))
        {
            var max = Math.Max(1000, MaxInputTokens);
            SetInputTokens((int)Math.Round(ratio * max / 500.0) * 500);
        }
    }

    private void ApplyOutputRailPointer(RoutedEvent evt)
    {
        if (TryComputeRailRatio(_outputRailNode, evt, out var ratio))
        {
            var max = Math.Max(500, MaxOutputTokens);
            SetOutputTokens((int)Math.Round(ratio * max / 250.0) * 250);
        }
    }

    private void ApplyRequestsRailPointer(RoutedEvent evt)
    {
        if (TryComputeRailRatio(_requestsRailNode, evt, out var ratio))
        {
            SetRequestsPerDay((int)Math.Round(ratio * MaxRequestsPerDay / 50.0) * 50);
        }
    }

    private void HandleInputRailKeyDown(RoutedEvent evt)
    {
        var key = (VirtualKey)evt.KeyCode;
        if (key is VirtualKey.Left or VirtualKey.Down) { evt.PreventDefault(); AdjustInputTokens(-InputStep); }
        else if (key is VirtualKey.Right or VirtualKey.Up) { evt.PreventDefault(); AdjustInputTokens(InputStep); }
    }

    private void HandleOutputRailKeyDown(RoutedEvent evt)
    {
        var key = (VirtualKey)evt.KeyCode;
        if (key is VirtualKey.Left or VirtualKey.Down) { evt.PreventDefault(); AdjustOutputTokens(-OutputStep); }
        else if (key is VirtualKey.Right or VirtualKey.Up) { evt.PreventDefault(); AdjustOutputTokens(OutputStep); }
    }

    private void HandleRequestsRailKeyDown(RoutedEvent evt)
    {
        var key = (VirtualKey)evt.KeyCode;
        if (key is VirtualKey.Left or VirtualKey.Down) { evt.PreventDefault(); AdjustRequestsPerDay(-RequestStep); }
        else if (key is VirtualKey.Right or VirtualKey.Up) { evt.PreventDefault(); AdjustRequestsPerDay(RequestStep); }
    }

    private bool TryComputeRailRatio(NodeId railNode, RoutedEvent evt, out double ratio)
    {
        ratio = 0.0;
        if (MountedArena is not { } arena || railNode.IsNone || !arena.IsAlive(railNode)) return false;
        var rect = OverlayPositioner.ComputeNodeViewportRect(arena, railNode);
        if (rect.Width <= 1f) return false;
        ratio = Math.Clamp((evt.PointerX - rect.X) / rect.Width, 0.0, 1.0);
        return true;
    }
}
