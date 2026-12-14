using Microsoft.EntityFrameworkCore;
using SoftwareEngineering.DAL.Entities;

namespace SoftwareEngineering.DAL.Repositories;

public class ActivityLogRepository : IActivityLogRepository
{
    private readonly IDbContextFactory<AppDbContext> contextFactory;

    public ActivityLogRepository(IDbContextFactory<AppDbContext> contextFactory)
    {
        this.contextFactory = contextFactory;
    }

    public async Task AddAsync(ActivityLog entry)
    {
        await using var context = await this.contextFactory.CreateDbContextAsync();
        context.ActivityLogs.Add(entry);
        await context.SaveChangesAsync();
    }

    public async Task<IReadOnlyList<ActivityLog>> GetByTaskAsync(Guid taskId)
    {
        await using var context = await this.contextFactory.CreateDbContextAsync();
        return await ForDisplay(context.ActivityLogs
                .Where(log => log.TaskId == taskId)
                .OrderByDescending(log => log.Id))
            .ToListAsync();
    }

    public async Task<IReadOnlyList<ActivityLog>> GetFeedAsync(Guid userId, Guid? projectId, long? beforeId, int take)
    {
        await using var context = await this.contextFactory.CreateDbContextAsync();
        var query = VisibleTo(context.ActivityLogs, userId);

        if (projectId.HasValue)
        {
            query = query.Where(log => log.ProjectId == projectId.Value);
        }

        if (beforeId.HasValue)
        {
            query = query.Where(log => log.Id < beforeId.Value);
        }

        return await ForDisplay(query.OrderByDescending(log => log.Id).Take(take)).ToListAsync();
    }

    public async Task<IReadOnlyList<ActivityLog>> GetAfterAsync(Guid userId, long afterId, int take)
    {
        await using var context = await this.contextFactory.CreateDbContextAsync();
        var query = VisibleTo(context.ActivityLogs, userId)
            .Where(log => log.Id > afterId && log.ActorId != userId)
            .OrderBy(log => log.Id)
            .Take(take);

        return await ForDisplay(query).ToListAsync();
    }

    // Лише проєкти, де користувач власник або учасник — чужих подій не видно
    private static IQueryable<ActivityLog> VisibleTo(IQueryable<ActivityLog> logs, Guid userId)
    {
        return logs.Where(log => log.Project.OwnerId == userId || log.Project.Members.Any(member => member.UserId == userId));
    }

    /// <summary>
    /// Вибираємо лише те, що потрібно для показу: імена людей і назву проєкту.
    /// Include(Actor) тягнув би весь рядок users разом із password_hash — історії він ні до чого.
    /// </summary>
    private static IQueryable<ActivityLog> ForDisplay(IQueryable<ActivityLog> logs)
    {
        return logs.Select(log => new ActivityLog
        {
            Id = log.Id,
            ProjectId = log.ProjectId,
            TaskId = log.TaskId,
            TaskTitle = log.TaskTitle,
            ActorId = log.ActorId,
            TargetUserId = log.TargetUserId,
            Action = log.Action,
            OldValue = log.OldValue,
            NewValue = log.NewValue,
            CreatedAt = log.CreatedAt,
            Project = new Project { Id = log.Project.Id, Name = log.Project.Name },
            Actor = log.Actor == null ? null : new User { Id = log.Actor.Id, FullName = log.Actor.FullName },
            TargetUser = log.TargetUser == null ? null : new User { Id = log.TargetUser.Id, FullName = log.TargetUser.FullName },
        });
    }
}
