using System.Windows.Input;

namespace UpLive.App.ViewModels;

public sealed class RelayCommand : ICommand
{
    private readonly Func<object?, Task>? _async;
    private readonly Action<object?>? _sync;
    private readonly Func<object?, bool>? _can;
    private bool _running;

    public RelayCommand(Action<object?> sync, Func<object?, bool>? can = null) { _sync = sync; _can = can; }
    public RelayCommand(Func<object?, Task> async, Func<object?, bool>? can = null) { _async = async; _can = can; }

    public bool CanExecute(object? parameter) => !_running && (_can?.Invoke(parameter) ?? true);
    public event EventHandler? CanExecuteChanged;
    public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);

    public async void Execute(object? parameter)
    {
        if (!CanExecute(parameter)) return;
        try
        {
            _running = true; RaiseCanExecuteChanged();
            if (_async != null) await _async(parameter);
            else _sync?.Invoke(parameter);
        }
        finally { _running = false; RaiseCanExecuteChanged(); }
    }
}