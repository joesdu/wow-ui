using System.Globalization;
using R3;

namespace WowUI.Demo.R3Arc.ViewModels;

/// <summary>Derived pricing and validation snapshot computed purely via R3 <c>Observable.CombineLatest</c>.</summary>
public sealed record PricingSnapshot(
    string ProjectName,
    int Seats,
    bool AnnualBilling,
    bool IncludeSla,
    decimal MonthlyPerSeat,
    int DiscountPercent,
    decimal MonthlyTotal,
    decimal AnnualTotal,
    bool CanDeploy,
    string ValidationHint);

/// <summary>
/// Pure R3 ViewModel demonstrating <see cref="ReactiveProperty{T}"/>, <see cref="Observable.CombineLatest"/>,
/// <see cref="ReadOnlyReactiveProperty{T}"/>, and <see cref="Subject{T}"/> with zero UI-framework coupling.
/// </summary>
public sealed class R3LabViewModel : IDisposable
{
    private readonly R3.DisposableBag _disposables;

    /// <summary>Creates the R3 reactive lab ViewModel with sensible interactive defaults.</summary>
    public R3LabViewModel()
    {
        // Tab 1: Live frame-driven telemetry controls
        StreamRunning = new ReactiveProperty<bool>(true);
        SampleCadenceFrames = new ReactiveProperty<double>(4.0);
        NoiseAmplitude = new ReactiveProperty<double>(18.0);
        _disposables.Add(StreamRunning);
        _disposables.Add(SampleCadenceFrames);
        _disposables.Add(NoiseAmplitude);

        // Tab 2: Search operator mode ("debounce-ms" | "debounce-frame" | "throttle-first")
        SearchOperatorMode = new ReactiveProperty<string>("debounce-ms");
        _disposables.Add(SearchOperatorMode);

        // Tab 3: Pure R3 ReactiveProperty + CombineLatest pricing & deployment form
        ProjectName = new ReactiveProperty<string>("wowui-telemetry-cluster");
        SeatCount = new ReactiveProperty<double>(12.0);
        AnnualBilling = new ReactiveProperty<bool>(true);
        IncludeSla = new ReactiveProperty<bool>(true);
        SimulateCommandFailure = new ReactiveProperty<bool>(false);
        CommandPolicy = new ReactiveProperty<string>("drop");
        _disposables.Add(ProjectName);
        _disposables.Add(SeatCount);
        _disposables.Add(AnnualBilling);
        _disposables.Add(IncludeSla);
        _disposables.Add(SimulateCommandFailure);
        _disposables.Add(CommandPolicy);

        Pricing = Observable.CombineLatest(
                ProjectName,
                SeatCount,
                AnnualBilling,
                IncludeSla,
                static (name, seatsRaw, annual, sla) => ComputePricing(name, seatsRaw, annual, sla))
            .ToReadOnlyReactiveProperty(ComputePricing(
                ProjectName.CurrentValue,
                SeatCount.CurrentValue,
                AnnualBilling.CurrentValue,
                IncludeSla.CurrentValue));
        _disposables.Add(Pricing);

        CanDeploy = Pricing
            .Select(static p => p.CanDeploy)
            .DistinctUntilChanged()
            .ToReadOnlyReactiveProperty(Pricing.CurrentValue.CanDeploy);
        _disposables.Add(CanDeploy);

        // Tab 4: Shared multi-subscriber bus & lifecycle child toggle
        ChildSubscriberMounted = new ReactiveProperty<bool>(true);
        SharedBus = new Subject<string>();
        BackgroundBurstStream = new Subject<double>();
        _disposables.Add(ChildSubscriberMounted);
        _disposables.Add(SharedBus);
        _disposables.Add(BackgroundBurstStream);
    }

    // Tab 1 controls
    public ReactiveProperty<bool> StreamRunning { get; }
    public ReactiveProperty<double> SampleCadenceFrames { get; }
    public ReactiveProperty<double> NoiseAmplitude { get; }

    // Tab 2 controls
    public ReactiveProperty<string> SearchOperatorMode { get; }

    // Tab 3 controls
    public ReactiveProperty<string> ProjectName { get; }
    public ReactiveProperty<double> SeatCount { get; }
    public ReactiveProperty<bool> AnnualBilling { get; }
    public ReactiveProperty<bool> IncludeSla { get; }
    public ReactiveProperty<bool> SimulateCommandFailure { get; }
    public ReactiveProperty<string> CommandPolicy { get; }
    public ReadOnlyReactiveProperty<PricingSnapshot> Pricing { get; }
    public ReadOnlyReactiveProperty<bool> CanDeploy { get; }

    // Tab 4 controls & shared streams
    public ReactiveProperty<bool> ChildSubscriberMounted { get; }
    public Subject<string> SharedBus { get; }
    public Subject<double> BackgroundBurstStream { get; }

    /// <summary>Broadcasts a message onto <see cref="SharedBus"/>.</summary>
    public void PublishBusEvent(string message) => SharedBus.OnNext(message);

    /// <summary>Emits a recoverable <c>OnErrorResume</c> onto <see cref="SharedBus"/> to demonstrate R3 error recovery.</summary>
    public void PublishRecoverableBusError(string reason) => SharedBus.OnErrorResume(new InvalidOperationException(reason));

    private static PricingSnapshot ComputePricing(string? rawName, double rawSeats, bool annual, bool sla)
    {
        var name = (rawName ?? string.Empty).Trim();
        var seats = Math.Clamp((int)Math.Round(rawSeats), 1, 250);
        var basePerSeat = sla ? 39m : 24m;
        var volumeDiscount = seats >= 50 ? 20 : seats >= 20 ? 10 : 0;
        var annualDiscount = annual ? 15 : 0;
        var totalDiscount = Math.Min(35, volumeDiscount + annualDiscount);
        var effectivePerSeat = Math.Round(basePerSeat * (100m - totalDiscount) / 100m, 2);
        var monthlyTotal = effectivePerSeat * seats;
        var annualTotal = monthlyTotal * 12m;

        var canDeploy = name.Length >= 3 && !name.Contains(' ', StringComparison.Ordinal);
        var hint = canDeploy
            ? string.Format(CultureInfo.InvariantCulture, "Ready to deploy '{0}' ({1} seats · {2}% discount)", name, seats, totalDiscount)
            : "Project name must be at least 3 non-space characters to enable DeployCommand.";

        return new PricingSnapshot(
            name,
            seats,
            annual,
            sla,
            effectivePerSeat,
            totalDiscount,
            monthlyTotal,
            annualTotal,
            canDeploy,
            hint);
    }

    public void Dispose() => _disposables.Dispose();
}
