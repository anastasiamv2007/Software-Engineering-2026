using SoftwareEngineering.BLL.Models;
using SoftwareEngineering.BLL.Results;

namespace SoftwareEngineering.BLL.Interfaces;

public interface IActivityLogService : IService
{
    /// <summary>
    /// Історія одного завдання (від нових до старих). Доступна лише учасникам проєкту.
    /// </summary>
    Task<Result<IReadOnlyList<ActivityEntryModel>>> GetTaskHistoryAsync(Guid taskId, Guid currentUserId);

    /// <summary>
    /// Стрічка подій з усіх проєктів користувача або з одного (projectId). beforeId — для «Показати ще».
    /// </summary>
    Task<Result<IReadOnlyList<ActivityEntryModel>>> GetFeedAsync(Guid currentUserId, Guid? projectId = null, long? beforeId = null, int take = 50);

    /// <summary>
    /// Нові події з проєктів користувача після afterId, зроблені іншими людьми (від старих до нових).
    /// Основа для фонових сповіщень: клієнт запам'ятовує останній побачений id і питає «що нового».
    /// </summary>
    Task<Result<IReadOnlyList<ActivityEntryModel>>> GetEventsAfterAsync(Guid currentUserId, long afterId, int take = 100);
}
