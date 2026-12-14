using System.Diagnostics.CodeAnalysis;
using SoftwareEngineering.DAL.Enums;

namespace SoftwareEngineering.BLL.Services;

/// <summary>
/// Єдине місце з правилами прав у проєкті. Сервіси й вікна питають тут, а не порівнюють ролі самі,
/// тож нова роль (як співвласник) додається в одному файлі.
/// [NotNullWhen(true)] підказує компілятору: якщо метод повернув true, роль точно не null.
///
/// Власник (Owner) — головний: лише він видаляє проєкт і передає власність.
/// Співвласник (CoOwner) — як співкерівник у Clash of Clans: керує завданнями, учасниками й ролями,
/// може призначити іншого співвласника, але не чіпає власника та інших співвласників.
/// </summary>
public static class ProjectPermissions
{
    /// <summary>
    /// Керівник проєкту: власник або співвласник. Може все із завданнями будь-кого
    /// (видалення, дедлайн, підзадачі, чужі коментарі), перейменовувати проєкт і додавати учасників.
    /// </summary>
    public static bool IsManager([NotNullWhen(true)] ProjectRole? role)
    {
        return role is ProjectRole.Owner or ProjectRole.CoOwner;
    }

    /// <summary>
    /// Працювати із завданнями (створювати, редагувати, призначати, копіювати): керівники і співвиконавці.
    /// Читач (Reviewer) і сторонні — ні.
    /// </summary>
    public static bool CanCreateTasks([NotNullWhen(true)] ProjectRole? role)
    {
        return IsManager(role) || role == ProjectRole.CoExecutor;
    }

    /// <summary>
    /// Хід виконання завдання: оновити статус (прогрес), відмітити підзадачі, відправити на перевірку.
    /// Керівники й співвиконавці — у будь-якому завданні проєкту; Читач — лише там, де він призначений виконавцем
    /// (опис ролі «Читач» у документації). Сторонні — ні.
    /// </summary>
    public static bool CanProgressTask(ProjectRole? role, bool isAssignee)
    {
        return CanCreateTasks(role) || (role == ProjectRole.Reviewer && isAssignee);
    }

    /// <summary>
    /// Додавати підзадачі — як створювати завдання: керівники й співвиконавці.
    /// Читач підзадачі лише відмічає, навіть у призначеному йому завданні.
    /// </summary>
    public static bool CanAddSubtasks([NotNullWhen(true)] ProjectRole? role)
    {
        return CanCreateTasks(role);
    }

    /// <summary>
    /// Приймати завдання з перевірки або повертати на доопрацювання: керівники і рецензент (Читач).
    /// </summary>
    public static bool CanReview([NotNullWhen(true)] ProjectRole? role)
    {
        return IsManager(role) || role == ProjectRole.Reviewer;
    }

    /// <summary>
    /// Видалити проєкт (каскадно, з усіма завданнями) і передати власність — лише головний власник.
    /// </summary>
    public static bool IsOwner([NotNullWhen(true)] ProjectRole? role)
    {
        return role == ProjectRole.Owner;
    }

    /// <summary>
    /// Чи може actor вилучити учасника з роллю target або змінити йому роль.
    /// Власника не чіпає ніхто; власник керує всіма іншими; співвласник — лише співвиконавцями та читачами.
    /// </summary>
    public static bool CanManageMember(ProjectRole? actor, ProjectRole target)
    {
        if (target == ProjectRole.Owner)
        {
            return false;
        }

        return actor switch
        {
            ProjectRole.Owner => true,
            ProjectRole.CoOwner => target is ProjectRole.CoExecutor or ProjectRole.Reviewer,
            _ => false,
        };
    }

    /// <summary>
    /// Ролі, які керівник може видати через зміну ролі. Owner сюди не входить:
    /// головного власника змінюють лише через «Передати власність».
    /// </summary>
    public static bool CanGrantRole(ProjectRole? actor, ProjectRole newRole)
    {
        return IsManager(actor) && newRole is ProjectRole.CoOwner or ProjectRole.CoExecutor or ProjectRole.Reviewer;
    }

    /// <summary>
    /// Покинути проєкт може будь-який учасник, крім головного власника (спершу передає власність).
    /// </summary>
    public static bool CanLeave([NotNullWhen(true)] ProjectRole? role)
    {
        return role is not null && role != ProjectRole.Owner;
    }
}
