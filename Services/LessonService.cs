using DriveDesk.Data;
using DriveDesk.Infrastructure;
using DriveDesk.ViewModels;
using Microsoft.EntityFrameworkCore;

namespace DriveDesk.Services;

public record LessonDraft(int StudentId, int InstructorId, LessonType Type, DateTime Start, int DurationMin);
public record SlotsResult(List<TimeSpan> Slots, string? Problem);

/// <summary>Норма часов вождения: сколько нужно по программе и сколько уже проведено или запланировано.</summary>
public record DrivingQuota(int RequiredMin, int UsedMin)
{
    public int RemainingMin => Math.Max(0, RequiredMin - UsedMin);
}

/// <summary>
/// Занятия: запись, перенос, отмена, отметка «проведено» или «пропущено», поиск свободного времени.
/// Конфликты (инструктор, автомобиль, курсант) и лимит часов блокируются здесь, на уровне сервиса.
/// </summary>
public static class LessonService
{
    public const int OpenHour = 8, CloseHour = 21, StepMin = 30;
    public const int MinDuration = 45, MaxDuration = 120, MaxDaysAhead = 60;

    private static SaveResult NoRights => SaveResult.Fail("Недостаточно прав для этого действия");
    private static SaveResult Gone => SaveResult.Fail("Занятие не найдено: возможно, его уже удалили");

    private static string Hours(int minutes) => (minutes / 60.0).ToString("0.#");

    // ---------- чтение ----------
    public static List<LessonItem> LoadRange(DateTime from, DateTime to)
    {
        var u = Session.User!;
        using var db = new AppDbContext();
        IQueryable<Lesson> q = db.Lessons.Where(l => l.StartTime >= from && l.StartTime < to);
        if (u.Role == Role.Student) { var id = u.StudentId; q = q.Where(l => l.StudentId == id); }
        else if (u.Role == Role.Instructor) { var id = u.InstructorId; q = q.Where(l => l.InstructorId == id); }

        var items = q.OrderBy(l => l.StartTime)
            .Select(l => new
            {
                l.Id, l.StartTime, l.DurationMin, l.Type, l.Status, l.StudentId, l.InstructorId, l.Comment, l.IsExtra,
                Student = l.Student.FullName,
                Group = l.Student.Group.Name,
                Instructor = l.Instructor != null ? l.Instructor.FullName : "",
                Vehicle = l.Vehicle != null ? l.Vehicle.Model + " · " + l.Vehicle.PlateNumber : ""
            })
            .ToList()
            .Select(x => new LessonItem
            {
                Id = x.Id, Start = x.StartTime, DurationMin = x.DurationMin, Type = x.Type, Status = x.Status,
                StudentId = x.StudentId, StudentName = x.Student, InstructorId = x.InstructorId,
                InstructorName = x.Instructor, Vehicle = x.Vehicle, Comment = x.Comment, IsExtra = x.IsExtra, GroupName = x.Group
            }).ToList();

        // занятия теории для групп показываются в том же расписании
        items.AddRange(TheoryService.LoadItems(db, from, to));
        return items.OrderBy(i => i.Start).ToList();
    }

    // ---------- что можно делать (для кнопок; сервис проверяет права ещё раз) ----------
    public static bool CanEdit(LessonItem l) => Session.IsAdmin && l.Status == LessonStatus.Planned;

    public static bool CanCancel(LessonItem l)
    {
        if (l.IsSession) return TheoryService.CanCancel(l);
        var u = Session.User;
        if (u == null || l.Status != LessonStatus.Planned) return false;
        return u.Role switch
        {
            Role.Admin => true,
            Role.Instructor => l.InstructorId == u.InstructorId,
            // курсант: только своё занятие и не позднее чем за N часов до начала
            _ => l.StudentId == u.StudentId && (l.Start - DateTime.Now).TotalHours >= AppSettings.Current.CancelHours
        };
    }

    /// <summary>Почему курсант не может отменить занятие (для подсказки на неактивной кнопке).</summary>
    public static string? WhyCannotCancel(LessonItem l)
    {
        if (l.IsSession) return "Занятие теории отменяет преподаватель или администратор";
        var u = Session.User;
        if (u == null || l.Status != LessonStatus.Planned) return "Отменить можно только запланированное занятие";
        if (u.Role == Role.Student && (l.Start - DateTime.Now).TotalHours < AppSettings.Current.CancelHours)
            return $"Занятие уже началось или до него меньше {AppSettings.Current.CancelHours} ч. Свяжитесь с инструктором или администратором.";
        return null;
    }

    private static bool CanMark(LessonItem l)
    {
        var u = Session.User;
        if (u == null || l.Status != LessonStatus.Planned || l.Start > DateTime.Now) return false;
        return u.Role == Role.Admin || (u.Role == Role.Instructor && l.InstructorId == u.InstructorId);
    }

    public static bool CanMarkDone(LessonItem l) => l.IsSession ? TheoryService.CanMarkDone(l) : CanMark(l);
    public static bool CanMarkMissed(LessonItem l) => !l.IsSession && CanMark(l);   // «пропущено» относится к вождению

    // ---------- норма часов вождения ----------
    /// <summary>Считаются проведённые и запланированные занятия по вождению. Отменённые, пропущенные и дополнительные не считаются.</summary>
    public static DrivingQuota GetQuota(AppDbContext db, int studentId, int? ignoreLessonId = null)
    {
        var st = db.Students.Include(s => s.Group).ThenInclude(g => g.Category).First(s => s.Id == studentId);
        int ignore = ignoreLessonId ?? -1;
        int used = db.Lessons
            .Where(l => l.StudentId == studentId && l.Type == LessonType.Driving && !l.IsExtra && l.Id != ignore
                        && (l.Status == LessonStatus.Planned || l.Status == LessonStatus.Done))
            .Select(l => l.DurationMin).ToList().Sum();
        return new DrivingQuota(st.Group.Category.DrivingHours * 60, used);
    }

    public static DrivingQuota GetQuota(int studentId, int? ignoreLessonId = null)
    {
        using var db = new AppDbContext();
        return GetQuota(db, studentId, ignoreLessonId);
    }

    /// <summary>Курсанту нельзя записываться на вождение, пока не проведена нужная доля теории. Возвращает причину или null.</summary>
    public static string? DrivingGateMessage(AppDbContext db, int studentId)
    {
        int percent = AppSettings.Current.DrivingAfterTheoryPercent;
        if (percent <= 0) return null;
        var p = ProgressService.Evaluate(db, studentId);
        double need = Math.Ceiling(p.TheoryRequired * percent / 100.0 * 2) / 2;   // округляем до получаса вверх
        if (p.TheoryDone >= need) return null;
        return $"Запись на вождение откроется после {need:0.#} ч теории: сейчас проведено {p.TheoryDone:0.#} из {p.TheoryRequired} ч";
    }

    public static string? DrivingGateMessage(int studentId)
    {
        using var db = new AppDbContext();
        return DrivingGateMessage(db, studentId);
    }

    private static string QuotaMessage(DrivingQuota q)
        => $"Программа вождения: проведено и запланировано {Hours(q.UsedMin)} из {Hours(q.RequiredMin)} ч, осталось {Hours(q.RemainingMin)} ч. "
           + (q.RemainingMin < MinDuration
               ? "Дополнительные занятия оформляет администратор."
               : "Выберите меньшую длительность.");

    // ---------- конфликты ----------
    private static List<Lesson> LoadDay(AppDbContext db, DateTime date, int studentId, int? instructorId, int? vehicleId, int? ignoreId)
    {
        var from = date.Date;
        var to = from.AddDays(1);
        int ignore = ignoreId ?? -1;
        return db.Lessons.Where(l => l.StartTime >= from && l.StartTime < to
                                     && l.Status != LessonStatus.Cancelled && l.Id != ignore
                                     && (l.StudentId == studentId
                                         || l.InstructorId == instructorId
                                         || (vehicleId != null && l.VehicleId == vehicleId)))
                         .ToList();
    }

    private static List<string> FindConflicts(IEnumerable<Lesson> day, DateTime start, int dur,
                                              int studentId, int? instructorId, int? vehicleId)
    {
        var errors = new List<string>();
        var end = start.AddMinutes(dur);
        foreach (var l in day)
        {
            var ls = l.StartTime;
            var le = ls.AddMinutes(l.DurationMin);
            if (!(start < le && end > ls)) continue;   // интервалы пересекаются
            var range = $"с {ls:HH:mm} до {le:HH:mm}";
            if (instructorId != null && l.InstructorId == instructorId) errors.Add($"Инструктор занят {range}");
            if (l.StudentId == studentId) errors.Add($"У курсанта уже есть занятие {range}");
            if (vehicleId != null && l.VehicleId == vehicleId) errors.Add($"Автомобиль занят {range}");
        }
        return errors.Distinct().ToList();
    }

    // ---------- свободное время ----------
    public static SlotsResult FreeSlots(int studentId, int instructorId, LessonType type,
                                        DateTime date, int duration, int? ignoreId)
    {
        var slots = new List<TimeSpan>();
        if (duration < MinDuration || duration > MaxDuration)
            return new(slots, $"Длительность: от {MinDuration} до {MaxDuration} минут");
        var now = DateTime.Now;
        if (date.Date < now.Date) return new(slots, "Дата не может быть в прошлом");
        if (date.Date > now.Date.AddDays(MaxDaysAhead))
            return new(slots, $"Записаться можно не дальше чем на {MaxDaysAhead} дней вперёд");

        using var db = new AppDbContext();
        var instr = db.Instructors.Find(instructorId);
        if (instr == null) return new(slots, "Инструктор не найден");
        if (type == LessonType.Driving && instr.Kind != StaffKind.Instructor) return new(slots, "Вождение ведёт только инструктор");
        if (type == LessonType.Theory && instr.Kind != StaffKind.Teacher) return new(slots, "Теорию ведёт только преподаватель");
        int? vehicleId = type == LessonType.Driving ? instr.VehicleId : null;
        if (type == LessonType.Driving && vehicleId == null)
            return new(slots, "У инструктора не закреплён автомобиль");
        if (type == LessonType.Driving)
        {
            var veh = db.Vehicles.Include(v => v.Category).First(v => v.Id == vehicleId);
            var grp = db.Students.Include(s => s.Group).ThenInclude(g => g.Category).First(s => s.Id == studentId).Group;
            if (veh.CategoryId != grp.CategoryId)
                return new(slots, $"Категория автомобиля ({veh.Category.Code}) не совпадает с категорией группы курсанта ({grp.Category.Code})");
        }

        // курсанту: только вождение и только в пределах нормы часов
        if (Session.User?.Role == Role.Student)
        {
            if (type != LessonType.Driving)
                return new(slots, "Курсант записывается только на вождение. Теорию назначает администратор.");
            var gate = DrivingGateMessage(db, studentId);
            if (gate != null) return new(slots, gate);
            var quota = GetQuota(db, studentId, ignoreId);
            if (duration > quota.RemainingMin) return new(slots, QuotaMessage(quota));
        }

        var avail = AvailabilityService.Load(db, instructorId);   // рабочие часы и блокировки инструктора
        var day = LoadDay(db, date, studentId, instructorId, vehicleId, ignoreId);
        var groupId = db.Students.Where(s => s.Id == studentId).Select(s => s.GroupId).First();
        var theory = TheoryService.SessionsOnDay(db, date, groupId);   // у группы в это время теория
        var len = TimeSpan.FromMinutes(duration);
        for (var t = TimeSpan.FromHours(OpenHour); t + len <= TimeSpan.FromHours(CloseHour); t += TimeSpan.FromMinutes(StepMin))
        {
            var start = date.Date + t;
            if (start <= now) continue;
            if (avail.WhyNot(start, start.AddMinutes(duration)) != null) continue;   // выходной, вне графика или блокировка
            bool theoryBusy = theory.Any(s => start < s.StartTime.AddMinutes(s.DurationMin) && start.AddMinutes(duration) > s.StartTime);
            if (!theoryBusy && FindConflicts(day, start, duration, studentId, instructorId, vehicleId).Count == 0)
                slots.Add(t);
        }
        return new(slots, null);
    }

    // ---------- проверка черновика ----------
    private static List<string> ValidateDraft(AppDbContext db, LessonDraft d, int? ignoreId, out int? vehicleId)
    {
        var e = new List<string>();
        vehicleId = null;
        var now = DateTime.Now;
        var end = d.Start.AddMinutes(d.DurationMin);

        if (d.DurationMin < MinDuration || d.DurationMin > MaxDuration)
            e.Add($"Длительность: от {MinDuration} до {MaxDuration} минут");
        if (d.Start <= now) e.Add("Время занятия уже прошло: выберите будущее время");
        if (d.Start > now.AddDays(MaxDaysAhead)) e.Add($"Записаться можно не дальше чем на {MaxDaysAhead} дней вперёд");
        if (d.Start.Hour < OpenHour || end.Date != d.Start.Date || end > d.Start.Date.AddHours(CloseHour))
            e.Add($"Занятия проходят с {OpenHour}:00 до {CloseHour}:00");

        var student = db.Students.Find(d.StudentId);
        var instr = db.Instructors.Find(d.InstructorId);
        if (student == null) e.Add("Курсант не найден");
        if (instr == null) e.Add("Инструктор не найден");
        if (student == null || instr == null) return e;

        if (d.Type == LessonType.Driving && instr.Kind != StaffKind.Instructor) e.Add("Вождение ведёт только инструктор");
        if (d.Type == LessonType.Theory && instr.Kind != StaffKind.Teacher) e.Add("Теорию ведёт только преподаватель");

        // рабочий график и блокировки: курсанту причина не раскрывается
        var why = AvailabilityService.Load(db, d.InstructorId).WhyNot(d.Start, end);
        if (why != null)
            e.Add(Session.User?.Role == Role.Student ? "Инструктор в это время недоступен" : $"Сотрудник недоступен: {why}");

        if (d.Type == LessonType.Driving)
        {
            if (instr.VehicleId == null) e.Add("У инструктора не закреплён автомобиль");
            else
            {
                vehicleId = instr.VehicleId;
                // категория автомобиля должна совпадать с категорией группы курсанта
                var veh = db.Vehicles.Include(v => v.Category).First(v => v.Id == instr.VehicleId);
                var grp = db.Groups.Include(g => g.Category).First(g => g.Id == student.GroupId);
                if (veh.CategoryId != grp.CategoryId)
                    e.Add($"Категория автомобиля ({veh.Category.Code}) не совпадает с категорией группы курсанта ({grp.Category.Code})");
            }
        }
        if (e.Count == 0)
            e.AddRange(FindConflicts(LoadDay(db, d.Start, d.StudentId, d.InstructorId, vehicleId, ignoreId),
                                     d.Start, d.DurationMin, d.StudentId, d.InstructorId, vehicleId));

        // у группы курсанта в это время не должно быть теории
        if (e.Count == 0)
            foreach (var s in TheoryService.SessionsOnDay(db, d.Start, student.GroupId))
            {
                var se = s.StartTime.AddMinutes(s.DurationMin);
                if (d.Start < se && end > s.StartTime)
                    e.Add($"У группы в это время теория «{s.Topic}» ({s.StartTime:HH:mm}–{se:HH:mm})");
            }
        return e;
    }

    private static SaveResult Commit(AppDbContext db)
    {
        try { db.SaveChanges(); return SaveResult.Success(); }
        catch (DbUpdateException ex)
        {
            AppPaths.Log(ex);
            return SaveResult.Fail("Не удалось сохранить занятие: данные нарушают ограничения базы.");
        }
    }

    private static void Log(string action, string details)
        => AuditService.Write(Session.User?.Id, action, "Lesson", details);

    // ---------- запись ----------
    public static SaveResult Create(LessonDraft d)
    {
        var u = Session.User;
        if (u == null || u.Role == Role.Instructor) return NoRights;

        using var db = new AppDbContext();
        var student = db.Students.Find(d.StudentId);
        if (u.Role == Role.Student)
        {
            if (u.StudentId != d.StudentId) return NoRights;
            if (student?.InstructorId != d.InstructorId)
                return SaveResult.Fail("Записаться можно только к закреплённому за вами инструктором");
            if (d.Type != LessonType.Driving)
                return SaveResult.Fail("Курсант записывается только на вождение. Теорию назначает администратор.");
            var gate = DrivingGateMessage(db, d.StudentId);
            if (gate != null) return SaveResult.Fail(gate);
        }

        var errors = ValidateDraft(db, d, null, out var vehicleId);

        // лимит часов вождения: курсанту нельзя сверх нормы, администратор оформляет дополнительное занятие
        bool extra = false;
        if (errors.Count == 0 && d.Type == LessonType.Driving)
        {
            var quota = GetQuota(db, d.StudentId);
            if (d.DurationMin > quota.RemainingMin)
            {
                if (u.Role == Role.Student) errors.Add(QuotaMessage(quota));
                else extra = true;
            }
        }
        if (errors.Count > 0) return new(errors);

        db.Lessons.Add(new Lesson
        {
            StudentId = d.StudentId,
            InstructorId = d.InstructorId,
            VehicleId = vehicleId,
            Type = d.Type,
            StartTime = d.Start,
            DurationMin = d.DurationMin,
            Status = LessonStatus.Planned,
            IsExtra = extra
        });
        var r = Commit(db);
        if (r.Ok) Log("Create", $"Занятие {d.Start:dd.MM.yyyy HH:mm}{(extra ? " (дополнительное)" : "")}: {student!.FullName}");
        return r;
    }

    // ---------- перенос / изменение (админ) ----------
    public static SaveResult Update(int id, LessonDraft d)
    {
        if (!Session.IsAdmin) return NoRights;
        using var db = new AppDbContext();
        var lesson = db.Lessons.Find(id);
        if (lesson == null) return Gone;
        if (lesson.Status != LessonStatus.Planned)
            return SaveResult.Fail("Изменить можно только запланированное занятие");

        var errors = ValidateDraft(db, d, id, out var vehicleId);
        if (errors.Count > 0) return new(errors);

        lesson.StudentId = d.StudentId;
        lesson.InstructorId = d.InstructorId;
        lesson.VehicleId = vehicleId;
        lesson.Type = d.Type;
        lesson.StartTime = d.Start;
        lesson.DurationMin = d.DurationMin;
        var r = Commit(db);
        if (r.Ok) Log("Update", $"Занятие №{id} перенесено на {d.Start:dd.MM.yyyy HH:mm}");
        return r;
    }

    // ---------- отмена ----------
    public static SaveResult Cancel(int id)
    {
        var u = Session.User;
        if (u == null) return NoRights;
        using var db = new AppDbContext();
        var lesson = db.Lessons.Find(id);
        if (lesson == null) return Gone;
        if (lesson.Status != LessonStatus.Planned)
            return SaveResult.Fail("Отменить можно только запланированное занятие");

        switch (u.Role)
        {
            case Role.Instructor when lesson.InstructorId != u.InstructorId:
            case Role.Student when lesson.StudentId != u.StudentId:
                return NoRights;
            case Role.Student:
                int n = AppSettings.Current.CancelHours;
                if ((lesson.StartTime - DateTime.Now).TotalHours < n)
                    return SaveResult.Fail($"Отменить занятие можно не позднее чем за {n} ч до начала. " +
                                           "Свяжитесь с инструктором или администратором.");
                break;
        }

        lesson.Status = LessonStatus.Cancelled;
        var r = Commit(db);
        if (r.Ok) Log("Cancel", $"Занятие №{id} {lesson.StartTime:dd.MM.yyyy HH:mm} отменено");
        return r;
    }

    // ---------- «проведено» и «пропущено» ----------
    private static SaveResult Mark(int id, LessonStatus status, string? comment)
    {
        var u = Session.User;
        if (u == null || u.Role == Role.Student) return NoRights;
        using var db = new AppDbContext();
        var lesson = db.Lessons.Find(id);
        if (lesson == null) return Gone;
        if (u.Role == Role.Instructor && lesson.InstructorId != u.InstructorId) return NoRights;
        if (lesson.Status != LessonStatus.Planned)
            return SaveResult.Fail("Отметить можно только запланированное занятие");
        if (lesson.StartTime > DateTime.Now)
            return SaveResult.Fail("Занятие ещё не началось, отметить его нельзя");

        comment = comment?.Trim();
        if (comment is { Length: > 200 }) return SaveResult.Fail("Комментарий: не более 200 символов");

        lesson.Status = status;
        lesson.Comment = string.IsNullOrEmpty(comment) ? null : comment;
        var r = Commit(db);
        if (r.Ok) Log(status == LessonStatus.Done ? "Done" : "Missed", $"Занятие №{id} {(status == LessonStatus.Done ? "проведено" : "пропущено")}");
        return r;
    }

    public static SaveResult MarkDone(int id, string? comment) => Mark(id, LessonStatus.Done, comment);
    public static SaveResult MarkMissed(int id, string? comment) => Mark(id, LessonStatus.Missed, comment);
}
