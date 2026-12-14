namespace SoftwareEngineering.ViewModels.Tasks;

/// <summary>
/// Пункт випадного списку фільтра: що показати і яке значення підставити. Value = null — «Всі».
/// </summary>
public sealed record FilterOption<T>(string Title, T? Value)
    where T : struct;

/// <summary>
/// Пункт фільтра категорій: назва з кольоровою крапкою. Id = null — «Всі».
/// </summary>
public sealed record CategoryOption(int? Id, string Name, string? ColorHex);

/// <summary>
/// Пункт фільтра проєктів. Id = null — «Усі проєкти».
/// </summary>
public sealed record ProjectOption(Guid? Id, string Name);

/// <summary>
/// Дії з меню «⋯» рядка завдання. Вікно виконує їх (відкриває сторінку чи діалог).
/// </summary>
public enum TaskAction
{
    Details,
    Edit,
    Copy,
    UpdateProgress,
    Delete,
}
