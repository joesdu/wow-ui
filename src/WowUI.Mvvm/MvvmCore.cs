using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using WowUI.Core;
using WowUI.Reactive;

namespace WowUI.Mvvm;

/// <summary>
/// Native AOT friendly MVVM ViewModel base class.
/// </summary>
public abstract class ObservableObject : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected bool SetProperty<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        return true;
    }

    protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}

public sealed class RelayCommand(Action execute, Func<bool>? canExecute = null) : ICommand
{
    public event EventHandler? CanExecuteChanged;
    public bool CanExecute(object? parameter) => canExecute?.Invoke() ?? true;
    public void Execute(object? parameter) => execute();
    public void NotifyCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}

/// <summary>
/// Zero-reflection compiled binding helper bridging INotifyPropertyChanged directly to fine-grained UI updates.
/// </summary>
public static class CompiledBinding
{
    public static IDisposable BindProperty<TSource, TValue>(
        TSource source,
        string propertyName,
        Func<TSource, TValue> getter,
        Action<TValue> apply,
        ReactiveScheduler? scheduler = null)
        where TSource : INotifyPropertyChanged
    {
        var targetScheduler = scheduler ?? ReactiveScheduler.Current;
        apply(getter(source));

        void Handler(object? sender, PropertyChangedEventArgs e)
        {
            if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName == propertyName)
            {
                targetScheduler.PostToFrame(() => apply(getter(source)));
            }
        }

        source.PropertyChanged += Handler;
        return new ActionDisposable(() => source.PropertyChanged -= Handler);
    }
}
