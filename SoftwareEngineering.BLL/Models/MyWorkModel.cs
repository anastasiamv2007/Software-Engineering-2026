namespace SoftwareEngineering.BLL.Models;

public class MyWorkModel
{
    public IReadOnlyList<TaskModel> Overdue { get; init; } = Array.Empty<TaskModel>();

    public IReadOnlyList<TaskModel> Today { get; init; } = Array.Empty<TaskModel>();

    public IReadOnlyList<TaskModel> Upcoming { get; init; } = Array.Empty<TaskModel>();

    public IReadOnlyList<TaskModel> Done { get; init; } = Array.Empty<TaskModel>();

    public IReadOnlyList<TaskModel> NeedsRevision { get; init; } = Array.Empty<TaskModel>();

    public int TotalCount =>
        this.Overdue.Count +
        this.Today.Count +
        this.Upcoming.Count +
        this.Done.Count;
}