using Moq;
using SoftwareEngineering.BLL.Results;
using SoftwareEngineering.BLL.Services;
using SoftwareEngineering.DAL.Entities;
using SoftwareEngineering.DAL.Enums;
using SoftwareEngineering.DAL.Repositories;

namespace SoftwareEngineering.Tests;

public class MyWorkTests
{
    private readonly Mock<ITaskRepository> taskRepositoryMock = new();
    private readonly Mock<IProjectRepository> projectRepositoryMock = new();
    private readonly Mock<ICategoryRepository> categoryRepositoryMock = new();

    private readonly Guid currentUserId = Guid.NewGuid();

    [Fact]
    public async Task GetMyWorkAsync_EmptyUserId_ReturnsValidation()
    {
        // Arrange
        var service = this.CreateService();

        // Act
        var result = await service.GetMyWorkAsync(Guid.Empty);

        // Assert
        Assert.Equal(ErrorType.Validation, result.Error!.Type);
        this.taskRepositoryMock.Verify(
            repository => repository.GetAssignedToUserAsync(It.IsAny<Guid>()),
            Times.Never);
    }

    [Fact]
    public async Task GetMyWorkAsync_NoAssignedTasks_ReturnsEmptyColumns()
    {
        // Arrange
        this.taskRepositoryMock
            .Setup(repository => repository.GetAssignedToUserAsync(this.currentUserId))
            .ReturnsAsync(Array.Empty<TaskItem>());
        var service = this.CreateService();

        // Act
        var result = await service.GetMyWorkAsync(this.currentUserId, new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc));

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal(0, result.Value!.TotalCount);
        Assert.Empty(result.Value.Overdue);
        Assert.Empty(result.Value.Today);
        Assert.Empty(result.Value.Upcoming);
        Assert.Empty(result.Value.Done);
        Assert.Empty(result.Value.NeedsRevision);
    }

    [Fact]
    public async Task GetMyWorkAsync_GroupsTasksByDeadlineAndStatus()
    {
        // Arrange — фіксуємо поточний момент 1 грудня 2026, 12:00 UTC
        var nowUtc = new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);
        var localToday = nowUtc.ToLocalTime().Date;

        var overdueTask = this.BuildTask(
            "PL-10",
            "Прострочене завдання",
            nowUtc.AddHours(-2),
            TaskItemStatus.InProgress);

        var todayTask = this.BuildTask(
            "PL-11",
            "Завдання на сьогодні",
            new DateTime(localToday.Year, localToday.Month, localToday.Day, 23, 30, 0, DateTimeKind.Local).ToUniversalTime(),
            TaskItemStatus.Todo);

        var upcomingTask = this.BuildTask(
            "PL-12",
            "Майбутнє завдання",
            nowUtc.AddDays(3),
            TaskItemStatus.Todo);

        var noDeadlineTask = this.BuildTask(
            "PL-13",
            "Завдання без дедлайну",
            null,
            TaskItemStatus.InProgress);

        var donePastTask = this.BuildTask(
            "PL-14",
            "Виконане завдання з минулим дедлайном",
            nowUtc.AddDays(-5),
            TaskItemStatus.Done);

        this.taskRepositoryMock
            .Setup(repository => repository.GetAssignedToUserAsync(this.currentUserId))
            .ReturnsAsync(new[] { overdueTask, todayTask, upcomingTask, noDeadlineTask, donePastTask });

        var service = this.CreateService();

        // Act
        var result = await service.GetMyWorkAsync(this.currentUserId, nowUtc);

        // Assert
        Assert.True(result.IsSuccess);
        var work = result.Value!;

        Assert.Equal(5, work.TotalCount);
        Assert.Single(work.Overdue);
        Assert.Equal(overdueTask.Id, work.Overdue[0].Id);

        Assert.Single(work.Today);
        Assert.Equal(todayTask.Id, work.Today[0].Id);

        Assert.Equal(2, work.Upcoming.Count);
        Assert.Equal(upcomingTask.Id, work.Upcoming[0].Id);
        Assert.Equal(noDeadlineTask.Id, work.Upcoming[1].Id);

        // Виконане завдання навіть зі старим дедлайном потрапляє в «Виконано», а не в «Протерміновано»
        Assert.Single(work.Done);
        Assert.Equal(donePastTask.Id, work.Done[0].Id);
        Assert.Empty(work.NeedsRevision);
    }

    [Fact]
    public async Task GetMyWorkAsync_NeedsRevisionTask_IncludedInNeedsRevisionAndDeadlineColumn()
    {
        // Arrange
        var nowUtc = new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);
        var revisionTask = this.BuildTask(
            "PL-20",
            "Повернуто на доопрацювання",
            nowUtc.AddDays(2),
            TaskItemStatus.NeedsRevision);

        this.taskRepositoryMock
            .Setup(repository => repository.GetAssignedToUserAsync(this.currentUserId))
            .ReturnsAsync(new[] { revisionTask });

        var service = this.CreateService();

        // Act
        var result = await service.GetMyWorkAsync(this.currentUserId, nowUtc);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Single(result.Value!.NeedsRevision);
        Assert.Equal(revisionTask.Id, result.Value.NeedsRevision[0].Id);
        Assert.Single(result.Value.Upcoming);
        Assert.Equal(revisionTask.Id, result.Value.Upcoming[0].Id);
    }

    [Fact]
    public async Task GetMyWorkAsync_MapsProjectAndCategoryNames()
    {
        // Arrange
        var nowUtc = new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);
        var task = this.BuildTask("PL-30", "Завдання з проєктом", nowUtc.AddDays(1), TaskItemStatus.Todo);
        task.Project = new Project { Id = task.ProjectId, Name = "Planora Core" };
        task.Category = new Category { Id = 7, Name = "Розробка", ColorHex = "#3B82F6" };

        this.taskRepositoryMock
            .Setup(repository => repository.GetAssignedToUserAsync(this.currentUserId))
            .ReturnsAsync(new[] { task });

        var service = this.CreateService();

        // Act
        var result = await service.GetMyWorkAsync(this.currentUserId, nowUtc);

        // Assert
        Assert.True(result.IsSuccess);
        var mapped = result.Value!.Upcoming[0];
        Assert.Equal("Planora Core", mapped.ProjectName);
        Assert.Equal("Розробка", mapped.CategoryName);
        Assert.Equal("#3B82F6", mapped.CategoryColorHex);
    }

    [Fact]
    public async Task GetMyWorkAsync_SortsTasksInsideColumnByDeadlineThenPriority()
    {
        // Arrange
        var nowUtc = new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);
        var sameDeadline = nowUtc.AddDays(2);

        var laterDeadline = this.BuildTask("PL-40", "Пізніший дедлайн", nowUtc.AddDays(4), TaskItemStatus.Todo, TaskPriority.High);
        var earlierLowPriority = this.BuildTask("PL-41", "Раніший низький", sameDeadline, TaskItemStatus.Todo, TaskPriority.Low);
        var earlierHighPriority = this.BuildTask("PL-42", "Раніший високий", sameDeadline, TaskItemStatus.Todo, TaskPriority.High);

        this.taskRepositoryMock
            .Setup(repository => repository.GetAssignedToUserAsync(this.currentUserId))
            .ReturnsAsync(new[] { laterDeadline, earlierLowPriority, earlierHighPriority });

        var service = this.CreateService();

        // Act
        var result = await service.GetMyWorkAsync(this.currentUserId, nowUtc);

        // Assert
        Assert.True(result.IsSuccess);
        var ids = result.Value!.Upcoming.Select(t => t.Id).ToList();
        Assert.Equal(new[] { earlierHighPriority.Id, earlierLowPriority.Id, laterDeadline.Id }, ids);
    }

    private TaskItem BuildTask(
        string code,
        string title,
        DateTime? deadlineUtc,
        TaskItemStatus status,
        TaskPriority priority = TaskPriority.Medium)
    {
        return new TaskItem
        {
            Id = Guid.NewGuid(),
            ProjectId = Guid.NewGuid(),
            TaskCode = code,
            Title = title,
            Deadline = deadlineUtc,
            Status = status,
            Priority = priority,
            OwnerId = Guid.NewGuid(),
            AssigneeId = this.currentUserId,
        };
    }

    private TaskService CreateService()
    {
        return new TaskService(
            this.taskRepositoryMock.Object,
            this.projectRepositoryMock.Object,
            this.categoryRepositoryMock.Object);
    }
}