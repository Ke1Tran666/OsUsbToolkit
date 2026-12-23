using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text;
using System.Windows.Input;

namespace OsUsbToolkit.App.Infrastructure;

/// <summary>
/// Ring-bounded log buffer that caps memory usage regardless of session length.
/// </summary>
public sealed class BoundedLogBuffer
{
    private readonly Queue<string> _lines;
    private readonly int _maxLines;
    private string _cachedText = string.Empty;
    private bool _dirty;

    public BoundedLogBuffer(int maxLines = 200)
    {
        _maxLines = Math.Max(20, maxLines);
        _lines = new Queue<string>(_maxLines);
    }

    public void AppendLine(string line)
    {
        if (_lines.Count >= _maxLines)
        {
            _lines.Dequeue();
        }
        _lines.Enqueue(line);
        _dirty = true;
    }

    public string Text
    {
        get
        {
            if (!_dirty) return _cachedText;
            var sb = new StringBuilder(_lines.Count * 64);
            foreach (var line in _lines)
            {
                sb.AppendLine(line);
            }
            _cachedText = sb.ToString();
            _dirty = false;
            return _cachedText;
        }
    }
}

public abstract class ObservableObject : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected bool SetProperty<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}

public class RelayCommand : ICommand
{
    private readonly Action<object?> _execute;
    private readonly Func<object?, bool>? _canExecute;

    public RelayCommand(Action<object?> execute, Func<object?, bool>? canExecute = null)
    {
        _execute = execute;
        _canExecute = canExecute;
    }

    public event EventHandler? CanExecuteChanged
    {
        add => CommandManager.RequerySuggested += value;
        remove => CommandManager.RequerySuggested -= value;
    }

    public bool CanExecute(object? parameter) => _canExecute == null || _canExecute(parameter);
    public void Execute(object? parameter) => _execute(parameter);
}

public class AsyncRelayCommand : ICommand
{
    private readonly Func<Task> _execute;
    private readonly Func<bool>? _canExecute;
    private bool _isExecuting;

    public AsyncRelayCommand(Func<Task> execute, Func<bool>? canExecute = null)
    {
        _execute = execute;
        _canExecute = canExecute;
    }

    public event EventHandler? CanExecuteChanged
    {
        add => CommandManager.RequerySuggested += value;
        remove => CommandManager.RequerySuggested -= value;
    }

    public bool CanExecute(object? parameter) => !_isExecuting && (_canExecute == null || _canExecute());

    public async void Execute(object? parameter)
    {
        if (!CanExecute(parameter)) return;
        _isExecuting = true;
        CommandManager.InvalidateRequerySuggested();
        try
        {
            await _execute();
        }
        finally
        {
            _isExecuting = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }
}
