using DriveDesk.Data;
using DriveDesk.Infrastructure;
using DriveDesk.ViewModels;

namespace DriveDesk.Services;

public class AuditRow
{
    public DateTime Time { get; init; }
    public string User { get; init; } = "";
    public string Action { get; init; } = "";
    public string Entity { get; init; } = "";
    public string Details { get; init; } = "";
}

public record AuditResult(List<AuditRow> Rows, int Total);

/// <summary>Чтение журнала действий с фильтрами по пользователю, действию, дате и тексту.</summary>
public static class AuditViewService
{
    private static readonly Dictionary<string, string> Actions = new()
    {
        ["Login"] = "Вход",
        ["LoginFailed"] = "Неудачный вход",
        ["Logout"] = "Выход",
        ["PasswordChanged"] = "Смена пароля",
        ["PasswordReset"] = "Сброс пароля",
        ["Block"] = "Блокировка",
        ["Unblock"] = "Разблокировка",
        ["Create"] = "Создание",
        ["Update"] = "Изменение",
        ["Delete"] = "Удаление",
        ["Cancel"] = "Отмена занятия",
        ["Done"] = "Занятие проведено",
        ["Missed"] = "Занятие пропущено",
        ["Report"] = "Отчёт",
        ["Backup"] = "Резервная копия",
        ["Restore"] = "Восстановление БД",
        ["Init"] = "Инициализация",
        ["SeedPayments"] = "Тестовые оплаты"
    };

    private static readonly Dictionary<string, string> Entities = new()
    {
        ["User"] = "Пользователь",
        ["Student"] = "Курсант",
        ["Instructor"] = "Инструктор",
        ["Vehicle"] = "Автомобиль",
        ["Group"] = "Группа",
        ["Category"] = "Категория",
        ["Lesson"] = "Занятие",
        ["Exam"] = "Экзамен",
        ["Payment"] = "Оплата",
        ["Schedule"] = "График работы",
        ["Block"] = "Блокировка времени",
        ["Database"] = "База данных",
        ["Report"] = "Отчёт"
    };

    public static string ActionTitle(string a) => Actions.TryGetValue(a, out var t) ? t : a;
    public static string EntityTitle(string e) => Entities.TryGetValue(e, out var t) ? t : e;

    public static List<Option> UserOptions()
    {
        using var db = new AppDbContext();
        var list = new List<Option> { new("", "Все пользователи") };
        list.AddRange(db.Users.OrderBy(u => u.Login).ToList().Select(u => new Option(u.Id.ToString(), u.Login)));
        return list;
    }

    public static List<Option> ActionOptions()
    {
        using var db = new AppDbContext();
        var list = new List<Option> { new("", "Все действия") };
        list.AddRange(db.AuditLogs.Select(a => a.Action).Distinct().ToList()
            .Select(a => new Option(a, ActionTitle(a))).OrderBy(o => o.Title));
        return list;
    }

    public static AuditResult Query(int? userId, string? action, DateTime? from, DateTime? to, string? text, int limit)
    {
        if (!Session.IsAdmin) return new(new List<AuditRow>(), 0);

        using var db = new AppDbContext();
        IQueryable<AuditLog> q = db.AuditLogs;
        if (userId != null) { var uid = userId; q = q.Where(a => a.UserId == uid); }
        if (action != null) q = q.Where(a => a.Action == action);
        if (from != null) { var f = from.Value.Date; q = q.Where(a => a.Timestamp >= f); }
        if (to != null) { var t = to.Value.Date.AddDays(1); q = q.Where(a => a.Timestamp < t); }

        var logins = db.Users.ToDictionary(u => u.Id, u => u.Login);
        var rows = q.OrderByDescending(a => a.Timestamp).Take(5000).ToList()
            .Select(a => new AuditRow
            {
                Time = a.Timestamp,
                User = a.UserId != null && logins.TryGetValue(a.UserId.Value, out var l) ? l : "—",
                Action = ActionTitle(a.Action),
                Entity = EntityTitle(a.Entity),
                Details = a.Details
            });

        // текстовый поиск в памяти: SQLite не различает регистр кириллицы
        var needle = text?.Trim();
        if (!string.IsNullOrEmpty(needle))
            rows = rows.Where(r => r.Details.Contains(needle, StringComparison.OrdinalIgnoreCase)
                                   || r.User.Contains(needle, StringComparison.OrdinalIgnoreCase)
                                   || r.Action.Contains(needle, StringComparison.OrdinalIgnoreCase)
                                   || r.Entity.Contains(needle, StringComparison.OrdinalIgnoreCase));
        var all = rows.ToList();
        return new(all.Take(limit).ToList(), all.Count);
    }
}
