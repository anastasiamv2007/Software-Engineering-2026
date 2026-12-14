using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SoftwareEngineering.DAL.Entities;
using SoftwareEngineering.DAL.Enums;

namespace SoftwareEngineering.DAL.Configurations;

public class ActivityLogConfiguration : IEntityTypeConfiguration<ActivityLog>
{
    public const int MaxValueLength = 500;
    public const int MaxTaskTitleLength = 220;

    public void Configure(EntityTypeBuilder<ActivityLog> builder)
    {
        var allowedActions = string.Join(", ", Enum.GetNames<ActivityAction>().Select(name => $"'{name}'"));

        builder.ToTable("activity_logs", table => table.HasCheckConstraint(
            "ck_activity_logs_action",
            $"action IN ({allowedActions})"));

        builder.HasKey(log => log.Id);

        // bigint з автонумерацією: id лише зростає
        builder.Property(log => log.Id).UseIdentityAlwaysColumn();

        builder.Property(log => log.Action).HasConversion<string>().HasMaxLength(40).IsRequired();
        builder.Property(log => log.TaskTitle).HasMaxLength(MaxTaskTitleLength);
        builder.Property(log => log.OldValue).HasMaxLength(MaxValueLength);
        builder.Property(log => log.NewValue).HasMaxLength(MaxValueLength);

        // Час події ставить сервер БД
        builder.Property(log => log.CreatedAt).HasDefaultValueSql("now()").ValueGeneratedOnAdd();

        // Проєкт видалено — разом з ним зникає і його історія
        builder.HasOne(log => log.Project)
            .WithMany()
            .HasForeignKey(log => log.ProjectId)
            .OnDelete(DeleteBehavior.Cascade);

        // Завдання видалено — історія лишається в стрічці проєкту, лише без посилання
        builder.HasOne(log => log.Task)
            .WithMany(task => task.ActivityLogs)
            .HasForeignKey(log => log.TaskId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasOne(log => log.Actor)
            .WithMany()
            .HasForeignKey(log => log.ActorId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasOne(log => log.TargetUser)
            .WithMany()
            .HasForeignKey(log => log.TargetUserId)
            .OnDelete(DeleteBehavior.SetNull);

        // Стрічка проєкту, історія завдання і (надалі) сповіщення для конкретного користувача
        builder.HasIndex(log => new { log.ProjectId, log.Id });
        builder.HasIndex(log => new { log.TaskId, log.Id });
        builder.HasIndex(log => new { log.TargetUserId, log.Id });
    }
}
