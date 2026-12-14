namespace SoftwareEngineering.DAL.Enums;

/// <summary>
/// Тип події в історії змін. У БД зберігається рядком (назвою) з CHECK-обмеженням,
/// тож нові значення додаються в кінець і вимагають міграції, що оновить CHECK.
/// </summary>
public enum ActivityAction
{
    // Завдання
    TaskCreated,
    TaskCopied,
    TaskRenamed,
    DescriptionChanged,
    PriorityChanged,
    CategoryChanged,
    StatusChanged,
    DeadlineChanged,
    Assigned,
    Unassigned,
    TaskDeleted,

    // Підзадачі
    SubtaskAdded,
    SubtaskCompleted,
    SubtaskReopened,
    SubtaskDeleted,

    // Коментарі
    CommentAdded,
    CommentDeleted,

    // Перевірка
    SubmittedForReview,
    Approved,
    ReturnedForRevision,

    // Проєкт і учасники
    ProjectRenamed,
    MemberAdded,
    MemberRemoved,
    MemberLeft,
    RoleChanged,
    OwnershipTransferred,
}
