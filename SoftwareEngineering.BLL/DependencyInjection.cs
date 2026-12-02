using Microsoft.Extensions.DependencyInjection;
using SoftwareEngineering.BLL.Activity;
using SoftwareEngineering.BLL.Interfaces;
using SoftwareEngineering.BLL.Services;
using SoftwareEngineering.DAL;

namespace SoftwareEngineering.BLL;

public static class DependencyInjection
{
    public static IServiceCollection AddBusinessLogic(this IServiceCollection services, string connectionString)
    {
        services.AddDataAccess(connectionString);

        services.AddScoped<ITaskService, TaskService>();
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IDatabaseSetupService, DatabaseSetupService>();
        services.AddSingleton<IUserSession, UserSession>();
        services.AddScoped<IProjectService, ProjectService>();
        services.AddScoped<ISubtaskService, SubtaskService>();
        services.AddScoped<ICommentService, CommentService>();
        services.AddScoped<ICategoryService, CategoryService>();
        services.AddScoped<IProjectMemberService, ProjectMemberService>();
        services.AddScoped<IReviewService, ReviewService>();
        services.AddSingleton(TimeProvider.System);
        services.AddScoped<IStatisticsService, StatisticsService>();

        // Історія змін: запис (у кожному сервісі після успішної дії) і читання
        services.AddScoped<IActivityRecorder, ActivityRecorder>();
        services.AddScoped<IActivityLogService, ActivityLogService>();
        return services;
    }
}