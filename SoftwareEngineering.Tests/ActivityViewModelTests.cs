using Moq;
using SoftwareEngineering.BLL.Interfaces;
using SoftwareEngineering.BLL.Models;
using SoftwareEngineering.BLL.Results;
using SoftwareEngineering.ViewModels.Activity;
using SoftwareEngineering.ViewModels.Services;

namespace SoftwareEngineering.Tests;

/// <summary>
/// MVVM: ViewModel вкладки «Активності» тестується без вікна — сервіси й повідомлення замінені моками.
/// </summary>
public class ActivityViewModelTests
{
    private readonly Mock<IActivityLogService> activityMock = new();
    private readonly Mock<IProjectService> projectMock = new();
    private readonly Mock<IUserSession> sessionMock = new();
    private readonly Mock<IDialogService> dialogsMock = new();

    private readonly Guid userId = Guid.NewGuid();
    private readonly ProjectModel alpha = new() { Id = Guid.NewGuid(), Name = "Alpha" };

    public ActivityViewModelTests()
    {
        this.sessionMock.Setup(session => session.CurrentUserId).Returns(this.userId);
        this.projectMock.Setup(service => service.GetUserProjectsAsync(this.userId))
            .ReturnsAsync(Result.Ok<IReadOnlyList<ProjectModel>>(new[] { this.alpha }));
        this.SetupFeed(null, null, Entries(1, 3));
    }

    [Fact]
    public async Task LoadAsync_FillsFilterWithAllProjectsFirst_AndShowsFeed()
    {
        var viewModel = this.CreateViewModel();

        await viewModel.LoadAsync();

        Assert.Equal(new[] { "Усі проєкти", "Alpha" }, viewModel.Projects.Select(project => project.Name));
        Assert.Equal(Guid.Empty, viewModel.SelectedProject!.Id);
        Assert.Equal(3, viewModel.Items.Count);
        Assert.False(viewModel.IsEmpty);
        Assert.False(viewModel.HasMore);

        // Заповнення фільтра не запускає другий запит стрічки
        this.activityMock.Verify(service => service.GetFeedAsync(this.userId, null, null, ActivityViewModel.PageSize), Times.Once);
    }

    [Fact]
    public async Task LoadAsync_NoEvents_SetsIsEmpty()
    {
        this.SetupFeed(null, null, Array.Empty<ActivityEntryModel>());
        var viewModel = this.CreateViewModel();

        await viewModel.LoadAsync();

        Assert.Empty(viewModel.Items);
        Assert.True(viewModel.IsEmpty);
    }

    [Fact]
    public async Task SelectingProject_ReloadsFeedForThatProject()
    {
        this.SetupFeed(this.alpha.Id, null, Entries(10, 2));
        var viewModel = this.CreateViewModel();
        await viewModel.LoadAsync();

        viewModel.SelectedProject = viewModel.Projects[1];
        await viewModel.FilterLoad;

        Assert.Equal(new long[] { 10, 9 }, viewModel.Items.Select(item => item.Id));
    }

    [Fact]
    public async Task FullPage_EnablesLoadMore_WhichAppendsOlderEvents()
    {
        // Перша порція повна (50) — можливо, є ще; друга — старіші за останню показану
        this.SetupFeed(null, null, Entries(100, ActivityViewModel.PageSize));
        this.SetupFeed(null, 51, Entries(50, 5));
        var viewModel = this.CreateViewModel();
        await viewModel.LoadAsync();

        Assert.True(viewModel.HasMore);
        Assert.True(viewModel.LoadMoreCommand.CanExecute(null));

        await viewModel.LoadMoreCommand.ExecuteAsync();

        Assert.Equal(ActivityViewModel.PageSize + 5, viewModel.Items.Count);
        Assert.False(viewModel.HasMore);
        Assert.False(viewModel.LoadMoreCommand.CanExecute(null));
    }

    [Fact]
    public async Task ServiceFailure_ShowsErrorThroughDialogService()
    {
        var error = new Error(ErrorType.Unexpected, "БД недоступна");
        this.activityMock.Setup(service => service.GetFeedAsync(this.userId, null, null, ActivityViewModel.PageSize))
            .ReturnsAsync(Result.Fail<IReadOnlyList<ActivityEntryModel>>(error.Type, error.Message));
        var viewModel = this.CreateViewModel();

        await viewModel.RefreshCommand.ExecuteAsync();

        this.dialogsMock.Verify(dialogs => dialogs.ShowError(error, "Не вдалося завантажити активності"), Times.Once);
        Assert.Empty(viewModel.Items);
    }

    [Fact]
    public async Task OpenSelected_TaskEvent_RaisesTaskOpenRequested()
    {
        var viewModel = this.CreateViewModel();
        await viewModel.LoadAsync();
        Guid? opened = null;
        viewModel.TaskOpenRequested += (_, taskId) => opened = taskId;

        viewModel.SelectedItem = viewModel.Items[0];
        await viewModel.OpenSelectedCommand.ExecuteAsync();

        Assert.Equal(viewModel.Items[0].TaskId, opened);
    }

    [Fact]
    public async Task OpenSelected_ProjectEvent_ShowsInfoInsteadOfOpening()
    {
        var projectEvent = new ActivityEntryModel { Id = 1, ProjectName = "Alpha", ActorName = "Ira", Text = "Проєкт перейменовано", CreatedAt = DateTime.UtcNow };
        this.SetupFeed(null, null, new[] { projectEvent });
        var viewModel = this.CreateViewModel();
        await viewModel.LoadAsync();
        var opened = false;
        viewModel.TaskOpenRequested += (_, _) => opened = true;

        viewModel.SelectedItem = viewModel.Items[0];
        await viewModel.OpenSelectedCommand.ExecuteAsync();

        Assert.False(opened);
        this.dialogsMock.Verify(dialogs => dialogs.ShowInfo(It.IsAny<string>(), "Активності"), Times.Once);
    }

    [Fact]
    public void ActivityItem_From_JoinsProjectAndTaskIntoWhere()
    {
        var entry = new ActivityEntryModel { Id = 5, ProjectName = "Alpha", TaskTitle = "PL-3 · Звіт", ActorName = "Ira", Text = "Створено", CreatedAt = DateTime.UtcNow };

        var item = ActivityItem.From(entry);

        Assert.Equal("Alpha · PL-3 · Звіт", item.Where);
        Assert.Equal("Ira", item.Actor);
    }

    [Fact]
    public async Task Command_IsDisabledWhileRunning()
    {
        var gate = new TaskCompletionSource<Result<IReadOnlyList<ActivityEntryModel>>>();
        this.activityMock.Setup(service => service.GetFeedAsync(this.userId, null, null, ActivityViewModel.PageSize)).Returns(gate.Task);
        var viewModel = this.CreateViewModel();

        var running = viewModel.RefreshCommand.ExecuteAsync();

        // Поки запит іде, кнопка «Оновити» вимкнена — повторне натискання не запустить його вдруге
        Assert.False(viewModel.RefreshCommand.CanExecute(null));
        gate.SetResult(Result.Ok<IReadOnlyList<ActivityEntryModel>>(Array.Empty<ActivityEntryModel>()));
        await running;
        Assert.True(viewModel.RefreshCommand.CanExecute(null));
    }

    // Події з id від first вниз: first, first-1, ... (нові зверху), кожна прив'язана до завдання
    private static ActivityEntryModel[] Entries(long first, int count)
    {
        return Enumerable.Range(0, count)
            .Select(index => new ActivityEntryModel
            {
                Id = first - index,
                TaskId = Guid.NewGuid(),
                ProjectName = "Alpha",
                ActorName = "Ira",
                Text = "Статус змінено",
                CreatedAt = DateTime.UtcNow,
            })
            .ToArray();
    }

    private void SetupFeed(Guid? projectId, long? beforeId, IReadOnlyList<ActivityEntryModel> entries)
    {
        this.activityMock.Setup(service => service.GetFeedAsync(this.userId, projectId, beforeId, ActivityViewModel.PageSize))
            .ReturnsAsync(Result.Ok(entries));
    }

    private ActivityViewModel CreateViewModel()
    {
        return new ActivityViewModel(this.activityMock.Object, this.projectMock.Object, this.sessionMock.Object, this.dialogsMock.Object);
    }
}
