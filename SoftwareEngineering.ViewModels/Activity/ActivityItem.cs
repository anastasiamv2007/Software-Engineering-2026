using System.Globalization;
using SoftwareEngineering.BLL.Models;

namespace SoftwareEngineering.ViewModels.Activity;

/// <summary>
/// Один рядок стрічки або історії завдання, уже підготовлений для показу:
/// XAML лише виводить When / Actor / Text / Where, нічого не форматуючи.
/// </summary>
public sealed record ActivityItem(long Id, Guid? TaskId, string When, string Actor, string Text, string Where)
{
    public static ActivityItem From(ActivityEntryModel entry)
    {
        // «Проєкт · PL-12 · Назва»; для події про проєкт — лише назва проєкту
        var where = string.Join(" · ", new[] { entry.ProjectName, entry.TaskTitle }.Where(part => !string.IsNullOrWhiteSpace(part)));

        return new ActivityItem(
            entry.Id,
            entry.TaskId,
            entry.CreatedAt.ToLocalTime().ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture),
            entry.ActorName,
            entry.Text,
            where);
    }
}
