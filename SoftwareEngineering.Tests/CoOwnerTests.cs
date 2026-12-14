using Moq;
using SoftwareEngineering.BLL.Models;
using SoftwareEngineering.BLL.Results;
using SoftwareEngineering.BLL.Services;
using SoftwareEngineering.DAL.Entities;
using SoftwareEngineering.DAL.Enums;
using SoftwareEngineering.DAL.Repositories;

namespace SoftwareEngineering.Tests;

/// <summary>
/// Співвласник: керує проєктом як власник, але не видаляє проєкт, не передає власність
/// і не чіпає власника та інших співвласників (як співкерівник у Clash of Clans).
/// </summary>
public class CoOwnerTests
{
    private readonly Mock<IProjectRepository> projectRepositoryMock = new();
    private readonly Mock<IUserRepository> userRepositoryMock = new();
    private readonly Mock<ITaskRepository> taskRepositoryMock = new();
    private readonly Mock<ICategoryRepository> categoryRepositoryMock = new();
    private readonly Mock<ICommentRepository> commentRepositoryMock = new();

    private readonly Guid projectId = Guid.NewGuid();
    private readonly Guid ownerId = Guid.NewGuid();
    private readonly Guid coOwnerId = Guid.NewGuid();
    private readonly Guid otherCoOwnerId = Guid.NewGuid();
    private readonly Guid coExecutorId = Guid.NewGuid();
    private readonly Guid reviewerId = Guid.NewGuid();

    public CoOwnerTests()
    {
        this.SetRole(this.ownerId, ProjectRole.Owner);
        this.SetRole(this.coOwnerId, ProjectRole.CoOwner);
        this.SetRole(this.otherCoOwnerId, ProjectRole.CoOwner);
        this.SetRole(this.coExecutorId, ProjectRole.CoExecutor);
        this.SetRole(this.reviewerId, ProjectRole.Reviewer);
    }

    // ---------- Правила (ProjectPermissions) ----------

    [Theory]
    [InlineData(ProjectRole.Owner, ProjectRole.CoOwner, true)]
    [InlineData(ProjectRole.Owner, ProjectRole.CoExecutor, true)]
    [InlineData(ProjectRole.Owner, ProjectRole.Owner, false)]
    [InlineData(ProjectRole.CoOwner, ProjectRole.CoExecutor, true)]
    [InlineData(ProjectRole.CoOwner, ProjectRole.Reviewer, true)]
    [InlineData(ProjectRole.CoOwner, ProjectRole.CoOwner, false)]
    [InlineData(ProjectRole.CoOwner, ProjectRole.Owner, false)]
    [InlineData(ProjectRole.CoExecutor, ProjectRole.Reviewer, false)]
    public void CanManageMember_FollowsHierarchy(ProjectRole actor, ProjectRole target, bool expected)
    {
        Assert.Equal(expected, ProjectPermissions.CanManageMember(actor, target));
    }

    [Fact]
    public void CoOwner_IsManagerButNotOwner_AndCanLeave()
    {
        Assert.True(ProjectPermissions.IsManager(ProjectRole.CoOwner));
        Assert.False(ProjectPermissions.IsOwner(ProjectRole.CoOwner));
        Assert.True(ProjectPermissions.CanCreateTasks(ProjectRole.CoOwner));
        Assert.True(ProjectPermissions.CanReview(ProjectRole.CoOwner));
        Assert.True(ProjectPermissions.CanLeave(ProjectRole.CoOwner));
        Assert.False(ProjectPermissions.CanLeave(ProjectRole.Owner));
    }

    // ---------- Учасники ----------

    [Fact]
    public async Task AddMember_ByCoOwner_AddsAsCoExecutor()
    {
        // Arrange
        var newUser = new User { Id = Guid.NewGuid(), Email = "new@test.com", FullName = "Новий" };
        this.userRepositoryMock.Setup(r => r.GetByEmailAsync("new@test.com", It.IsAny<CancellationToken>())).ReturnsAsync(newUser);

        // Act
        var result = await this.CreateMemberService().AddCoExecutorAsync(this.projectId, "new@test.com", this.coOwnerId);

        // Assert
        Assert.True(result.IsSuccess);
        this.projectRepositoryMock.Verify(r => r.AddMemberAsync(It.Is<ProjectMember>(m => m.UserId == newUser.Id && m.Role == ProjectRole.CoExecutor)), Times.Once);
    }

    [Fact]
    public async Task RemoveMember_CoOwnerRemovesCoExecutor_Succeeds()
    {
        // Act
        var result = await this.CreateMemberService().RemoveMemberAsync(this.projectId, this.coExecutorId, this.coOwnerId);

        // Assert
        Assert.True(result.IsSuccess);
        this.projectRepositoryMock.Verify(r => r.RemoveMemberAsync(this.projectId, this.coExecutorId), Times.Once);
    }

    [Fact]
    public async Task RemoveMember_CoOwnerRemovesAnotherCoOwner_ReturnsForbidden()
    {
        // Act
        var result = await this.CreateMemberService().RemoveMemberAsync(this.projectId, this.otherCoOwnerId, this.coOwnerId);

        // Assert
        Assert.Equal(ErrorType.Forbidden, result.Error!.Type);
        this.projectRepositoryMock.Verify(r => r.RemoveMemberAsync(It.IsAny<Guid>(), It.IsAny<Guid>()), Times.Never);
    }

    [Fact]
    public async Task RemoveMember_CoOwnerRemovesOwner_ReturnsValidation()
    {
        // Act
        var result = await this.CreateMemberService().RemoveMemberAsync(this.projectId, this.ownerId, this.coOwnerId);

        // Assert
        Assert.Equal(ErrorType.Validation, result.Error!.Type);
        this.projectRepositoryMock.Verify(r => r.RemoveMemberAsync(It.IsAny<Guid>(), It.IsAny<Guid>()), Times.Never);
    }

    [Fact]
    public async Task RemoveMember_OwnerRemovesCoOwner_Succeeds()
    {
        // Act
        var result = await this.CreateMemberService().RemoveMemberAsync(this.projectId, this.coOwnerId, this.ownerId);

        // Assert
        Assert.True(result.IsSuccess);
    }

    // ---------- Ролі ----------

    // Співкерівник може призначити собі подібного
    [Fact]
    public async Task ChangeRole_CoOwnerPromotesCoExecutorToCoOwner_Succeeds()
    {
        // Act
        var result = await this.CreateMemberService().ChangeRoleAsync(this.projectId, this.coExecutorId, ProjectRole.CoOwner, this.coOwnerId);

        // Assert
        Assert.True(result.IsSuccess);
        this.projectRepositoryMock.Verify(r => r.UpdateMemberRoleAsync(this.projectId, this.coExecutorId, ProjectRole.CoOwner), Times.Once);
    }

    [Fact]
    public async Task ChangeRole_CoOwnerDemotesAnotherCoOwner_ReturnsForbidden()
    {
        // Act
        var result = await this.CreateMemberService().ChangeRoleAsync(this.projectId, this.otherCoOwnerId, ProjectRole.Reviewer, this.coOwnerId);

        // Assert
        Assert.Equal(ErrorType.Forbidden, result.Error!.Type);
        this.projectRepositoryMock.Verify(r => r.UpdateMemberRoleAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<ProjectRole>()), Times.Never);
    }

    [Fact]
    public async Task ChangeRole_OwnerDemotesCoOwner_Succeeds()
    {
        // Act
        var result = await this.CreateMemberService().ChangeRoleAsync(this.projectId, this.coOwnerId, ProjectRole.CoExecutor, this.ownerId);

        // Assert
        Assert.True(result.IsSuccess);
        this.projectRepositoryMock.Verify(r => r.UpdateMemberRoleAsync(this.projectId, this.coOwnerId, ProjectRole.CoExecutor), Times.Once);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ChangeRole_CoOwnerTouchesOwnerOrOwnRole_ReturnsValidation(bool targetIsOwner)
    {
        // Act
        var target = targetIsOwner ? this.ownerId : this.coOwnerId;
        var result = await this.CreateMemberService().ChangeRoleAsync(this.projectId, target, ProjectRole.CoExecutor, this.coOwnerId);

        // Assert
        Assert.Equal(ErrorType.Validation, result.Error!.Type);
    }

    // Головного власника призначають лише передачею власності, а не зміною ролі
    [Fact]
    public async Task ChangeRole_ToOwner_ReturnsValidation()
    {
        // Act
        var result = await this.CreateMemberService().ChangeRoleAsync(this.projectId, this.coExecutorId, ProjectRole.Owner, this.ownerId);

        // Assert
        Assert.Equal(ErrorType.Validation, result.Error!.Type);
    }

    [Fact]
    public async Task TransferOwnership_ByCoOwner_ReturnsForbidden()
    {
        // Act
        var result = await this.CreateMemberService().TransferOwnershipAsync(this.projectId, this.coExecutorId, this.coOwnerId);

        // Assert
        Assert.Equal(ErrorType.Forbidden, result.Error!.Type);
        this.projectRepositoryMock.Verify(r => r.TransferOwnershipAsync(It.IsAny<Guid>(), It.IsAny<Guid>()), Times.Never);
    }

    // ---------- Проєкт ----------

    [Fact]
    public async Task RenameProject_ByCoOwner_Succeeds()
    {
        // Arrange
        this.SetupProject();

        // Act
        var result = await this.CreateProjectService().UpdateProjectAsync(new UpdateProjectModel { Id = this.projectId, Name = "Нова назва" }, this.coOwnerId);

        // Assert
        Assert.True(result.IsSuccess);
    }

    // Видалення каскадно знищує всі завдання — лише головному власнику
    [Fact]
    public async Task DeleteProject_ByCoOwner_ReturnsForbidden()
    {
        // Arrange
        this.SetupProject();

        // Act
        var result = await this.CreateProjectService().DeleteProjectAsync(this.projectId, this.coOwnerId);

        // Assert
        Assert.Equal(ErrorType.Forbidden, result.Error!.Type);
        this.projectRepositoryMock.Verify(r => r.DeleteAsync(It.IsAny<Guid>()), Times.Never);
    }

    // ---------- Завдання і перевірка ----------

    [Fact]
    public async Task DeleteTask_OfAnotherAuthor_ByCoOwner_Succeeds()
    {
        // Arrange: завдання створив співвиконавець, видаляє співвласник
        var task = new TaskItem { Id = Guid.NewGuid(), ProjectId = this.projectId, OwnerId = this.coExecutorId, Title = "Чуже" };
        this.taskRepositoryMock.Setup(r => r.GetByIdAsync(task.Id)).ReturnsAsync(task);

        // Act
        var result = await this.CreateTaskService().DeleteTaskAsync(task.Id, this.coOwnerId);

        // Assert
        Assert.True(result.IsSuccess);
        this.taskRepositoryMock.Verify(r => r.DeleteAsync(task.Id), Times.Once);
    }

    [Fact]
    public async Task ApproveReview_ByCoOwner_SetsDone()
    {
        // Arrange
        var task = new TaskItem { Id = Guid.NewGuid(), ProjectId = this.projectId, Status = TaskItemStatus.InReview };
        this.taskRepositoryMock.Setup(r => r.GetByIdAsync(task.Id)).ReturnsAsync(task);
        var service = new ReviewService(this.taskRepositoryMock.Object, this.projectRepositoryMock.Object, this.commentRepositoryMock.Object);

        // Act
        var result = await service.ApproveAsync(task.Id, this.coOwnerId);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal(TaskItemStatus.Done, task.Status);
    }

    private void SetRole(Guid userId, ProjectRole role)
    {
        this.projectRepositoryMock.Setup(r => r.GetMemberRoleAsync(this.projectId, userId)).ReturnsAsync(role);
    }

    private void SetupProject()
    {
        var project = new Project { Id = this.projectId, Name = "Проєкт", OwnerId = this.ownerId };
        this.projectRepositoryMock.Setup(r => r.GetByIdAsync(this.projectId)).ReturnsAsync(project);
    }

    private ProjectMemberService CreateMemberService()
    {
        return new ProjectMemberService(this.projectRepositoryMock.Object, this.userRepositoryMock.Object);
    }

    private ProjectService CreateProjectService()
    {
        return new ProjectService(this.projectRepositoryMock.Object);
    }

    private TaskService CreateTaskService()
    {
        return new TaskService(this.taskRepositoryMock.Object, this.projectRepositoryMock.Object, this.categoryRepositoryMock.Object);
    }
}
