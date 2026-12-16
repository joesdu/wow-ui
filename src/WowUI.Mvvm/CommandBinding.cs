using System.ComponentModel;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using WowUI.Core;
using WowUI.Reactive;

namespace WowUI.Mvvm;

/// <summary>
/// Zero-reflection <see cref="ICommand"/>, <see cref="IRelayCommand"/>, and <see cref="IAsyncRelayCommand"/>
/// binding helpers connecting MVVM commands directly to <see cref="NodeArena"/>
/// <see cref="ElementStateFlags.Disabled"/> and <see cref="ElementStateFlags.Loading"/> states
/// and <see cref="EventKind.Click"/> dispatch.
/// </summary>
public static class CommandBinding
{
    /// <summary>
    /// Binds a static <see cref="ICommand"/> (including <see cref="IRelayCommand"/> and <see cref="IAsyncRelayCommand"/>)
    /// and optional static <paramref name="parameter"/> to <paramref name="node"/>:
    /// syncs <see cref="ICommand.CanExecute"/> to <see cref="ElementStateFlags.Disabled"/>,
    /// syncs <see cref="IAsyncRelayCommand.IsRunning"/> to <see cref="ElementStateFlags.Loading"/>,
    /// marshals background notifications onto <paramref name="scheduler"/> via <see cref="ReactiveScheduler.PostToFrame"/>,
    /// executes the command on <see cref="EventKind.Click"/> when enabled, and cleanly detaches on disposal.
    /// </summary>
    public static IDisposable BindCommand(
        NodeArena arena,
        NodeId node,
        ICommand? command,
        object? parameter = null,
        ReactiveScheduler? scheduler = null,
        bool cancelOnDispose = false)
    {
        ArgumentNullException.ThrowIfNull(arena);
        _ = arena.GetDirty(node);
        var targetScheduler = scheduler ?? ReactiveScheduler.Current;
        return new StaticCommandSubscription(arena, node, command, parameter, targetScheduler, cancelOnDispose);
    }

    /// <summary>
    /// Binds a static <see cref="ICommand"/> with a reactive/dynamic <paramref name="parameterGetter"/> to <paramref name="node"/>.
    /// </summary>
    public static IDisposable BindCommand(
        NodeArena arena,
        NodeId node,
        ICommand? command,
        Func<object?> parameterGetter,
        ReactiveScheduler? scheduler = null,
        bool cancelOnDispose = false)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(parameterGetter);
        _ = arena.GetDirty(node);
        var targetScheduler = scheduler ?? ReactiveScheduler.Current;
        return new ReactiveCommandSubscription(arena, node, () => command, parameterGetter, targetScheduler, cancelOnDispose);
    }

    /// <summary>
    /// Binds a reactive <paramref name="commandGetter"/> and optional <paramref name="parameterGetter"/> to <paramref name="node"/>.
    /// Automatically re-subscribes <see cref="ICommand.CanExecuteChanged"/> and
    /// <see cref="IAsyncRelayCommand"/> <see cref="INotifyPropertyChanged.PropertyChanged"/> when the command instance changes.
    /// </summary>
    public static IDisposable BindCommand(
        NodeArena arena,
        NodeId node,
        Func<ICommand?> commandGetter,
        Func<object?>? parameterGetter = null,
        ReactiveScheduler? scheduler = null,
        bool cancelOnDispose = false)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(commandGetter);
        _ = arena.GetDirty(node);
        var targetScheduler = scheduler ?? ReactiveScheduler.Current;
        return new ReactiveCommandSubscription(arena, node, commandGetter, parameterGetter, targetScheduler, cancelOnDispose);
    }

    /// <summary>
    /// Requests cancellation if <paramref name="command"/> is a cancelable <see cref="IAsyncRelayCommand"/>.
    /// Returns <see langword="true"/> when cancellation was requested.
    /// </summary>
    public static bool TryCancel(ICommand? command)
    {
        if (command is IAsyncRelayCommand { CanBeCanceled: true } asyncCommand)
        {
            asyncCommand.Cancel();
            return true;
        }
        return false;
    }

    /// <summary>
    /// Binds a cancel button node directly to an <see cref="IAsyncRelayCommand"/>: disables the node whenever
    /// <see cref="IAsyncRelayCommand.CanBeCanceled"/> is <see langword="false"/> and invokes
    /// <see cref="IAsyncRelayCommand.Cancel"/> on <see cref="EventKind.Click"/>.
    /// </summary>
    public static IDisposable BindCancelCommand(
        NodeArena arena,
        NodeId node,
        IAsyncRelayCommand? command,
        ReactiveScheduler? scheduler = null)
    {
        ArgumentNullException.ThrowIfNull(arena);
        _ = arena.GetDirty(node);
        var targetScheduler = scheduler ?? ReactiveScheduler.Current;
        return new CancelCommandSubscription(arena, node, command, targetScheduler);
    }

    private static bool IsRelevantAsyncCommandProperty(string? propertyName)
        => string.IsNullOrEmpty(propertyName) ||
           string.Equals(propertyName, nameof(IAsyncRelayCommand.IsRunning), StringComparison.Ordinal) ||
           string.Equals(propertyName, nameof(IAsyncRelayCommand.CanBeCanceled), StringComparison.Ordinal) ||
           string.Equals(propertyName, nameof(IAsyncRelayCommand.IsCancellationRequested), StringComparison.Ordinal);

    private static void ExecuteCommandSafe(ICommand command, object? parameter)
    {
        if (command is IAsyncRelayCommand asyncCommand)
        {
            var executionTask = asyncCommand.ExecuteAsync(parameter);
            ObserveAsyncFault(executionTask);
            return;
        }

        command.Execute(parameter);
    }

    private static void ObserveAsyncFault(Task? task)
    {
        if (task is null) return;
        if (task.IsFaulted)
        {
            // Mark the fault observed without clearing ExecutionTask.Exception so callers can still inspect it.
            _ = task.Exception;
            return;
        }

        if (!task.IsCompleted)
        {
            _ = task.ContinueWith(
                static t => _ = t.Exception,
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }
    }

    private sealed class StaticCommandSubscription : IDisposable
    {
        private readonly NodeArena _arena;
        private readonly NodeId _node;
        private readonly ICommand? _command;
        private readonly object? _parameter;
        private readonly ReactiveScheduler _scheduler;
        private readonly bool _cancelOnDispose;
        private readonly Action _refreshAction;
        private int _refreshQueued;
        private int _disposed;

        public StaticCommandSubscription(
            NodeArena arena,
            NodeId node,
            ICommand? command,
            object? parameter,
            ReactiveScheduler scheduler,
            bool cancelOnDispose)
        {
            _arena = arena;
            _node = node;
            _command = command;
            _parameter = parameter;
            _scheduler = scheduler;
            _cancelOnDispose = cancelOnDispose;
            _refreshAction = RefreshOnUiThread;

            UpdateCommandState();
            if (_command is not null)
            {
                _command.CanExecuteChanged += OnCanExecuteChanged;
                if (_command is IAsyncRelayCommand asyncCommand)
                {
                    asyncCommand.PropertyChanged += OnAsyncPropertyChanged;
                }
            }
            _arena.AddEventListener(_node, EventKind.Click, OnClick);
        }

        private void OnCanExecuteChanged(object? sender, EventArgs e)
            => ScheduleOrUpdateState();

        private void OnAsyncPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (IsRelevantAsyncCommandProperty(e.PropertyName))
            {
                ScheduleOrUpdateState();
            }
        }

        private void ScheduleOrUpdateState()
        {
            if (Volatile.Read(ref _disposed) != 0)
            {
                return;
            }

            if (_scheduler.CheckAccess())
            {
                UpdateCommandState();
            }
            else if (Interlocked.Exchange(ref _refreshQueued, 1) == 0)
            {
                _scheduler.PostToFrame(_refreshAction);
            }
        }

        private void RefreshOnUiThread()
        {
            Interlocked.Exchange(ref _refreshQueued, 0);
            UpdateCommandState();
        }

        private void UpdateCommandState()
        {
            if (Volatile.Read(ref _disposed) != 0 || !_arena.IsAlive(_node))
            {
                return;
            }

            var isRunning = _command is IAsyncRelayCommand { IsRunning: true };
            var canExecute = _command is not null && _command.CanExecute(_parameter);
            _arena.SetStateFlag(_node, ElementStateFlags.Loading, isRunning);
            _arena.SetStateFlag(_node, ElementStateFlags.Disabled, !canExecute);
        }

        private void OnClick(RoutedEvent routedEvent)
        {
            if (Volatile.Read(ref _disposed) != 0 || !_arena.IsAlive(_node) || _command is null)
            {
                return;
            }

            if ((_arena.GetState(_node) & ElementStateFlags.Disabled) != 0)
            {
                return;
            }

            if (_command.CanExecute(_parameter))
            {
                ExecuteCommandSafe(_command, _parameter);
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            if (_command is not null)
            {
                _command.CanExecuteChanged -= OnCanExecuteChanged;
                if (_command is IAsyncRelayCommand asyncCommand)
                {
                    asyncCommand.PropertyChanged -= OnAsyncPropertyChanged;
                    if (_cancelOnDispose && asyncCommand.CanBeCanceled)
                    {
                        asyncCommand.Cancel();
                    }
                }
            }

            if (_arena.IsAlive(_node))
            {
                _arena.RemoveEventListener(_node, EventKind.Click, OnClick);
            }
        }
    }

    private sealed class ReactiveCommandSubscription : IDisposable
    {
        private readonly NodeArena _arena;
        private readonly NodeId _node;
        private readonly Func<ICommand?> _commandGetter;
        private readonly Func<object?>? _parameterGetter;
        private readonly ReactiveScheduler _scheduler;
        private readonly bool _cancelOnDispose;
        private readonly Action _refreshAction;
        private readonly ReactiveEffect _effect;
        private ICommand? _currentCommand;
        private object? _currentParameter;
        private int _refreshQueued;
        private int _disposed;

        public ReactiveCommandSubscription(
            NodeArena arena,
            NodeId node,
            Func<ICommand?> commandGetter,
            Func<object?>? parameterGetter,
            ReactiveScheduler scheduler,
            bool cancelOnDispose)
        {
            _arena = arena;
            _node = node;
            _commandGetter = commandGetter;
            _parameterGetter = parameterGetter;
            _scheduler = scheduler;
            _cancelOnDispose = cancelOnDispose;
            _refreshAction = RefreshOnUiThread;

            _arena.AddEventListener(_node, EventKind.Click, OnClick);
            var initialized = false;
            try
            {
                _effect = new ReactiveEffect(SyncFromGetters, _scheduler);
                initialized = true;
            }
            finally
            {
                if (!initialized)
                {
                    DetachCurrentCommand(cancelIfRequested: false);
                    if (_arena.IsAlive(_node))
                    {
                        _arena.RemoveEventListener(_node, EventKind.Click, OnClick);
                    }
                }
            }
        }

        private void SyncFromGetters()
        {
            if (Volatile.Read(ref _disposed) != 0)
            {
                return;
            }

            var nextCommand = _commandGetter();
            var nextParameter = _parameterGetter is not null ? _parameterGetter() : null;
            _currentParameter = nextParameter;

            if (!ReferenceEquals(_currentCommand, nextCommand))
            {
                DetachCurrentCommand(cancelIfRequested: false);
                _currentCommand = nextCommand;
                if (_currentCommand is not null)
                {
                    _currentCommand.CanExecuteChanged += OnCanExecuteChanged;
                    if (_currentCommand is IAsyncRelayCommand asyncCommand)
                    {
                        asyncCommand.PropertyChanged += OnAsyncPropertyChanged;
                    }
                }
            }

            UpdateCommandState();
        }

        private void OnCanExecuteChanged(object? sender, EventArgs e)
            => ScheduleOrRefreshState();

        private void OnAsyncPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (IsRelevantAsyncCommandProperty(e.PropertyName))
            {
                ScheduleOrRefreshState();
            }
        }

        private void ScheduleOrRefreshState()
        {
            if (Volatile.Read(ref _disposed) != 0)
            {
                return;
            }

            if (_scheduler.CheckAccess())
            {
                RefreshStateUntracked();
            }
            else if (Interlocked.Exchange(ref _refreshQueued, 1) == 0)
            {
                _scheduler.PostToFrame(_refreshAction);
            }
        }

        private void RefreshOnUiThread()
        {
            Interlocked.Exchange(ref _refreshQueued, 0);
            RefreshStateUntracked();
        }

        private void RefreshStateUntracked()
        {
            if (Volatile.Read(ref _disposed) != 0 || !_arena.IsAlive(_node))
            {
                return;
            }

            if (_parameterGetter is not null)
            {
                using var shield = new Computed<object?>(_parameterGetter, _scheduler);
                _currentParameter = shield.Peek();
            }
            UpdateCommandState();
        }

        private void UpdateCommandState()
        {
            if (Volatile.Read(ref _disposed) != 0 || !_arena.IsAlive(_node))
            {
                return;
            }

            var isRunning = _currentCommand is IAsyncRelayCommand { IsRunning: true };
            var canExecute = _currentCommand is not null && _currentCommand.CanExecute(_currentParameter);
            _arena.SetStateFlag(_node, ElementStateFlags.Loading, isRunning);
            _arena.SetStateFlag(_node, ElementStateFlags.Disabled, !canExecute);
        }

        private void OnClick(RoutedEvent routedEvent)
        {
            if (Volatile.Read(ref _disposed) != 0 || !_arena.IsAlive(_node))
            {
                return;
            }

            if ((_arena.GetState(_node) & ElementStateFlags.Disabled) != 0)
            {
                return;
            }

            var cmd = _currentCommand;
            if (cmd is null)
            {
                return;
            }

            var param = _parameterGetter is not null ? _parameterGetter() : _currentParameter;
            if (cmd.CanExecute(param))
            {
                ExecuteCommandSafe(cmd, param);
            }
        }

        private void DetachCurrentCommand(bool cancelIfRequested)
        {
            if (_currentCommand is null) return;
            var cmd = _currentCommand;
            _currentCommand = null;

            cmd.CanExecuteChanged -= OnCanExecuteChanged;
            if (cmd is IAsyncRelayCommand asyncCommand)
            {
                asyncCommand.PropertyChanged -= OnAsyncPropertyChanged;
                if (cancelIfRequested && asyncCommand.CanBeCanceled)
                {
                    asyncCommand.Cancel();
                }
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            try
            {
                _effect.Dispose();
            }
            finally
            {
                DetachCurrentCommand(cancelIfRequested: _cancelOnDispose);
                if (_arena.IsAlive(_node))
                {
                    _arena.RemoveEventListener(_node, EventKind.Click, OnClick);
                }
            }
        }
    }

    private sealed class CancelCommandSubscription : IDisposable
    {
        private readonly NodeArena _arena;
        private readonly NodeId _node;
        private readonly IAsyncRelayCommand? _command;
        private readonly ReactiveScheduler _scheduler;
        private readonly Action _refreshAction;
        private int _refreshQueued;
        private int _disposed;

        public CancelCommandSubscription(
            NodeArena arena,
            NodeId node,
            IAsyncRelayCommand? command,
            ReactiveScheduler scheduler)
        {
            _arena = arena;
            _node = node;
            _command = command;
            _scheduler = scheduler;
            _refreshAction = RefreshOnUiThread;

            UpdateCancelState();
            if (_command is not null)
            {
                _command.PropertyChanged += OnPropertyChanged;
            }
            _arena.AddEventListener(_node, EventKind.Click, OnClick);
        }

        private void OnPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (Volatile.Read(ref _disposed) != 0 || !IsRelevantAsyncCommandProperty(e.PropertyName))
            {
                return;
            }

            if (_scheduler.CheckAccess())
            {
                UpdateCancelState();
            }
            else if (Interlocked.Exchange(ref _refreshQueued, 1) == 0)
            {
                _scheduler.PostToFrame(_refreshAction);
            }
        }

        private void RefreshOnUiThread()
        {
            Interlocked.Exchange(ref _refreshQueued, 0);
            UpdateCancelState();
        }

        private void UpdateCancelState()
        {
            if (Volatile.Read(ref _disposed) != 0 || !_arena.IsAlive(_node))
            {
                return;
            }

            var canCancel = _command is { CanBeCanceled: true };
            _arena.SetStateFlag(_node, ElementStateFlags.Disabled, !canCancel);
        }

        private void OnClick(RoutedEvent routedEvent)
        {
            if (Volatile.Read(ref _disposed) != 0 || !_arena.IsAlive(_node) || _command is null)
            {
                return;
            }

            if ((_arena.GetState(_node) & ElementStateFlags.Disabled) != 0)
            {
                return;
            }

            if (_command.CanBeCanceled)
            {
                _command.Cancel();
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            if (_command is not null)
            {
                _command.PropertyChanged -= OnPropertyChanged;
            }

            if (_arena.IsAlive(_node))
            {
                _arena.RemoveEventListener(_node, EventKind.Click, OnClick);
            }
        }
    }
}
