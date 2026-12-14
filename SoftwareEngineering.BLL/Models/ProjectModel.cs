using SoftwareEngineering.DAL.Enums;

namespace SoftwareEngineering.BLL.Models;

public class ProjectModel : BaseModel
{
    public string Name { get; set; } = string.Empty;
    public Guid OwnerId { get; set; }
    public DateTime CreatedAt { get; set; }
    public int TasksCount { get; set; }

    // Роль поточного користувача в проєкті (заповнюється в GetUserProjectsAsync): за нею UI вирішує, які дії показати
    public ProjectRole? CurrentUserRole { get; set; }
}

public class CreateProjectModel
{
    public string Name { get; set; } = string.Empty;
    public Guid? OwnerId { get; set; }
}

public class UpdateProjectModel
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
}