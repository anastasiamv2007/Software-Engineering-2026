using Serilog;
using SoftwareEngineering.BLL.Interfaces;
using SoftwareEngineering.BLL.Models;
using SoftwareEngineering.BLL.Results;
using SoftwareEngineering.BLL.Services;
using SoftwareEngineering.DAL.Enums;
using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;


namespace SoftwareEngineering.Client
{
    public partial class MainWindow : Window
    {
        private readonly ITaskService taskService;
        private readonly IProjectService projectService;
        private readonly IUserSession userSession;
        private IReadOnlyList<TaskModel> allTasks = new List<TaskModel>();
        private TaskModel? currentSelectedTask;
        private readonly ICategoryService categoryService;
        private readonly ISubtaskService subtaskService;
        private readonly ICommentService commentService;
        private readonly IReviewService reviewService;
        private readonly IAuthService authService;
        private readonly IActivityLogService activityLogService;
        private Guid? detailsTaskId;
        private CategoryModel? selectedCategory;
        private string selectedCategoryColor = CategoryPalette[0];
        private readonly IStatisticsService statisticsService;


        private static readonly string[] CategoryPalette =
        {
            "#3B82F6", "#EC4899", "#8B5CF6", "#10B981", "#F59E0B", "#EF4444", "#06B6D4", "#6366F1",
        };

        public MainWindow(ITaskService taskService, IProjectService projectService, IUserSession userSession, ICategoryService categoryService, ISubtaskService subtaskService, ICommentService commentService, IStatisticsService statisticsService, IReviewService reviewService, IAuthService authService, IActivityLogService activityLogService)
        {
            InitializeComponent();
            this.taskService = taskService ?? throw new ArgumentNullException(nameof(taskService));
            this.projectService = projectService ?? throw new ArgumentNullException(nameof(projectService));
            this.userSession = userSession ?? throw new ArgumentNullException(nameof(userSession));
            this.categoryService = categoryService ?? throw new ArgumentNullException(nameof(categoryService));
            this.subtaskService = subtaskService ?? throw new ArgumentNullException(nameof(subtaskService));
            this.commentService = commentService ?? throw new ArgumentNullException(nameof(commentService));
            this.reviewService = reviewService ?? throw new ArgumentNullException(nameof(reviewService));
            this.authService = authService ?? throw new ArgumentNullException(nameof(authService));
            this.activityLogService = activityLogService ?? throw new ArgumentNullException(nameof(activityLogService));
            this.statisticsService = statisticsService ?? throw new ArgumentNullException(nameof(statisticsService));

            BuildCategoryPalette();
            StartCategoryCreateMode();

            // Поточний користувач береться із сесії, а не вводиться вручну
            UserNameText.Text = userSession.CurrentUser?.FullName ?? "Користувач";
            UserInitialsText.Text = GetInitials(userSession.CurrentUser?.FullName);

            DeadlineDatePicker.SelectedDate = DateTime.Now.AddDays(1);

            // Перемикачі теми показують поточний вибір; відписуємось при закритті, щоб статична подія не тримала вікно після виходу
            SyncThemeControls();
            ThemeManager.ThemeChanged += OnThemeChanged;
            Closed += (_, _) => ThemeManager.ThemeChanged -= OnThemeChanged;

            Loaded += async (_, _) =>
            {
                // Категорії потрібні для фільтра на сторінці завдань
                await LoadCategoriesAsync();
                await LoadTasksAsync();
            };
        }

        private void TasksDataGrid_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            // Подвійний клік по заголовку чи смузі прокрутки не має відкривати деталі вибраного раніше рядка
            var row = ItemsControl.ContainerFromElement(TasksDataGrid, (DependencyObject)e.OriginalSource) as DataGridRow;
            if (row?.Item is TaskModel)
            {
                // Та сама логіка, що й у кнопки "Деталі"
                GoToDetails_Click(sender, new RoutedEventArgs());
            }
        }

        private Guid CurrentUserId => userSession.CurrentUserId ?? Guid.Empty;

        // "Іван Петренко" -> "ІП"; логування виходу вже є всередині App.SignOut / SignOutAndDisconnect
        private static string GetInitials(string? fullName)
        {
            var parts = (fullName ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            return parts.Length == 0 ? "?" : string.Concat(parts.Take(2).Select(part => char.ToUpperInvariant(part[0])));
        }

        // Вкладка «Проєкти» змінила проєкти — список завдань, статистика й календар мають це побачити одразу
        private async void ProjectsView_ProjectsChanged(object? sender, EventArgs e)
        {
            await LoadTasksAsync();
        }

        // Меню облікового запису відкривається над карткою користувача, на всю її ширину
        private void AccountButton_Click(object sender, RoutedEventArgs e)
        {
            var menu = AccountButton.ContextMenu;
            menu.PlacementTarget = AccountButton;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Top;
            menu.MinWidth = AccountButton.ActualWidth;
            menu.IsOpen = true;
        }

        private void SignOut_Click(object sender, RoutedEventArgs e)
        {
            var result = MessageBox.Show(
                "Ви дійсно хочете вийти з облікового запису?\nЗбережений вхід на цьому пристрої буде скасовано.",
                "Вихід",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);
            if (result == MessageBoxResult.Yes)
            {
                ((App)Application.Current).SignOut();
            }
        }

        private void SignOutAndDisconnect_Click(object sender, RoutedEventArgs e)
        {
            var result = MessageBox.Show(
                "Відключитися від цієї бази та обрати іншу?\nЯкщо вхід збережено, для цієї бази логін наступного разу не знадобиться.",
                "Змінити базу",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);
            if (result == MessageBoxResult.Yes)
            {
                ((App)Application.Current).SignOutAndDisconnect();
            }
        }

        // DatePicker повертає лише дату — якщо день не змінився, лишаємо початковий дедлайн разом із часом
        private static DateTime? KeepTimeIfSameDay(DateTime? original, DateTime? picked)
        {
            return original.HasValue && picked.HasValue && original.Value.ToLocalTime().Date == picked.Value.Date
                ? original
                : picked;
        }

        private void Nav_Click(object sender, RoutedEventArgs e)
        {
            if (sender is RadioButton { Tag: string page })
            {
                ShowPage(page);
            }
        }

        // ---------- Історія вкладок: «назад» / «вперед» бічними кнопками миші або Alt+← / Alt+→ ----------
        //
        // Правила, щоб не відкрити вкладку в недійсному стані:
        // 1. Форми (редагування, прогрес, видалення) в історію не потрапляють: вони заповнені даними
        //    на момент відкриття, і після збереження чи видалення повертатися в них не можна.
        // 2. Деталі запам'ятовуються разом з id завдання і при поверненні завантажуються з БД заново.
        //    Якщо завдання вже видалили, цей крок історії мовчки пропускається.
        // 3. Решта вкладок і так перечитує дані, коли відкривається (або показує вже оновлений список).

        private const int MaxPageHistory = 50;

        private static readonly HashSet<string> FormPages = new() { "Edit", "UpdateProgress", "Delete" };

        private readonly List<PageEntry> backHistory = new();

        private readonly List<PageEntry> forwardHistory = new();

        private PageEntry currentEntry = new("Overview", null);

        private bool isNavigatingHistory;

        private void Window_PreviewMouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            // XButton1 — бічна кнопка «назад», XButton2 — «вперед»
            if (e.ChangedButton == System.Windows.Input.MouseButton.XButton1)
            {
                NavigateHistory(backHistory, forwardHistory);
                e.Handled = true;
            }
            else if (e.ChangedButton == System.Windows.Input.MouseButton.XButton2)
            {
                NavigateHistory(forwardHistory, backHistory);
                e.Handled = true;
            }
        }

        private void Window_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            // З Alt клавіша приходить як Key.System, а сама стрілка — у SystemKey
            if (e.Key != System.Windows.Input.Key.System)
            {
                return;
            }

            if (e.SystemKey == System.Windows.Input.Key.Left)
            {
                NavigateHistory(backHistory, forwardHistory);
                e.Handled = true;
            }
            else if (e.SystemKey == System.Windows.Input.Key.Right)
            {
                NavigateHistory(forwardHistory, backHistory);
                e.Handled = true;
            }
        }

        // from — звідки беремо крок (назад або вперед), to — куди кладемо поточну вкладку, щоб можна було повернутися
        private async void NavigateHistory(List<PageEntry> from, List<PageEntry> to)
        {
            // Поки деталі вантажаться з БД, повторні натискання ігноруємо, щоб кроки не перемішались
            if (isNavigatingHistory)
            {
                return;
            }

            isNavigatingHistory = true;
            using var navigation = UiBusy.Scope(() => { }, () => isNavigatingHistory = false);

            while (from.Count > 0)
            {
                var target = from[^1];
                from.RemoveAt(from.Count - 1);

                if (target.Page == "Details")
                {
                    if (target.TaskId is null)
                    {
                        continue;
                    }

                    var details = await taskService.GetDetailsAsync(target.TaskId.Value, CurrentUserId);
                    if (details.IsFailure)
                    {
                        // Завдання видалили або доступ забрали — пропускаємо цей крок і пробуємо наступний
                        continue;
                    }

                    ShowTaskDetails(details.Value!);
                    await LoadSubtasksAsync();
                    await LoadCommentsAsync();
                }

                Remember(to, currentEntry);
                ShowPage(target.Page, rememberInHistory: false);
                return;
            }
        }

        private static void Remember(List<PageEntry> history, PageEntry entry)
        {
            if (FormPages.Contains(entry.Page))
            {
                return;
            }

            history.Add(entry);
            if (history.Count > MaxPageHistory)
            {
                history.RemoveAt(0);
            }
        }

        // Підсвічуємо в меню пункт відкритої вкладки (у деталей і форм пункту немає — лишається попередній)
        private void SyncNavigation(string page)
        {
            var button = FindNavButtons(this).FirstOrDefault(radio => radio.Tag as string == page);
            if (button != null)
            {
                button.IsChecked = true;
            }
        }

        private static IEnumerable<RadioButton> FindNavButtons(DependencyObject parent)
        {
            foreach (var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
            {
                if (child is RadioButton { GroupName: "Nav" } radio)
                {
                    yield return radio;
                }

                foreach (var nested in FindNavButtons(child))
                {
                    yield return nested;
                }
            }
        }

        // Крок історії: вкладка і, для деталей, яке саме завдання було відкрито
        private sealed record PageEntry(string Page, Guid? TaskId);

        // async void: помилка завантаження сторінки дійде до глобального обробника в App, а не загубиться
        private async void ShowPage(string page, bool rememberInHistory = true)
        {
            var entry = new PageEntry(page, page == "Details" ? detailsTaskId : null);
            if (rememberInHistory && entry != currentEntry)
            {
                // Новий перехід, як у браузері, обнуляє «вперед»
                Remember(backHistory, currentEntry);
                forwardHistory.Clear();
            }

            currentEntry = entry;
            SyncNavigation(page);

            foreach (FrameworkElement element in PagesHost.Children)
            {
                element.Visibility = element.Name == $"Page_{page}" ? Visibility.Visible : Visibility.Collapsed;
            }

            // Список категорій оновлюємо щоразу, коли відкривається вкладка
            if (page == "Categories")
            {
                await LoadCategoriesAsync();
            }

            if (page == "Projects")
            {
                var projectsView = Page_Projects.Children.OfType<ProjectsView>().FirstOrDefault();
            }

            if (page == "Review")
            {
                await LoadReviewQueueAsync();
            }

            if (page == "Create")
            {
                await LoadProjectChoicesAsync();
            }

            if (page == "Calendar")
            {
                RenderCalendar();
            }

            if (page == "Settings")
            {
                LoadProfileForm();
            }

            if (page == "Activity")
            {
                await LoadActivityPageAsync();
            }

            if (page == "MyWork")
            {
                await LoadMyWorkAsync();
            }
        }

        private void CancelToTasks_Click(object sender, RoutedEventArgs e)
        {
            ShowPage("Tasks");
            NavTasks.IsChecked = true;
        }

        private async Task LoadTasksAsync()
        {
            // Лише завдання проєктів, де користувач — власник або співвиконавець
            var result = await taskService.GetUserTasksAsync(CurrentUserId);
            if (result.ShowIfFailed("Не вдалося завантажити завдання"))
            {
                return;
            }

            allTasks = result.Value!;
            ApplyFilter();
            if (Page_Calendar.Visibility == Visibility.Visible)
            {
                RenderCalendar();
            }
            if (Page_MyWork.Visibility == Visibility.Visible)
            {
                await LoadMyWorkAsync();
            }

            await UpdateStatsAsync(); ;
        }

        private void ApplyFilter()
        {
            if (allTasks == null) return;

            var criteria = new TaskFilterCriteria
            {
                Status = GetSelectedEnum<TaskItemStatus>(FilterStatusComboBox),
                Priority = GetSelectedEnum<TaskPriority>(FilterPriorityComboBox),
                CategoryId = GetSelectedCategoryId(FilterCategoryComboBox),
                OnlyOverdue = FilterOverdueCheckBox.IsChecked ?? false,
                DeadlineFrom = FilterDeadlineFromPicker.SelectedDate,
                DeadlineTo = FilterDeadlineToPicker.SelectedDate,
                SortBy = GetSelectedEnum<TaskSortOption>(SortComboBox) ?? TaskSortOption.ByDeadlineAsc,
            };

            var filterResult = TaskFilter.Apply(allTasks, criteria);
            if (filterResult.IsFailure)
            {
                // Помилку видно під панеллю фільтрів, а не у вікні: фільтр змінюють часто, MessageBox заважав би
                FilterErrorText.Text = filterResult.Error!.Message;
                FilterErrorText.Visibility = Visibility.Visible;
                return;
            }

            FilterErrorText.Visibility = Visibility.Collapsed;

            IReadOnlyList<TaskModel> filteredList = filterResult.Value!;

            // Пошук за назвою працює поверх фільтрів
            var query = SearchBox.Text?.Trim() ?? string.Empty;
            if (!string.IsNullOrEmpty(query))
            {
                filteredList = filteredList.Where(t => t.Title.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();
            }

            TasksDataGrid.ItemsSource = filteredList;
        }

        private static T? GetSelectedEnum<T>(ComboBox comboBox) where T : struct
        {
            if (comboBox?.SelectedItem is ComboBoxItem { Tag: not null } selectedItem &&
                Enum.TryParse(selectedItem.Tag.ToString(), out T result))
            {
                return result;
            }

            return null;
        }

        /// <summary>
        /// Оновлює списки категорій у фільтрі та формах завдання, зберігаючи поточний вибір.
        /// </summary>
        private void RefreshCategoryLists(IReadOnlyList<CategoryModel> categories)
        {
            FillCategoryComboBox(FilterCategoryComboBox, categories, "Всі");
            FillCategoryComboBox(CategoryComboBox, categories, "Без категорії");
            FillCategoryComboBox(EditCategoryComboBox, categories, "Без категорії");
        }

        private static void FillCategoryComboBox(ComboBox comboBox, IReadOnlyList<CategoryModel> categories, string emptyText)
        {
            var selectedId = GetSelectedCategoryId(comboBox);

            comboBox.Items.Clear();
            comboBox.Items.Add(new ComboBoxItem { Content = emptyText });
            foreach (var category in categories)
            {
                var item = new StackPanel { Orientation = Orientation.Horizontal };
                item.Children.Add(new System.Windows.Shapes.Ellipse
                {
                    Width = 10,
                    Height = 10,
                    Margin = new Thickness(0, 0, 6, 0),
                    Fill = ToBrush(category.ColorHex),
                    VerticalAlignment = VerticalAlignment.Center,
                });
                item.Children.Add(new TextBlock { Text = category.Name });

                comboBox.Items.Add(new ComboBoxItem { Content = item, Tag = category.Id });
            }

            SelectCategory(comboBox, selectedId);
        }

        private static int? GetSelectedCategoryId(ComboBox comboBox)
        {
            return (comboBox.SelectedItem as ComboBoxItem)?.Tag as int?;
        }

        // Якщо категорії вже немає у списку (її видалили) — обирається порожній пункт
        private static void SelectCategory(ComboBox comboBox, int? categoryId)
        {
            if (comboBox.Items.Count == 0)
            {
                return;
            }

            comboBox.SelectedItem = comboBox.Items
                .OfType<ComboBoxItem>()
                .FirstOrDefault(item => item.Tag as int? == categoryId) ?? comboBox.Items[0];
        }

        private void OnFilterChanged(object sender, RoutedEventArgs e)
        {
            if (IsLoaded)
            {
                ApplyFilter();
            }
        }

        private void OnClearFiltersClicked(object sender, RoutedEventArgs e)
        {
            FilterStatusComboBox.SelectedIndex = 0;
            FilterPriorityComboBox.SelectedIndex = 0;
            FilterCategoryComboBox.SelectedIndex = 0;
            SortComboBox.SelectedIndex = 0;
            FilterOverdueCheckBox.IsChecked = false;
            FilterDeadlineFromPicker.SelectedDate = null;
            FilterDeadlineToPicker.SelectedDate = null;
            SearchBox.Text = string.Empty;

            ApplyFilter();
        }

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (allTasks != null) ApplyFilter();
        }

        private async Task UpdateStatsAsync()
        {
            var result = await statisticsService.GetStatisticsAsync(CurrentUserId);
            if (result.ShowIfFailed("Не вдалося отримати статистику"))
            {
                return;
            }

            var stats = result.Value!;

            StatTotal.Text = stats.Total.ToString();
            StatInProgress.Text = stats.InProgress.ToString();
            StatDone.Text = stats.Completed.ToString();
            StatOverdue.Text = stats.Overdue.ToString();

            AnTotal.Text = stats.Total.ToString();
            AnDone.Text = stats.Completed.ToString();
            AnActive.Text = stats.Active.ToString();
            AnOverdue.Text = stats.Overdue.ToString();
            AnProgress.Value = stats.CompletedPercent;
            AnProgressText.Text = $"Виконано завдань: {stats.CompletedPercent:0}%";


            UpcomingList.ItemsSource = allTasks
              .Where(t => t.Status != TaskItemStatus.Done)
              .OrderBy(t => t.Deadline)
              .Take(5)
              .ToList();
        }

        private void GoToCreate_Click(object sender, RoutedEventArgs e)
        {
            ShowPage("Create");
            NavCreate.IsChecked = true;
        }

        private async void CreateButton_Click(object sender, RoutedEventArgs e)
        {
            var priority = GetSelectedPriority(PriorityOptions);

            // Проєкт тільки зі списку: створювати проєкт «на льоту» з назви більше не можна
            if (ProjectComboBox.SelectedItem is not ProjectModel project)
            {
                MessageBox.Show("Оберіть проєкт зі списку.", "Завдання не створено", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var created = await taskService.CreateAsync(new TaskModel
            {
                ProjectId = project.Id,
                OwnerId = CurrentUserId,
                Title = TitleTextBox.Text?.Trim() ?? string.Empty,
                Description = DescriptionTextBox.Text?.Trim() ?? string.Empty,
                Deadline = EndOfDay(DeadlineDatePicker.SelectedDate),
                Priority = priority,
                CategoryId = GetSelectedCategoryId(CategoryComboBox),
                Status = TaskItemStatus.Todo,
            });
            if (created.ShowIfFailed("Завдання не створено"))
            {
                return;
            }

            MessageBox.Show($"Завдання {created.Value!.TaskCode} успішно створено!", "Успіх", MessageBoxButton.OK, MessageBoxImage.Information);

            TitleTextBox.Clear();
            DescriptionTextBox.Clear();
            CategoryComboBox.SelectedIndex = 0;
            await LoadTasksAsync();
            ShowPage("Tasks");
            NavTasks.IsChecked = true;
        }

        private async void GoToDetails_Click(object sender, RoutedEventArgs e)
        {
            if (TasksDataGrid.SelectedItem is TaskModel selected)
            {
                await OpenTaskDetailsAsync(selected.Id);
            }
            else
            {
                MessageBox.Show("Виберіть завдання зі списку.", "Увага", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        private async void CopyTask_Click(object sender, RoutedEventArgs e)
        {
            if (TasksDataGrid.SelectedItem is not TaskModel selected)
            {
                MessageBox.Show("Виберіть завдання, яке потрібно скопіювати.", "Увага", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var dialog = new DuplicateTaskWindow(taskService, selected, CurrentUserId) { Owner = this };
            if (dialog.ShowDialog() != true || dialog.CreatedTask is not { } copy)
            {
                return;
            }

            MessageBox.Show($"Створено копію {copy.TaskCode} «{copy.Title}».", "Успіх", MessageBoxButton.OK, MessageBoxImage.Information);

            await LoadTasksAsync();
            ShowPage("Tasks");
            NavTasks.IsChecked = true;
            TasksDataGrid.SelectedItem = allTasks.FirstOrDefault(task => task.Id == copy.Id);
        }

        private void ShowTaskDetails(TaskDetailsModel details)
        {
            var task = details.Task;

            DetailsCodeText.Text = $"{task.TaskCode} · {details.ProjectName}";
            DetailsTitleText.Text = task.Title;

            DetailsBadges.Children.Clear();
            DetailsBadges.Children.Add(CreateBadge(StatusText(task.Status), "Brush.AccentSoft", "Brush.AccentSoftText"));
            DetailsBadges.Children.Add(CreateBadge($"Пріоритет: {PriorityText(task.Priority)}", "Brush.SurfaceAlt", "Brush.TextSecondary"));
            if (details.IsOverdue)
            {
                DetailsBadges.Children.Add(CreateBadge("Прострочено", "Brush.DangerSoft", "Brush.DangerSoftText"));
            }

            if (details.CategoryName != null)
            {
                DetailsBadges.Children.Add(CreateCategoryBadge(details.CategoryName, details.CategoryColorHex ?? "#64748B"));
            }

            ShowDescription(task.Description);


            DetailsMembersList.ItemsSource = details.Members
                .Select(member => new { member.FullName, member.Email, Role = RoleText(member.Role) })
                .ToList();

            DetailsInfoGrid.Children.Clear();
            DetailsInfoGrid.RowDefinitions.Clear();
            AddInfoRow("Проєкт", details.ProjectName);
            AddInfoRow("Власник проєкту", details.ProjectOwnerName);
            AddInfoRow("Власник завдання", $"{details.OwnerName}\n{details.OwnerEmail}");
            if (details.CreatorName != null && details.CreatorName != details.OwnerName)
            {
                AddInfoRow("Автор", details.CreatorName);
            }

            AddInfoRow("Виконавець", details.AssigneeName ?? "Не призначено");
            AddInfoRow("Категорія", details.CategoryName ?? "Без категорії");
            AddInfoRow("Дедлайн", task.Deadline.HasValue ? task.Deadline.Value.ToLocalTime().ToString("dd.MM.yyyy HH:mm") : "Не вказано");
            AddInfoRow("Створено", details.CreatedAt.ToLocalTime().ToString("dd.MM.yyyy HH:mm"));
            AddInfoRow("Ваша роль", details.CurrentUserRole.HasValue ? RoleText(details.CurrentUserRole.Value) : "Автор завдання");
            AddInfoRow("Ваші права", details.CanDeleteOrChangeDeadline
                ? "Редагування, дедлайн, видалення"
                : details.CanEdit ? "Редагування (без дедлайну та видалення)" : "Лише перегляд");

            DetailsEditButton.IsEnabled = details.CanEdit;

            // Копіювати, як і створювати, можуть лише власник проєкту та співвиконавці
            DetailsCopyButton.IsEnabled = ProjectPermissions.CanCreateTasks(details.CurrentUserRole);

            // Ті самі права, що перевіряє SubtaskService: відмічати може і виконавець, видаляти — автор завдання або власник проєкту
            detailsTaskId = task.Id;
            var canEditSubtasks = details.CanEdit || task.AssigneeId == CurrentUserId;
            DetailsSubtasksList.IsEnabled = canEditSubtasks;
            DetailsAddSubtaskPanel.Visibility = canEditSubtasks ? Visibility.Visible : Visibility.Collapsed;
            DetailsSubtasksList.Tag = details.CanDeleteOrChangeDeadline ? Visibility.Visible : Visibility.Collapsed;
            NewSubtaskTitleTextBox.Clear();
            NewCommentTextBox.Clear();

            var canSubmitForReview =
                (ProjectPermissions.CanCreateTasks(details.CurrentUserRole) || task.AssigneeId == CurrentUserId) &&
                task.Status is TaskItemStatus.Todo or TaskItemStatus.InProgress or TaskItemStatus.NeedsRevision;

            DetailsSubmitReviewButton.Visibility = canSubmitForReview ? Visibility.Visible : Visibility.Collapsed;
        }

        private void AddInfoRow(string label, string value)
        {
            var row = DetailsInfoGrid.RowDefinitions.Count;
            DetailsInfoGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var labelText = new TextBlock { Text = label, Margin = new Thickness(0, 6, 12, 6) };
            var valueText = new TextBlock { Text = value, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 6) };
            labelText.SetResourceReference(TextBlock.ForegroundProperty, "Brush.TextMuted");
            valueText.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Text");
            Grid.SetRow(labelText, row);
            Grid.SetRow(valueText, row);
            Grid.SetColumn(valueText, 1);

            DetailsInfoGrid.Children.Add(labelText);
            DetailsInfoGrid.Children.Add(valueText);
        }

        // Кольори беремо як посилання на ресурси теми: при перемиканні теми бейдж перефарбується сам
        // Стилі й токени дизайну (Themes/Controls.xaml) для елементів, що створюються в коді, а не в розмітці
        private static Style AppStyle(string key) => (Style)Application.Current.FindResource(key);

        private static double FontToken(string name) => (double)Application.Current.FindResource($"FontSize.{name}");

        private static CornerRadius RadiusToken(string name) => (CornerRadius)Application.Current.FindResource($"Radius.{name}");

        private static Border CreateBadge(string text, string backgroundKey, string foregroundKey)
        {
            // Та сама «пігулка», що в таблицях і списках: стилі Pill / PillText зі спільного словника
            var label = new TextBlock { Text = text, Style = AppStyle("PillText") };
            label.SetResourceReference(TextBlock.ForegroundProperty, foregroundKey);

            var badge = new Border
            {
                Style = AppStyle("Pill"),
                Margin = new Thickness(0, 0, 8, 4),
                Child = label,
            };
            badge.SetResourceReference(Border.BackgroundProperty, backgroundKey);
            return badge;
        }

        // Категорія має власний колір, обраний користувачем, — він однаковий в обох темах
        private static Border CreateCategoryBadge(string text, string colorHex)
        {
            return new Border
            {
                Style = AppStyle("Pill"),
                Background = ToBrush(colorHex),
                Margin = new Thickness(0, 0, 8, 4),
                Child = new TextBlock { Text = text, Style = AppStyle("PillText"), Foreground = Brushes.White },
            };
        }

        private static string StatusText(TaskItemStatus status) => status switch
        {
            TaskItemStatus.Todo => "До виконання",
            TaskItemStatus.InProgress => "В процесі",
            TaskItemStatus.InReview => "На перевірці",
            TaskItemStatus.NeedsRevision => "Потребує доопрацювання",
            TaskItemStatus.Done => "Виконано",
            _ => status.ToString(),
        };

        private static string PriorityText(TaskPriority priority) => priority switch
        {
            TaskPriority.High => "високий",
            TaskPriority.Medium => "середній",
            TaskPriority.Low => "низький",
            _ => priority.ToString(),
        };

        private static string RoleText(ProjectRole role) => role switch
        {
            ProjectRole.Owner => "Власник",
            ProjectRole.CoOwner => "Співвласник",
            ProjectRole.CoExecutor => "Співвиконавець",
            ProjectRole.Reviewer => "Читач",
            _ => role.ToString(),
        };


        private async void GoToEdit_Click(object sender, RoutedEventArgs e)
        {
            if (TasksDataGrid.SelectedItem is TaskModel selected)
            {
                currentSelectedTask = selected;

                EditTitleTextBox.Text = selected.Title;
                EditDescriptionTextBox.Text = selected.Description;
                EditDeadlineDatePicker.SelectedDate = selected.Deadline;

                SelectPriority(EditPriorityOptions, selected.Priority);

                SelectCategory(EditCategoryComboBox, selected.CategoryId);
                await LoadAssigneeChoicesAsync(selected);


                ShowPage("Edit");
            }

            else
            {
                MessageBox.Show("Виберіть завдання зі списку.", "Увага", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        private async void SaveEditButton_Click(object sender, RoutedEventArgs e)
        {
            if (currentSelectedTask == null) return;

            var priority = GetSelectedPriority(EditPriorityOptions);

            // Редагуємо копію: якщо сервіс відмовить, у списку лишаться справжні (збережені) значення
            var edited = new TaskModel
            {
                Id = currentSelectedTask.Id,
                ProjectId = currentSelectedTask.ProjectId,
                Title = EditTitleTextBox.Text?.Trim() ?? string.Empty,
                Description = EditDescriptionTextBox.Text?.Trim() ?? string.Empty,
                Deadline = KeepTimeIfSameDay(currentSelectedTask.Deadline, EditDeadlineDatePicker.SelectedDate),
                Priority = priority,
                CategoryId = GetSelectedCategoryId(EditCategoryComboBox),
            };

            var updated = await taskService.UpdateAsync(edited, CurrentUserId);
            if (updated.ShowIfFailed("Завдання не оновлено"))
            {
                return;
            }

            if (EditAssigneeComboBox.IsEnabled)
            {
                var newAssigneeId = (EditAssigneeComboBox.SelectedItem as ComboBoxItem)?.Tag as Guid?;
                if (newAssigneeId != currentSelectedTask.AssigneeId)
                {
                    var assigned = await taskService.AssignAsync(currentSelectedTask.Id, newAssigneeId, CurrentUserId);
                    if (assigned.ShowIfFailed("Зміни збережено, але виконавця не змінено"))
                    {
                        await LoadTasksAsync();
                        return;
                    }
                }
            }

            MessageBox.Show("Завдання успішно оновлено!", "Успіх", MessageBoxButton.OK, MessageBoxImage.Information);

            await LoadTasksAsync();
            ShowPage("Tasks");
            NavTasks.IsChecked = true;
        }

        // Завдання для форм «Оновити прогрес» і «Видалити»: обирається в списку, ідентифікатор користувач не бачить
        private TaskModel? progressTask;
        private TaskModel? deleteTask;

        private void GoToUpdateProgress_Click(object sender, RoutedEventArgs e)
        {
            if (TasksDataGrid.SelectedItem is not TaskModel selected)
            {
                MessageBox.Show("Виберіть завдання зі списку.", "Увага", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            progressTask = selected;
            ProgTaskText.Text = $"{selected.TaskCode} · {selected.Title}";
            ShowPage("UpdateProgress");
        }

        private async void SaveProgressButton_Click(object sender, RoutedEventArgs e)
        {
            if (progressTask is not { } task)
            {
                return;
            }

            var taskId = task.Id;

            var status = TaskItemStatus.InProgress;
            if (ProgStatusComboBox.SelectedItem is ComboBoxItem selectedItem &&
              selectedItem.Tag is TaskItemStatus parsedStatus)
            {
                status = parsedStatus;
            }

            var result = await taskService.UpdateProgressAsync(taskId, status, CurrentUserId);
            if (result.ShowIfFailed("Прогрес не оновлено"))
            {
                return;
            }

            MessageBox.Show("Прогрес успішно оновлено!", "Успіх", MessageBoxButton.OK, MessageBoxImage.Information);

            await LoadTasksAsync();
            ShowPage("Tasks");
            NavTasks.IsChecked = true;
        }

        private void GoToDelete_Click(object sender, RoutedEventArgs e)
        {
            if (TasksDataGrid.SelectedItem is not TaskModel selected)
            {
                MessageBox.Show("Виберіть завдання зі списку.", "Увага", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            deleteTask = selected;
            DelTaskText.Text = $"{selected.TaskCode} · {selected.Title}";
            DelStatusText.Text = "Підтвердьте видалення. Підзадачі й коментарі завдання буде видалено разом з ним.";
            ShowPage("Delete");
        }

        private async void ConfirmDeleteButton_Click(object sender, RoutedEventArgs e)
        {
            if (deleteTask is not { } task)
            {
                return;
            }

            DelStatusText.Text = "Видаляємо…";
            var taskId = task.Id;

            var result = await taskService.DeleteTaskByOwnerAsync(new TaskModel { Id = taskId }, CurrentUserId);
            if (result.IsFailure)
            {
                // На цій сторінці результат показується в рядку статусу, а не окремим вікном
                var prefix = result.Error!.Type == ErrorType.Unexpected ? "ПОМИЛКА" : "ВІДХИЛЕНО";
                DelStatusText.Text = $"[{prefix}]: {result.Error.Message}";
                return;
            }

            DelStatusText.Text = $"[УСПІХ]: Завдання {result.Value!.TaskCode} успішно видалено!";
            MessageBox.Show("Завдання успішно видалено!", "Успіх", MessageBoxButton.OK, MessageBoxImage.Information);

            await LoadTasksAsync();
            ShowPage("Tasks");
            NavTasks.IsChecked = true;
        }

        // Пріоритет у формах — група перемикачів-сегментів; обраний той, у якого IsChecked
        private static TaskPriority GetSelectedPriority(Panel options)
        {
            return options.Children.OfType<RadioButton>().FirstOrDefault(option => option.IsChecked == true)?.Tag is TaskPriority priority
                ? priority
                : TaskPriority.Medium;
        }

        private static void SelectPriority(Panel options, TaskPriority priority)
        {
            foreach (var option in options.Children.OfType<RadioButton>())
            {
                option.IsChecked = option.Tag is TaskPriority value && value == priority;
            }
        }

        // ---------- Категорії ----------
        private static Brush ToBrush(string hex)
        {
            return (Brush)new BrushConverter().ConvertFromString(hex)!;
        }

        private async Task LoadCategoriesAsync()
        {
            var result = await categoryService.GetAllAsync();
            if (result.IsFailure)
            {
                ShowCategoryError(result.Error!.Message);
                return;
            }

            CatList.ItemsSource = result.Value;
            RefreshCategoryLists(result.Value!);
        }

        /// <summary>
        /// Після зміни категорії оновлюємо і завдання: у них показуються назва та колір категорії.
        /// </summary>
        private async Task ReloadAfterCategoryChangeAsync()
        {
            StartCategoryCreateMode();
            await LoadCategoriesAsync();
            await LoadTasksAsync();
        }

        private void BuildCategoryPalette()
        {
            foreach (var hex in CategoryPalette)
            {
                var button = new Button
                {
                    Style = AppStyle("ColorSwatch"),
                    Background = ToBrush(hex),
                    Tag = hex,
                };
                button.Click += (_, _) => SelectCategoryColor(hex);
                CatPalette.Children.Add(button);
            }
        }

        private void SelectCategoryColor(string hex)
        {
            selectedCategoryColor = hex;
            CatPreviewDot.Fill = ToBrush(hex);

            foreach (Button button in CatPalette.Children)
            {
                button.BorderThickness = new Thickness((string)button.Tag == hex ? 3 : 0);
                button.SetResourceReference(Button.BorderBrushProperty, "Brush.Text");
            }
        }

        private void StartCategoryCreateMode()
        {
            selectedCategory = null;
            CatList.SelectedItem = null;
            CatHeader.Text = "Створити категорію";
            CatSaveButton.Content = "Додати категорію";
            CatDeleteButton.Visibility = Visibility.Collapsed;
            CatName.Text = string.Empty;
            CatError.Visibility = Visibility.Collapsed;
            SelectCategoryColor(CategoryPalette[0]);
        }

        private void ShowCategoryError(string message)
        {
            CatError.Text = message;
            CatError.Visibility = Visibility.Visible;
        }

        private void CatList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (CatList.SelectedItem is not CategoryModel category)
            {
                return;
            }

            selectedCategory = category;
            CatHeader.Text = "Редагування категорії";
            CatSaveButton.Content = "Зберегти зміни";
            CatDeleteButton.Visibility = Visibility.Visible;
            CatName.Text = category.Name;
            CatError.Visibility = Visibility.Collapsed;
            SelectCategoryColor(category.ColorHex);
        }

        private void CatName_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (CatPreviewText != null)
            {
                CatPreviewText.Text = string.IsNullOrWhiteSpace(CatName.Text) ? "Поки що без назви" : CatName.Text.Trim();
            }
        }

        private void CatCancel_Click(object sender, RoutedEventArgs e)
        {
            StartCategoryCreateMode();
        }

        private async void CatSave_Click(object sender, RoutedEventArgs e)
        {
            CatError.Visibility = Visibility.Collapsed;

            Result result = selectedCategory is null
                ? await categoryService.CreateAsync(new CreateCategoryModel { Name = CatName.Text, ColorHex = selectedCategoryColor })
                : await categoryService.UpdateAsync(new UpdateCategoryModel { Id = selectedCategory.Id, Name = CatName.Text, ColorHex = selectedCategoryColor });

            if (result.IsFailure)
            {
                ShowCategoryError(result.Error!.Message);
                return;
            }

            await ReloadAfterCategoryChangeAsync();
        }

        private async void CatDelete_Click(object sender, RoutedEventArgs e)
        {
            if (selectedCategory is null)
            {
                return;
            }

            var answer = MessageBox.Show(
                $"Видалити категорію \"{selectedCategory.Name}\"? У завданнях категорію буде скинуто.",
                "Підтвердження",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (answer != MessageBoxResult.Yes)
            {
                return;
            }

            var result = await categoryService.DeleteAsync(selectedCategory.Id);
            if (result.IsFailure)
            {
                ShowCategoryError(result.Error!.Message);
                return;
            }

            await ReloadAfterCategoryChangeAsync();
        }


        private async Task LoadAssigneeChoicesAsync(TaskModel task)
        {
            EditAssigneeComboBox.Items.Clear();
            EditAssigneeComboBox.Items.Add(new ComboBoxItem { Content = "Не призначено" });
            EditAssigneeComboBox.SelectedIndex = 0;
            EditAssigneeComboBox.IsEnabled = false;

            var result = await taskService.GetAssigneeCandidatesAsync(task.Id, CurrentUserId);
            if (result.IsFailure)
            {
                return;
            }

            foreach (var option in result.Value!)
            {
                EditAssigneeComboBox.Items.Add(new ComboBoxItem { Content = option.FullName, Tag = option.UserId });
            }

            EditAssigneeComboBox.SelectedItem = EditAssigneeComboBox.Items
                .OfType<ComboBoxItem>()
                .FirstOrDefault(item => item.Tag as Guid? == task.AssigneeId) ?? EditAssigneeComboBox.Items[0];
            EditAssigneeComboBox.IsEnabled = true;
        }

        // ---------- Коментарі ----------
        private async Task LoadCommentsAsync()
        {
            if (detailsTaskId is not { } taskId)
            {
                return;
            }

            // Історія змін живе поруч із коментарями: оновлюємо її разом з ними
            await LoadTaskHistoryAsync();

            var result = await commentService.GetByTaskAsync(taskId, CurrentUserId);
            if (result.IsFailure)
            {
                DetailsCommentsList.ItemsSource = null;
                DetailsCommentsText.Text = $"Коментарі: {result.Error!.Message}";
                return;
            }

            var comments = result.Value!;
            DetailsCommentsText.Text = comments.Count == 0 ? "Коментарі (поки немає)" : $"Коментарі ({comments.Count})";
            DetailsCommentsList.ItemsSource = comments
                .Select(comment => new
                {
                    comment.Id,
                    comment.Content,
                    Header = comment.AuthorRole.HasValue
                        ? $"{comment.AuthorName} ({RoleText(comment.AuthorRole.Value)})"
                        : comment.AuthorName,
                    // У БД час зберігається в UTC — показуємо місцевий
                    Time = comment.CreatedAt.ToLocalTime().ToString("dd.MM.yyyy HH:mm"),
                    DeleteVisibility = comment.CanDelete ? Visibility.Visible : Visibility.Collapsed,
                })
                .ToList();

            if (DetailsCommentsList.Items.Count > 0)
            {
                DetailsCommentsList.ScrollIntoView(DetailsCommentsList.Items[^1]);
            }
        }

        private async void SendComment_Click(object sender, RoutedEventArgs e)
        {
            if (detailsTaskId is not { } taskId)
            {
                return;
            }

            using var busy = UiBusy.Disable(SendCommentButton);
            var result = await commentService.AddAsync(taskId, NewCommentTextBox.Text, CurrentUserId);

            if (result.ShowIfFailed("Коментар не надіслано"))
            {
                return;
            }

            NewCommentTextBox.Clear();
            await LoadCommentsAsync();
        }

        private async void DeleteComment_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button { Tag: Guid commentId })
            {
                return;
            }

            var answer = MessageBox.Show("Видалити коментар?", "Підтвердження", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (answer != MessageBoxResult.Yes)
            {
                return;
            }

            var result = await commentService.DeleteAsync(commentId, CurrentUserId);
            if (result.IsFailure)
            {
                MessageBox.Show(result.Error!.Message, "Коментар не видалено", MessageBoxButton.OK, MessageBoxImage.Warning);
            }

            await LoadCommentsAsync();
        }

        // ---------- Підзадачі ----------
        private async Task LoadSubtasksAsync()
        {
            if (detailsTaskId is not { } taskId)
            {
                return;
            }

            var result = await subtaskService.GetByTaskAsync(taskId, CurrentUserId);
            if (result.IsFailure)
            {
                DetailsSubtasksList.ItemsSource = null;
                DetailsSubtasksText.Text = result.Error!.Message;
                DetailsSubtasksProgress.Value = 0;
                return;
            }

            ShowSubtasks(result.Value!);
        }

        private void ShowSubtasks(IReadOnlyList<SubtaskModel> subtasks)
        {
            DetailsSubtasksList.ItemsSource = subtasks;

            var completed = subtasks.Count(subtask => subtask.IsCompleted);
            DetailsSubtasksText.Text = subtasks.Count == 0
                ? "Підзадач немає"
                : $"Виконано {completed} з {subtasks.Count}";
            DetailsSubtasksProgress.Value = subtasks.Count == 0 ? 0 : completed * 100.0 / subtasks.Count;
        }

        private async void AddSubtask_Click(object sender, RoutedEventArgs e)
        {
            await AddSubtaskAsync();
        }

        private async void NewSubtaskTitleTextBox_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key == System.Windows.Input.Key.Enter)
            {
                await AddSubtaskAsync();
            }
        }

        private async Task AddSubtaskAsync()
        {
            if (detailsTaskId is not { } taskId)
            {
                return;
            }

            var result = await subtaskService.AddAsync(taskId, NewSubtaskTitleTextBox.Text, CurrentUserId);
            if (result.IsFailure)
            {
                MessageBox.Show(result.Error!.Message, "Підзадачу не додано", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            NewSubtaskTitleTextBox.Clear();
            await LoadSubtasksAsync();
            await LoadTaskHistoryAsync();
        }

        private async void SubtaskCheckBox_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not CheckBox { Tag: Guid subtaskId } checkBox)
            {
                return;
            }

            var result = await subtaskService.SetCompletedAsync(subtaskId, checkBox.IsChecked == true, CurrentUserId);
            if (result.IsFailure)
            {
                MessageBox.Show(result.Error!.Message, "Помилка", MessageBoxButton.OK, MessageBoxImage.Warning);
            }

            // Перечитуємо з БД: і після успіху (прогрес), і після помилки (повертаємо галочку у справжній стан)
            await LoadSubtasksAsync();
            await LoadTaskHistoryAsync();
        }

        private async void DeleteSubtask_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button { Tag: Guid subtaskId })
            {
                return;
            }

            var answer = MessageBox.Show("Видалити підзадачу?", "Підтвердження", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (answer != MessageBoxResult.Yes)
            {
                return;
            }

            var result = await subtaskService.DeleteAsync(subtaskId, CurrentUserId);
            if (result.IsFailure)
            {
                MessageBox.Show(result.Error!.Message, "Підзадачу не видалено", MessageBoxButton.OK, MessageBoxImage.Warning);
            }

            await LoadSubtasksAsync();
            await LoadTaskHistoryAsync();
        }

        //..
        private async void SubmitForReview_Click(object sender, RoutedEventArgs e)
        {
            if (detailsTaskId is not { } taskId)
            {
                return;
            }

            using var busy = UiBusy.Disable(DetailsSubmitReviewButton);
            var result = await reviewService.SubmitForReviewAsync(taskId, CurrentUserId);

            if (result.ShowIfFailed("Не вдалося відправити на перевірку"))
            {
                return;
            }

            MessageBox.Show("Завдання відправлено на перевірку!", "Успіх", MessageBoxButton.OK, MessageBoxImage.Information);

            await LoadTasksAsync();
            var details = await taskService.GetDetailsAsync(taskId, CurrentUserId);
            if (details.IsSuccess)
            {
                ShowTaskDetails(details.Value!);
            }
        }

        private async Task LoadReviewQueueAsync()
        {
            var result = await reviewService.GetReviewQueueAsync(CurrentUserId);
            if (result.ShowIfFailed("Не вдалося завантажити чергу перевірки"))
            {
                return;
            }

            ReviewQueueDataGrid.ItemsSource = result.Value!;
            ReviewSelectedTitleText.Text = result.Value!.Count == 0
                ? "Немає завдань, що очікують перевірки"
                : "Оберіть завдання зі списку ліворуч";
            ReviewSelectedDescriptionText.Text = "Опис вибраного завдання з'явиться тут.";
            ReviewCommentTextBox.Clear();
            ReviewApproveButton.IsEnabled = false;
            ReviewRequestRevisionButton.IsEnabled = false;
        }

        private async void RefreshReviewQueue_Click(object sender, RoutedEventArgs e)
        {
            await LoadReviewQueueAsync();
        }

        private void ReviewQueueDataGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (ReviewQueueDataGrid.SelectedItem is ReviewTaskItemModel selected)
            {
                ReviewSelectedTitleText.Text = $"{selected.TaskCode} · {selected.Title}";
                ReviewSelectedDescriptionText.Text = string.IsNullOrWhiteSpace(selected.Description)
                    ? "Немає опису"
                    : selected.Description;
                ReviewApproveButton.IsEnabled = true;
                ReviewRequestRevisionButton.IsEnabled = true;
            }
            else
            {
                ReviewApproveButton.IsEnabled = false;
                ReviewRequestRevisionButton.IsEnabled = false;
            }
        }

        private async void ApproveReview_Click(object sender, RoutedEventArgs e)
        {
            if (ReviewQueueDataGrid.SelectedItem is not ReviewTaskItemModel selected)
            {
                return;
            }

            // Кнопки вимкнені лише на час запиту; після успіху черга оновиться і вимкне їх сама (нічого не вибрано)
            Result result;
            using (UiBusy.Disable(ReviewApproveButton, ReviewRequestRevisionButton))
            {
                result = await reviewService.ApproveAsync(selected.TaskId, CurrentUserId);
            }

            if (result.ShowIfFailed("Не вдалося прийняти завдання"))
            {
                return;
            }

            MessageBox.Show($"Завдання {selected.TaskCode} прийнято (Done)!", "Успіх", MessageBoxButton.OK, MessageBoxImage.Information);
            await LoadTasksAsync();
            await LoadReviewQueueAsync();
        }

        private async void RequestRevision_Click(object sender, RoutedEventArgs e)
        {
            if (ReviewQueueDataGrid.SelectedItem is not ReviewTaskItemModel selected)
            {
                return;
            }

            Result result;
            using (UiBusy.Disable(ReviewApproveButton, ReviewRequestRevisionButton))
            {
                result = await reviewService.RequestRevisionAsync(selected.TaskId, ReviewCommentTextBox.Text, CurrentUserId);
            }

            if (result.ShowIfFailed("Не вдалося повернути завдання на доопрацювання"))
            {
                return;
            }

            MessageBox.Show($"Завдання {selected.TaskCode} повернуто на доопрацювання!", "Успіх", MessageBoxButton.OK, MessageBoxImage.Information);
            await LoadTasksAsync();
            await LoadReviewQueueAsync();
        }

        // ---------- Створення завдання: вибір проєкту ----------

        private async Task LoadProjectChoicesAsync()
        {
            var previousId = (ProjectComboBox.SelectedItem as ProjectModel)?.Id;

            var result = await projectService.GetProjectsForNewTaskAsync(CurrentUserId);
            if (result.ShowIfFailed("Не вдалося завантажити проєкти"))
            {
                return;
            }

            var projects = result.Value!;
            ProjectComboBox.ItemsSource = projects;

            // Пам'ятаємо останній вибраний проєкт, щоб не обирати його щоразу заново
            ProjectComboBox.SelectedItem = projects.FirstOrDefault(project => project.Id == previousId) ?? projects.FirstOrDefault();

            var hasProjects = projects.Count > 0;
            ProjectComboBox.IsEnabled = hasProjects;
            CreateTaskButton.IsEnabled = hasProjects;
            NoProjectsHint.Visibility = hasProjects ? Visibility.Collapsed : Visibility.Visible;
        }

        // DatePicker повертає північ обраного дня; дедлайн «на сьогодні» тоді вже в минулому, тому беремо кінець дня
        private static DateTime? EndOfDay(DateTime? date)
        {
            return date?.Date.AddDays(1).AddMinutes(-1);
        }

        private async Task OpenTaskDetailsAsync(Guid taskId)
        {
            var details = await taskService.GetDetailsAsync(taskId, CurrentUserId);
            if (details.ShowIfFailed("Деталі недоступні"))
            {
                // Завдання вже видалили (або разом із проєктом, або з іншого ПК) — прибираємо його зі списку
                if (details.Error!.Type == ErrorType.NotFound)
                {
                    await LoadTasksAsync();
                }

                return;
            }

            ShowTaskDetails(details.Value!);
            await LoadSubtasksAsync();
            await LoadCommentsAsync();
            ShowPage("Details");
        }

        // ---------- Календар ----------

        private static readonly CultureInfo UkrainianCulture = CultureInfo.GetCultureInfo("uk-UA");

        private DateTime calendarMonth = new(DateTime.Today.Year, DateTime.Today.Month, 1);

        private DateTime calendarSelectedDay = DateTime.Today;

        private void RenderCalendar()
        {
            // Обраний день лишається обраним, якщо він у цьому місяці; інакше — перше число
            if (calendarSelectedDay.Year != calendarMonth.Year || calendarSelectedDay.Month != calendarMonth.Month)
            {
                calendarSelectedDay = calendarMonth;
            }

            var days = TaskCalendar.BuildMonth(allTasks, calendarMonth.Year, calendarMonth.Month, DateTime.Now, calendarSelectedDay);
            CalendarDaysControl.ItemsSource = days;
            CalendarMonthTitle.Text = Capitalize(calendarMonth.ToString("MMMM yyyy", UkrainianCulture));
            ShowCalendarDay(days.Single(day => day.IsSelected));
        }

        private void ShowCalendarDay(CalendarDayModel day)
        {
            calendarSelectedDay = day.Date;
            CalendarSelectedDayTitle.Text = Capitalize(day.Date.ToString("dddd, d MMMM", UkrainianCulture));

            var now = DateTime.UtcNow;
            CalendarDayTasksList.ItemsSource = day.Tasks
                .Select(task => new CalendarTaskRow(
                    task.Id,
                    task.TaskCode,
                    task.Title,
                    task.Deadline!.Value.ToLocalTime().ToString("HH:mm"),
                    StatusText(task.Status),
                    task.Status != TaskItemStatus.Done && task.Deadline.Value.ToUniversalTime() < now))
                .ToList();
            CalendarNoTasksText.Visibility = day.Tasks.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void CalendarDay_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is not CalendarDayModel day)
            {
                return;
            }

            // Перебудовуємо сітку, щоб підсвітити обраний день; клік по дню сусіднього місяця переходить на той місяць
            calendarSelectedDay = day.Date;
            calendarMonth = new DateTime(day.Date.Year, day.Date.Month, 1);
            RenderCalendar();
        }

        private void CalendarPrevMonth_Click(object sender, RoutedEventArgs e)
        {
            calendarMonth = calendarMonth.AddMonths(-1);
            RenderCalendar();
        }

        private void CalendarNextMonth_Click(object sender, RoutedEventArgs e)
        {
            calendarMonth = calendarMonth.AddMonths(1);
            RenderCalendar();
        }

        private void CalendarToday_Click(object sender, RoutedEventArgs e)
        {
            calendarSelectedDay = DateTime.Today;
            calendarMonth = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
            RenderCalendar();
        }

        private async void CalendarDayTasks_DoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (CalendarDayTasksList.SelectedItem is CalendarTaskRow row)
            {
                await OpenTaskDetailsAsync(row.Id);
            }
        }

        private static string Capitalize(string text)
        {
            return string.IsNullOrEmpty(text) ? text : char.ToUpper(text[0], UkrainianCulture) + text[1..];
        }

        // Рядок списку завдань обраного дня: усе вже відформатовано для показу
        private sealed record CalendarTaskRow(Guid Id, string Code, string Title, string Time, string Status, bool IsOverdue);

        // ---------- Опис завдання: виділення, копіювання, клікабельні посилання ----------

        private string? shownDescription;

        private void ShowDescription(string? description)
        {
            shownDescription = string.IsNullOrWhiteSpace(description) ? null : description;
            CopyDescriptionButton.IsEnabled = shownDescription != null;
            CopyDescriptionButton.Content = "Копіювати";

            var paragraph = new Paragraph { Margin = new Thickness(0) };
            if (shownDescription == null)
            {
                var placeholder = new Run("Немає опису") { FontStyle = FontStyles.Italic };
                placeholder.SetResourceReference(TextElement.ForegroundProperty, "Brush.TextFaint");
                paragraph.Inlines.Add(placeholder);
            }
            else
            {
                foreach (var segment in TextLinks.Split(shownDescription))
                {
                    if (segment.Link == null)
                    {
                        AddTextWithLineBreaks(paragraph.Inlines, segment.Text);
                        continue;
                    }

                    var link = new Hyperlink(new Run(segment.Text))
                    {
                        NavigateUri = segment.Link,
                        ToolTip = segment.Link.AbsoluteUri,
                        Cursor = System.Windows.Input.Cursors.Hand,
                    };
                    link.RequestNavigate += OpenLinkInBrowser;
                    paragraph.Inlines.Add(link);
                }
            }

            DetailsDescriptionBox.Document = new FlowDocument(paragraph) { PagePadding = new Thickness(0) };
        }

        // Переноси рядків з опису зберігаємо явними LineBreak, щоб абзаци виглядали так, як їх ввели
        private static void AddTextWithLineBreaks(InlineCollection inlines, string text)
        {
            var lines = text.Replace("\r\n", "\n").Split('\n');
            for (var i = 0; i < lines.Length; i++)
            {
                if (i > 0)
                {
                    inlines.Add(new LineBreak());
                }

                if (lines[i].Length > 0)
                {
                    inlines.Add(new Run(lines[i]));
                }
            }
        }

        // Те саме, що webbrowser.open у Python: оболонка Windows відкриває адресу в браузері за замовчуванням.
        // TextLinks пропускає лише http(s), тож сюди не потрапить file:// чи інша схема, яка запустила б програму.
        private void OpenLinkInBrowser(object sender, System.Windows.Navigation.RequestNavigateEventArgs e)
        {
            Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
            Log.Information("Відкрито посилання з опису завдання {TaskId}: {Host}", detailsTaskId, e.Uri.Host);
            e.Handled = true;
        }

        private async void CopyDescription_Click(object sender, RoutedEventArgs e)
        {
            if (shownDescription == null)
            {
                return;
            }

            Clipboard.SetText(shownDescription);

            // Коротке підтвердження на самій кнопці замість вікна з повідомленням
            CopyDescriptionButton.Content = "Скопійовано ✓";
            await Task.Delay(TimeSpan.FromSeconds(1.5));
            CopyDescriptionButton.Content = "Копіювати";
        }

        // ---------- Тема оформлення ----------

        private bool syncingThemeControls;

        private void OnThemeChanged(object? sender, EventArgs e)
        {
            SyncThemeControls();
        }

        private void SyncThemeControls()
        {
            // Програмна зміна IsChecked теж викликає Checked — прапорець не дає їй знову зберегти тему
            syncingThemeControls = true;
            foreach (var option in ThemeOptions.Children.OfType<RadioButton>())
            {
                option.IsChecked = option.Tag as string == ThemeManager.Preference.ToString();
            }

            syncingThemeControls = false;

            ThemeToggleButton.Content = ThemeManager.IsDark ? "☀  Світла тема" : "☾  Темна тема";
        }

        private void ThemeRadio_Checked(object sender, RoutedEventArgs e)
        {
            if (syncingThemeControls || sender is not RadioButton { Tag: string tag } || !Enum.TryParse(tag, out AppTheme theme))
            {
                return;
            }

            if (theme != ThemeManager.Preference)
            {
                ThemeManager.SetPreference(theme);
            }
        }

        private void ThemeToggle_Click(object sender, RoutedEventArgs e)
        {
            // З темної — на світлу; зі світлої — на ту темну, яку обирали останньою
            ThemeManager.SetPreference(ThemeManager.IsDark ? AppTheme.Light : ThemeManager.LastDarkTheme);
        }

        // ---------- Профіль і пароль ----------

        private void LoadProfileForm()
        {
            if (userSession.CurrentUser is not { } user)
            {
                return;
            }

            ProfileFullNameTextBox.Text = user.FullName;
            ProfileEmailTextBox.Text = user.Email;
            ProfileHeaderNameText.Text = user.FullName;
            ProfileAvatarText.Text = GetInitials(user.FullName);
            ProfileMetaText.Text = $"{user.Email} · у системі з {user.CreatedAt.ToLocalTime():dd.MM.yyyy}";

            OldPasswordBox.Clear();
            NewPasswordBox.Clear();
            ConfirmPasswordBox.Clear();
        }

        private void ResetProfileForm_Click(object sender, RoutedEventArgs e)
        {
            LoadProfileForm();
        }

        private async void SaveProfile_Click(object sender, RoutedEventArgs e)
        {
            Result<UserModel> result;
            using (UiBusy.Disable(SaveProfileButton))
            {
                result = await authService.UpdateProfileAsync(CurrentUserId, ProfileFullNameTextBox.Text, ProfileEmailTextBox.Text);
            }

            if (result.ShowIfFailed("Профіль не оновлено"))
            {
                return;
            }

            // Нові ім'я та email — у сесію, бічну панель і саму форму
            var updated = result.Value!;
            userSession.SetUser(updated);
            UserNameText.Text = updated.FullName;
            UserInitialsText.Text = GetInitials(updated.FullName);
            LoadProfileForm();

            MessageBox.Show("Дані профілю оновлено.", "Готово", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private async void ChangePassword_Click(object sender, RoutedEventArgs e)
        {
            // Збіг підтвердження — суто перевірка форми, сервісу її не передаємо
            if (NewPasswordBox.Password != ConfirmPasswordBox.Password)
            {
                MessageBox.Show("Новий пароль і підтвердження не збігаються.", "Пароль не змінено", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            Result result;
            using (UiBusy.Disable(ChangePasswordButton))
            {
                result = await authService.ChangePasswordAsync(CurrentUserId, OldPasswordBox.Password, NewPasswordBox.Password);
            }

            if (result.ShowIfFailed("Пароль не змінено"))
            {
                return;
            }

            // Старий «Запам'ятати мене» прив'язаний до старого пароля — на цьому комп'ютері перевипускаємо його
            await ((App)Application.Current).RefreshRememberedSessionAsync(CurrentUserId);

            OldPasswordBox.Clear();
            NewPasswordBox.Clear();
            ConfirmPasswordBox.Clear();
            MessageBox.Show("Пароль змінено.", "Готово", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        // ---------- Моя робота ----------

        private MyWorkModel? currentMyWork;

        private async void RefreshMyWork_Click(object sender, RoutedEventArgs e)
        {
            using (UiBusy.Disable(RefreshMyWorkButton))
            {
                await LoadMyWorkAsync();
            }
        }

        private void MyWorkSearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            RenderMyWorkBoard();
        }

        private async Task LoadMyWorkAsync()
        {
            var result = await taskService.GetMyWorkAsync(CurrentUserId);
            if (result.ShowIfFailed("Не вдалося завантажити розділ «Моя робота»"))
            {
                return;
            }

            currentMyWork = result.Value!;
            RenderMyWorkBoard();
        }

        private void RenderMyWorkBoard()
        {
            if (currentMyWork is null)
            {
                return;
            }

            var query = MyWorkSearchBox.Text?.Trim() ?? string.Empty;
            bool Matches(TaskModel task) =>
                string.IsNullOrEmpty(query) ||
                task.Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                task.TaskCode.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrEmpty(task.ProjectName) && task.ProjectName.Contains(query, StringComparison.OrdinalIgnoreCase));

            var overdue = currentMyWork.Overdue.Where(Matches).ToList();
            var today = currentMyWork.Today.Where(Matches).ToList();
            var upcoming = currentMyWork.Upcoming.Where(Matches).ToList();
            var done = currentMyWork.Done.Where(Matches).ToList();

            MyWorkOverdueBadge.Text = overdue.Count.ToString();
            MyWorkTodayBadge.Text = today.Count.ToString();
            MyWorkUpcomingBadge.Text = upcoming.Count.ToString();
            MyWorkDoneBadge.Text = done.Count.ToString();

            if (currentMyWork.NeedsRevision.Count > 0)
            {
                MyWorkRevisionBannerText.Text = $"⚠ Завдань на доопрацюванні: {currentMyWork.NeedsRevision.Count} — перевірте зауваження рецензента.";
                MyWorkRevisionBanner.Visibility = Visibility.Visible;
            }
            else
            {
                MyWorkRevisionBanner.Visibility = Visibility.Collapsed;
            }

            FillMyWorkColumn(MyWorkOverdueColumn, overdue, "Brush.DangerText", isOverdue: true, isDone: false);
            FillMyWorkColumn(MyWorkTodayColumn, today, "Brush.AccentText", isOverdue: false, isDone: false);
            FillMyWorkColumn(MyWorkUpcomingColumn, upcoming, "Brush.TextMuted", isOverdue: false, isDone: false);
            FillMyWorkColumn(MyWorkDoneColumn, done, "Brush.TextFaint", isOverdue: false, isDone: true);
        }

        private void FillMyWorkColumn(StackPanel column, IReadOnlyList<TaskModel> tasks, string codeBrushKey, bool isOverdue, bool isDone)
        {
            column.Children.Clear();

            if (tasks.Count == 0)
            {
                var empty = new TextBlock
                {
                    Text = "Немає завдань",
                    FontSize = FontToken("Small"),
                    Margin = new Thickness(4, 6, 0, 0),
                };
                empty.SetResourceReference(TextBlock.ForegroundProperty, "Brush.TextFaint");
                column.Children.Add(empty);
                return;
            }

            foreach (var task in tasks)
            {
                column.Children.Add(CreateMyWorkCard(task, codeBrushKey, isOverdue, isDone));
            }
        }

        private Border CreateMyWorkCard(TaskModel task, string codeBrushKey, bool isOverdue, bool isDone)
        {
            var card = new Border
            {
                CornerRadius = RadiusToken("Card"),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(14, 12, 14, 12),
                Margin = new Thickness(0, 0, 0, 10),
                Cursor = System.Windows.Input.Cursors.Hand,
                Opacity = isDone ? 0.72 : 1.0,
                ToolTip = "Натисніть, щоб відкрити деталі завдання",
            };
            card.SetResourceReference(Border.BackgroundProperty, "Brush.Surface");
            card.SetResourceReference(Border.BorderBrushProperty, isOverdue ? "Brush.DangerSoftBorder" : "Brush.Border");
            card.MouseLeftButtonUp += async (_, _) => await OpenTaskDetailsAsync(task.Id);

            var stack = new StackPanel();

            // Верхній рядок: код (PL-110) зліва + короткий дедлайн (Вчора / 19:00 / 26 Жовт.) справа
            var topRow = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            var deadlineText = new TextBlock
            {
                Text = FormatMyWorkDeadline(task.Deadline),
                FontSize = FontToken("Caption"),
                FontWeight = FontWeights.SemiBold,
            };
            deadlineText.SetResourceReference(TextBlock.ForegroundProperty, isOverdue ? "Brush.DangerText" : "Brush.TextMuted");
            DockPanel.SetDock(deadlineText, Dock.Right);
            topRow.Children.Add(deadlineText);

            var codeText = new TextBlock
            {
                Text = task.TaskCode,
                FontSize = FontToken("Caption"),
                FontWeight = FontWeights.Bold,
            };
            codeText.SetResourceReference(TextBlock.ForegroundProperty, codeBrushKey);
            topRow.Children.Add(codeText);
            stack.Children.Add(topRow);

            // Назва завдання
            var titleText = new TextBlock
            {
                Text = task.Title,
                FontSize = FontToken("Body"),
                FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 10),
            };
            titleText.SetResourceReference(TextBlock.ForegroundProperty, isDone ? "Brush.TextMuted" : "Brush.Text");
            stack.Children.Add(titleText);

            // Нижні бейджі: категорія + проєкт (та «На доопрацюванні», якщо повернуто)
            var badges = new WrapPanel();
            if (task.CategoryName != null)
            {
                badges.Children.Add(CreateCategoryBadge(task.CategoryName, task.CategoryColorHex ?? "#64748B"));
            }

            if (!string.IsNullOrWhiteSpace(task.ProjectName))
            {
                badges.Children.Add(CreateBadge(task.ProjectName, "Brush.SurfaceAlt", "Brush.TextSecondary"));
            }

            if (task.Status == TaskItemStatus.NeedsRevision)
            {
                badges.Children.Add(CreateBadge("На доопрацюванні", "Brush.WarningSoft", "Brush.WarningSoftText"));
            }

            stack.Children.Add(badges);
            card.Child = stack;
            return card;
        }

        private static string FormatMyWorkDeadline(DateTime? deadlineUtc)
        {
            if (!deadlineUtc.HasValue)
            {
                return "Без дати";
            }

            var local = deadlineUtc.Value.ToLocalTime();
            var today = DateTime.Today;

            if (local.Date == today)
            {
                return local.ToString("HH:mm");
            }

            if (local.Date == today.AddDays(-1))
            {
                return "Вчора";
            }

            if (local.Date == today.AddDays(1))
            {
                return "Завтра";
            }

            return Capitalize(local.ToString("d MMM", UkrainianCulture));
        }

        // ---------- Історія змін (№12) ----------

        private const int ActivityPageSize = 50;

        private readonly List<ActivityRow> activityRows = new();

        private bool activityFilterLoading;

        private async Task LoadTaskHistoryAsync()
        {
            if (detailsTaskId is not { } taskId)
            {
                return;
            }

            var result = await activityLogService.GetTaskHistoryAsync(taskId, CurrentUserId);
            if (result.IsFailure)
            {
                DetailsHistoryList.ItemsSource = null;
                DetailsHistoryText.Text = $"Історія змін: {result.Error!.Message}";
                return;
            }

            var entries = result.Value!;
            DetailsHistoryText.Text = entries.Count == 0 ? "Історія змін (поки порожня)" : $"Історія змін ({entries.Count})";
            DetailsHistoryList.ItemsSource = entries.Select(ToActivityRow).ToList();
        }

        private async Task LoadActivityPageAsync()
        {
            await LoadActivityFilterAsync();
            await LoadActivityFeedAsync(reset: true);
        }

        // Фільтр «Усі проєкти» + проєкти користувача; вибір зберігається між відкриттями вкладки
        private async Task LoadActivityFilterAsync()
        {
            var previous = (ActivityProjectFilter.SelectedItem as ProjectModel)?.Id;
            var result = await projectService.GetUserProjectsAsync(CurrentUserId);
            if (result.ShowIfFailed("Не вдалося завантажити проєкти"))
            {
                return;
            }

            var options = new List<ProjectModel> { new() { Id = Guid.Empty, Name = "Усі проєкти" } };
            options.AddRange(result.Value!);

            activityFilterLoading = true;
            ActivityProjectFilter.ItemsSource = options;
            ActivityProjectFilter.SelectedItem = options.FirstOrDefault(project => project.Id == previous) ?? options[0];
            activityFilterLoading = false;
        }

        // reset: true — з початку (нові зверху); false — «Показати ще», старіші за вже показані
        private async Task LoadActivityFeedAsync(bool reset)
        {
            var projectId = ActivityProjectFilter.SelectedItem is ProjectModel { Id: var id } && id != Guid.Empty ? id : (Guid?)null;
            long? beforeId = reset || activityRows.Count == 0 ? null : activityRows[^1].Id;

            var result = await activityLogService.GetFeedAsync(CurrentUserId, projectId, beforeId, ActivityPageSize);
            if (result.ShowIfFailed("Не вдалося завантажити активності"))
            {
                return;
            }

            if (reset)
            {
                activityRows.Clear();
            }

            var page = result.Value!;
            activityRows.AddRange(page.Select(ToActivityRow));

            ActivityFeedList.ItemsSource = null;
            ActivityFeedList.ItemsSource = activityRows;
            ActivityEmptyText.Visibility = activityRows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            // Повна порція — можливо, є ще старіші події
            ActivityMoreButton.Visibility = page.Count == ActivityPageSize ? Visibility.Visible : Visibility.Collapsed;
        }

        private async void ActivityProjectFilter_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!activityFilterLoading)
            {
                await LoadActivityFeedAsync(reset: true);
            }
        }

        private async void RefreshActivity_Click(object sender, RoutedEventArgs e)
        {
            using (UiBusy.Disable(RefreshActivityButton))
            {
                await LoadActivityPageAsync();
            }
        }

        private async void ActivityMore_Click(object sender, RoutedEventArgs e)
        {
            using (UiBusy.Disable(ActivityMoreButton))
            {
                await LoadActivityFeedAsync(reset: false);
            }
        }

        private async void ActivityFeedList_DoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (ActivityFeedList.SelectedItem is not ActivityRow row)
            {
                return;
            }

            // Подія про проєкт або про вже видалене завдання — відкривати нічого
            if (row.TaskId is not { } taskId)
            {
                MessageBox.Show("Ця подія не прив'язана до наявного завдання (воно видалене або це подія проєкту).",
                    "Активності", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            await OpenTaskDetailsAsync(taskId);
        }

        private static ActivityRow ToActivityRow(ActivityEntryModel entry)
        {
            var where = string.Join(" · ", new[] { entry.ProjectName, entry.TaskTitle }.Where(part => !string.IsNullOrWhiteSpace(part)));
            return new ActivityRow(
                entry.Id,
                entry.TaskId,
                entry.CreatedAt.ToLocalTime().ToString("dd.MM.yyyy HH:mm"),
                entry.ActorName,
                entry.Text,
                where);
        }

        // Рядок історії: усе вже відформатовано для показу
        private sealed record ActivityRow(long Id, Guid? TaskId, string When, string Actor, string Text, string Where);
    }
}