using System.Windows.Input;
using WowUI.Core;
using WowUI.Reactive;

namespace WowUI.Mvvm;

/// <summary>
/// Zero-reflection <see cref="ICommand"/> binding helpers connecting MVVM commands directly to
/// <see cref="NodeArena"/> <see cref="ElementStateFlags.Disabled"/> state and <see cref="EventKind.Click"/> dispatch.
/// </summary>
public static class CommandBinding
{
    /// <summary>
    /// Binds a static <see cref="ICommand"/> and optional static <paramref name="parameter"/> to <paramref name="node"/>:
    /// syncs <see cref="ICommand.CanExecute"/> to <see cref="ElementStateFlags.Disabled"/>, updates automatically on
    /// <see cref="ICommand.CanExecuteChanged"/> (marshalling background notifications to <paramref name="scheduler"/>),
    /// executes the command on <see cref="EventKind.Click"/> when enabled, and cleanly detaches on disposal.
    /// </summary>
    public static IDisposable BindCommand(
        NodeArena arena,
        NodeId node,
        ICommand? command,
        object? parameter = null,
        ReactiveScheduler? scheduler = null)
    {
        ArgumentNullException.ThrowIfNull(arena);
        _ = arena.GetDirty(node);
        var targetScheduler = scheduler ?? ReactiveScheduler.Current;
        return new StaticCommandSubscription(arena, node, command, parameter, targetScheduler);
    }

    /// <summary>
    /// Binds a static <see cref="ICommand"/> with a reactive/dynamic <paramref name="parameterGetter"/> to <paramref name="node"/>.
    /// </summary>
    public static IDisposable BindCommand(
        NodeArena arena,
        NodeId node,
        ICommand? command,
        Func<object?> parameterGetter,
        ReactiveScheduler? scheduler = null)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(parameterGetter);
        _ = arena.GetDirty(node);
        var targetScheduler = scheduler ?? ReactiveScheduler.Current;
        return new ReactiveCommandSubscription(arena, node, () => command, parameterGetter, targetScheduler);
    }

    /// <summary>
    /// Binds a reactive <paramref name="commandGetter"/> and optional <paramref name="parameterGetter"/> to <paramref name="node"/>.
    /// Automatically re-subscribes <see cref="ICommand.CanExecuteChanged"/> when the command instance changes.
    /// </summary>
    public static IDisposable BindCommand(
        NodeArena arena,
        NodeId node,
        Func<ICommand?> commandGetter,
        Func<object?>? parameterGetter = null,
        ReactiveScheduler? scheduler = null)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(commandGetter);
        _ = arena.GetDirty(node);
        var targetScheduler = scheduler ?? ReactiveScheduler.Current;
        return new ReactiveCommandSubscription(arena, node, commandGetter, parameterGetter, targetScheduler);
    }

    private sealed class StaticCommandSubscription : IDisposable
    {
        private readonly NodeArena _arena;
        private readonly NodeId _node;
        private readonly ICommand? _command;
        private readonly object? _parameter;
        private readonly ReactiveScheduler _scheduler;
        private bool _disposed;

        public StaticCommandSubscription(
            NodeArena arena,
            NodeId node,
            ICommand? command,
            object? parameter,
            ReactiveScheduler scheduler)
        {
            _arena = arena;
            _node = node;
            _command = command;
            _parameter = parameter;
            _scheduler = scheduler;

            UpdateDisabledState();
            if (_command is not null)
            {
                _command.CanExecuteChanged += OnCanExecuteChanged;
            }
            _arena.AddEventListener(_node, EventKind.Click, OnClick);
        }

        private void OnCanExecuteChanged(object? sender, EventArgs e)
        {
            if (_disposed)
            {
                return;
            }

            if (_scheduler.CheckAccess())
            {
                UpdateDisabledState();
            }
            else
            {
                _scheduler.PostToFrame(UpdateDisabledState);
            }
        }

        private void UpdateDisabledState()
        {
            if (_disposed || !_arena.IsAlive(_node))
            {
                return;
            }

            var canExecute = _command is not null && _command.CanExecute(_parameter);
            _arena.SetStateFlag(_node, ElementStateFlags.Disabled, !canExecute);
        }

        private void OnClick(RoutedEvent routedEvent)
        {
            if (_disposed || !_arena.IsAlive(_node) || _command is null)
            {
                return;
            }

            if ((_arena.GetState(_node) & ElementStateFlags.Disabled) != 0)
            {
                return;
            }

            if (_command.CanExecute(_parameter))
            {
                _command.Execute(_parameter);
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;

            if (_command is not null)
            {
                _command.CanExecuteChanged -= OnCanExecuteChanged;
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
        private readonly ReactiveEffect _effect;
        private ICommand? _currentCommand;
        private object? _currentParameter;
        private bool _disposed;

        public ReactiveCommandSubscription(
            NodeArena arena,
            NodeId node,
            Func<ICommand?> commandGetter,
            Func<object?>? parameterGetter,
            ReactiveScheduler scheduler)
        {
            _arena = arena;
            _node = node;
            _commandGetter = commandGetter;
            _parameterGetter = parameterGetter;
            _scheduler = scheduler;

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
                    if (_currentCommand is not null)
                    {
                        _currentCommand.CanExecuteChanged -= OnCanExecuteChanged;
                        _currentCommand = null;
                    }
                    if (_arena.IsAlive(_node))
                    {
                        _arena.RemoveEventListener(_node, EventKind.Click, OnClick);
                    }
                }
            }
        }

        private void SyncFromGetters()
        {
            if (_disposed)
            {
                return;
            }

            var nextCommand = _commandGetter();
            var nextParameter = _parameterGetter is not null ? _parameterGetter() : null;
            _currentParameter = nextParameter;

            if (!ReferenceEquals(_currentCommand, nextCommand))
            {
                if (_currentCommand is not null)
                {
                    _currentCommand.CanExecuteChanged -= OnCanExecuteChanged;
                }
                _currentCommand = nextCommand;
                if (_currentCommand is not null)
                {
                    _currentCommand.CanExecuteChanged += OnCanExecuteChanged;
                }
            }

            UpdateDisabledState();
        }

        private void OnCanExecuteChanged(object? sender, EventArgs e)
        {
            if (_disposed)
            {
                return;
            }

            if (_scheduler.CheckAccess())
            {
                RefreshDisabledStateUntracked();
            }
            else
            {
                _scheduler.PostToFrame(RefreshDisabledStateUntracked);
            }
        }

        private void RefreshDisabledStateUntracked()
        {
            if (_disposed || !_arena.IsAlive(_node))
            {
                return;
            }

            if (_parameterGetter is not null)
            {
                using var shield = new Computed<object?>(_parameterGetter, _scheduler);
                _currentParameter = shield.Peek();
            }
            UpdateDisabledState();
        }

        private void UpdateDisabledState()
        {
            if (_disposed || !_arena.IsAlive(_node))
            {
                return;
            }

            var canExecute = _currentCommand is not null && _currentCommand.CanExecute(_currentParameter);
            _arena.SetStateFlag(_node, ElementStateFlags.Disabled, !canExecute);
        }

        private void OnClick(RoutedEvent routedEvent)
        {
            if (_disposed || !_arena.IsAlive(_node))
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
                cmd.Execute(param);
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;

            try
            {
                _effect.Dispose();
            }
            finally
            {
                if (_currentCommand is not null)
                {
                    _currentCommand.CanExecuteChanged -= OnCanExecuteChanged;
                    _currentCommand = null;
                }
                if (_arena.IsAlive(_node))
                {
                    _arena.RemoveEventListener(_node, EventKind.Click, OnClick);
                }
            }
        }
    }
}
