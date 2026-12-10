using DriveDesk.Data;
using DriveDesk.Infrastructure;
using DriveDesk.Validation;
using Microsoft.EntityFrameworkCore;
using System.Globalization;

namespace DriveDesk.Services;

public record DaySchedule(bool Working, TimeSpan From, TimeSpan To);
public record DayInput(bool Working, string From, string To);
public record BlockItem(int Id, string Period, string Reason, DateTime Start);

/// <summary>Рабочий график и блокировки одного сотрудника, загруженные для проверок.</summary>
public class StaffAvailability
{
    private readonly Dictionary<DayOfWeek, DaySchedule> _week;
    private readonly List<StaffBlock> _blocks;

    public StaffAvailability(Dictionary<DayOfWeek, DaySchedule> week, List<StaffBlock> blocks)
    {
        _week = week;
        _blocks = blocks;
    }

    public DaySchedule For(DayOfWeek d) => _week[d];

    /// <summary>Возвращает причину, по которой время недоступно, или null, если сотрудник свободен для записи.</summary>
    public string? WhyNot(DateTime start, DateTime end)
    {
        var day = For(start.DayOfWeek);
        if (!day.Working) return "выходной по графику";
        if (end.Date != start.Date || start.TimeOfDay < day.From || end.TimeOfDay > day.To)
            return $"вне рабочих часов ({AvailabilityService.Fmt(day.From)}–{AvailabilityService.Fmt(day.To)})";

        var block = _blocks.FirstOrDefault(b => start < b.EndTime && end > b.StartTime);
        if (block != null)
            return string.IsNullOrWhiteSpace(block.Reason) ? "время заблокировано" : $"время заблокировано: {block.Reason}";
        return null;
    }
}

/// <summary>
/// Рабочий график сотрудника (по дням недели) и блокировки (отпуск, выходной, перерыв).
/// Запись на занятие возможна только в рабочее время без блокировок. Курсант причин не видит.
/// </summary>
public static class AvailabilityService
{
    private static SaveResult NoRights => SaveResult.Fail("Недостаточно прав для этого действия");

    public static string Fmt(TimeSpan t) => $"{(int)t.TotalHours:00}:{t.Minutes:00}";

    /// <summary>График по умолчанию: пн–пт с 9:00 до 19:00, суббота и воскресенье выходные.</summary>
    public static DaySchedule DefaultFor(DayOfWeek d)
        => new(d is not (DayOfWeek.Saturday or DayOfWeek.Sunday), TimeSpan.FromHours(9), TimeSpan.FromHours(19));

    private static bool CanManage(int staffId)
    {
        var u = Session.User;
        return u != null && (u.Role == Role.Admin || (u.Role == Role.Instructor && u.InstructorId == staffId));
    }

    private static void Log(string action, string entity, string details)
        => AuditService.Write(Session.User?.Id, action, entity, details);

    // ---------- загрузка ----------
    public static StaffAvailability Load(AppDbContext db, int staffId)
    {
        var rows = db.StaffWorkDays.Where(x => x.StaffId == staffId).ToList();
        var week = new Dictionary<DayOfWeek, DaySchedule>();
        for (int i = 0; i < 7; i++)
        {
            var dow = (DayOfWeek)i;
            var row = rows.FirstOrDefault(r => r.DayOfWeek == i);
            week[dow] = row == null
                ? DefaultFor(dow)
                : new DaySchedule(row.IsWorking, TimeSpan.FromMinutes(row.StartMin), TimeSpan.FromMinutes(row.EndMin));
        }
        var from = DateTime.Today.AddDays(-1);
        var blocks = db.StaffBlocks.Where(b => b.StaffId == staffId && b.EndTime > from).ToList();
        return new StaffAvailability(week, blocks);
    }

    /// <summary>График на неделю в порядке пн … вс.</summary>
    public static DaySchedule[] GetWeek(int staffId)
    {
        using var db = new AppDbContext();
        var a = Load(db, staffId);
        return Enumerable.Range(1, 7).Select(i => a.For((DayOfWeek)(i % 7))).ToArray();
    }

    public static List<BlockItem> GetBlocks(int staffId)
    {
        using var db = new AppDbContext();
        var now = DateTime.Now;
        return db.StaffBlocks.Where(b => b.StaffId == staffId && b.EndTime > now.Date).OrderBy(b => b.StartTime).ToList()
            .Select(b =>
            {
                bool wholeDays = b.StartTime.TimeOfDay == TimeSpan.Zero && b.EndTime.TimeOfDay == TimeSpan.Zero;
                string period = wholeDays
                    ? (b.EndTime.AddDays(-1).Date == b.StartTime.Date
                        ? $"{b.StartTime:dd.MM.yyyy} (весь день)"
                        : $"{b.StartTime:dd.MM.yyyy} – {b.EndTime.AddDays(-1):dd.MM.yyyy}")
                    : $"{b.StartTime:dd.MM.yyyy} {b.StartTime:HH:mm}–{b.EndTime:HH:mm}";
                return new BlockItem(b.Id, period, b.Reason ?? "", b.StartTime);
            }).ToList();
    }

    /// <summary>Пометки для расписания сотрудника: выходной по графику, блокировки в этот день.</summary>
    public static List<string> DayNotes(int staffId, DateTime day)
    {
        using var db = new AppDbContext();
        var a = Load(db, staffId);
        var notes = new List<string>();
        if (!a.For(day.DayOfWeek).Working) notes.Add("Выходной по графику");

        var from = day.Date;
        var to = from.AddDays(1);
        foreach (var b in db.StaffBlocks.Where(b => b.StaffId == staffId && b.StartTime < to && b.EndTime > from)
                                        .OrderBy(b => b.StartTime).ToList())
        {
            string reason = string.IsNullOrWhiteSpace(b.Reason) ? "" : $": {b.Reason}";
            bool whole = b.StartTime <= from && b.EndTime >= to;
            notes.Add(whole ? $"Заблокирован весь день{reason}"
                            : $"Заблокировано {(b.StartTime > from ? b.StartTime : from):HH:mm}–{(b.EndTime < to ? b.EndTime : to):HH:mm}{reason}");
        }
        return notes;
    }

    // ---------- что мешает: уже назначенные занятия ----------
    private static List<string> PlannedInside(AppDbContext db, int staffId, DateTime start, DateTime end)
    {
        var now = DateTime.Now;
        var result = new List<string>();
        var lessons = db.Lessons.Include(l => l.Student)
            .Where(l => l.InstructorId == staffId && l.Status == LessonStatus.Planned && l.StartTime >= now)
            .ToList()
            .Where(l => l.StartTime < end && l.StartTime.AddMinutes(l.DurationMin) > start);
        result.AddRange(lessons.Select(l => $"{l.StartTime:dd.MM HH:mm}, вождение, {TextHelper.ShortName(l.Student.FullName)}"));

        var sessions = db.TheorySessions
            .Where(s => s.TeacherId == staffId && s.Status == LessonStatus.Planned && s.StartTime >= now)
            .ToList()
            .Where(s => s.StartTime < end && s.StartTime.AddMinutes(s.DurationMin) > start);
        result.AddRange(sessions.Select(s => $"{s.StartTime:dd.MM HH:mm}, теория «{s.Topic}»"));
        return result;
    }

    private static string ListFirst(List<string> items)
        => string.Join("; ", items.Take(5)) + (items.Count > 5 ? $" и ещё {items.Count - 5}" : "");

    // ---------- недельный график ----------
    public static SaveResult SaveWeek(int staffId, DayInput[] days)
    {
        if (!CanManage(staffId)) return NoRights;
        if (days.Length != 7) return SaveResult.Fail("Некорректный график");

        var errors = new List<string>();
        string[] names = { "Понедельник", "Вторник", "Среда", "Четверг", "Пятница", "Суббота", "Воскресенье" };
        var parsed = new DaySchedule[7];
        for (int i = 0; i < 7; i++)
        {
            var d = days[i];
            if (!d.Working)
            {
                parsed[i] = new DaySchedule(false, TimeSpan.FromHours(9), TimeSpan.FromHours(19));
                continue;
            }
            var from = Rules.ParseTime(d.From);
            var to = Rules.ParseTime(d.To);
            if (from == null || to == null) { errors.Add($"{names[i]}: время в формате чч:мм"); continue; }
            if (from >= to) { errors.Add($"{names[i]}: начало должно быть раньше конца"); continue; }
            if (from < TimeSpan.FromHours(LessonService.OpenHour) || to > TimeSpan.FromHours(LessonService.CloseHour))
            { errors.Add($"{names[i]}: рабочее время школы с {LessonService.OpenHour}:00 до {LessonService.CloseHour}:00"); continue; }
            if ((to - from) < TimeSpan.FromHours(1)) { errors.Add($"{names[i]}: рабочий день не короче часа"); continue; }
            parsed[i] = new DaySchedule(true, from.Value, to.Value);
        }
        if (errors.Count > 0) return new(errors);

        using var db = new AppDbContext();
        if (!db.Instructors.Any(i => i.Id == staffId)) return SaveResult.Fail("Сотрудник не найден");

        // новый график не должен оставлять уже назначенные занятия вне рабочих часов
        var now = DateTime.Now;
        var outside = new List<string>();
        foreach (var l in db.Lessons.Include(l => l.Student)
                     .Where(l => l.InstructorId == staffId && l.Status == LessonStatus.Planned && l.StartTime >= now).ToList())
        {
            var sch = parsed[((int)l.StartTime.DayOfWeek + 6) % 7];
            if (!sch.Working || l.StartTime.TimeOfDay < sch.From || l.StartTime.AddMinutes(l.DurationMin).TimeOfDay > sch.To)
                outside.Add($"{l.StartTime:dd.MM HH:mm}, вождение, {TextHelper.ShortName(l.Student.FullName)}");
        }
        foreach (var s in db.TheorySessions.Where(s => s.TeacherId == staffId && s.Status == LessonStatus.Planned && s.StartTime >= now).ToList())
        {
            var sch = parsed[((int)s.StartTime.DayOfWeek + 6) % 7];
            if (!sch.Working || s.StartTime.TimeOfDay < sch.From || s.StartTime.AddMinutes(s.DurationMin).TimeOfDay > sch.To)
                outside.Add($"{s.StartTime:dd.MM HH:mm}, теория «{s.Topic}»");
        }
        if (outside.Count > 0)
            return SaveResult.Fail("Новый график не подходит: уже есть занятия вне рабочего времени: " + ListFirst(outside) +
                                   ". Сначала перенесите или отмените их.");

        var existing = db.StaffWorkDays.Where(x => x.StaffId == staffId).ToList();
        for (int i = 0; i < 7; i++)
        {
            int dow = (i + 1) % 7;
            var row = existing.FirstOrDefault(r => r.DayOfWeek == dow);
            if (row == null) { row = new StaffWorkDay { StaffId = staffId, DayOfWeek = dow }; db.StaffWorkDays.Add(row); }
            row.IsWorking = parsed[i].Working;
            row.StartMin = (int)parsed[i].From.TotalMinutes;
            row.EndMin = (int)parsed[i].To.TotalMinutes;
        }
        try { db.SaveChanges(); }
        catch (DbUpdateException ex)
        {
            AppPaths.Log(ex);
            return SaveResult.Fail("Не удалось сохранить график: данные нарушают ограничения базы.");
        }
        Log("Update", "Schedule", $"График работы сотрудника №{staffId}");
        return SaveResult.Success();
    }

    // ---------- блокировки ----------
    private static SaveResult AddBlock(AppDbContext db, int staffId, DateTime start, DateTime end, string reason, string description)
    {
        if (db.StaffBlocks.Any(b => b.StaffId == staffId && b.EndTime > start && b.StartTime < end))
            return SaveResult.Fail("В этот период уже есть блокировка. Удалите её или выберите другие даты.");

        var inside = PlannedInside(db, staffId, start, end);
        if (inside.Count > 0)
            return SaveResult.Fail("На это время уже назначены занятия: " + ListFirst(inside) + ". Сначала перенесите или отмените их.");

        db.StaffBlocks.Add(new StaffBlock { StaffId = staffId, StartTime = start, EndTime = end, Reason = reason.Length == 0 ? null : reason });
        try { db.SaveChanges(); }
        catch (DbUpdateException ex)
        {
            AppPaths.Log(ex);
            return SaveResult.Fail("Не удалось сохранить блокировку: данные нарушают ограничения базы.");
        }
        Log("Create", "Block", $"Блокировка сотрудника №{staffId}: {description}");
        return SaveResult.Success();
    }

    /// <summary>Выходной или отпуск: целые дни от даты «с» до даты «по» включительно.</summary>
    public static SaveResult AddDaysBlock(int staffId, FormValues v)
    {
        if (!CanManage(staffId)) return NoRights;
        var e = new List<string>();
        if (Rules.Date(v["DateFrom"]) is { } e1) e.Add("Дата «с»: " + e1);
        if (Rules.Date(v["DateTo"]) is { } e2) e.Add("Дата «по»: " + e2);
        var reason = v["Reason"].Trim();
        if (reason.Length > 60) e.Add("Причина: не более 60 символов");
        if (e.Count > 0) return new(e);

        var from = Rules.ParseDate(v["DateFrom"])!.Value.Date;
        var to = Rules.ParseDate(v["DateTo"])!.Value.Date;
        if (from < DateTime.Today) e.Add("Дата «с» не может быть в прошлом");
        if (to < from) e.Add("Дата «по» не может быть раньше даты «с»");
        if (to > DateTime.Today.AddDays(365)) e.Add("Блокировать можно не дальше чем на год вперёд");
        if ((to - from).TotalDays > 120) e.Add("Один период блокировки не длиннее 120 дней");
        if (e.Count > 0) return new(e);

        using var db = new AppDbContext();
        if (!db.Instructors.Any(i => i.Id == staffId)) return SaveResult.Fail("Сотрудник не найден");
        return AddBlock(db, staffId, from, to.AddDays(1), reason, $"{from:dd.MM.yyyy}–{to:dd.MM.yyyy}");
    }

    /// <summary>Перерыв: часть одного дня.</summary>
    public static SaveResult AddPartBlock(int staffId, FormValues v)
    {
        if (!CanManage(staffId)) return NoRights;
        var e = new List<string>();
        if (Rules.Date(v["Date"]) is { } e1) e.Add("Дата: " + e1);
        if (Rules.Time(v["TimeFrom"]) is { } e2) e.Add("Время «с»: " + e2);
        if (Rules.Time(v["TimeTo"]) is { } e3) e.Add("Время «до»: " + e3);
        var reason = v["Reason"].Trim();
        if (reason.Length > 60) e.Add("Причина: не более 60 символов");
        if (e.Count > 0) return new(e);

        var date = Rules.ParseDate(v["Date"])!.Value.Date;
        var from = Rules.ParseTime(v["TimeFrom"])!.Value;
        var to = Rules.ParseTime(v["TimeTo"])!.Value;
        if (date < DateTime.Today) e.Add("Дата не может быть в прошлом");
        if (from >= to) e.Add("Начало должно быть раньше конца");
        if (to - from < TimeSpan.FromMinutes(30)) e.Add("Перерыв не короче 30 минут");
        if (from < TimeSpan.FromHours(LessonService.OpenHour) || to > TimeSpan.FromHours(LessonService.CloseHour))
            e.Add($"Время с {LessonService.OpenHour}:00 до {LessonService.CloseHour}:00");
        if (date + to <= DateTime.Now) e.Add("Этот промежуток уже прошёл");
        if (date > DateTime.Today.AddDays(365)) e.Add("Блокировать можно не дальше чем на год вперёд");
        if (e.Count > 0) return new(e);

        using var db = new AppDbContext();
        if (!db.Instructors.Any(i => i.Id == staffId)) return SaveResult.Fail("Сотрудник не найден");
        return AddBlock(db, staffId, date + from, date + to, reason, $"{date:dd.MM.yyyy} {Fmt(from)}–{Fmt(to)}");
    }

    public static SaveResult DeleteBlock(int id)
    {
        using var db = new AppDbContext();
        var b = db.StaffBlocks.Find(id);
        if (b == null) return SaveResult.Fail("Блокировка не найдена: возможно, её уже удалили");
        if (!CanManage(b.StaffId)) return NoRights;
        db.StaffBlocks.Remove(b);
        db.SaveChanges();
        Log("Delete", "Block", $"Блокировка сотрудника №{b.StaffId} удалена");
        return SaveResult.Success();
    }
}
