using SoftwareEngineering.BLL.Results;

namespace SoftwareEngineering.ViewModels.Services;

/// <summary>
/// Повідомлення користувачу. ViewModel не викликає MessageBox напряму: у програмі цей інтерфейс
/// реалізує вікно повідомлень WPF, а в тестах — мок, який лише запам'ятовує, що показали.
/// </summary>
public interface IDialogService
{
    void ShowError(Error error, string title);

    void ShowInfo(string message, string title);
}

public static class DialogServiceExtensions
{
    /// <summary>
    /// Те саме, що ShowIfFailed у вікнах: якщо дія не вдалась — показати помилку і повернути true.
    /// </summary>
    public static bool ShowIfFailed(this IDialogService dialogs, Result result, string title)
    {
        if (result.IsSuccess)
        {
            return false;
        }

        dialogs.ShowError(result.Error!, title);
        return true;
    }
}
