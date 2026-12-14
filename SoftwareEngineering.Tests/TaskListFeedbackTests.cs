using Moq;
using SoftwareEngineering.BLL.Models;
using SoftwareEngineering.BLL.Services;
using SoftwareEngineering.DAL.Entities;
using SoftwareEngineering.DAL.Enums;
using SoftwareEngineering.DAL.Repositories;

namespace SoftwareEngineering.Tests;

/// <summary>
/// Зауваження викладача до списку завдань: фільтр за проєктом, пошук за назвою або кодом,
/// роль користувача в кожному проєкті (за нею список показує дозволені дії).
/// </summary>
public class TaskListFeedbackTests
{
    private readonly Guid alphaId = Guid.NewGuid();
    private readonly Guid betaId = Guid.NewGuid();

    [Fact]
    public void Filter_ByProject_KeepsOnlyThatProject()
    {
        var result = TaskFilter.Apply(this.Tasks(), new TaskFilterCriteria { ProjectId = this.betaId });

        Assert.Equal(new[] { "PL-2" }, result.Value!.Select(task => task.TaskCode));
    }

    [Theory]
    [InlineData("звіт", "PL-1")]
    [InlineData("pl-2", "PL-2")]
    [InlineData("  ПРЕЗЕНТАЦІЯ ", "PL-2")]
    public void Filter_SearchText_MatchesTitleOrCodeIgnoringCase(string search, string expectedCode)
    {
        var result = TaskFilter.Apply(this.Tasks(), new TaskFilterCriteria { SearchText = search });

        Assert.Equal(new[] { expectedCode }, result.Value!.Select(task => task.TaskCode));
    }

    [Fact]
    public void Filter_EmptySearch_KeepsEverything()
    {
        var result = TaskFilter.Apply(this.Tasks(), new TaskFilterCriteria { SearchText = "   " });

        Assert.Equal(2, result.Value!.Count);
    }

    [Fact]
    public async Task GetUserProjects_FillsCurrentUserRole()
    {
        var userId = Guid.NewGuid();
        var repository = new Mock<IProjectRepository>();
        repository.Setup(repo => repo.GetAllByUserIdAsync(userId)).ReturnsAsync(new List<Project>
        {
            new() { Id = this.alphaId, Name = "Alpha", OwnerId = userId },
            new()
            {
                Id = this.betaId,
                Name = "Beta",
                OwnerId = Guid.NewGuid(),
                Members = new List<ProjectMember> { new() { ProjectId = this.betaId, UserId = userId, Role = ProjectRole.Reviewer } },
            },
        });
        var service = new ProjectService(repository.Object);

        var result = await service.GetUserProjectsAsync(userId);

        Assert.Equal(ProjectRole.Owner, result.Value!.Single(project => project.Id == this.alphaId).CurrentUserRole);
        Assert.Equal(ProjectRole.Reviewer, result.Value!.Single(project => project.Id == this.betaId).CurrentUserRole);
    }

    private List<TaskModel> Tasks()
    {
        return new List<TaskModel>
        {
            new() { Id = Guid.NewGuid(), ProjectId = this.alphaId, TaskCode = "PL-1", Title = "Звіт з лабораторної" },
            new() { Id = Guid.NewGuid(), ProjectId = this.betaId, TaskCode = "PL-2", Title = "Презентація" },
        };
    }
}
