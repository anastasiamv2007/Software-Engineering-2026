using System.Globalization;
using SoftwareEngineering.DAL.Enums;

namespace SoftwareEngineering.BLL.Activity;

/// <summary>
/// Перетворює подію на текст для людини. Чиста функція: у БД лежать дія і значення,
/// а формулювання живе тут — його можна змінити без міграцій і легко протестувати.
/// Тексти безособові («Дедлайн змінено»), а автор показується окремо — так не треба вгадувати рід автора.
/// </summary>
public static class ActivityFormatter
{
    public const string UnknownUser = "Невідомий користувач";

    private static readonly CultureInfo Ukrainian = CultureInfo.GetCultureInfo("uk-UA");

    public static string Describe(ActivityAction action, string? oldValue, string? newValue, string? targetName)
    {
        var target = string.IsNullOrWhiteSpace(targetName) ? "користувача" : targetName;

        return action switch
        {
            ActivityAction.TaskCreated => "Створено завдання",
            ActivityAction.TaskCopied => $"Створено копією завдання «{oldValue}»",
            ActivityAction.TaskRenamed => $"Назву змінено: «{oldValue}» → «{newValue}»",
            ActivityAction.DescriptionChanged => "Опис змінено",
            ActivityAction.PriorityChanged => $"Пріоритет: {Priority(oldValue)} → {Priority(newValue)}",
            ActivityAction.CategoryChanged => $"Категорія: {Category(oldValue)} → {Category(newValue)}",
            ActivityAction.StatusChanged => $"Статус: {Status(oldValue)} → {Status(newValue)}",
            ActivityAction.DeadlineChanged => $"Дедлайн: {Date(oldValue)} → {Date(newValue)}",
            ActivityAction.Assigned => $"Призначено виконавця: {target}",
            ActivityAction.Unassigned => $"Знято виконавця: {target}",
            ActivityAction.TaskDeleted => "Завдання видалено",
            ActivityAction.SubtaskAdded => $"Додано підзадачу «{newValue}»",
            ActivityAction.SubtaskCompleted => $"Підзадачу «{newValue}» виконано",
            ActivityAction.SubtaskReopened => $"Підзадачу «{newValue}» знову відкрито",
            ActivityAction.SubtaskDeleted => $"Видалено підзадачу «{oldValue}»",
            ActivityAction.CommentAdded => $"Коментар: «{newValue}»",
            ActivityAction.CommentDeleted => "Видалено коментар",
            ActivityAction.SubmittedForReview => "Відправлено на перевірку",
            ActivityAction.Approved => "Перевірку пройдено: завдання виконано",
            ActivityAction.ReturnedForRevision => $"Повернуто на доопрацювання: «{newValue}»",
            ActivityAction.ProjectRenamed => $"Проєкт перейменовано: «{oldValue}» → «{newValue}»",
            ActivityAction.MemberAdded => $"Додано учасника: {target}",
            ActivityAction.MemberRemoved => $"Вилучено учасника: {target}",
            ActivityAction.MemberLeft => "Учасник покинув проєкт",
            ActivityAction.RoleChanged => $"Роль {target}: {Role(oldValue)} → {Role(newValue)}",
            ActivityAction.OwnershipTransferred => $"Власність проєкту передано: {target}",
            _ => action.ToString(),
        };
    }

    public static string Status(string? value) => Enum.TryParse<TaskItemStatus>(value, out var status)
        ? status switch
        {
            TaskItemStatus.Todo => "До виконання",
            TaskItemStatus.InProgress => "В роботі",
            TaskItemStatus.InReview => "На перевірці",
            TaskItemStatus.NeedsRevision => "На доопрацюванні",
            TaskItemStatus.Done => "Виконано",
            _ => status.ToString(),
        }
        : "—";

    public static string Priority(string? value) => Enum.TryParse<TaskPriority>(value, out var priority)
        ? priority switch
        {
            TaskPriority.High => "Високий",
            TaskPriority.Medium => "Середній",
            TaskPriority.Low => "Низький",
            _ => priority.ToString(),
        }
        : "—";

    public static string Role(string? value) => Enum.TryParse<ProjectRole>(value, out var role)
        ? role switch
        {
            ProjectRole.Owner => "Власник",
            ProjectRole.CoOwner => "Співвласник",
            ProjectRole.CoExecutor => "Співвиконавець",
            ProjectRole.Reviewer => "Читач",
            _ => role.ToString(),
        }
        : "—";

    // Дата зберігається в ISO (UTC); показуємо в місцевому часі
    public static string Date(string? value) => DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var date)
        ? date.ToLocalTime().ToString("dd.MM.yyyy HH:mm", Ukrainian)
        : "без дедлайну";

    private static string Category(string? value) => string.IsNullOrWhiteSpace(value) ? "без категорії" : $"«{value}»";
}
