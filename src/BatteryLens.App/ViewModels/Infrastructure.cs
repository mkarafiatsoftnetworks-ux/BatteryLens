using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;

namespace BatteryLens.App.ViewModels;

public abstract class ObservableObject : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    /// <summary>Sets the field and notifies only when the value really changed, so the UI does not flicker.</summary>
    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        OnPropertyChanged(name);
        return true;
    }
}

public sealed class RelayCommand : ICommand
{
    private readonly Action<object?> _execute;

    public RelayCommand(Action<object?> execute) => _execute = execute;

    public RelayCommand(Action execute) => _execute = _ => execute();

    public event EventHandler? CanExecuteChanged { add { } remove { } }

    public bool CanExecute(object? parameter) => true;

    public void Execute(object? parameter) => _execute(parameter);
}

public interface IClipboardService
{
    bool SetText(string text);
}

public enum AppTheme
{
    System,
    Light,
    Dark,
}

public sealed record ThemeOption(string Title, AppTheme Theme);

public sealed record IntervalOption(string Title, TimeSpan Interval);

/// <summary>Key is null for real hardware, otherwise a simulation scenario key.</summary>
public sealed record DataSourceOption(string Title, string? Key);

/// <summary>Visible when the bound text is not empty.</summary>
public sealed class NonEmptyToVisibilityConverter : System.Windows.Data.IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture) =>
        value is string s && s.Length > 0 ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;

    public object ConvertBack(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture) =>
        throw new NotSupportedException();
}
