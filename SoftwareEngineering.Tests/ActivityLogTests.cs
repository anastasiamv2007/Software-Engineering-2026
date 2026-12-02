using Moq;
using SoftwareEngineering.BLL.Activity;
using SoftwareEngineering.BLL.Models;
using SoftwareEngineering.BLL.Results;
using SoftwareEngineering.BLL.Services;
using SoftwareEngineering.DAL.Entities;
using SoftwareEngineering.DAL.Enums;
using SoftwareEngineering.DAL.Repositories;

namespace SoftwareEngineering.Tests;

/// <summary>
/// Історія змін (№12): текст подій, запис після дій у сервісах, читання з перевіркою прав.
/// </summary>
public class ActivityLogTests
{
    private readonly Mock<ITaskRepository> taskRepositoryMock = new();
    private readonly Mock<IProjectRepository> projectRepositoryMock = new();
    private readonly Mock<ICategoryRepository> categoryRepositoryMock = new();
    private readonly Mock<IActivityLogRepository> activityRepositoryMock = new();
    private readonly Mock<IActivityRecorder> recorderMock = new();
    private readonly List<ActivityEvent> recorded = new();

    private readonly Guid projectId = Guid.NewGuid();
    private readonly Guid userId = Guid.NewGuid();
    private readonly Guid otherUserId = Guid.NewGuid();
    private readonly TaskItem task;

    public ActivityLogTests()
    {
        this.task = new TaskItem
        {
            Id = Guid.NewGuid(),
            ProjectId = this.projectId,
            TaskCode = "PL-7",
            Title = "Звіт",
            OwnerId = this.userId,
            Priority = TaskPriority.Medium,
            Status = TaskItemStatus.Todo,
            Deadline = DateTime.UtcNow.AddDays(3),
        };

        this.taskRepositoryMock.Setup(r => r.GetByIdAsync(this.task.Id)).ReturnsAsync(this.task);
        this.projectRepositoryMock.Setup(r => r.GetMemberRoleAsync(this.projectId, this.userId)).ReturnsAsync(ProjectRole.Owner);
        this.projectRepositoryMock.Setup(r => r.GetMemberRoleAsync(this.projectId, this.otherUserId)).ReturnsAsync(ProjectRole.CoExecutor);
        this.recorderMock
            .Setup(r => r.RecordAsync(It.IsAny<ActivityEvent>()))
            .Callback<ActivityEvent>(activity => this.recorded.Add(activity))
            .Returns(Task.CompletedTask);
    }

    // ---------- Текст подій ----------

    [Theory]
    [InlineData(ActivityAction.StatusChanged, "InProgress", "Done", null, "Статус: В роботі → Виконано")]
    [InlineData(ActivityAction.PriorityChanged, "Low", "High", null, "Пріоритет: Низький → Високий")]
    [InlineData(ActivityAction.TaskRenamed, "Старе", "Нове", null, "Назву змінено: «Старе» → «Нове»")]
    [InlineData(ActivityAction.RoleChanged, "CoExecutor", "CoOwner", "Олена", "Роль Олена: Співвиконавець → Співвласник")]
    [InlineData(ActivityAction.Assigned, null, null, "Олена", "Призначено виконавця: Олена")]
    [InlineData(ActivityAction.Assigned, null, null, null, "Призначено виконавця: користувача")]
    [InlineData(ActivityAction.CategoryChanged, null, "Навчання", null, "Категорія: без категорії → «Навчання»")]
    public void Describe_BuildsUkrainianText(ActivityAction action, string? oldValue, string? newValue, string? target, string expected)
    {
        Assert.Equal(expected, ActivityFormatter.Describe(action, oldValue, newValue, target));
    }

    [Fact]
    public void Describe_DeadlineRemoved_ShowsNoDeadline()
    {
        var oldDate = ActivityEvent.FormatDate(new DateTime(2026, 11, 12, 20, 0, 0, DateTimeKind.Utc));

        var text = ActivityFormatter.Describe(ActivityAction.DeadlineChanged, oldDate, null, null);

        Assert.StartsWith("Дедлайн: 12.11.2026", text);
        Assert.EndsWith("→ без дедлайну", text);
    }

    // Текст мусить бути для кожного типу дії, інакше в історії з'явиться назва enum
    [Fact]
    public void Describe_EveryActionHasUkrainianText()
    {
        foreach (var action in Enum.GetValues<ActivityAction>())
        {
            Assert.NotEqual(action.ToString(), ActivityFormatter.Describe(action, "a", "b", "c"));
        }
    }

    // ---------- Запис ----------

    [Fact]
    public async Task Recorder_TruncatesLongValuesAndMapsFields()
    {
        // Arrange
        ActivityLog? saved = null;
        this.activityRepositoryMock.Setup(r => r.AddAsync(It.IsAny<ActivityLog>()))
            .Callback<ActivityLog>(log => saved = log)
            .Returns(Task.CompletedTask);
        var recorder = new ActivityRecorder(this.activityRepositoryMock.Object);

        // Act
        await recorder.RecordAsync(ActivityEvent.ForTask(this.task, ActivityAction.CommentAdded, this.userId) with { NewValue = new string('к', 2000) });

        // Assert
        Assert.Equal(this.projectId, saved!.ProjectId);
        Assert.Equal(this.task.Id, saved.TaskId);
        Assert.Equal("PL-7 · Звіт", saved.TaskTitle);
        Assert.Equal(500, saved.NewValue!.Length);
        Assert.EndsWith("…", saved.NewValue);
    }

    [Fact]
    public async Task CreateTask_RecordsTaskCreated()
    {
        // Arrange
        this.taskRepositoryMock.SetupAdd();
        var model = new TaskModel { ProjectId = this.projectId, OwnerId = this.userId, Title = "Нове", Deadline = DateTime.UtcNow.AddDays(2) };

        // Act
        await this.CreateTaskService().CreateAsync(model);

        // Assert
        var activity = Assert.Single(this.recorded);
        Assert.Equal(ActivityAction.TaskCreated, activity.Action);
        Assert.Equal(this.userId, activity.ActorId);
        Assert.Equal("PL-1 · Нове", activity.TaskTitle);
    }

    // Одне редагування — окрема подія на кожне змінене поле, незмінені не пишуться
    [Fact]
    public async Task UpdateTask_RecordsOnlyChangedFields()
    {
        // Arrange
        var edited = new TaskModel
        {
            Id = this.task.Id,
            ProjectId = this.projectId,
            Title = "Звіт v2",
            Description = this.task.Description,
            Deadline = this.task.Deadline,
            Priority = TaskPriority.High,
            CategoryId = this.task.CategoryId,
        };

        // Act
        await this.CreateTaskService().UpdateAsync(edited, this.userId);

        // Assert
        Assert.Equal(new[] { ActivityAction.TaskRenamed, ActivityAction.PriorityChanged }, this.recorded.Select(a => a.Action));
        Assert.Equal("Звіт", this.recorded[0].OldValue);
        Assert.Equal("High", this.recorded[1].NewValue);
    }

    [Fact]
    public async Task UpdateProgress_RecordsOldAndNewStatus()
    {
        // Act
        await this.CreateTaskService().UpdateProgressAsync(this.task.Id, TaskItemStatus.InProgress, this.userId);

        // Assert
        var activity = Assert.Single(this.recorded);
        Assert.Equal(ActivityAction.StatusChanged, activity.Action);
        Assert.Equal("Todo", activity.OldValue);
        Assert.Equal("InProgress", activity.NewValue);
    }

    // Адресат призначення — новий виконавець; при знятті — той, кого зняли (для майбутніх сповіщень)
    [Fact]
    public async Task Assign_And_Unassign_RecordTargetUser()
    {
        // Arrange
        var service = this.CreateTaskService();

        // Act
        await service.AssignAsync(this.task.Id, this.otherUserId, this.userId);
        await service.AssignAsync(this.task.Id, null, this.userId);

        // Assert
        Assert.Equal(ActivityAction.Assigned, this.recorded[0].Action);
        Assert.Equal(this.otherUserId, this.recorded[0].TargetUserId);
        Assert.Equal(ActivityAction.Unassigned, this.recorded[1].Action);
        Assert.Equal(this.otherUserId, this.recorded[1].TargetUserId);
    }

    // Після видалення завдання посилання на нього бути не може — лишається знімок назви
    [Fact]
    public async Task DeleteTask_RecordsDeletionWithoutTaskLink()
    {
        // Act
        await this.CreateTaskService().DeleteTaskAsync(this.task.Id, this.userId);

        // Assert
        var activity = Assert.Single(this.recorded);
        Assert.Equal(ActivityAction.TaskDeleted, activity.Action);
        Assert.Null(activity.TaskId);
        Assert.Equal("PL-7 · Звіт", activity.TaskTitle);
    }

    [Fact]
    public async Task RejectedAction_RecordsNothing()
    {
        // Arrange: читач не може змінювати статус чужого завдання
        var readerId = Guid.NewGuid();
        this.projectRepositoryMock.Setup(r => r.GetMemberRoleAsync(this.projectId, readerId)).ReturnsAsync(ProjectRole.Reviewer);

        // Act
        var result = await this.CreateTaskService().UpdateProgressAsync(this.task.Id, TaskItemStatus.Done, readerId);

        // Assert
        Assert.Equal(ErrorType.Forbidden, result.Error!.Type);
        Assert.Empty(this.recorded);
    }

    [Fact]
    public async Task AddComment_RecordsCommentText()
    {
        // Arrange
        var service = new CommentService(new Mock<ICommentRepository>().Object, this.taskRepositoryMock.Object, this.projectRepositoryMock.Object, this.recorderMock.Object);

        // Act
        await service.AddAsync(this.task.Id, "Готово до перевірки", this.otherUserId);

        // Assert
        var activity = Assert.Single(this.recorded);
        Assert.Equal(ActivityAction.CommentAdded, activity.Action);
        Assert.Equal("Готово до перевірки", activity.NewValue);
        Assert.Equal(this.task.Id, activity.TaskId);
    }

    [Fact]
    public async Task CompleteSubtask_RecordsSubtaskCompleted()
    {
        // Arrange
        var subtask = new Subtask { Id = Guid.NewGuid(), TaskId = this.task.Id, Title = "Таблиця" };
        var subtaskRepositoryMock = new Mock<ISubtaskRepository>();
        subtaskRepositoryMock.Setup(r => r.GetByIdAsync(subtask.Id)).ReturnsAsync(subtask);
        var service = new SubtaskService(subtaskRepositoryMock.Object, this.taskRepositoryMock.Object, this.projectRepositoryMock.Object, this.recorderMock.Object);

        // Act
        await service.SetCompletedAsync(subtask.Id, true, this.userId);

        // Assert
        var activity = Assert.Single(this.recorded);
        Assert.Equal(ActivityAction.SubtaskCompleted, activity.Action);
        Assert.Equal("Таблиця", activity.NewValue);
    }

    // Рішення рецензента стосується виконавця завдання
    [Fact]
    public async Task ApproveReview_RecordsApprovedForAssignee()
    {
        // Arrange
        this.task.Status = TaskItemStatus.InReview;
        this.task.AssigneeId = this.otherUserId;
        var service = new ReviewService(this.taskRepositoryMock.Object, this.projectRepositoryMock.Object, new Mock<ICommentRepository>().Object, this.recorderMock.Object);

        // Act
        await service.ApproveAsync(this.task.Id, this.userId);

        // Assert
        var activity = Assert.Single(this.recorded);
        Assert.Equal(ActivityAction.Approved, activity.Action);
        Assert.Equal(this.otherUserId, activity.TargetUserId);
    }

    [Fact]
    public async Task ChangeRole_RecordsOldAndNewRole()
    {
        // Arrange
        var service = new ProjectMemberService(this.projectRepositoryMock.Object, new Mock<IUserRepository>().Object, this.recorderMock.Object);

        // Act
        await service.ChangeRoleAsync(this.projectId, this.otherUserId, ProjectRole.CoOwner, this.userId);

        // Assert
        var activity = Assert.Single(this.recorded);
        Assert.Equal(ActivityAction.RoleChanged, activity.Action);
        Assert.Equal(this.otherUserId, activity.TargetUserId);
        Assert.Equal("CoExecutor", activity.OldValue);
        Assert.Equal("CoOwner", activity.NewValue);
        Assert.Null(activity.TaskId);
    }

    [Theory]
    [InlineData("Нова назва", 1)]
    [InlineData("Проєкт", 0)]
    public async Task RenameProject_RecordsOnlyRealRename(string newName, int expectedEvents)
    {
        // Arrange
        var project = new Project { Id = this.projectId, Name = "Проєкт", OwnerId = this.userId };
        this.projectRepositoryMock.Setup(r => r.GetByIdAsync(this.projectId)).ReturnsAsync(project);
        var service = new ProjectService(this.projectRepositoryMock.Object, this.recorderMock.Object);

        // Act
        await service.UpdateProjectAsync(new UpdateProjectModel { Id = this.projectId, Name = newName }, this.userId);

        // Assert
        Assert.Equal(expectedEvents, this.recorded.Count(a => a.Action == ActivityAction.ProjectRenamed));
    }

    // ---------- Читання ----------

    [Fact]
    public async Task GetTaskHistory_ForMember_ReturnsFormattedEntries()
    {
        // Arrange
        this.activityRepositoryMock.Setup(r => r.GetByTaskAsync(this.task.Id)).ReturnsAsync(new[]
        {
            new ActivityLog
            {
                Id = 5,
                ProjectId = this.projectId,
                TaskId = this.task.Id,
                Action = ActivityAction.StatusChanged,
                OldValue = "Todo",
                NewValue = "Done",
                Actor = new User { FullName = "Ihor" },
            },
        });

        // Act
        var result = await this.CreateActivityLogService().GetTaskHistoryAsync(this.task.Id, this.userId);

        // Assert
        var entry = Assert.Single(result.Value!);
        Assert.Equal("Ihor", entry.ActorName);
        Assert.Equal("Статус: До виконання → Виконано", entry.Text);
    }

    // Історію бачать лише учасники проєкту
    [Fact]
    public async Task GetTaskHistory_ForStranger_ReturnsForbidden()
    {
        // Act
        var result = await this.CreateActivityLogService().GetTaskHistoryAsync(this.task.Id, Guid.NewGuid());

        // Assert
        Assert.Equal(ErrorType.Forbidden, result.Error!.Type);
        this.activityRepositoryMock.Verify(r => r.GetByTaskAsync(It.IsAny<Guid>()), Times.Never);
    }

    [Fact]
    public async Task GetTaskHistory_UnknownTask_ReturnsNotFound()
    {
        // Act
        var result = await this.CreateActivityLogService().GetTaskHistoryAsync(Guid.NewGuid(), this.userId);

        // Assert
        Assert.Equal(ErrorType.NotFound, result.Error!.Type);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(ActivityLogService.MaxPageSize + 1)]
    public async Task GetFeed_InvalidPageSize_ReturnsValidation(int take)
    {
        // Act
        var result = await this.CreateActivityLogService().GetFeedAsync(this.userId, take: take);

        // Assert
        Assert.Equal(ErrorType.Validation, result.Error!.Type);
    }

    [Fact]
    public async Task GetFeed_ForeignProject_ReturnsForbidden()
    {
        // Act
        var result = await this.CreateActivityLogService().GetFeedAsync(this.userId, projectId: Guid.NewGuid());

        // Assert
        Assert.Equal(ErrorType.Forbidden, result.Error!.Type);
    }

    // «Показати ще»: стрічка просить у репозиторія події, старіші за останню показану
    [Fact]
    public async Task GetFeed_PassesPagingToRepository()
    {
        // Arrange
        this.activityRepositoryMock.Setup(r => r.GetFeedAsync(this.userId, this.projectId, 100, 50)).ReturnsAsync(Array.Empty<ActivityLog>());

        // Act
        var result = await this.CreateActivityLogService().GetFeedAsync(this.userId, this.projectId, beforeId: 100, take: 50);

        // Assert
        Assert.True(result.IsSuccess);
        this.activityRepositoryMock.Verify(r => r.GetFeedAsync(this.userId, this.projectId, 100, 50), Times.Once);
    }

    [Fact]
    public async Task GetEventsAfter_NegativeId_ReturnsValidation()
    {
        // Act
        var result = await this.CreateActivityLogService().GetEventsAfterAsync(this.userId, -1);

        // Assert
        Assert.Equal(ErrorType.Validation, result.Error!.Type);
    }

    private TaskService CreateTaskService()
    {
        return new TaskService(this.taskRepositoryMock.Object, this.projectRepositoryMock.Object, this.categoryRepositoryMock.Object, this.recorderMock.Object);
    }

    private ActivityLogService CreateActivityLogService()
    {
        return new ActivityLogService(this.activityRepositoryMock.Object, this.taskRepositoryMock.Object, this.projectRepositoryMock.Object);
    }
}
