using SoftwareEngineering.DAL.Enums;

namespace SoftwareEngineering.BLL.Models;

/// <summary>
/// Рядок історії змін для показу: хто, коли, що (Text уже людською мовою).
/// </summary>
public class ActivityEntryModel
{
    public long Id { get; init; }

    public Guid ProjectId { get; init; }

    public string? ProjectName { get; init; }

    /// <summary>
    /// Порожній, якщо подія про проєкт або завдання вже видалене.
    /// </summary>
    public Guid? TaskId { get; init; }

    public string? TaskTitle { get; init; }

    public string ActorName { get; init; } = string.Empty;

    public ActivityAction Action { get; init; }

    public string Text { get; init; } = string.Empty;

    public DateTime CreatedAt { get; init; }
}
