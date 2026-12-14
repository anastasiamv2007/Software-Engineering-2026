using System.Windows.Input;

namespace SoftwareEngineering.ViewModels.Commands;

/// <summary>
/// Команда для кнопки: у XAML пишемо Command="{Binding RefreshCommand}" замість Click="..." в коді вікна.
/// Поки дія виконується, CanExecute повертає false — WPF сам вимикає кнопку, і подвійне натискання
/// не запустить запит двічі (раніше для цього був UiBusy у коді вікна).
/// </summary>
public sealed class AsyncRelayCommand : ICommand
{
    private readonly Func<Task> execute;
    private readonly Func<bool>? canExecute;

    public AsyncRelayCommand(Func<Task> execute, Func<bool>? canExecute = null)
    {
        this.execute = execute ?? throw new ArgumentNullException(nameof(execute));
        this.canExecute = canExecute;
    }

    public event EventHandler? CanExecuteChanged;

    public bool IsRunning { get; private set; }

    public bool CanExecute(object? parameter)
    {
        return !this.IsRunning && (this.canExecute?.Invoke() ?? true);
    }

    // ICommand вимагає void. Виняток, якщо він станеться, дійде до глобального обробника в App.
    public async void Execute(object? parameter)
    {
        await this.ExecuteAsync();
    }

    /// <summary>
    /// Те саме, що натискання кнопки, але з Task — щоб тести могли дочекатися результату.
    /// </summary>
    public async Task ExecuteAsync()
    {
        if (!this.CanExecute(null))
        {
            return;
        }

        this.IsRunning = true;
        this.RaiseCanExecuteChanged();
        try
        {
            await this.execute();
        }
        finally
        {
            this.IsRunning = false;
            this.RaiseCanExecuteChanged();
        }
    }

    /// <summary>
    /// Попросити WPF перепитати CanExecute (наприклад, коли змінилась умова «є ще події»).
    /// </summary>
    public void RaiseCanExecuteChanged()
    {
        this.CanExecuteChanged?.Invoke(this, EventArgs.Empty);
    }
}
