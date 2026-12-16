using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace WowUI.Demo.Shared;

/// <summary>
/// Nested <c>CommunityToolkit.Mvvm</c> ViewModel demonstrating multi-segment zero-reflection
/// property path bindings (<c>ViewModel.Profile.DisplayName</c>) and C# partial-property
/// <see cref="ObservablePropertyAttribute"/> source generation.
/// </summary>
public sealed partial class ToolkitUserProfile : ObservableObject
{
    [ObservableProperty]
    public partial string DisplayName { get; set; }

    [ObservableProperty]
    public partial string Role { get; set; }

    [ObservableProperty]
    public partial int Age { get; set; }

    [ObservableProperty]
    public partial string Value { get; set; }

    public ToolkitUserProfile(string displayName = "Ada (Lead)", string role = "Architect", int age = 28, string value = "nested-v1")
    {
        DisplayName = displayName;
        Role = role;
        Age = age;
        Value = value;
    }
}

/// <summary>
/// Realistic <c>CommunityToolkit.Mvvm</c> ViewModel showcasing <c>[ObservableProperty]</c>
/// (both partial-property and field styles), <c>[NotifyPropertyChangedFor]</c>,
/// <c>[NotifyCanExecuteChangedFor]</c>, synchronous + parameterized <c>[RelayCommand]</c>,
/// and cancelable async <c>[RelayCommand(IncludeCancelCommand = true)]</c> with a deterministic
/// <see cref="TaskCompletionSource{TResult}"/> gate for headless unit testing.
/// </summary>
public sealed partial class ToolkitProfileViewModel : ObservableObject
{
    private Func<CancellationToken, Task<string>>? _syncHandler;
    private TaskCompletionSource<string>? _activeSyncGate;

    // Field-style [ObservableProperty]
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FullName))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private string _firstName = "Ada";

    // C# partial-property [ObservableProperty] (Native AOT & C# 13+ style)
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FullName))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    public partial string LastName { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyTagCommand))]
    public partial string SelectedTag { get; set; }

    [ObservableProperty]
    public partial ToolkitUserProfile? Profile { get; set; }

    [ObservableProperty]
    public partial string StatusText { get; set; }

    [ObservableProperty]
    public partial int SaveCount { get; set; }

    [ObservableProperty]
    public partial int SyncCount { get; set; }

    [ObservableProperty]
    public partial string LastAppliedTag { get; set; }

    [ObservableProperty]
    public partial int Count { get; set; }

    [ObservableProperty]
    public partial string Value { get; set; }

    public ToolkitProfileViewModel()
    {
        LastName = "Lovelace";
        SelectedTag = "release";
        Profile = new ToolkitUserProfile();
        StatusText = "Ready";
        LastAppliedTag = string.Empty;
        Count = 3;
        Value = "root-v1";
    }

    /// <summary>Derived display name notified automatically via <c>[NotifyPropertyChangedFor]</c>.</summary>
    public string FullName => string.IsNullOrWhiteSpace(LastName)
        ? FirstName
        : $"{FirstName} {LastName}".Trim();

    /// <summary>Alias exposing the source-generated <see cref="SyncCommand"/> as <c>SyncAsyncCommand</c>.</summary>
    public IAsyncRelayCommand SyncAsyncCommand => SyncCommand;

    /// <summary>Alias exposing the source-generated <see cref="SyncCancelCommand"/> as <c>SyncAsyncCancelCommand</c>.</summary>
    public System.Windows.Input.ICommand SyncAsyncCancelCommand => SyncCancelCommand;

    /// <summary>Active deterministic gate for an in-flight <see cref="SyncAsyncCommand"/> execution, if any.</summary>
    public TaskCompletionSource<string>? ActiveSyncGate => _activeSyncGate;

    /// <summary>Overrides the async sync body with a custom handler for deterministic tests.</summary>
    public void SetSyncHandler(Func<CancellationToken, Task<string>>? handler) => _syncHandler = handler;

    /// <summary>Completes the currently in-flight sync operation.</summary>
    public bool CompleteActiveSync(string status = "Synced")
        => _activeSyncGate?.TrySetResult(status) ?? false;

    /// <summary>Faults the currently in-flight sync operation.</summary>
    public bool FailActiveSync(Exception exception)
        => _activeSyncGate?.TrySetException(exception) ?? false;

    private bool CanSave()
        => !string.IsNullOrWhiteSpace(FirstName) && !string.IsNullOrWhiteSpace(LastName);

    [RelayCommand(CanExecute = nameof(CanSave))]
    private void Save()
    {
        SaveCount++;
        StatusText = $"Saved {FullName}";
    }

    private static bool CanApplyTag(string? tag)
        => !string.IsNullOrWhiteSpace(tag);

    [RelayCommand(CanExecute = nameof(CanApplyTag))]
    private void ApplyTag(string? tag)
    {
        LastAppliedTag = tag ?? string.Empty;
        StatusText = $"Tag: {LastAppliedTag}";
    }

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task SyncAsync(CancellationToken cancellationToken)
    {
        StatusText = "Syncing...";
        try
        {
            string result;
            if (_syncHandler is not null)
            {
                result = await _syncHandler(cancellationToken).ConfigureAwait(false);
            }
            else
            {
                var tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
                _activeSyncGate = tcs;
                using var reg = cancellationToken.Register(
                    static state => ((TaskCompletionSource<string>)state!).TrySetCanceled(),
                    tcs);
                result = await tcs.Task.ConfigureAwait(false);
            }

            SyncCount++;
            StatusText = result;
        }
        catch (OperationCanceledException)
        {
            StatusText = "Cancelled";
            throw;
        }
        catch (Exception ex)
        {
            StatusText = $"Error: {ex.Message}";
            throw;
        }
        finally
        {
            _activeSyncGate = null;
        }
    }
}
