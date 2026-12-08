using System.Collections.ObjectModel;
using SoftwareEngineering.BLL.Interfaces;
using SoftwareEngineering.BLL.Models;
using SoftwareEngineering.ViewModels.Commands;
using SoftwareEngineering.ViewModels.Services;

namespace SoftwareEngineering.ViewModels.Activity;

/// <summary>
/// Вкладка «Активності» (№12): стрічка подій з усіх проєктів користувача або з одного.
/// Тут уся логіка сторінки — фільтр, «Оновити», «Показати ще», відкриття завдання.
/// Вікно лише прив'язує до неї XAML; жодного звернення до елементів керування.
/// </summary>
public sealed class ActivityViewModel : ViewModelBase
{
    public const int PageSize = 50;

    private readonly IActivityLogService activityLogService;
    private readonly IProjectService projectService;
    private readonly IUserSession userSession;
    private readonly IDialogService dialogs;

    private ProjectModel? selectedProject;
    private ActivityItem? selectedItem;
    private bool hasMore;
    private bool isEmpty;

    // Поки список проєктів заповнюється, зміна SelectedProject не має запускати ще одне завантаження
    private bool fillingProjects;

    public ActivityViewModel(IActivityLogService activityLogService, IProjectService projectService, IUserSession userSession, IDialogService dialogs)
    {
        this.activityLogService = activityLogService ?? throw new ArgumentNullException(nameof(activityLogService));
        this.projectService = projectService ?? throw new ArgumentNullException(nameof(projectService));
        this.userSession = userSession ?? throw new ArgumentNullException(nameof(userSession));
        this.dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));

        this.RefreshCommand = new AsyncRelayCommand(this.LoadAsync);
        this.LoadMoreCommand = new AsyncRelayCommand(() => this.LoadFeedAsync(reset: false), () => this.HasMore);
        this.OpenSelectedCommand = new AsyncRelayCommand(this.OpenSelectedAsync);
    }

    /// <summary>
    /// Просить вікно відкрити деталі завдання. Навігація — справа вікна, ViewModel лише каже «яке».
    /// </summary>
    public event EventHandler<Guid>? TaskOpenRequested;

    /// <summary>
    /// Події на екрані. ObservableCollection сама повідомляє ListBox про додані й видалені рядки.
    /// </summary>
    public ObservableCollection<ActivityItem> Items { get; } = new();

    /// <summary>
    /// Варіанти фільтра: «Усі проєкти» (Id = Guid.Empty) і проєкти користувача.
    /// </summary>
    public ObservableCollection<ProjectModel> Projects { get; } = new();

    public AsyncRelayCommand RefreshCommand { get; }

    public AsyncRelayCommand LoadMoreCommand { get; }

    public AsyncRelayCommand OpenSelectedCommand { get; }

    /// <summary>
    /// Завантаження, запущене зміною фільтра. Потрібне тестам, щоб дочекатися результату.
    /// </summary>
    public Task FilterLoad { get; private set; } = Task.CompletedTask;

    public ProjectModel? SelectedProject
    {
        get => this.selectedProject;
        set
        {
            // Новий фільтр — стрічка з початку
            if (this.SetProperty(ref this.selectedProject, value) && !this.fillingProjects)
            {
                this.FilterLoad = this.LoadFeedAsync(reset: true);
            }
        }
    }

    public ActivityItem? SelectedItem
    {
        get => this.selectedItem;
        set => this.SetProperty(ref this.selectedItem, value);
    }

    /// <summary>
    /// Остання порція була повною — можливо, є старіші події (кнопка «Показати ще»).
    /// </summary>
    public bool HasMore
    {
        get => this.hasMore;
        private set
        {
            if (this.SetProperty(ref this.hasMore, value))
            {
                this.LoadMoreCommand.RaiseCanExecuteChanged();
            }
        }
    }

    /// <summary>
    /// Подій немає — показати підказку замість порожнього списку.
    /// </summary>
    public bool IsEmpty
    {
        get => this.isEmpty;
        private set => this.SetProperty(ref this.isEmpty, value);
    }

    private Guid CurrentUserId => this.userSession.CurrentUserId ?? Guid.Empty;

    /// <summary>
    /// Відкриття вкладки або «Оновити»: список проєктів для фільтра, потім стрічка з початку.
    /// </summary>
    public async Task LoadAsync()
    {
        await this.LoadProjectsAsync();
        await this.LoadFeedAsync(reset: true);
    }

    // Вибраний раніше проєкт лишається вибраним між відкриттями вкладки
    private async Task LoadProjectsAsync()
    {
        var previousId = this.SelectedProject?.Id;
        var result = await this.projectService.GetUserProjectsAsync(this.CurrentUserId);
        if (this.dialogs.ShowIfFailed(result, "Не вдалося завантажити проєкти"))
        {
            return;
        }

        this.fillingProjects = true;
        try
        {
            this.Projects.Clear();
            this.Projects.Add(new ProjectModel { Id = Guid.Empty, Name = "Усі проєкти" });
            foreach (var project in result.Value!)
            {
                this.Projects.Add(project);
            }

            this.SelectedProject = this.Projects.FirstOrDefault(project => project.Id == previousId) ?? this.Projects[0];
        }
        finally
        {
            this.fillingProjects = false;
        }
    }

    // reset: true — з початку (нові зверху); false — «Показати ще», старіші за вже показані
    private async Task LoadFeedAsync(bool reset)
    {
        var projectId = this.SelectedProject is { Id: var id } && id != Guid.Empty ? id : (Guid?)null;
        long? beforeId = reset || this.Items.Count == 0 ? null : this.Items[^1].Id;

        var result = await this.activityLogService.GetFeedAsync(this.CurrentUserId, projectId, beforeId, PageSize);
        if (this.dialogs.ShowIfFailed(result, "Не вдалося завантажити активності"))
        {
            return;
        }

        if (reset)
        {
            this.Items.Clear();
        }

        var page = result.Value!;
        foreach (var entry in page)
        {
            this.Items.Add(ActivityItem.From(entry));
        }

        this.IsEmpty = this.Items.Count == 0;
        this.HasMore = page.Count == PageSize;
    }

    private Task OpenSelectedAsync()
    {
        if (this.SelectedItem is not { } item)
        {
            return Task.CompletedTask;
        }

        // Подія про проєкт або про вже видалене завдання — відкривати нічого
        if (item.TaskId is not { } taskId)
        {
            this.dialogs.ShowInfo("Ця подія не прив'язана до наявного завдання (воно видалене або це подія проєкту).", "Активності");
            return Task.CompletedTask;
        }

        this.TaskOpenRequested?.Invoke(this, taskId);
        return Task.CompletedTask;
    }
}
