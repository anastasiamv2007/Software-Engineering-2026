using Serilog;
using SoftwareEngineering.DAL.Configurations;
using SoftwareEngineering.DAL.Entities;
using SoftwareEngineering.DAL.Repositories;

namespace SoftwareEngineering.BLL.Activity;

/// <summary>
/// Записує події історії змін. Сервіси викликають його після успішної дії — явно, поруч із Logger.Information.
/// Чому не автоматично: тригер у БД не знає, хто натиснув кнопку (усі клієнти ходять під одним логіном БД),
/// а перехоплювач збереження EF бачить змінені поля, але не саму дію («відправлено на перевірку»).
/// </summary>
public interface IActivityRecorder
{
    Task RecordAsync(ActivityEvent activity);
}

public sealed class ActivityRecorder : IActivityRecorder
{
    private readonly IActivityLogRepository repository;

    public ActivityRecorder(IActivityLogRepository repository)
    {
        this.repository = repository;
    }

    public async Task RecordAsync(ActivityEvent activity)
    {
        await this.repository.AddAsync(new ActivityLog
        {
            ProjectId = activity.ProjectId,
            TaskId = activity.TaskId,
            TaskTitle = Truncate(activity.TaskTitle, ActivityLogConfiguration.MaxTaskTitleLength),
            ActorId = activity.ActorId,
            TargetUserId = activity.TargetUserId,
            Action = activity.Action,
            OldValue = Truncate(activity.OldValue, ActivityLogConfiguration.MaxValueLength),
            NewValue = Truncate(activity.NewValue, ActivityLogConfiguration.MaxValueLength),
        });

        Log.ForContext<ActivityRecorder>().Debug(
            "Історія змін: {Action} у проєкті {ProjectId}, завдання {TaskId}, автор {ActorId}",
            activity.Action,
            activity.ProjectId,
            activity.TaskId,
            activity.ActorId);
    }

    // Довгий коментар чи опис у історії не потрібен повністю — достатньо початку
    private static string? Truncate(string? value, int maxLength)
    {
        if (value is null || value.Length <= maxLength)
        {
            return value;
        }

        return value[..(maxLength - 1)] + "…";
    }
}

/// <summary>
/// «Нічого не записувати». Підставляється, коли сервіс створено без журналу (наприклад, у старих тестах),
/// щоб у коді сервісів не було перевірок на null.
/// </summary>
public sealed class NoActivityRecorder : IActivityRecorder
{
    public static readonly NoActivityRecorder Instance = new();

    private NoActivityRecorder()
    {
    }

    public Task RecordAsync(ActivityEvent activity)
    {
        return Task.CompletedTask;
    }
}
