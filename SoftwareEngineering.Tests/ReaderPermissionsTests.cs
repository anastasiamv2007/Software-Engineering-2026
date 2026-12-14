using Moq;
using SoftwareEngineering.BLL.Results;
using SoftwareEngineering.BLL.Services;
using SoftwareEngineering.DAL.Entities;
using SoftwareEngineering.DAL.Enums;
using SoftwareEngineering.DAL.Repositories;

namespace SoftwareEngineering.Tests;

/// <summary>
/// Права Читача за описом ролі в документації: переглядає, коментує, рецензує; оновлює статус
/// і відправляє на перевірку лише завдання, де він призначений виконавцем; підзадачі не додає.
/// </summary>
public class ReaderPermissionsTests
{
    private readonly Mock<ITaskRepository> taskRepositoryMock = new();
    private readonly Mock<IProjectRepository> projectRepositoryMock = new();
    private readonly Mock<ICategoryRepository> categoryRepositoryMock = new();
    private readonly Mock<ICommentRepository> commentRepositoryMock = new();

    private readonly Guid readerId = Guid.NewGuid();
    private readonly TaskItem task;

    public ReaderPermissionsTests()
    {
        this.task = new TaskItem
        {
            Id = Guid.NewGuid(),
            ProjectId = Guid.NewGuid(),
            OwnerId = Guid.NewGuid(),
            TaskCode = "PL-1",
            Title = "Звіт",
            Status = TaskItemStatus.InProgress,
        };

        this.taskRepositoryMock.Setup(repository => repository.GetByIdAsync(this.task.Id)).ReturnsAsync(this.task);
        this.projectRepositoryMock
            .Setup(repository => repository.GetMemberRoleAsync(this.task.ProjectId, this.readerId))
            .ReturnsAsync(ProjectRole.Reviewer);
    }

    [Theory]
    [InlineData(ProjectRole.Owner, false, true)]
    [InlineData(ProjectRole.CoOwner, false, true)]
    [InlineData(ProjectRole.CoExecutor, false, true)]
    [InlineData(ProjectRole.Reviewer, true, true)]
    [InlineData(ProjectRole.Reviewer, false, false)]
    [InlineData(null, true, false)]
    public void CanProgressTask_FollowsRoleTable(ProjectRole? role, bool isAssignee, bool expected)
    {
        Assert.Equal(expected, ProjectPermissions.CanProgressTask(role, isAssignee));
    }

    [Theory]
    [InlineData(ProjectRole.Owner, true)]
    [InlineData(ProjectRole.CoOwner, true)]
    [InlineData(ProjectRole.CoExecutor, true)]
    [InlineData(ProjectRole.Reviewer, false)]
    [InlineData(null, false)]
    public void CanAddSubtasks_ReaderCannot(ProjectRole? role, bool expected)
    {
        Assert.Equal(expected, ProjectPermissions.CanAddSubtasks(role));
    }

    [Fact]
    public async Task UpdateProgress_ReaderAssignee_SavesStatus()
    {
        this.task.AssigneeId = this.readerId;

        var result = await this.CreateTaskService().UpdateProgressAsync(this.task.Id, TaskItemStatus.Done, this.readerId);

        Assert.True(result.IsSuccess);
        Assert.Equal(TaskItemStatus.Done, this.task.Status);
    }

    [Fact]
    public async Task UpdateProgress_ReaderNotAssignee_ReturnsForbidden()
    {
        var result = await this.CreateTaskService().UpdateProgressAsync(this.task.Id, TaskItemStatus.Done, this.readerId);

        Assert.Equal(ErrorType.Forbidden, result.Error?.Type);
        this.taskRepositoryMock.Verify(repository => repository.UpdateAsync(It.IsAny<TaskItem>()), Times.Never);
    }

    [Fact]
    public async Task SubmitForReview_ReaderAssignee_MovesToInReview()
    {
        this.task.AssigneeId = this.readerId;

        var result = await this.CreateReviewService().SubmitForReviewAsync(this.task.Id, this.readerId);

        Assert.True(result.IsSuccess);
        Assert.Equal(TaskItemStatus.InReview, this.task.Status);
    }

    [Fact]
    public async Task SubmitForReview_ReaderNotAssignee_ReturnsForbidden()
    {
        var result = await this.CreateReviewService().SubmitForReviewAsync(this.task.Id, this.readerId);

        Assert.Equal(ErrorType.Forbidden, result.Error?.Type);
        Assert.Equal(TaskItemStatus.InProgress, this.task.Status);
    }

    private TaskService CreateTaskService()
    {
        return new TaskService(this.taskRepositoryMock.Object, this.projectRepositoryMock.Object, this.categoryRepositoryMock.Object);
    }

    private ReviewService CreateReviewService()
    {
        return new ReviewService(this.taskRepositoryMock.Object, this.projectRepositoryMock.Object, this.commentRepositoryMock.Object);
    }
}
