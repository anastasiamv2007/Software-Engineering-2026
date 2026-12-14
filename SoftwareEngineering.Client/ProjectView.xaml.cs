using SoftwareEngineering.BLL.Interfaces;
using SoftwareEngineering.BLL.Models;
using SoftwareEngineering.BLL.Results;
using SoftwareEngineering.BLL.Services;
using SoftwareEngineering.DAL.Enums;
using System.Windows;
using System.Windows.Controls;

namespace SoftwareEngineering.Client;

public partial class ProjectsView : UserControl
{
    private readonly IProjectService _projectService;
    private readonly IProjectMemberService _projectMemberService;
    private readonly UserSession _userSession;
    private ProjectModel? _selectedProject;
    private bool _isCreateMode = false;

    /// <summary>
    /// Проєкти змінились так, що це зачіпає завдання (видалення проєкту каскадно видаляє його завдання,
    /// вилучення учасника чи зміна ролі змінює доступ). Головне вікно на це перечитує свій список завдань.
    /// </summary>
    public event EventHandler? ProjectsChanged;

    public ProjectsView()
    {
        InitializeComponent();

        var app = (App)Application.Current;
        _projectService = app.GetService<IProjectService>();
        _projectMemberService = app.GetService<IProjectMemberService>();
        _userSession = app.GetService<UserSession>();

        // Оновлюємо список кожного разу, коли вкладка "Пул проєктів" стає видимою
        IsVisibleChanged += ProjectsView_IsVisibleChanged;
    }

    private async void UserControl_Loaded(object sender, RoutedEventArgs e)
    {
        await LoadProjectsAsync();
    }

    private async void ProjectsView_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if ((bool)e.NewValue)
        {
            await LoadProjectsAsync();
        }
    }

    private async Task LoadProjectsAsync()
    {
        var currentUserId = _userSession.CurrentUser?.Id ?? Guid.Empty;
        var projects = await _projectService.GetUserProjectsAsync(currentUserId);
        if (projects.ShowIfFailed("Не вдалося завантажити проєкти"))
        {
            return;
        }

        LstProjects.ItemsSource = projects.Value!;
        DetailsPanel.Visibility = Visibility.Collapsed;
        _selectedProject = null;
    }

    private async void LstProjects_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (LstProjects.SelectedItem is ProjectModel selected)
        {
            _selectedProject = selected;
            _isCreateMode = false;

            TxtHeader.Text = "Редагування проєкту";
            TxtProjectName.Text = selected.Name;
            TxtTasksCount.Text = selected.TasksCount.ToString();
            TxtCreatedAt.Text = selected.CreatedAt.ToLocalTime().ToString("dd.MM.yyyy HH:mm");

            // Поки не відомо, яка в нас роль у проєкті, кнопки керування сховані; роль приходить зі списку учасників
            ApplyProjectPermissions(null);
            TxtCoExecutorEmail.Text = string.Empty;
            MembersPanel.Visibility = Visibility.Visible;

            DetailsPanel.Visibility = Visibility.Visible;
            await LoadMembersAsync(selected.Id);
        }
    }

    private void BtnCreateNew_Click(object sender, RoutedEventArgs e)
    {
        LstProjects.SelectedItem = null;
        _selectedProject = null;
        _isCreateMode = true;

        TxtHeader.Text = "Створення нового проєкту";
        TxtProjectName.Text = string.Empty;
        TxtTasksCount.Text = "0";
        TxtCreatedAt.Text = DateTime.Now.ToString("dd.MM.yyyy HH:mm");

        TxtProjectName.IsReadOnly = false;
        BtnLeaveProject.Visibility = Visibility.Collapsed;
        BtnTransferOwnership.Visibility = Visibility.Collapsed;
        BtnSave.Visibility = Visibility.Visible;
        BtnDelete.Visibility = Visibility.Collapsed;

        // Співвиконавців можна додати лише до вже створеного проєкту
        CoExecutorPanel.Visibility = Visibility.Collapsed;

        MembersPanel.Visibility = Visibility.Collapsed;

        DetailsPanel.Visibility = Visibility.Visible;
        TxtProjectName.Focus();
    }

    private async void BtnSave_Click(object sender, RoutedEventArgs e)
    {
        var currentUserId = _userSession.CurrentUser?.Id ?? Guid.Empty;

        Result result;
        if (_isCreateMode)
        {
            result = await _projectService.CreateProjectAsync(
                new CreateProjectModel { Name = TxtProjectName.Text, OwnerId = currentUserId },
                currentUserId);
        }
        else if (_selectedProject != null)
        {
            result = await _projectService.UpdateProjectAsync(
                new UpdateProjectModel { Id = _selectedProject.Id, Name = TxtProjectName.Text },
                currentUserId);
        }
        else
        {
            return;
        }

        if (result.ShowIfFailed("Проєкт не збережено"))
        {
            return;
        }

        await LoadProjectsAsync();
        ProjectsChanged?.Invoke(this, EventArgs.Empty);
    }

    private async void BtnDelete_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedProject != null)
        {
            // У БД каскад: разом із проєктом зникають його завдання, підзадачі й коментарі — кажемо про це прямо
            var tasksNote = _selectedProject.TasksCount > 0
                ? $"\nРазом із ним буде видалено завдань: {_selectedProject.TasksCount} (з підзадачами та коментарями)."
                : string.Empty;
            var result = MessageBox.Show($"Ви дійсно бажаєте видалити проєкт \"{_selectedProject.Name}\"?{tasksNote}",
                                         "Підтвердження", MessageBoxButton.YesNo, MessageBoxImage.Warning);

            if (result == MessageBoxResult.Yes)
            {
                var currentUserId = _userSession.CurrentUser?.Id ?? Guid.Empty;
                var deleted = await _projectService.DeleteProjectAsync(_selectedProject.Id, currentUserId);
                if (deleted.ShowIfFailed("Проєкт не видалено"))
                {
                    return;
                }

                await LoadProjectsAsync();
                ProjectsChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    private async void BtnAddCoExecutor_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedProject == null) return;

        var email = TxtCoExecutorEmail.Text.Trim();
        var currentUserId = _userSession.CurrentUser?.Id ?? Guid.Empty;

        // Сервіс сам перевіряє email і права — відмова приходить у Result
        var result = await _projectMemberService.AddCoExecutorAsync(_selectedProject.Id, email, currentUserId);

        if (result.ShowIfFailed("Співвиконавця не додано"))
        {
            return;
        }

        MessageBox.Show($"Користувача {email} успішно додано до проєкту!", "Успіх", MessageBoxButton.OK, MessageBoxImage.Information);
        TxtCoExecutorEmail.Text = string.Empty;
        await LoadMembersAsync(_selectedProject.Id);
    }

    private static string RoleText(ProjectRole role) => role switch
    {
        ProjectRole.Owner => "Власник",
        ProjectRole.CoOwner => "Співвласник",
        ProjectRole.CoExecutor => "Співвиконавець",
        ProjectRole.Reviewer => "Читач",
        _ => role.ToString(),
    };

    /// <summary>
    /// Що видно на вкладці, залежно від ролі: керівники (власник і співвласники) перейменовують проєкт і додають людей;
    /// видалити проєкт і передати власність може лише власник; покинути проєкт — усі, крім власника.
    /// </summary>
    private void ApplyProjectPermissions(ProjectRole? role)
    {
        static Visibility VisibleIf(bool condition) => condition ? Visibility.Visible : Visibility.Collapsed;

        var isManager = ProjectPermissions.IsManager(role);
        var isOwner = ProjectPermissions.IsOwner(role);

        TxtProjectName.IsReadOnly = !isManager;
        BtnSave.Visibility = VisibleIf(isManager);
        CoExecutorPanel.Visibility = VisibleIf(isManager);
        BtnDelete.Visibility = VisibleIf(isOwner);
        BtnTransferOwnership.Visibility = VisibleIf(isOwner);
        BtnLeaveProject.Visibility = VisibleIf(ProjectPermissions.CanLeave(role));
    }

    private async Task LoadMembersAsync(Guid projectId)
    {
        var currentUserId = _userSession.CurrentUser?.Id ?? Guid.Empty;
        var result = await _projectMemberService.GetMembersAsync(projectId, currentUserId);

        // Користувач міг вибрати інший проєкт, поки йшов запит
        if (_selectedProject?.Id != projectId)
        {
            return;
        }

        if (result.IsFailure)
        {
            MembersList.ItemsSource = null;
            return;
        }

        // Наша роль у цьому проєкті — з того ж списку учасників
        var members = result.Value!;
        var myRole = members.FirstOrDefault(member => member.UserId == currentUserId)?.Role;
        ApplyProjectPermissions(myRole);

        MembersList.ItemsSource = members
            .Select(member =>
            {
                // Власника не чіпає ніхто; співвласник керує лише співвиконавцями й читачами; себе — ніхто
                var canManage = member.UserId != currentUserId && ProjectPermissions.CanManageMember(myRole, member.Role);
                return new MemberRow
                {
                    UserId = member.UserId,
                    FullName = member.FullName,
                    Email = member.Email,
                    Role = member.Role,
                    RemoveVisibility = canManage ? Visibility.Visible : Visibility.Collapsed,
                    RoleComboVisibility = canManage ? Visibility.Visible : Visibility.Collapsed,
                    RoleTextVisibility = canManage ? Visibility.Collapsed : Visibility.Visible,
                };
            })
            .ToList();
    }

    private async void CmbMemberRole_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // SelectionChanged спрацьовує і під час побудови списку — реагуємо лише на справжню зміну
        if (_selectedProject == null
            || sender is not ComboBox { DataContext: MemberRow row, SelectedValue: ProjectRole newRole } comboBox
            || newRole == row.Role)
        {
            return;
        }

        var currentUserId = _userSession.CurrentUser?.Id ?? Guid.Empty;
        var result = await _projectMemberService.ChangeRoleAsync(_selectedProject.Id, row.UserId, newRole, currentUserId);

        if (result.IsSuccess)
        {
            row.Role = newRole;
            ProjectsChanged?.Invoke(this, EventArgs.Empty);
            return;
        }

        MessageBox.Show(result.Error?.Message ?? "Не вдалося змінити роль.", "Роль не змінено", MessageBoxButton.OK, MessageBoxImage.Warning);

        // Повертаємо попереднє значення (повторний SelectionChanged відсіється перевіркою newRole == row.Role)
        comboBox.SelectedValue = row.Role;
    }

    private async void BtnRemoveMember_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedProject == null || sender is not Button { Tag: Guid memberId })
        {
            return;
        }

        var answer = MessageBox.Show(
            "Видалити учасника з проєкту?\nЙого задачі перейдуть до власника проєкту, а виконавця в задачах буде знято.",
            "Підтвердження",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (answer != MessageBoxResult.Yes)
        {
            return;
        }

        var currentUserId = _userSession.CurrentUser?.Id ?? Guid.Empty;
        var result = await _projectMemberService.RemoveMemberAsync(_selectedProject.Id, memberId, currentUserId);

        // Список перечитуємо в будь-якому разі: учасника могли вже прибрати з іншого ПК
        result.ShowIfFailed("Учасника не видалено");
        await LoadMembersAsync(_selectedProject.Id);
        if (result.IsSuccess)
        {
            ProjectsChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private async void BtnLeaveProject_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedProject == null)
        {
            return;
        }

        var answer = MessageBox.Show(
            $"Ви дійсно бажаєте покинути проєкт \"{_selectedProject.Name}\"?\nВи втратите доступ до проєкту. З завдань, де ви виконавець, вас буде знято, а завдання, автором яких ви є, перейдуть власнику проєкту.",
            "Покинути проєкт",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (answer != MessageBoxResult.Yes)
        {
            return;
        }

        var currentUserId = _userSession.CurrentUser?.Id ?? Guid.Empty;
        var result = await _projectMemberService.LeaveProjectAsync(_selectedProject.Id, currentUserId);

        if (result.ShowIfFailed("Не вдалося покинути проєкт"))
        {
            return;
        }

        MessageBox.Show($"Ви покинули проєкт \"{_selectedProject.Name}\".", "Успіх", MessageBoxButton.OK, MessageBoxImage.Information);
        await LoadProjectsAsync();
        ProjectsChanged?.Invoke(this, EventArgs.Empty);
    }

    private async void BtnTransferOwnership_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedProject == null) return;

        var currentUserId = _userSession.CurrentUser?.Id ?? Guid.Empty;
        var candidatesResult = await _projectMemberService.GetTransferCandidatesAsync(_selectedProject.Id, currentUserId);

        if (candidatesResult.ShowIfFailed("Не вдалося отримати список учасників"))
        {
            return;
        }

        var candidates = candidatesResult.Value!;
        if (candidates.Count == 0)
        {
            MessageBox.Show(
                "У проєкті поки немає інших учасників. Спочатку додайте хоча б одного співвиконавця за email.",
                "Немає кандидатів",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        var dialog = new TransferOwnershipWindow(
            _projectMemberService,
            _selectedProject.Id,
            _selectedProject.Name,
            currentUserId,
            candidates)
        {
            Owner = Window.GetWindow(this)
        };

        if (dialog.ShowDialog() == true && dialog.IsTransferred)
        {
            var transferredProjectId = _selectedProject.Id;

            await LoadProjectsAsync();
            ProjectsChanged?.Invoke(this, EventArgs.Empty);

            var updatedProject = LstProjects.Items
                .OfType<ProjectModel>()
                .FirstOrDefault(p => p.Id == transferredProjectId);

            if (updatedProject != null)
            {
                LstProjects.SelectedItem = updatedProject;
            }
        }
    }

    private sealed record RoleOption(ProjectRole Role, string Title);

    /// <summary>
    /// Рядок списку учасників: роль можна змінити у випадаючому списку (власник або співвласник, за ProjectPermissions).
    /// </summary>
    private sealed class MemberRow
    {
        // Власник і співвласник можуть видати ці три ролі (зокрема призначити співвласника)
        public static IReadOnlyList<RoleOption> AssignableRoles { get; } = new[]
        {
            new RoleOption(ProjectRole.CoOwner, RoleText(ProjectRole.CoOwner)),
            new RoleOption(ProjectRole.CoExecutor, RoleText(ProjectRole.CoExecutor)),
            new RoleOption(ProjectRole.Reviewer, RoleText(ProjectRole.Reviewer)),
        };

        public Guid UserId { get; init; }

        public string FullName { get; init; } = string.Empty;

        public string Email { get; init; } = string.Empty;

        public ProjectRole Role { get; set; }

        public string RoleTitle => RoleText(this.Role);

        public IReadOnlyList<RoleOption> RoleOptions => AssignableRoles;

        public Visibility RemoveVisibility { get; init; }

        public Visibility RoleComboVisibility { get; init; }

        public Visibility RoleTextVisibility { get; init; }
    }
}
