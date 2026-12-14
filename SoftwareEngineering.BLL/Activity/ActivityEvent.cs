using SoftwareEngineering.DAL.Entities;
using SoftwareEngineering.DAL.Enums;

namespace SoftwareEngineering.BLL.Activity;

/// <summary>
/// Подія для запису в історію змін. Сервіс створює її після успішної дії й передає в IActivityRecorder.
/// </summary>
public sealed record ActivityEvent(Guid ProjectId, ActivityAction Action, Guid? ActorId)
{
    public Guid? TaskId { get; init; }

    public string? TaskTitle { get; init; }

    public Guid? TargetUserId { get; init; }

    public string? OldValue { get; init; }

    public string? NewValue { get; init; }

    /// <summary>
    /// Подія про завдання: проєкт, посилання на завдання і знімок «PL-12 · Назва».
    /// </summary>
    public static ActivityEvent ForTask(TaskItem task, ActivityAction action, Guid actorId)
    {
        return new ActivityEvent(task.ProjectId, action, actorId)
        {
            TaskId = task.Id,
            TaskTitle = DescribeTask(task),
        };
    }

    /// <summary>
    /// Завдання вже видалене: посилання на нього не ставимо (інакше зовнішній ключ відмовить), лише знімок назви.
    /// </summary>
    public static ActivityEvent ForDeletedTask(TaskItem task, Guid actorId)
    {
        return new ActivityEvent(task.ProjectId, ActivityAction.TaskDeleted, actorId)
        {
            TaskTitle = DescribeTask(task),
        };
    }

    public static string DescribeTask(TaskItem task)
    {
        return string.IsNullOrWhiteSpace(task.TaskCode) ? task.Title : $"{task.TaskCode} · {task.Title}";
    }

    /// <summary>
    /// Дату пишемо у форматі ISO (UTC), а в місцевий час переводить уже форматер під час показу.
    /// </summary>
    public static string? FormatDate(DateTime? value)
    {
        return value?.ToUniversalTime().ToString("O");
    }
}
