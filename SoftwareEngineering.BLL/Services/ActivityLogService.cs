using SoftwareEngineering.BLL.Activity;
using SoftwareEngineering.BLL.Interfaces;
using SoftwareEngineering.BLL.Models;
using SoftwareEngineering.BLL.Results;
using SoftwareEngineering.DAL.Entities;
using SoftwareEngineering.DAL.Repositories;

namespace SoftwareEngineering.BLL.Services;

/// <summary>
/// Читання історії змін (№12). Запис робить IActivityRecorder у кожному сервісі після успішної дії.
/// </summary>
public class ActivityLogService : BaseService, IActivityLogService
{
    public const int MaxPageSize = 200;

    private readonly IActivityLogRepository activityLogRepository;
    private readonly ITaskRepository taskRepository;
    private readonly IProjectRepository projectRepository;

    public ActivityLogService(IActivityLogRepository activityLogRepository, ITaskRepository taskRepository, IProjectRepository projectRepository)
    {
        this.activityLogRepository = activityLogRepository;
        this.taskRepository = taskRepository;
        this.projectRepository = projectRepository;
    }

    public async Task<Result<IReadOnlyList<ActivityEntryModel>>> GetTaskHistoryAsync(Guid taskId, Guid currentUserId)
    {
        if (taskId == Guid.Empty || currentUserId == Guid.Empty)
        {
            return this.Fail<IReadOnlyList<ActivityEntryModel>>(ErrorType.Validation, "Не вказано завдання або користувача.");
        }

        var task = await this.taskRepository.GetByIdAsync(taskId);
        if (task is null)
        {
            return this.Fail<IReadOnlyList<ActivityEntryModel>>(ErrorType.NotFound, "Завдання не знайдено.");
        }

        // Історію бачать усі учасники проєкту, зокрема Читач
        if (await this.projectRepository.GetMemberRoleAsync(task.ProjectId, currentUserId) is null)
        {
            return this.Fail<IReadOnlyList<ActivityEntryModel>>(ErrorType.Forbidden, "Історія завдання доступна лише учасникам проєкту.");
        }

        var logs = await this.activityLogRepository.GetByTaskAsync(taskId);
        return Result.Ok(ToModels(logs));
    }

    public async Task<Result<IReadOnlyList<ActivityEntryModel>>> GetFeedAsync(Guid currentUserId, Guid? projectId = null, long? beforeId = null, int take = 50)
    {
        if (currentUserId == Guid.Empty)
        {
            return this.Fail<IReadOnlyList<ActivityEntryModel>>(ErrorType.Validation, "Ідентифікатор користувача не вказано.");
        }

        if (take is < 1 or > MaxPageSize)
        {
            return this.Fail<IReadOnlyList<ActivityEntryModel>>(ErrorType.Validation, $"За раз можна отримати від 1 до {MaxPageSize} подій.");
        }

        if (projectId.HasValue && await this.projectRepository.GetMemberRoleAsync(projectId.Value, currentUserId) is null)
        {
            return this.Fail<IReadOnlyList<ActivityEntryModel>>(ErrorType.Forbidden, "Історія проєкту доступна лише його учасникам.");
        }

        // Сам запит у репозиторії теж відсікає чужі проєкти — перевірка вище лише дає зрозуміле повідомлення
        var logs = await this.activityLogRepository.GetFeedAsync(currentUserId, projectId, beforeId, take);
        return Result.Ok(ToModels(logs));
    }

    public async Task<Result<IReadOnlyList<ActivityEntryModel>>> GetEventsAfterAsync(Guid currentUserId, long afterId, int take = 100)
    {
        if (currentUserId == Guid.Empty)
        {
            return this.Fail<IReadOnlyList<ActivityEntryModel>>(ErrorType.Validation, "Ідентифікатор користувача не вказано.");
        }

        if (afterId < 0 || take is < 1 or > MaxPageSize)
        {
            return this.Fail<IReadOnlyList<ActivityEntryModel>>(ErrorType.Validation, "Некоректні параметри запиту подій.");
        }

        var logs = await this.activityLogRepository.GetAfterAsync(currentUserId, afterId, take);
        return Result.Ok(ToModels(logs));
    }

    public static ActivityEntryModel ToModel(ActivityLog log)
    {
        return new ActivityEntryModel
        {
            Id = log.Id,
            ProjectId = log.ProjectId,
            ProjectName = log.Project?.Name,
            TaskId = log.TaskId,
            TaskTitle = log.TaskTitle,
            ActorName = log.Actor?.FullName ?? ActivityFormatter.UnknownUser,
            Action = log.Action,
            Text = ActivityFormatter.Describe(log.Action, log.OldValue, log.NewValue, log.TargetUser?.FullName),
            CreatedAt = log.CreatedAt,
        };
    }

    private static IReadOnlyList<ActivityEntryModel> ToModels(IEnumerable<ActivityLog> logs)
    {
        return logs.Select(ToModel).ToList();
    }
}
