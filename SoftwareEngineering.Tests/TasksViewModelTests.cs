using Moq;
using SoftwareEngineering.BLL.Interfaces;
using SoftwareEngineering.BLL.Models;
using SoftwareEngineering.BLL.Results;
using SoftwareEngineering.DAL.Enums;
using SoftwareEngineering.ViewModels.Services;
using SoftwareEngineering.ViewModels.Tasks;

namespace SoftwareEngineering.Tests;

/// <summary>
/// MVVM: ViewModel списку завдань без вікна — завантаження з обмеженням частоти, фільтри, права в меню «⋯».
/// </summary>
public class TasksViewModelTests
{
    private readonly Mock<ITaskService> taskMock = new();
    private readonly Mock<IProjectService> projectMock = new();
    private readonly Mock<IUserSession> sessionMock = new();
    private readonly Mock<IDialogService> dialogsMock = new();
    private readonly ManualTime time = new();

    private readonly Guid userId = Guid.NewGuid();
    private readonly ProjectModel ownProject = new() { Id = Guid.NewGuid(), Name = "Alpha", CurrentUserRole = ProjectRole.Owner };
    private readonly ProjectModel readerProject = new() { Id = Guid.NewGuid(), Name = "Beta", CurrentUserRole = ProjectRole.Reviewer };

    private readonly TaskModel ownTask;
    private readonly TaskModel readerTask;
    private readonly TaskModel readerAssignedTask;

    public TasksViewModelTests()
    {
        this.ownTask = new TaskModel { Id = Guid.NewGuid(), ProjectId = this.ownProject.Id, ProjectName = "Alpha", TaskCode = "PL-1", Title = "Звіт", OwnerId = this.userId };
        this.readerTask = new TaskModel { Id = Guid.NewGuid(), ProjectId = this.readerProject.Id, ProjectName = "Beta", TaskCode = "PL-2", Title = "Презентація", OwnerId = Guid.NewGuid() };
        this.readerAssignedTask = new TaskModel
        {
            Id = Guid.NewGuid(),
            ProjectId = this.readerProject.Id,
            ProjectName = "Beta",
            TaskCode = "PL-3",
            Title = "Вичитати",
            OwnerId = Guid.NewGuid(),
            AssigneeId = this.userId,
        };

        this.sessionMock.Setup(session => session.CurrentUserId).Returns(this.userId);
        this.projectMock.Setup(service => service.GetUserProjectsAsync(this.userId))
            .ReturnsAsync(Result.Ok<IReadOnlyList<ProjectModel>>(new[] { this.ownProject, this.readerProject }));
        this.taskMock.Setup(service => service.GetUserTasksAsync(this.userId))
            .ReturnsAsync(Result.Ok<IReadOnlyList<TaskModel>>(new[] { this.ownTask, this.readerTask, this.readerAssignedTask }));
    }

    [Fact]
    public async Task LoadAsync_ShowsAllTasksAndProjectFilter()
    {
        var viewModel = this.CreateViewModel();

        Assert.True(await viewModel.LoadAsync());

        Assert.Equal(3, viewModel.Rows.Count);
        Assert.Equal(new[] { "Усі проєкти", "Alpha", "Beta" }, viewModel.Projects.Select(project => project.Name));
        Assert.Equal("Показано 3 з 3", viewModel.SummaryText);
    }

    [Fact]
    public async Task LoadAsync_SecondCallWithin10Seconds_DoesNotQueryDatabase()
    {
        var viewModel = this.CreateViewModel();
        await viewModel.LoadAsync();

        this.time.Advance(TimeSpan.FromSeconds(5));
        var reloaded = await viewModel.LoadAsync();

        Assert.False(reloaded);

        // Кнопка «Оновити» пояснює, коли можна знову
        await viewModel.RefreshAsync();
        Assert.Contains("через 5 с", viewModel.RefreshText);
        this.taskMock.Verify(service => service.GetUserTasksAsync(this.userId), Times.Once);
    }

    [Fact]
    public async Task LoadAsync_After10Seconds_QueriesAgain()
    {
        var viewModel = this.CreateViewModel();
        await viewModel.LoadAsync();

        this.time.Advance(TasksViewModel.MinRefreshInterval);

        Assert.True(await viewModel.LoadAsync());
        this.taskMock.Verify(service => service.GetUserTasksAsync(this.userId), Times.Exactly(2));
    }

    [Fact]
    public async Task LoadAsync_Force_IgnoresRateLimit()
    {
        // Після власних змін (створення, редагування) список оновлюється одразу
        var viewModel = this.CreateViewModel();
        await viewModel.LoadAsync();

        Assert.True(await viewModel.LoadAsync(force: true));
        this.taskMock.Verify(service => service.GetUserTasksAsync(this.userId), Times.Exactly(2));
    }

    [Fact]
    public async Task LoadAsync_Reloaded_RaisesTasksReloaded()
    {
        var viewModel = this.CreateViewModel();
        var raised = 0;
        viewModel.TasksReloaded += (_, _) => raised++;

        await viewModel.LoadAsync();
        await viewModel.LoadAsync();

        Assert.Equal(1, raised);
    }

    [Fact]
    public async Task ServiceFailure_ShowsErrorAndAllowsRetry()
    {
        this.taskMock.SetupSequence(service => service.GetUserTasksAsync(this.userId))
            .ReturnsAsync(Result.Fail<IReadOnlyList<TaskModel>>(ErrorType.Unexpected, "БД недоступна"))
            .ReturnsAsync(Result.Ok<IReadOnlyList<TaskModel>>(new[] { this.ownTask }));
        var viewModel = this.CreateViewModel();

        Assert.False(await viewModel.LoadAsync());
        this.dialogsMock.Verify(dialogs => dialogs.ShowError(It.IsAny<Error>(), "Не вдалося завантажити завдання"), Times.Once);

        // Невдала спроба не «займає» 10 секунд — можна одразу спробувати ще
        Assert.True(await viewModel.LoadAsync());
        Assert.Single(viewModel.Rows);
    }

    [Fact]
    public async Task Reload_KeepsSameOptionInstances()
    {
        // ComboBox не втрачає вибір: варіанти оновлюються на місці, без Clear()
        var viewModel = this.CreateViewModel();
        await viewModel.LoadAsync();
        var beta = viewModel.Projects.Single(project => project.Name == "Beta");
        var cleared = false;
        viewModel.Projects.CollectionChanged += (_, args) => cleared |= args.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Reset;

        await viewModel.LoadAsync(force: true);

        Assert.False(cleared);
        Assert.Same(beta, viewModel.Projects.Single(project => project.Name == "Beta"));
        Assert.Same(TasksViewModel.AllProjects, viewModel.SelectedProject);
    }

    [Fact]
    public async Task SelectingProject_FiltersRows()
    {
        var viewModel = this.CreateViewModel();
        await viewModel.LoadAsync();

        viewModel.SelectedProject = viewModel.Projects.Single(project => project.Name == "Beta");

        Assert.Equal(new[] { "PL-2", "PL-3" }, viewModel.Rows.Select(row => row.TaskCode).OrderBy(code => code));
    }

    [Fact]
    public async Task SearchText_MatchesCode()
    {
        var viewModel = this.CreateViewModel();
        await viewModel.LoadAsync();

        viewModel.SearchText = "pl-3";

        Assert.Equal("Вичитати", Assert.Single(viewModel.Rows).Title);
    }

    [Fact]
    public async Task InvalidPeriod_ShowsFilterErrorAndKeepsRows()
    {
        var viewModel = this.CreateViewModel();
        await viewModel.LoadAsync();

        viewModel.DeadlineFrom = new DateTime(2026, 12, 20);
        var before = viewModel.Rows.ToList();

        viewModel.DeadlineTo = new DateTime(2026, 12, 10);

        // Таблиця лишається такою, якою була до помилкового періоду
        Assert.True(viewModel.HasFilterError);
        Assert.Equal(before, viewModel.Rows);

        viewModel.DeadlineTo = null;
        Assert.False(viewModel.HasFilterError);
    }

    [Fact]
    public async Task ClearFilters_ResetsEverything()
    {
        var viewModel = this.CreateViewModel();
        await viewModel.LoadAsync();
        viewModel.SearchText = "Звіт";
        viewModel.OnlyOverdue = true;

        viewModel.ClearFiltersCommand.Execute(null);

        Assert.Equal(string.Empty, viewModel.SearchText);
        Assert.False(viewModel.OnlyOverdue);
        Assert.Equal(3, viewModel.Rows.Count);
    }

    [Fact]
    public async Task Rows_OwnerSeesAllActions()
    {
        var viewModel = this.CreateViewModel();
        await viewModel.LoadAsync();

        var row = viewModel.Rows.Single(item => item.Id == this.ownTask.Id);

        Assert.True(row.CanEdit && row.CanCopy && row.CanUpdateProgress && row.CanDelete);
        Assert.Equal("Власник", row.RoleTitle);
    }

    [Fact]
    public async Task Rows_ReaderSeesOnlyWhatRoleAllows()
    {
        var viewModel = this.CreateViewModel();
        await viewModel.LoadAsync();

        var foreign = viewModel.Rows.Single(item => item.Id == this.readerTask.Id);
        var assigned = viewModel.Rows.Single(item => item.Id == this.readerAssignedTask.Id);

        // Чуже завдання — лише перегляд
        Assert.False(foreign.CanEdit || foreign.CanCopy || foreign.CanUpdateProgress || foreign.CanDelete);

        // Призначене йому — може оновити прогрес, але не редагувати, копіювати чи видаляти
        Assert.True(assigned.CanUpdateProgress);
        Assert.False(assigned.CanEdit || assigned.CanCopy || assigned.CanDelete);
        Assert.Equal("Ви", assigned.AssigneeText);
    }

    [Fact]
    public async Task MenuCommand_RequestsAction()
    {
        var viewModel = this.CreateViewModel();
        await viewModel.LoadAsync();
        TaskActionRequest? request = null;
        viewModel.ActionRequested += (_, args) => request = args;
        var row = viewModel.Rows.Single(item => item.Id == this.ownTask.Id);

        row.DeleteCommand.Execute(null);

        Assert.Equal(TaskAction.Delete, request!.Action);
        Assert.Equal(this.ownTask.Id, request.Task.Id);
    }

    [Fact]
    public async Task Reload_KeepsSelectedRowAndFilters()
    {
        var viewModel = this.CreateViewModel();
        await viewModel.LoadAsync();
        viewModel.SelectedProject = viewModel.Projects.Single(project => project.Name == "Beta");
        viewModel.Select(this.readerAssignedTask.Id);

        await viewModel.LoadAsync(force: true);

        Assert.Equal("Beta", viewModel.SelectedProject!.Name);
        Assert.Equal(this.readerAssignedTask.Id, viewModel.SelectedRow!.Id);
    }

    [Fact]
    public void ShortDescription_LongTextIsTrimmed()
    {
        var task = new TaskModel { Id = Guid.NewGuid(), Title = "Довге", Description = new string('а', 500) };

        var row = new TaskRowViewModel(task, ProjectRole.CoExecutor, this.userId, (_, _) => { });

        Assert.EndsWith("…", row.ShortDescription);
        Assert.True(row.ShortDescription.Length < 300);
    }

    private TasksViewModel CreateViewModel()
    {
        return new TasksViewModel(this.taskMock.Object, this.projectMock.Object, this.sessionMock.Object, this.dialogsMock.Object, this.time);
    }

    // Годинник, який рухається лише вручну: перевіряємо обмеження «раз на 10 секунд» без очікування
    private sealed class ManualTime : TimeProvider
    {
        private DateTimeOffset now = new(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => this.now;

        public void Advance(TimeSpan by) => this.now += by;
    }
}
