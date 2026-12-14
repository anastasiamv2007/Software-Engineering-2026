using System.Windows;
using SoftwareEngineering.BLL.Results;
using SoftwareEngineering.ViewModels.Services;

namespace SoftwareEngineering.Client;

/// <summary>
/// Реалізація IDialogService для WPF: ViewModel просить «покажи помилку», а показує її MessageBox тут.
/// </summary>
internal sealed class DialogService : IDialogService
{
    public void ShowError(Error error, string title)
    {
        // Як у ResultMessages: непередбачена помилка — червона іконка; валідація, права, «не знайдено» — попередження
        var icon = error.Type == ErrorType.Unexpected ? MessageBoxImage.Error : MessageBoxImage.Warning;
        MessageBox.Show(error.Message, title, MessageBoxButton.OK, icon);
    }

    public void ShowInfo(string message, string title)
    {
        MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Information);
    }
}
