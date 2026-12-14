using SoftwareEngineering.BLL.Activity;
using SoftwareEngineering.BLL.Interfaces;
using SoftwareEngineering.BLL.Models;
using SoftwareEngineering.BLL.Results;
using SoftwareEngineering.DAL.Entities;
using SoftwareEngineering.DAL.Enums;
using SoftwareEngineering.DAL.Repositories;

namespace SoftwareEngineering.BLL.Services;

public class SubtaskService : BaseService, ISubtaskService
{
    public const int MaxTitleLength = 200;

    private readonly ISubtaskRepository subtaskRepository;
    private readonly ITaskRepository taskRepository;
    private readonly IProjectRepository projectRepository;
    private readonly IActivityRecorder activity;

    // activity необов'язковий: DI передає справжній журнал, а тести, яким історія не важлива, можуть його не задавати
    public SubtaskService(ISubtaskRepository subtaskRepository, ITaskRepository taskRepository, IProjectRepository projectRepository, IActivityRecorder? activity = null)
    {
        this.activity = activity ?? NoActivityRecorder.Instance;
        this.subtaskRepository = subtaskRepository;
        this.taskRepository = taskRepository;
        this.projectRepository = projectRepository;
    }

    public async Task<Result<IReadOnlyList<SubtaskModel>>> GetByTaskAsync(Guid taskId, Guid currentUserId)
    {
        var access = await this.GetAccessAsync(taskId, currentUserId);
        if (access.Error is { } error)
        {
            return this.Fail<IReadOnlyList<SubtaskModel>>(error.Type, error.Message);
        }

        if (!access.CanView)
        {
            return this.Fail<IReadOnlyList<SubtaskModel>>(ErrorType.Forbidden, "Переглядати підзадачі можуть лише учасники проєкту.");
        }

        var subtasks = await this.subtaskRepository.GetByTaskIdAsync(taskId);
        IReadOnlyList<SubtaskModel> models = subtasks.Select(ToModel).ToList();
        return Result.Ok(models);
    }

    public async Task<Result<SubtaskModel>> AddAsync(Guid taskId, string title, Guid currentUserId)
    {
        var trimmedTitle = title?.Trim() ?? string.Empty;
        if (trimmedTitle.Length == 0)
        {
            return this.Fail<SubtaskModel>(ErrorType.Validation, "Назва підзадачі не може бути порожньою.");
        }

        if (trimmedTitle.Length > MaxTitleLength)
        {
            return this.Fail<SubtaskModel>(ErrorType.Validation, $"Назва підзадачі не повинна перевищувати {MaxTitleLength} символів.");
        }

        var access = await this.GetAccessAsync(taskId, currentUserId);
        if (access.Error is { } error)
        {
            return this.Fail<SubtaskModel>(error.Type, error.Message);
        }

        if (!access.CanAdd)
        {
            return this.Fail<SubtaskModel>(ErrorType.Forbidden, "Додавати підзадачі можуть власник, співвласники та співвиконавці проєкту.");
        }

        var subtask = new Subtask
        {
            Id = Guid.NewGuid(),
            TaskId = taskId,
            Title = trimmedTitle,
            IsCompleted = false,
        };

        await this.subtaskRepository.AddAsync(subtask);
        this.Logger.Information("Користувач {UserId} створив підзадачу {SubtaskId} для завдання {TaskId}", currentUserId, subtask.Id, taskId);
        await this.activity.RecordAsync(ActivityEvent.ForTask(access.Task!, ActivityAction.SubtaskAdded, currentUserId) with { NewValue = subtask.Title });

        return Result.Ok(ToModel(subtask));
    }

    public async Task<Result<SubtaskModel>> SetCompletedAsync(Guid subtaskId, bool isCompleted, Guid currentUserId)
    {
        var subtask = await this.subtaskRepository.GetByIdAsync(subtaskId);
        if (subtask is null)
        {
            return this.Fail<SubtaskModel>(ErrorType.NotFound, "Підзадачу не знайдено. Можливо, її вже видалили.");
        }

        var access = await this.GetAccessAsync(subtask.TaskId, currentUserId);
        if (access.Error is { } error)
        {
            return this.Fail<SubtaskModel>(error.Type, error.Message);
        }

        if (!access.CanTick)
        {
            return this.Fail<SubtaskModel>(ErrorType.Forbidden, "Відмічати підзадачі можуть керівники й співвиконавці проєкту, а Читач — лише у завданні, де він виконавець.");
        }

        if (subtask.IsCompleted == isCompleted)
        {
            return Result.Ok(ToModel(subtask));
        }

        subtask.IsCompleted = isCompleted;
        await this.subtaskRepository.UpdateAsync(subtask);
        this.Logger.Information(
            "Користувач {UserId} змінив стан підзадачі {SubtaskId} на {IsCompleted}",
            currentUserId,
            subtaskId,
            isCompleted);
        await this.activity.RecordAsync(
            ActivityEvent.ForTask(access.Task!, isCompleted ? ActivityAction.SubtaskCompleted : ActivityAction.SubtaskReopened, currentUserId) with
            {
                NewValue = subtask.Title,
            });

        return Result.Ok(ToModel(subtask));
    }

    public async Task<Result> DeleteAsync(Guid subtaskId, Guid currentUserId)
    {
        var subtask = await this.subtaskRepository.GetByIdAsync(subtaskId);
        if (subtask is null)
        {
            return this.Fail(ErrorType.NotFound, "Підзадачу не знайдено. Можливо, її вже видалили.");
        }

        var access = await this.GetAccessAsync(subtask.TaskId, currentUserId);
        if (access.Error is { } error)
        {
            return this.Fail(error.Type, error.Message);
        }

        if (!access.CanManage)
        {
            return this.Fail(ErrorType.Forbidden, "Видаляти підзадачі може лише автор завдання, власник або співвласник проєкту.");
        }

        await this.subtaskRepository.DeleteAsync(subtaskId);
        this.Logger.Information("Користувач {UserId} видалив підзадачу {SubtaskId}", currentUserId, subtaskId);
        await this.activity.RecordAsync(ActivityEvent.ForTask(access.Task!, ActivityAction.SubtaskDeleted, currentUserId) with { OldValue = subtask.Title });

        return Result.Ok();
    }

    private static SubtaskModel ToModel(Subtask subtask)
    {
        return new SubtaskModel
        {
            Id = subtask.Id,
            TaskId = subtask.TaskId,
            Title = subtask.Title,
            IsCompleted = subtask.IsCompleted,
        };
    }

    /// <summary>
    /// Права користувача щодо підзадач завдання — ті самі правила, що й для самих завдань у TaskService.
    /// </summary>
    private async Task<TaskAccess> GetAccessAsync(Guid taskId, Guid userId)
    {
        if (taskId == Guid.Empty || userId == Guid.Empty)
        {
            return TaskAccess.Failed(ErrorType.Validation, "Не вказано завдання або користувача.");
        }

        var task = await this.taskRepository.GetByIdAsync(taskId);
        if (task is null)
        {
            return TaskAccess.Failed(ErrorType.NotFound, "Завдання не знайдено або його вже видалено.");
        }

        var role = await this.projectRepository.GetMemberRoleAsync(task.ProjectId, userId);
        var isTaskOwner = task.OwnerId == userId;
        var isAssignee = task.AssigneeId == userId;

        return new TaskAccess(
            CanView: role != null || isTaskOwner || isAssignee,
            CanAdd: ProjectPermissions.CanAddSubtasks(role),
            CanTick: ProjectPermissions.CanProgressTask(role, isAssignee),
            CanManage: ProjectPermissions.IsManager(role) || isTaskOwner,
            Error: null,
            Task: task);
    }

    // Task — саме завдання (для запису в історію змін), щоб не читати його з БД вдруге
    // CanAdd — додати підзадачу; CanTick — відмітити виконання (Читачу — лише в призначеному йому завданні)
    private sealed record TaskAccess(bool CanView, bool CanAdd, bool CanTick, bool CanManage, Error? Error, TaskItem? Task = null)
    {
        public static TaskAccess Failed(ErrorType type, string message) => new(false, false, false, false, new Error(type, message));
    }
}
