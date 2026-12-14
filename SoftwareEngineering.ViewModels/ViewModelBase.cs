using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace SoftwareEngineering.ViewModels;

/// <summary>
/// Основа всіх ViewModel. INotifyPropertyChanged — це «дзвіночок» для WPF:
/// коли властивість змінилась, Binding у XAML отримує подію і сам оновлює екран.
/// Тому ViewModel не пише в TextBox, а лише змінює свої властивості.
/// </summary>
public abstract class ViewModelBase : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>
    /// Записує нове значення в поле і повідомляє екран. Повертає false, якщо значення не змінилось
    /// (тоді нічого не перемальовується). Назву властивості компілятор підставляє сам ([CallerMemberName]).
    /// </summary>
    protected bool SetProperty<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        this.OnPropertyChanged(propertyName);
        return true;
    }

    protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        this.PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
