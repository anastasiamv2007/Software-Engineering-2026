using SoftwareEngineering.BLL.Models;
using SoftwareEngineering.BLL.Services;
using SoftwareEngineering.DAL.Enums;
using SoftwareEngineering.ViewModels.Commands;

namespace SoftwareEngineering.ViewModels.Tasks;

/// <summary>
/// Один рядок таблиці завдань: дані для колонок, короткий опис для розгорнутого рядка
/// і права поточного користувача — за ними меню «⋯» показує лише дозволені дії.
/// Права беруться з ProjectPermissions, тобто ті самі, що перевіряють сервіси.
/// </summary>
public sealed class TaskRowViewModel
{
    private const int ShortDescriptionLength = 280;

    public TaskRowViewModel(TaskModel task, ProjectRole? role, Guid currentUserId, Action<TaskAction, TaskModel> requestAction)
    {
        this.Task = task ?? throw new ArgumentNullException(nameof(task));
        ArgumentNullException.ThrowIfNull(requestAction);

        var isAuthor = task.OwnerId == currentUserId;
        var isAssignee = task.AssigneeId == currentUserId;

        this.RoleTitle = RoleText(role, isAuthor);
        this.CanEdit = ProjectPermissions.CanCreateTasks(role) || isAuthor;
        this.CanCopy = ProjectPermissions.CanCreateTasks(role);
        this.CanUpdateProgress = ProjectPermissions.CanProgressTask(role, isAssignee);
        this.CanDelete = isAuthor || ProjectPermissions.IsManager(role);

        this.AssigneeText = task.AssigneeId switch
        {
            null => "Не призначено",
            var id when id == currentUserId => "Ви",
            _ => "Інший учасник",
        };

        var description = task.Description?.Trim();
        this.ShortDescription = string.IsNullOrEmpty(description)
            ? "Опис відсутній."
            : description.Length <= ShortDescriptionLength ? description : string.Concat(description.AsSpan(0, ShortDescriptionLength), "…");

        // Кожен пункт меню просить вікно виконати дію з цим завданням
        RelayCommand Action(TaskAction action) => new(() => requestAction(action, this.Task));

        this.OpenDetailsCommand = Action(TaskAction.Details);
        this.EditCommand = Action(TaskAction.Edit);
        this.CopyCommand = Action(TaskAction.Copy);
        this.UpdateProgressCommand = Action(TaskAction.UpdateProgress);
        this.DeleteCommand = Action(TaskAction.Delete);
    }

    public TaskModel Task { get; }

    // Властивості для колонок (і SortMemberPath) — щоб XAML не писав Task.X
    public Guid Id => this.Task.Id;

    public string Title => this.Task.Title;

    public string TaskCode => this.Task.TaskCode;

    public string ProjectName => this.Task.ProjectName ?? "—";

    public string? CategoryName => this.Task.CategoryName;

    public string? CategoryColorHex => this.Task.CategoryColorHex;

    public DateTime? Deadline => this.Task.Deadline;

    public TaskPriority Priority => this.Task.Priority;

    public TaskItemStatus Status => this.Task.Status;

    public string ShortDescription { get; }

    public string AssigneeText { get; }

    public string RoleTitle { get; }

    public bool CanEdit { get; }

    public bool CanCopy { get; }

    public bool CanUpdateProgress { get; }

    public bool CanDelete { get; }

    public RelayCommand OpenDetailsCommand { get; }

    public RelayCommand EditCommand { get; }

    public RelayCommand CopyCommand { get; }

    public RelayCommand UpdateProgressCommand { get; }

    public RelayCommand DeleteCommand { get; }

    private static string RoleText(ProjectRole? role, bool isAuthor)
    {
        return role switch
        {
            ProjectRole.Owner => "Власник",
            ProjectRole.CoOwner => "Співвласник",
            ProjectRole.CoExecutor => "Співвиконавець",
            ProjectRole.Reviewer => "Читач",
            _ => isAuthor ? "Автор завдання" : "—",
        };
    }
}
