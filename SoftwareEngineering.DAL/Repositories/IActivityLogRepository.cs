using SoftwareEngineering.DAL.Entities;

namespace SoftwareEngineering.DAL.Repositories;

public interface IActivityLogRepository
{
    /// <summary>
    /// Записує подію; Id і CreatedAt заповнює база.
    /// </summary>
    Task AddAsync(ActivityLog entry);

    /// <summary>
    /// Історія одного завдання, від нових до старих (з автором і адресатом).
    /// </summary>
    Task<IReadOnlyList<ActivityLog>> GetByTaskAsync(Guid taskId);

    /// <summary>
    /// Стрічка подій з проєктів, де користувач власник або учасник, від нових до старих.
    /// beforeId — для «Показати ще»: лише події, старіші за вже показані.
    /// </summary>
    Task<IReadOnlyList<ActivityLog>> GetFeedAsync(Guid userId, Guid? projectId, long? beforeId, int take);

    /// <summary>
    /// Нові події з проєктів користувача після afterId, зроблені не ним, від старих до нових (для сповіщень).
    /// </summary>
    Task<IReadOnlyList<ActivityLog>> GetAfterAsync(Guid userId, long afterId, int take);
}
