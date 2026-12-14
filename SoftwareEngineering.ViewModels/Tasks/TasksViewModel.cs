using System.Collections.ObjectModel;
using System.Globalization;
using SoftwareEngineering.BLL.Interfaces;
using SoftwareEngineering.BLL.Models;
using SoftwareEngineering.BLL.Services;
using SoftwareEngineering.DAL.Enums;
using SoftwareEngineering.ViewModels.Commands;
using SoftwareEngineering.ViewModels.Services;

namespace SoftwareEngineering.ViewModels.Tasks;

/// <summary>
/// Сторінка «Список завдань»: завантаження з БД (з обмеженням частоти), пошук, фільтри, сортування
/// і рядки з правами для меню «⋯». Вікно лише прив'язує до неї XAML і виконує дії, які вона просить.
/// </summary>
public sealed class TasksViewModel : ViewModelBase
{
    /// <summary>
    /// Не частіше ніж раз на 10 секунд (до 6 запитів на хвилину): перемикання вкладок і «Оновити»
    /// не засипають БД запитами. Свої зміни (створення, редагування) оновлюють список одразу (force).
    /// </summary>
    public static readonly TimeSpan MinRefreshInterval = TimeSpan.FromSeconds(10);

    private readonly ITaskService taskService;
    private readonly IProjectService projectService;
    private readonly IUserSession userSession;
    private readonly IDialogService dialogs;
    private readonly TimeProvider time;

    private readonly Dictionary<Guid, ProjectRole?> roles = new();

    private DateTimeOffset? lastLoad;

    private string searchText = string.Empty;
    private FilterOption<TaskItemStatus> selectedStatus;
    private FilterOption<TaskPriority> selectedPriority;
    private CategoryOption? selectedCategory;
    private ProjectOption? selectedProject;
    private FilterOption<TaskSortOption> selectedSort;
    private DateTime? deadlineFrom;
    private DateTime? deadlineTo;
    private bool onlyOverdue;
    private TaskRowViewModel? selectedRow;
    private string? filterError;
    private string summaryText = string.Empty;
    private string refreshText = string.Empty;

    // Поки списки варіантів заповнюються, зміни вибору не повинні щоразу перефільтровувати таблицю
    private bool suppressFilter;

    public TasksViewModel(ITaskService taskService, IProjectService projectService, IUserSession userSession, IDialogService dialogs, TimeProvider time)
    {
        this.taskService = taskService ?? throw new ArgumentNullException(nameof(taskService));
        this.projectService = projectService ?? throw new ArgumentNullException(nameof(projectService));
        this.userSession = userSession ?? throw new ArgumentNullException(nameof(userSession));
        this.dialogs = dialogs ?? throw new ArgumentNullException(nameof(dialogs));
        this.time = time ?? throw new ArgumentNullException(nameof(time));

        this.selectedStatus = this.StatusOptions[0];
        this.selectedPriority = this.PriorityOptions[0];
        this.selectedSort = this.SortOptions[0];
        this.Categories.Add(AllCategories);
        this.selectedCategory = AllCategories;
        this.Projects.Add(AllProjects);
        this.selectedProject = AllProjects;

        this.RefreshCommand = new AsyncRelayCommand(this.RefreshAsync);
        this.ClearFiltersCommand = new RelayCommand(this.ClearFilters);
    }

    /// <summary>
    /// Користувач обрав дію в меню «⋯» (або подвійний клік — «Деталі»). Сторінки й діалоги відкриває вікно.
    /// </summary>
    public event EventHandler<TaskActionRequest>? ActionRequested;

    /// <summary>
    /// Завдання щойно перечитано з БД — вікно оновлює календар, огляд і статистику.
    /// </summary>
    public event EventHandler? TasksReloaded;

    public static CategoryOption AllCategories { get; } = new(null, "Всі", null);

    public static ProjectOption AllProjects { get; } = new(null, "Усі проєкти");

    public IReadOnlyList<FilterOption<TaskItemStatus>> StatusOptions { get; } = new FilterOption<TaskItemStatus>[]
    {
        new("Всі", null),
        new("До виконання", TaskItemStatus.Todo),
        new("В роботі", TaskItemStatus.InProgress),
        new("На перевірці", TaskItemStatus.InReview),
        new("На доопрацюванні", TaskItemStatus.NeedsRevision),
        new("Виконано", TaskItemStatus.Done),
    };

    public IReadOnlyList<FilterOption<TaskPriority>> PriorityOptions { get; } = new FilterOption<TaskPriority>[]
    {
        new("Всі", null),
        new("Високий", TaskPriority.High),
        new("Середній", TaskPriority.Medium),
        new("Низький", TaskPriority.Low),
    };

    public IReadOnlyList<FilterOption<TaskSortOption>> SortOptions { get; } = new FilterOption<TaskSortOption>[]
    {
        new("Дедлайном (найближчі)", TaskSortOption.ByDeadlineAsc),
        new("Пріоритетом (високий → низький)", TaskSortOption.ByPriorityDesc),
        new("Назвою (А-Я)", TaskSortOption.ByTitleAsc),
        new("Статусом (до виконання → виконано)", TaskSortOption.ByStatus),
    };

    public ObservableCollection<CategoryOption> Categories { get; } = new();

    public ObservableCollection<ProjectOption> Projects { get; } = new();

    /// <summary>
    /// Рядки таблиці після пошуку, фільтрів і сортування.
    /// </summary>
    public ObservableCollection<TaskRowViewModel> Rows { get; } = new();

    /// <summary>
    /// Усі завдання користувача, як прийшли з БД. Ними ж користуються календар і огляд.
    /// </summary>
    public IReadOnlyList<TaskModel> AllTasks { get; private set; } = Array.Empty<TaskModel>();

    public AsyncRelayCommand RefreshCommand { get; }

    public RelayCommand ClearFiltersCommand { get; }

    public string SearchText
    {
        get => this.searchText;
        set => this.SetFilter(ref this.searchText, value ?? string.Empty);
    }

    public FilterOption<TaskItemStatus> SelectedStatus
    {
        get => this.selectedStatus;
        set => this.SetFilter(ref this.selectedStatus, value ?? this.StatusOptions[0]);
    }

    public FilterOption<TaskPriority> SelectedPriority
    {
        get => this.selectedPriority;
        set => this.SetFilter(ref this.selectedPriority, value ?? this.PriorityOptions[0]);
    }

    public CategoryOption? SelectedCategory
    {
        get => this.selectedCategory;
        set => this.SetFilter(ref this.selectedCategory, value);
    }

    public ProjectOption? SelectedProject
    {
        get => this.selectedProject;
        set => this.SetFilter(ref this.selectedProject, value);
    }

    public FilterOption<TaskSortOption> SelectedSort
    {
        get => this.selectedSort;
        set => this.SetFilter(ref this.selectedSort, value ?? this.SortOptions[0]);
    }

    public DateTime? DeadlineFrom
    {
        get => this.deadlineFrom;
        set => this.SetFilter(ref this.deadlineFrom, value);
    }

    public DateTime? DeadlineTo
    {
        get => this.deadlineTo;
        set => this.SetFilter(ref this.deadlineTo, value);
    }

    public bool OnlyOverdue
    {
        get => this.onlyOverdue;
        set => this.SetFilter(ref this.onlyOverdue, value);
    }

    /// <summary>
    /// Вибраний рядок: один клік розгортає під ним короткий опис (RowDetails).
    /// </summary>
    public TaskRowViewModel? SelectedRow
    {
        get => this.selectedRow;
        set => this.SetProperty(ref this.selectedRow, value);
    }

    /// <summary>
    /// Помилка фільтра (наприклад, «з» пізніше за «по») — показується під панеллю, таблиця лишається попередньою.
    /// </summary>
    public string? FilterError
    {
        get => this.filterError;
        private set
        {
            if (this.SetProperty(ref this.filterError, value))
            {
                this.OnPropertyChanged(nameof(this.HasFilterError));
            }
        }
    }

    public bool HasFilterError => this.FilterError is not null;

    /// <summary>
    /// «Показано 5 з 12».
    /// </summary>
    public string SummaryText
    {
        get => this.summaryText;
        private set => this.SetProperty(ref this.summaryText, value);
    }

    /// <summary>
    /// Коли дані востаннє взято з БД, або чому зараз не оновлено (обмеження частоти).
    /// </summary>
    public string RefreshText
    {
        get => this.refreshText;
        private set => this.SetProperty(ref this.refreshText, value);
    }

    private Guid CurrentUserId => this.userSession.CurrentUserId ?? Guid.Empty;

    /// <summary>
    /// Перечитати проєкти й завдання з БД. Без force — не частіше за MinRefreshInterval;
    /// повертає true, якщо дані справді оновлено.
    /// </summary>
    public async Task<bool> LoadAsync(bool force = false)
    {
        var now = this.time.GetUtcNow();
        if (!force && this.SecondsUntilRefresh(now) > 0)
        {
            return false;
        }

        // Час фіксуємо до запиту: друге натискання під час завантаження теж не піде в БД
        this.lastLoad = now;

        var projects = await this.projectService.GetUserProjectsAsync(this.CurrentUserId);
        if (this.dialogs.ShowIfFailed(projects, "Не вдалося завантажити проєкти"))
        {
            this.lastLoad = null;
            return false;
        }

        var tasks = await this.taskService.GetUserTasksAsync(this.CurrentUserId);
        if (this.dialogs.ShowIfFailed(tasks, "Не вдалося завантажити завдання"))
        {
            this.lastLoad = null;
            return false;
        }

        this.roles.Clear();
        foreach (var project in projects.Value!)
        {
            this.roles[project.Id] = project.CurrentUserRole;
        }

        this.AllTasks = tasks.Value!;
        this.FillProjects(projects.Value!);
        this.ApplyFilter();
        this.RefreshText = $"Оновлено о {now.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture)}";
        this.TasksReloaded?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>
    /// Кнопка «Оновити»: якщо дані щойно брались із БД — пояснити, коли можна знову.
    /// </summary>
    public async Task RefreshAsync()
    {
        if (!await this.LoadAsync())
        {
            var wait = this.SecondsUntilRefresh(this.time.GetUtcNow());
            if (wait > 0)
            {
                this.RefreshText = $"Дані щойно оновлено. Повторно — через {wait:0} с.";
            }
        }
    }

    /// <summary>
    /// Категорії приходять зі сторінки «Категорії» (вікно перечитує їх після змін). Вибір зберігається.
    /// </summary>
    public void SetCategories(IReadOnlyList<CategoryModel> list)
    {
        ArgumentNullException.ThrowIfNull(list);
        var previousId = this.SelectedCategory?.Id;
        var options = list.Select(category => new CategoryOption(category.Id, category.Name, category.ColorHex)).Prepend(AllCategories).ToList();

        this.suppressFilter = true;
        try
        {
            SyncOptions(this.Categories, options);
            this.SelectedCategory = this.Categories.FirstOrDefault(option => option.Id == previousId) ?? AllCategories;
        }
        finally
        {
            this.suppressFilter = false;
        }

        this.ApplyFilter();
    }

    /// <summary>
    /// Виділити завдання (наприклад, щойно створену копію).
    /// </summary>
    public void Select(Guid taskId)
    {
        this.SelectedRow = this.Rows.FirstOrDefault(row => row.Id == taskId);
    }

    /// <summary>
    /// Подвійний клік по рядку — відкрити деталі.
    /// </summary>
    public void OpenDetails(TaskRowViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row);
        this.RequestAction(TaskAction.Details, row.Task);
    }

    private void FillProjects(IReadOnlyList<ProjectModel> projects)
    {
        var previousId = this.SelectedProject?.Id;
        var options = projects
            .OrderBy(project => project.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(project => new ProjectOption(project.Id, project.Name))
            .Prepend(AllProjects)
            .ToList();

        this.suppressFilter = true;
        try
        {
            SyncOptions(this.Projects, options);
            this.SelectedProject = this.Projects.FirstOrDefault(option => option.Id == previousId) ?? AllProjects;
        }
        finally
        {
            this.suppressFilter = false;
        }
    }

    /// <summary>
    /// Оновити список варіантів на місці, без Clear(): якщо вибраний пункт лишається в списку,
    /// ComboBox не втрачає вибір (після Clear() WPF скидає SelectedItem у null і поле стає порожнім).
    /// </summary>
    private static void SyncOptions<T>(ObservableCollection<T> target, IReadOnlyList<T> desired)
    {
        for (var i = 0; i < desired.Count; i++)
        {
            if (i < target.Count && EqualityComparer<T>.Default.Equals(target[i], desired[i]))
            {
                continue;
            }

            var existing = target.IndexOf(desired[i]);
            if (existing > i)
            {
                target.Move(existing, i);
            }
            else
            {
                target.Insert(i, desired[i]);
            }
        }

        while (target.Count > desired.Count)
        {
            target.RemoveAt(target.Count - 1);
        }
    }

    private int SecondsUntilRefresh(DateTimeOffset now)
    {
        if (this.lastLoad is not { } last || now - last >= MinRefreshInterval)
        {
            return 0;
        }

        return (int)Math.Ceiling((MinRefreshInterval - (now - last)).TotalSeconds);
    }

    private void ClearFilters()
    {
        this.suppressFilter = true;
        try
        {
            this.SearchText = string.Empty;
            this.SelectedStatus = this.StatusOptions[0];
            this.SelectedPriority = this.PriorityOptions[0];
            this.SelectedCategory = AllCategories;
            this.SelectedProject = AllProjects;
            this.SelectedSort = this.SortOptions[0];
            this.DeadlineFrom = null;
            this.DeadlineTo = null;
            this.OnlyOverdue = false;
        }
        finally
        {
            this.suppressFilter = false;
        }

        this.ApplyFilter();
    }

    // Змінилось значення фільтра — одразу перефільтрувати (крім пакетних змін під suppressFilter)
    private void SetFilter<T>(ref T field, T value)
    {
        if (this.SetProperty(ref field, value) && !this.suppressFilter)
        {
            this.ApplyFilter();
        }
    }

    private void ApplyFilter()
    {
        var criteria = new TaskFilterCriteria
        {
            SearchText = this.SearchText,
            Status = this.SelectedStatus.Value,
            Priority = this.SelectedPriority.Value,
            CategoryId = this.SelectedCategory?.Id,
            ProjectId = this.SelectedProject?.Id,
            OnlyOverdue = this.OnlyOverdue,
            DeadlineFrom = this.DeadlineFrom,
            DeadlineTo = this.DeadlineTo,
            SortBy = this.SelectedSort.Value ?? TaskSortOption.ByDeadlineAsc,
        };

        // Фільтрація — чиста логіка BLL (TaskFilter); тут лише перетворення на рядки таблиці
        var result = TaskFilter.Apply(this.AllTasks, criteria);
        if (result.IsFailure)
        {
            this.FilterError = result.Error!.Message;
            return;
        }

        this.FilterError = null;
        var selectedId = this.SelectedRow?.Id;

        this.Rows.Clear();
        foreach (var task in result.Value!)
        {
            this.roles.TryGetValue(task.ProjectId, out var role);
            this.Rows.Add(new TaskRowViewModel(task, role, this.CurrentUserId, this.RequestAction));
        }

        this.SelectedRow = this.Rows.FirstOrDefault(row => row.Id == selectedId);
        this.SummaryText = $"Показано {this.Rows.Count} з {this.AllTasks.Count}";
    }

    private void RequestAction(TaskAction action, TaskModel task)
    {
        this.ActionRequested?.Invoke(this, new TaskActionRequest(action, task));
    }
}

/// <summary>
/// Що зробити і з яким завданням — аргумент події ActionRequested.
/// </summary>
public sealed record TaskActionRequest(TaskAction Action, TaskModel Task);
