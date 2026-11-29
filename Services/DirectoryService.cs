using DriveDesk.Data;
using DriveDesk.Infrastructure;
using DriveDesk.Validation;
using Microsoft.EntityFrameworkCore;

namespace DriveDesk.Services;

/// <summary>Значения полей формы по ключам.</summary>
public class FormValues
{
    private readonly Dictionary<string, string> _d = new();
    public string this[string key]
    {
        get => _d.TryGetValue(key, out var v) ? v : "";
        set => _d[key] = value;
    }
    public bool Bool(string key) => this[key] == "1";
}

public record SaveResult(List<string> Errors, string? Info = null)
{
    public bool Ok => Errors.Count == 0;
    public static SaveResult Success(string? info = null) => new(new List<string>(), info);
    public static SaveResult Fail(params string[] errors) => new(errors.ToList());
}

/// <summary>
/// Бизнес-логика справочников. Второй уровень проверок: те же правила, что в формах,
/// плюс контекстные (уникальность, связи). Права проверяются здесь, а не только скрытием кнопок.
/// </summary>
public static class DirectoryService
{
    private static SaveResult NoRights => SaveResult.Fail("Недостаточно прав для этого действия");
    private static SaveResult Gone => SaveResult.Fail("Запись не найдена: возможно, её уже удалили");

    private static void Check(List<string> e, string label, string? err)
    {
        if (err != null) e.Add($"{label}: {err}");
    }

    private static int? OptInt(string s) => int.TryParse(s, out var n) ? n : null;

    /// <summary>Инструктор по вождению должен вести категорию группы курсанта (категория берётся из его автомобиля).</summary>
    private static string? InstructorFits(AppDbContext db, int instructorId, int groupId)
    {
        var ins = db.Instructors.Include(i => i.Vehicle).ThenInclude(v => v!.Category)
                    .FirstOrDefault(i => i.Id == instructorId);
        var grp = db.Groups.Include(g => g.Category).FirstOrDefault(g => g.Id == groupId);
        if (ins == null || grp == null) return null;
        if (ins.Kind != StaffKind.Instructor) return "Преподаватель теории не может быть инструктором по вождению";
        if (ins.Vehicle == null) return $"У инструктора {ins.FullName} не закреплён автомобиль: категория неизвестна";
        if (ins.Vehicle.CategoryId != grp.CategoryId)
            return $"Инструктор {ins.FullName} ведёт категорию {ins.Vehicle.Category.Code}, а группа {grp.Name} учится на категорию {grp.Category.Code}";
        return null;
    }
    private static string Clean(string s) => string.Join(' ', s.Split(' ', StringSplitOptions.RemoveEmptyEntries));
    private static void Log(string action, string entity, string details)
        => AuditService.Write(Session.User?.Id, action, entity, details);

    /// <summary>Последний рубеж: ограничения БД (UNIQUE, CHECK, FK).</summary>
    private static SaveResult Commit(AppDbContext db)
    {
        try
        {
            db.SaveChanges();
            return SaveResult.Success();
        }
        catch (DbUpdateException ex)
        {
            AppPaths.Log(ex);
            return SaveResult.Fail("Не удалось сохранить: данные нарушают ограничения базы (возможно, такая запись уже существует).");
        }
    }

    private static string Credentials(string what, string login, string password)
        => $"{what} добавлен(а).\n\nЛогин: {login}\nВременный пароль: {password}\n\n" +
           "Пароль показывается один раз: запишите его и передайте владельцу. При первом входе потребуется задать свой пароль.";

    // ===================== КУРСАНТЫ =====================
    public static SaveResult SaveStudent(int? id, FormValues v)
    {
        if (!Session.IsAdmin) return NoRights;
        var e = new List<string>();
        Check(e, "ФИО", Rules.FullName(v["FullName"]));
        Check(e, "Телефон", Rules.Phone(v["Phone"]));
        Check(e, "Дата рождения", Rules.BirthDate(v["BirthDate"], AppSettings.Current.MinStudentAge));
        Check(e, "Дата зачисления", Rules.Date(v["EnrollDate"]));
        Check(e, "Медсправка до", Rules.Date(v["MedicalUntil"]));
        if (!int.TryParse(v["GroupId"], out var groupId)) e.Add("Группа: выберите группу");
        if (e.Count > 0) return new(e);

        var fullName = Clean(v["FullName"]);
        var phone = Rules.NormalizePhone(v["Phone"])!;
        var birth = Rules.ParseDate(v["BirthDate"])!.Value;
        var enroll = Rules.ParseDate(v["EnrollDate"])!.Value;
        var medical = Rules.ParseDate(v["MedicalUntil"])!.Value;
        int? instructorId = OptInt(v["InstructorId"]);
        int self = id ?? 0;

        using var db = new AppDbContext();
        if (enroll < birth) e.Add("Дата зачисления не может быть раньше даты рождения");
        if (!db.Groups.Any(g => g.Id == groupId)) e.Add("Выбранная группа не найдена");
        if (instructorId != null && !db.Instructors.Any(i => i.Id == instructorId)) e.Add("Выбранный инструктор не найден");
        if (instructorId != null && e.Count == 0)
        {
            var fit = InstructorFits(db, instructorId.Value, groupId);
            if (fit != null) e.Add(fit);
        }
        if (db.Students.Any(s => s.Phone == phone && s.Id != self)) e.Add("Курсант с таким телефоном уже существует");
        if (e.Count > 0) return new(e);

        Student? student;
        if (id == null) { student = new Student(); db.Students.Add(student); }
        else
        {
            student = db.Students.Find(id.Value);
            if (student == null) return Gone;
        }
        student.FullName = fullName;
        student.Phone = phone;
        student.BirthDate = birth;
        student.EnrollDate = enroll;
        student.MedicalValidUntil = medical;
        student.GroupId = groupId;
        student.InstructorId = instructorId;

        string? info = null;
        if (id == null && v.Bool("CreateAccount"))
        {
            var (login, pwd) = AccountGenerator.AddAccount(db, fullName, Role.Student, student, null);
            info = Credentials("Курсант", login, pwd);
        }

        var r = Commit(db);
        if (!r.Ok) return r;
        Log(id == null ? "Create" : "Update", "Student", $"Курсант: {fullName}");
        return SaveResult.Success(info);
    }

    public static SaveResult DeleteStudent(int id)
    {
        if (!Session.IsAdmin) return NoRights;
        using var db = new AppDbContext();
        var s = db.Students.Find(id);
        if (s == null) return Gone;

        var e = new List<string>();
        int lessons = db.Lessons.Count(l => l.StudentId == id);
        int exams = db.Exams.Count(x => x.StudentId == id);
        if (lessons > 0) e.Add($"У курсанта есть занятия ({lessons}). Сначала нужно удалить или перенести их.");
        if (exams > 0) e.Add($"У курсанта есть записи об экзаменах ({exams}).");
        if (e.Count > 0) return new(e);

        db.Users.RemoveRange(db.Users.Where(u => u.StudentId == id));
        db.Students.Remove(s);
        var r = Commit(db);
        if (r.Ok) Log("Delete", "Student", $"Курсант: {s.FullName}");
        return r;
    }

    // ===================== ИНСТРУКТОРЫ =====================
    public static SaveResult SaveInstructor(int? id, FormValues v)
    {
        if (!Session.IsAdmin) return NoRights;
        var e = new List<string>();
        Check(e, "ФИО", Rules.FullName(v["FullName"]));
        Check(e, "Телефон", Rules.Phone(v["Phone"]));
        if (!Enum.TryParse<StaffKind>(v["Kind"], out var kind)) e.Add("Должность: выберите должность");
        if (e.Count > 0) return new(e);

        var fullName = Clean(v["FullName"]);
        var phone = Rules.NormalizePhone(v["Phone"])!;
        int? vehicleId = OptInt(v["VehicleId"]);
        int self = id ?? 0;

        using var db = new AppDbContext();
        if (db.Instructors.Any(i => i.Phone == phone && i.Id != self)) e.Add("Инструктор с таким телефоном уже существует");
        if (vehicleId != null)
        {
            if (!db.Vehicles.Any(x => x.Id == vehicleId)) e.Add("Выбранный автомобиль не найден");
            var other = db.Instructors.Where(i => i.VehicleId == vehicleId && i.Id != self)
                                      .Select(i => i.FullName).FirstOrDefault();
            if (other != null) e.Add($"Автомобиль уже закреплён за инструктором {other}");
        }
        if (kind == StaffKind.Teacher && vehicleId != null) e.Add("Преподавателю теории автомобиль не закрепляется");

        // смена должности или автомобиля не должна ломать связи с курсантами и занятиями
        if (id != null && e.Count == 0)
        {
            var assigned = db.Students.Include(s => s.Group).Where(s => s.InstructorId == id).ToList();
            var old = db.Instructors.AsNoTracking().First(i => i.Id == id);
            if (kind == StaffKind.Teacher && assigned.Count > 0)
                e.Add($"Нельзя сделать преподавателем: за сотрудником закреплены курсанты ({assigned.Count}). Сначала переназначьте их.");
            else if (kind == StaffKind.Instructor)
            {
                if (db.TheorySessions.Any(s => s.TeacherId == id))
                    e.Add("Нельзя сделать инструктором: у сотрудника есть занятия теории");
                if (vehicleId == null && assigned.Count > 0)
                    e.Add("Нельзя снять автомобиль: за инструктором закреплены курсанты");
                if (vehicleId != null)
                {
                    int newCategory = db.Vehicles.Find(vehicleId.Value)!.CategoryId;
                    int bad = assigned.Count(s => s.Group.CategoryId != newCategory);
                    if (bad > 0) e.Add($"Категория этого автомобиля не совпадает с категорией у {bad} курсантов инструктора. Сначала переназначьте их.");
                }
                if (old.VehicleId != vehicleId && db.Lessons.Any(l => l.InstructorId == id && l.Type == LessonType.Driving
                        && l.Status == LessonStatus.Planned && l.StartTime >= DateTime.Now))
                    e.Add("Есть запланированные занятия по вождению: сначала перенесите или отмените их, потом меняйте автомобиль");
            }
        }
        if (e.Count > 0) return new(e);

        Instructor? ins;
        if (id == null) { ins = new Instructor(); db.Instructors.Add(ins); }
        else
        {
            ins = db.Instructors.Find(id.Value);
            if (ins == null) return Gone;
        }
        ins.FullName = fullName;
        ins.Phone = phone;
        ins.VehicleId = vehicleId;
        ins.Kind = kind;

        string? info = null;
        if (id == null && v.Bool("CreateAccount"))
        {
            var (login, pwd) = AccountGenerator.AddAccount(db, fullName, Role.Instructor, null, ins);
            info = Credentials(kind == StaffKind.Teacher ? "Преподаватель" : "Инструктор", login, pwd);
        }

        var r = Commit(db);
        if (!r.Ok) return r;
        Log(id == null ? "Create" : "Update", "Instructor", $"Инструктор: {fullName}");
        return SaveResult.Success(info);
    }

    public static SaveResult DeleteInstructor(int id)
    {
        if (!Session.IsAdmin) return NoRights;
        using var db = new AppDbContext();
        var ins = db.Instructors.Find(id);
        if (ins == null) return Gone;

        var e = new List<string>();
        int students = db.Students.Count(s => s.InstructorId == id);
        int lessons = db.Lessons.Count(l => l.InstructorId == id);
        if (students > 0) e.Add($"За инструктором закреплены курсанты ({students}). Переназначьте их.");
        if (lessons > 0) e.Add($"У инструктора есть занятия ({lessons}).");
        int theory = db.TheorySessions.Count(s => s.TeacherId == id);
        if (theory > 0) e.Add($"У преподавателя есть занятия теории ({theory}).");
        if (e.Count > 0) return new(e);

        db.Users.RemoveRange(db.Users.Where(u => u.InstructorId == id));
        db.Instructors.Remove(ins);
        var r = Commit(db);
        if (r.Ok) Log("Delete", "Instructor", $"Инструктор: {ins.FullName}");
        return r;
    }

    // ===================== МАШИНЫ =====================
    public static SaveResult SaveVehicle(int? id, FormValues v)
    {
        if (!Session.IsAdmin) return NoRights;
        var e = new List<string>();
        Check(e, "Модель", Rules.Model(v["Model"]));
        Check(e, "Госномер", Rules.Plate(v["Plate"]));
        if (v["Transmission"] is not ("МКПП" or "АКПП")) e.Add("КПП: выберите МКПП или АКПП");
        if (!int.TryParse(v["CategoryId"], out var categoryId)) e.Add("Категория: выберите категорию");
        if (e.Count > 0) return new(e);

        var model = Clean(v["Model"]);
        var plate = Rules.NormalizePlate(v["Plate"]);
        int self = id ?? 0;

        using var db = new AppDbContext();
        if (db.Vehicles.Any(x => x.PlateNumber == plate && x.Id != self)) e.Add("Автомобиль с таким госномером уже есть");
        if (!db.Categories.Any(c => c.Id == categoryId)) e.Add("Выбранная категория не найдена");
        if (id != null && e.Count == 0)
        {
            var current = db.Vehicles.Find(id.Value);
            if (current != null && current.CategoryId != categoryId)
            {
                var owner = db.Instructors.FirstOrDefault(i => i.VehicleId == id);
                if (owner != null)
                {
                    int kids = db.Students.Count(s => s.InstructorId == owner.Id);
                    if (kids > 0)
                        e.Add($"Нельзя сменить категорию: автомобиль закреплён за инструктором {owner.FullName}, у которого есть курсанты ({kids}).");
                }
                if (db.Lessons.Any(l => l.VehicleId == id && l.Status == LessonStatus.Planned && l.StartTime >= DateTime.Now))
                    e.Add("Нельзя сменить категорию: на этот автомобиль есть запланированные занятия.");
            }
        }
        if (e.Count > 0) return new(e);

        Vehicle? veh;
        if (id == null) { veh = new Vehicle(); db.Vehicles.Add(veh); }
        else
        {
            veh = db.Vehicles.Find(id.Value);
            if (veh == null) return Gone;
        }
        veh.Model = model;
        veh.CategoryId = categoryId;
        veh.PlateNumber = plate;
        veh.Transmission = v["Transmission"];

        var r = Commit(db);
        if (r.Ok) Log(id == null ? "Create" : "Update", "Vehicle", $"Автомобиль: {model} {plate}");
        return r;
    }

    public static SaveResult DeleteVehicle(int id)
    {
        if (!Session.IsAdmin) return NoRights;
        using var db = new AppDbContext();
        var veh = db.Vehicles.Find(id);
        if (veh == null) return Gone;

        var e = new List<string>();
        int owners = db.Instructors.Count(i => i.VehicleId == id);
        int lessons = db.Lessons.Count(l => l.VehicleId == id);
        if (owners > 0) e.Add("Автомобиль закреплён за инструктором. Сначала откройте инструктора и снимите автомобиль.");
        if (lessons > 0) e.Add($"С этим автомобилем есть занятия ({lessons}).");
        if (e.Count > 0) return new(e);

        db.Vehicles.Remove(veh);
        var r = Commit(db);
        if (r.Ok) Log("Delete", "Vehicle", $"Автомобиль: {veh.Model} {veh.PlateNumber}");
        return r;
    }

    // ===================== ГРУППЫ =====================
    public static SaveResult SaveGroup(int? id, FormValues v)
    {
        if (!Session.IsAdmin) return NoRights;
        var e = new List<string>();
        Check(e, "Название", Rules.GroupName(v["Name"]));
        Check(e, "Дата начала", Rules.Date(v["StartDate"]));
        if (!int.TryParse(v["CategoryId"], out var categoryId)) e.Add("Категория: выберите категорию");
        if (e.Count > 0) return new(e);

        var name = v["Name"].Trim();
        var start = Rules.ParseDate(v["StartDate"])!.Value;
        int self = id ?? 0;
        var upper = name.ToUpper();

        using var db = new AppDbContext();
        if (!db.Categories.Any(c => c.Id == categoryId)) e.Add("Выбранная категория не найдена");
        if (db.Groups.Any(g => g.Name.ToUpper() == upper && g.Id != self)) e.Add("Группа с таким названием уже существует");
        if (id != null && e.Count == 0)
        {
            var current = db.Groups.Find(id.Value);
            if (current != null && current.CategoryId != categoryId)
            {
                int bad = db.Students.Include(s => s.Instructor).ThenInclude(i => i!.Vehicle)
                            .Where(s => s.GroupId == id.Value && s.InstructorId != null).ToList()
                            .Count(s => s.Instructor!.Vehicle?.CategoryId != categoryId);
                if (bad > 0)
                    e.Add($"Нельзя сменить категорию: у {bad} курсантов группы закреплены инструкторы другой категории. Сначала переназначьте их.");
            }
        }
        if (e.Count > 0) return new(e);

        StudyGroup? grp;
        if (id == null) { grp = new StudyGroup(); db.Groups.Add(grp); }
        else
        {
            grp = db.Groups.Find(id.Value);
            if (grp == null) return Gone;
        }
        grp.Name = name;
        grp.CategoryId = categoryId;
        grp.StartDate = start;

        var r = Commit(db);
        if (r.Ok) Log(id == null ? "Create" : "Update", "Group", $"Группа: {name}");
        return r;
    }

    public static SaveResult DeleteGroup(int id)
    {
        if (!Session.IsAdmin) return NoRights;
        using var db = new AppDbContext();
        var grp = db.Groups.Find(id);
        if (grp == null) return Gone;

        int students = db.Students.Count(s => s.GroupId == id);
        if (students > 0) return SaveResult.Fail($"В группе есть курсанты ({students}). Переведите их в другую группу.");
        int sessions = db.TheorySessionGroups.Count(x => x.GroupId == id);
        if (sessions > 0) return SaveResult.Fail($"У группы есть занятия теории ({sessions}).");

        db.Groups.Remove(grp);
        var r = Commit(db);
        if (r.Ok) Log("Delete", "Group", $"Группа: {grp.Name}");
        return r;
    }

    // ===================== КАТЕГОРИИ =====================
    public static SaveResult SaveCategory(int? id, FormValues v)
    {
        if (!Session.IsAdmin) return NoRights;
        var e = new List<string>();
        Check(e, "Код", Rules.CategoryCode(v["Code"]));
        Check(e, "Часы теории", Rules.IntRange(v["TheoryHours"], 1, 500));
        Check(e, "Часы вождения", Rules.IntRange(v["DrivingHours"], 1, 500));
        Check(e, "Стоимость", Rules.Money(v["Price"]));
        if (e.Count > 0) return new(e);

        var code = v["Code"].Trim().ToUpperInvariant();
        int self = id ?? 0;

        using var db = new AppDbContext();
        if (db.Categories.Any(c => c.Code == code && c.Id != self)) e.Add("Категория с таким кодом уже существует");
        if (e.Count > 0) return new(e);

        Category? cat;
        if (id == null) { cat = new Category(); db.Categories.Add(cat); }
        else
        {
            cat = db.Categories.Find(id.Value);
            if (cat == null) return Gone;
        }
        cat.Code = code;
        cat.TheoryHours = int.Parse(v["TheoryHours"]);
        cat.DrivingHours = int.Parse(v["DrivingHours"]);
        cat.PriceKop = Rules.ParseKop(v["Price"]);

        var r = Commit(db);
        if (r.Ok) Log(id == null ? "Create" : "Update", "Category", $"Категория: {code}");
        return r;
    }

    public static SaveResult DeleteCategory(int id)
    {
        if (!Session.IsAdmin) return NoRights;
        using var db = new AppDbContext();
        var cat = db.Categories.Find(id);
        if (cat == null) return Gone;

        int groups = db.Groups.Count(g => g.CategoryId == id);
        if (groups > 0) return SaveResult.Fail($"Категория используется в группах ({groups}).");

        db.Categories.Remove(cat);
        var r = Commit(db);
        if (r.Ok) Log("Delete", "Category", $"Категория: {cat.Code}");
        return r;
    }
}
