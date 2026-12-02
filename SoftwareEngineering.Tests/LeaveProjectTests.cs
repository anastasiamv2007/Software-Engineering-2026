using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Moq;
using SoftwareEngineering.BLL.Results;
using SoftwareEngineering.BLL.Services;
using SoftwareEngineering.DAL.Entities;
using SoftwareEngineering.DAL.Enums;
using SoftwareEngineering.DAL.Repositories;
using Xunit;

namespace SoftwareEngineering.Tests;

public class LeaveProjectTests
{
    private readonly Mock<IProjectRepository> _projectRepoMock;
    private readonly Mock<IUserRepository> _userRepoMock;
    private readonly ProjectMemberService _service;

    public LeaveProjectTests()
    {
        _projectRepoMock = new Mock<IProjectRepository>();
        _userRepoMock = new Mock<IUserRepository>();
        _service = new ProjectMemberService(_projectRepoMock.Object, _userRepoMock.Object);
    }

    [Theory]
    [InlineData(ProjectRole.CoExecutor)]
    [InlineData(ProjectRole.Reviewer)]
    public async Task LeaveProjectAsync_WhenNonOwnerMember_RemovesMemberAndReturnsOk(ProjectRole role)
    {
        var projectId = Guid.NewGuid();
        var userId = Guid.NewGuid();

        _projectRepoMock.Setup(r => r.GetMemberRoleAsync(projectId, userId)).ReturnsAsync(role);
        _projectRepoMock.Setup(r => r.RemoveMemberAsync(projectId, userId)).ReturnsAsync(2);

        var result = await _service.LeaveProjectAsync(projectId, userId);

        Assert.True(result.IsSuccess);
        _projectRepoMock.Verify(r => r.RemoveMemberAsync(projectId, userId), Times.Once);
    }

    [Fact]
    public async Task LeaveProjectAsync_WhenLastOwner_ReturnsValidationAndDoesNotRemove()
    {
        var projectId = Guid.NewGuid();
        var ownerId = Guid.NewGuid();

        _projectRepoMock.Setup(r => r.GetMemberRoleAsync(projectId, ownerId)).ReturnsAsync(ProjectRole.Owner);
        _projectRepoMock.Setup(r => r.GetMembersAsync(projectId)).ReturnsAsync(new List<ProjectMember>
        {
            new() { ProjectId = projectId, UserId = ownerId, Role = ProjectRole.Owner },
            new() { ProjectId = projectId, UserId = Guid.NewGuid(), Role = ProjectRole.CoExecutor },
        });

        var result = await _service.LeaveProjectAsync(projectId, ownerId);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorType.Validation, result.Error!.Type);
        _projectRepoMock.Verify(r => r.RemoveMemberAsync(It.IsAny<Guid>(), It.IsAny<Guid>()), Times.Never);
    }

    // Співвласник виходить, як звичайний учасник: головний власник у проєкті лишається
    [Fact]
    public async Task LeaveProjectAsync_WhenCoOwner_RemovesMemberAndReturnsOk()
    {
        var projectId = Guid.NewGuid();
        var coOwnerId = Guid.NewGuid();

        _projectRepoMock.Setup(r => r.GetMemberRoleAsync(projectId, coOwnerId)).ReturnsAsync(ProjectRole.CoOwner);
        _projectRepoMock.Setup(r => r.RemoveMemberAsync(projectId, coOwnerId)).ReturnsAsync(1);

        var result = await _service.LeaveProjectAsync(projectId, coOwnerId);

        Assert.True(result.IsSuccess);
        _projectRepoMock.Verify(r => r.RemoveMemberAsync(projectId, coOwnerId), Times.Once);
    }

    // Головний власник не виходить навіть за наявності співвласників: інакше projects.owner_id лишився б на ньому
    [Fact]
    public async Task LeaveProjectAsync_WhenOwnerAndCoOwnersExist_StillReturnsValidation()
    {
        var projectId = Guid.NewGuid();
        var ownerId = Guid.NewGuid();

        _projectRepoMock.Setup(r => r.GetMemberRoleAsync(projectId, ownerId)).ReturnsAsync(ProjectRole.Owner);
        _projectRepoMock.Setup(r => r.GetMembersAsync(projectId)).ReturnsAsync(new List<ProjectMember>
        {
            new() { ProjectId = projectId, UserId = ownerId, Role = ProjectRole.Owner },
            new() { ProjectId = projectId, UserId = Guid.NewGuid(), Role = ProjectRole.CoOwner },
        });

        var result = await _service.LeaveProjectAsync(projectId, ownerId);

        Assert.Equal(ErrorType.Validation, result.Error!.Type);
        _projectRepoMock.Verify(r => r.RemoveMemberAsync(It.IsAny<Guid>(), It.IsAny<Guid>()), Times.Never);
    }

    [Fact]
    public async Task LeaveProjectAsync_WhenUserIsNotMember_ReturnsNotFound()
    {
        var projectId = Guid.NewGuid();
        var userId = Guid.NewGuid();

        _projectRepoMock.Setup(r => r.GetMemberRoleAsync(projectId, userId)).ReturnsAsync((ProjectRole?)null);

        var result = await _service.LeaveProjectAsync(projectId, userId);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorType.NotFound, result.Error!.Type);
        _projectRepoMock.Verify(r => r.RemoveMemberAsync(It.IsAny<Guid>(), It.IsAny<Guid>()), Times.Never);
    }
}