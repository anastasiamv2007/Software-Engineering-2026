using SoftwareEngineering.DAL.Enums;

namespace SoftwareEngineering.DAL.Entities;

/// <summary>
/// Подія історії змін: хто, що, з чим і коли зробив.
/// Текст для людини не зберігається — його будує форматер з Action і значень, тож формулювання можна міняти без міграцій.
/// </summary>
public class ActivityLog
{
    /// <summary>
    /// Автонумерація: номери лише зростають, тож клієнт може питати «події після N» (основа для сповіщень).
    /// </summary>
    public long Id { get; set; }

    public Guid ProjectId { get; set; }

    /// <summary>
    /// Порожній для подій проєкту (учасники, перейменування) і для видаленого завдання.
    /// </summary>
    public Guid? TaskId { get; set; }

    /// <summary>
    /// Знімок «PL-12 · Назва» на момент події — щоб у стрічці було видно навіть видалене завдання.
    /// </summary>
    public string? TaskTitle { get; set; }

    /// <summary>
    /// Хто зробив зміну.
    /// </summary>
    public Guid? ActorId { get; set; }

    /// <summary>
    /// Кого зміна стосується (кого призначили, кому змінили роль) — по цьому полю шукатимуться сповіщення.
    /// </summary>
    public Guid? TargetUserId { get; set; }

    public ActivityAction Action { get; set; }

    public string? OldValue { get; set; }

    public string? NewValue { get; set; }

    /// <summary>
    /// Ставить база (now()), а не клієнт: у кожного клієнта свій годинник.
    /// </summary>
    public DateTime CreatedAt { get; set; }

    public Project Project { get; set; } = null!;

    public TaskItem? Task { get; set; }

    public User? Actor { get; set; }

    public User? TargetUser { get; set; }
}
