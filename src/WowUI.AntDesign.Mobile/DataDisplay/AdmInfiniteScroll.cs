using WowUI.Controls;
using WowUI.Core;
using WowUI.Reactive;
using WowUI.Style;

namespace WowUI.AntDesign.Mobile;

/// <summary>
/// Ant Design Mobile v5 InfiniteScroll footer trigger supporting async pagination (<see cref="LoadMoreAsync"/>),
/// re-entrancy guards, unmount cancellation, and localized status text.
/// </summary>
public sealed class AdmInfiniteScroll : AdmComponentBase
{
    /// <summary>Scoped style key for <see cref="AdmInfiniteScroll"/>.</summary>
    public static readonly ComponentStyleKey ComponentKey = ComponentStyleKey.Register("WowUI.AntDesign.Mobile.AdmInfiniteScroll");

    private bool _hasMore = true;
    private Signal<bool>? _hasMoreSig;

    private bool _isLoading;
    private Signal<bool>? _isLoadingSig;

    private bool _hasError;
    private Signal<bool>? _hasErrorSig;

    private string? _statusText;
    private Signal<string?>? _statusTextSig;

    /// <inheritdoc />
    public override ComponentStyleKey StyleKey => ComponentKey;

    /// <summary>True when more items remain to be loaded.</summary>
    public bool HasMore
    {
        get => _hasMoreSig is not null ? _hasMoreSig.Value : _hasMore;
        set
        {
            if (_hasMoreSig is not null) _hasMoreSig.Value = value;
            _hasMore = value;
        }
    }

    /// <summary>True while <see cref="LoadMoreAsync"/> is actively executing.</summary>
    public bool IsLoading
    {
        get => _isLoadingSig is not null ? _isLoadingSig.Value : _isLoading;
        private set
        {
            if (_isLoadingSig is not null) _isLoadingSig.Value = value;
            _isLoading = value;
        }
    }

    /// <summary>True if the previous load attempt failed.</summary>
    public bool HasError
    {
        get => _hasErrorSig is not null ? _hasErrorSig.Value : _hasError;
        private set
        {
            if (_hasErrorSig is not null) _hasErrorSig.Value = value;
            _hasError = value;
        }
    }

    /// <summary>Optional custom status text overriding the localized default label.</summary>
    public string? StatusText
    {
        get => _statusTextSig is not null ? _statusTextSig.Value : _statusText;
        set
        {
            if (_statusTextSig is not null) _statusTextSig.Value = value;
            _statusText = value;
        }
    }

    /// <summary>Distance in logical pixels from the bottom edge that triggers automatic loading (default <c>250</c>).</summary>
    public float Threshold { get; set; } = 250f;

    /// <summary>Async loader invoked when reaching the scroll threshold or tapping retry.</summary>
    public Func<CancellationToken, Task>? LoadMoreAsync { get; set; }

    /// <summary>Executes <see cref="LoadMoreAsync"/> with re-entrancy protection and component-scoped unmount cancellation.</summary>
    public async Task TriggerLoadMoreAsync()
    {
        if (!HasMore || IsLoading || LoadMoreAsync is null)
        {
            return;
        }

        var ct = UnmountToken;
        IsLoading = true;
        HasError = false;
        try
        {
            await LoadMoreAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception)
        {
            if (!ct.IsCancellationRequested)
            {
                HasError = true;
            }
            throw;
        }
        finally
        {
            if (!ct.IsCancellationRequested)
            {
                IsLoading = false;
            }
        }
    }

    /// <summary>Evaluates scroll geometry and starts loading when within <see cref="Threshold"/> of the bottom.</summary>
    public void CheckScrollPosition(float scrollOffsetY, float maxScrollY)
    {
        if (!HasMore || IsLoading)
        {
            return;
        }

        if (maxScrollY - scrollOffsetY <= MathF.Max(0f, Threshold))
        {
            RunAsync(_ => TriggerLoadMoreAsync());
        }
    }

    /// <inheritdoc />
    protected override void BuildAdmStyles(StyleSheetBuilder css, in AdmThemeToken token)
    {
        css.Rule(".adm-infinite-scroll")
           .FlexRow()
           .JustifyCenter()
           .AlignCenter()
           .Width(CssLength.Percent(100f))
           .Padding(16f)
           .Color(token.ColorWeak)
           .FontSize(token.FontSizeMD);
    }

    /// <inheritdoc />
    protected override UiNode Render()
    {
        var scheduler = ReactiveScheduler.Current;
        _hasMoreSig = new Signal<bool>(_hasMore, scheduler);
        _isLoadingSig = new Signal<bool>(_isLoading, scheduler);
        _hasErrorSig = new Signal<bool>(_hasError, scheduler);
        _statusTextSig = new Signal<string?>(_statusText, scheduler);

        var root = Ui.Div("adm-infinite-scroll", b =>
        {
            b.Text(ResolveLabel);
            b.Slot();
        });

        return ConfigureRoot(root, defaultRole: SemanticsRole.Text, defaultNameGetter: ResolveLabel);
    }

    private string ResolveLabel()
    {
        if (!string.IsNullOrEmpty(StatusText))
        {
            return StatusText!;
        }

        var strings = ResolvedConfig.Strings;
        if (IsLoading || HasMore)
        {
            return strings.Loading;
        }

        return strings.NoMore;
    }

    /// <inheritdoc />
    protected override void OnUnmounting()
    {
        base.OnUnmounting();
        _hasMoreSig = null;
        _isLoadingSig = null;
        _hasErrorSig = null;
        _statusTextSig = null;
    }
}
