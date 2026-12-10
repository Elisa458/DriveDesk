using DriveDesk.Data;
using DriveDesk.Infrastructure;
using DriveDesk.Services;
using DriveDesk.Validation;
using DriveDesk.Views;
using Microsoft.EntityFrameworkCore;

namespace DriveDesk.ViewModels;

public interface IRow
{
    int Id { get; }
    string Title { get; }
}

/// <summary>Дополнительная кнопка над выбранной строкой (например, «Сбросить пароль»).</summary>
public record RowAction(string Title, Func<IRow, SaveResult> Run, Func<IRow, string>? Confirm = null, bool Danger = false);

/// <summary>Колонка таблицы: заголовок, свойство строки, вес ширины, формат.</summary>
public record Col(string Header, string Path, double Width = 1, string? Format = null, bool Badge = false);

/// <summary>Описание справочника: колонки, форма, сохранение и удаление.</summary>
public abstract class DirectoryDef
{
    public abstract string ItemName { get; }      // «курсанта» (для «Удалить курсанта …»)
    public abstract string NewTitle { get; }
    public abstract string EditTitle { get; }
    public abstract IReadOnlyList<Col> Columns { get; }
    public abstract IReadOnlyList<IRow> Load();
    public abstract List<FormField> BuildForm(int? id);
    public abstract SaveResult Save(int? id, FormValues v);
    public abstract SaveResult Delete(int id);
    public virtual bool CanEdit => Session.IsAdmin;
    public virtual bool AllowAdd => true;
    public virtual bool AllowEdit => true;
    public virtual bool AllowDelete => true;
    public virtual bool ShowFilters => true;   // фильтры и счётчик (не нужны, когда в таблице одна строка)

    /// <summary>Подпись кнопки «Открыть …» и экран, который она открывает (null: подробного экрана нет).</summary>
    public virtual string? DetailsButton => null;
    public virtual Crumb? Details(IRow row) => null;
    public virtual IReadOnlyList<RowAction> Actions => Array.Empty<RowAction>();

    /// <summary>Свойство строки для выпадающего фильтра (null: фильтра нет).</summary>
    public virtual string? FilterPath => null;
    public virtual string FilterAll => "Все";

    protected static List<Option> Opts<T>(IEnumerable<T> items, Func<T, int> id, Func<T, string> title)
        => items.Select(x => new Option(id(x).ToString(), title(x))).ToList();

    protected static string D(DateTime? d) => d?.ToString("dd.MM.yyyy") ?? "";
    protected static string Today => DateTime.Today.ToString("dd.MM.yyyy");
}

// ============================ КУРСАНТЫ ============================
public class StudentItem : IRow
{
    public int Id { get; init; }
    public string Title { get; init; } = "";
    public string Phone { get; init; } = "";
    public DateTime BirthDate { get; init; }
    public string Group { get; init; } = "";
    public string Instructor { get; init; } = "";
    public DateTime MedicalUntil { get; init; }
}

public class StudentsDef : DirectoryDef
{
    public override bool ShowFilters => Session.User?.Role != Role.Student;
    public override string? DetailsButton => "Открыть карточку";
    public override Crumb? Details(IRow row)
        => new Crumb(TextHelper.ShortName(row.Title), () => new StudentCardPage(row.Id));
    public override string? FilterPath => "Group";
    public override string FilterAll => "Все группы";
    public override string ItemName => "курсанта";
    public override string NewTitle => "Новый курсант";
    public override string EditTitle => "Редактирование курсанта";

    public override IReadOnlyList<Col> Columns { get; } = new List<Col>
    {
        new("ФИО", "Title", 2.2),
        new("Телефон", "Phone", 1.3),
        new("Дата рождения", "BirthDate", 1.1, "dd.MM.yyyy"),
        new("Группа", "Group", 0.9),
        new("Инструктор", "Instructor", 2),
        new("Медсправка до", "MedicalUntil", 1.1, "dd.MM.yyyy"),
    };

    public override IReadOnlyList<IRow> Load()
    {
        var u = Session.User!;
        using var db = new AppDbContext();
        IQueryable<Student> q = db.Students;
        // Курсант видит только себя, инструктор только своих курсантов, админ всех
        if (u.Role == Role.Student) { var id = u.StudentId; q = q.Where(s => s.Id == id); }
        else if (u.Role == Role.Instructor) { var id = u.InstructorId; q = q.Where(s => s.InstructorId == id); }

        return q.OrderBy(s => s.FullName)
            .Select(s => new
            {
                s.Id, s.FullName, s.Phone, s.BirthDate, s.MedicalValidUntil,
                Group = s.Group.Name,
                Instructor = s.Instructor != null ? s.Instructor.FullName : "—"
            })
            .ToList()
            .Select(x => (IRow)new StudentItem
            {
                Id = x.Id, Title = x.FullName, Phone = x.Phone, BirthDate = x.BirthDate,
                Group = x.Group, Instructor = x.Instructor, MedicalUntil = x.MedicalValidUntil
            }).ToList();
    }

    public override List<FormField> BuildForm(int? id)
    {
        using var db = new AppDbContext();
        var s = id == null ? null : db.Students.Find(id.Value);
        var groups = Opts(db.Groups.OrderBy(g => g.Name).ToList(), g => g.Id, g => g.Name);
        var instr = new List<Option> { new("", "— не назначен —") };
        // в списке только инструкторы по вождению, с категорией: сразу видно, кто подходит
        instr.AddRange(Opts(
            db.Instructors.Include(i => i.Vehicle).ThenInclude(v => v!.Category)
              .Where(i => i.Kind == StaffKind.Instructor).OrderBy(i => i.FullName).ToList(),
            i => i.Id,
            i => i.Vehicle != null ? $"{i.FullName} · кат. {i.Vehicle.Category.Code}" : $"{i.FullName} · без автомобиля"));
        int minAge = AppSettings.Current.MinStudentAge;

        var fields = new List<FormField>
        {
            new("FullName", "ФИО", FieldKind.Name, s?.FullName ?? "", Rules.FullName),
            new("Phone", "Телефон", FieldKind.Phone,
                s != null ? (Rules.NormalizePhone(s.Phone) is { } n ? Rules.FormatPhone(n) : s.Phone) : "",
                Rules.Phone, hint: "+375 (29) 123-45-67"),
            new("BirthDate", "Дата рождения", FieldKind.Date, D(s?.BirthDate), v => Rules.BirthDate(v, minAge), hint: "дд.мм.гггг"),
            new("GroupId", "Группа", FieldKind.Combo, s?.GroupId.ToString() ?? groups.FirstOrDefault()?.Key ?? "",
                Rules.Selected, options: groups),
            new("InstructorId", "Инструктор", FieldKind.Combo, s?.InstructorId?.ToString() ?? "", null, options: instr),
            new("EnrollDate", "Дата зачисления", FieldKind.Date, s != null ? D(s.EnrollDate) : Today, Rules.Date, hint: "дд.мм.гггг"),
            new("MedicalUntil", "Медсправка действительна до", FieldKind.Date, D(s?.MedicalValidUntil), Rules.Date, hint: "дд.мм.гггг"),
        };
        if (id == null)
            fields.Add(new("CreateAccount", "Создать учётную запись для входа", FieldKind.Check, "1"));
        return fields;
    }

    public override SaveResult Save(int? id, FormValues v) => DirectoryService.SaveStudent(id, v);
    public override SaveResult Delete(int id) => DirectoryService.DeleteStudent(id);
}

// ============================ СОТРУДНИКИ (инструкторы и преподаватели) ============================
public class InstructorItem : IRow
{
    public int Id { get; init; }
    public string Title { get; init; } = "";
    public string Position { get; init; } = "";
    public string Phone { get; init; } = "";
    public string Category { get; init; } = "";
    public string Car { get; init; } = "";
    public int StudentsCount { get; init; }
}

public class InstructorsDef : DirectoryDef
{
    public override string? FilterPath => "Position";
    public override string FilterAll => "Все должности";
    public override string ItemName => "сотрудника";
    public override string? DetailsButton => "График и блокировки";
    public override Crumb? Details(IRow row)
        => new Crumb($"График: {TextHelper.ShortName(row.Title)}", () => new StaffSchedulePage(row.Id));
    public override string NewTitle => "Новый сотрудник";
    public override string EditTitle => "Редактирование сотрудника";

    public override IReadOnlyList<Col> Columns { get; } = new List<Col>
    {
        new("ФИО", "Title", 2.2),
        new("Должность", "Position", 1.4),
        new("Телефон", "Phone", 1.3),
        new("Категория", "Category", 0.9),
        new("Автомобиль", "Car", 2),
        new("Курсантов", "StudentsCount", 0.9),
    };

    public override IReadOnlyList<IRow> Load()
    {
        using var db = new AppDbContext();
        var counts = db.Students.Where(s => s.InstructorId != null)
            .GroupBy(s => s.InstructorId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToList().ToDictionary(x => x.Key!.Value, x => x.Count);

        return db.Instructors.Include(i => i.Vehicle).ThenInclude(v => v!.Category)
            .OrderBy(i => i.Kind).ThenBy(i => i.FullName).ToList()
            .Select(i => (IRow)new InstructorItem
            {
                Id = i.Id,
                Title = i.FullName,
                Position = i.Kind == StaffKind.Teacher ? "Преподаватель" : "Инструктор",
                Phone = i.Phone,
                Category = i.Vehicle?.Category.Code ?? "—",
                Car = i.Vehicle != null ? $"{i.Vehicle.Model} · {i.Vehicle.PlateNumber}" : "—",
                StudentsCount = counts.TryGetValue(i.Id, out var n) ? n : 0
            }).ToList();
    }

    public override List<FormField> BuildForm(int? id)
    {
        using var db = new AppDbContext();
        var ins = id == null ? null : db.Instructors.Find(id.Value);
        var kinds = new List<Option>
        {
            new("Instructor", "Инструктор (вождение)"),
            new("Teacher", "Преподаватель (теория)")
        };
        var cars = new List<Option> { new("", "— не закреплён —") };
        cars.AddRange(Opts(db.Vehicles.Include(v => v.Category).OrderBy(v => v.Category.Code).ThenBy(v => v.Model).ToList(),
            v => v.Id, v => $"{v.Model} · {v.PlateNumber} · кат. {v.Category.Code}"));

        var fields = new List<FormField>
        {
            new("Kind", "Должность", FieldKind.Combo, ins?.Kind.ToString() ?? "Instructor", Rules.Selected, options: kinds),
            new("FullName", "ФИО", FieldKind.Name, ins?.FullName ?? "", Rules.FullName),
            new("Phone", "Телефон", FieldKind.Phone,
                ins != null ? (Rules.NormalizePhone(ins.Phone) is { } n ? Rules.FormatPhone(n) : ins.Phone) : "",
                Rules.Phone, hint: "+375 (29) 123-45-67"),
            new("VehicleId", "Автомобиль (только для инструктора)", FieldKind.Combo, ins?.VehicleId?.ToString() ?? "", null, options: cars),
        };
        if (id == null)
            fields.Add(new("CreateAccount", "Создать учётную запись для входа", FieldKind.Check, "1"));
        return fields;
    }

    public override SaveResult Save(int? id, FormValues v) => DirectoryService.SaveInstructor(id, v);
    public override SaveResult Delete(int id) => DirectoryService.DeleteInstructor(id);
}

// ============================ МАШИНЫ ============================
public class VehicleItem : IRow
{
    public int Id { get; init; }
    public string Title { get; init; } = "";    // модель
    public string Category { get; init; } = "";
    public string Plate { get; init; } = "";
    public string Transmission { get; init; } = "";
    public string Owner { get; init; } = "";
}

public class VehiclesDef : DirectoryDef
{
    public override string? FilterPath => "Category";
    public override string FilterAll => "Все категории";
    public override string ItemName => "автомобиль";
    public override string NewTitle => "Новый автомобиль";
    public override string EditTitle => "Редактирование автомобиля";

    public override IReadOnlyList<Col> Columns { get; } = new List<Col>
    {
        new("Модель", "Title", 2),
        new("Категория", "Category", 1),
        new("Госномер", "Plate", 1.2),
        new("КПП", "Transmission", 0.8),
        new("Инструктор", "Owner", 2),
    };

    public override IReadOnlyList<IRow> Load()
    {
        using var db = new AppDbContext();
        var owners = db.Instructors.Where(i => i.VehicleId != null).ToList()
                       .ToDictionary(i => i.VehicleId!.Value, i => i.FullName);
        return db.Vehicles.Include(v => v.Category)
            .OrderBy(v => v.Category.Code).ThenBy(v => v.Model).ToList()
            .Select(v => (IRow)new VehicleItem
            {
                Id = v.Id,
                Title = v.Model,
                Category = v.Category.Code,
                Plate = v.PlateNumber,
                Transmission = v.Transmission,
                Owner = owners.TryGetValue(v.Id, out var o) ? o : "—"
            }).ToList();
    }

    public override List<FormField> BuildForm(int? id)
    {
        using var db = new AppDbContext();
        var v = id == null ? null : db.Vehicles.Find(id.Value);
        var cats = Opts(db.Categories.OrderBy(c => c.Code).ToList(), c => c.Id, c => c.Code);
        var kpp = new List<Option> { new("МКПП", "МКПП (механика)"), new("АКПП", "АКПП (автомат)") };
        return new List<FormField>
        {
            new("CategoryId", "Категория", FieldKind.Combo, v?.CategoryId.ToString() ?? "", Rules.Selected, options: cats),
            new("Model", "Модель", FieldKind.Text, v?.Model ?? "", Rules.Model),
            new("Plate", "Госномер", FieldKind.Plate, v?.PlateNumber ?? "", Rules.Plate, hint: "1234 AB-7"),
            new("Transmission", "КПП", FieldKind.Combo, v?.Transmission ?? "МКПП", Rules.Selected, options: kpp),
        };
    }

    public override SaveResult Save(int? id, FormValues v) => DirectoryService.SaveVehicle(id, v);
    public override SaveResult Delete(int id) => DirectoryService.DeleteVehicle(id);
}

// ============================ ГРУППЫ ============================
public class GroupItem : IRow
{
    public int Id { get; init; }
    public string Title { get; init; } = "";
    public string Category { get; init; } = "";
    public DateTime StartDate { get; init; }
    public int StudentsCount { get; init; }
}

public class GroupsDef : DirectoryDef
{
    public override string? FilterPath => "Category";
    public override string FilterAll => "Все категории";
    public override string ItemName => "группу";
    public override string NewTitle => "Новая группа";
    public override string EditTitle => "Редактирование группы";

    public override IReadOnlyList<Col> Columns { get; } = new List<Col>
    {
        new("Название", "Title", 1.5),
        new("Категория", "Category", 1),
        new("Начало обучения", "StartDate", 1.3, "dd.MM.yyyy"),
        new("Курсантов", "StudentsCount", 1),
    };

    public override IReadOnlyList<IRow> Load()
    {
        using var db = new AppDbContext();
        return db.Groups.OrderBy(g => g.Name)
            .Select(g => new
            {
                g.Id, g.Name, g.StartDate,
                Category = g.Category.Code,
                Count = db.Students.Count(s => s.GroupId == g.Id)
            })
            .ToList()
            .Select(x => (IRow)new GroupItem
            {
                Id = x.Id, Title = x.Name, Category = x.Category, StartDate = x.StartDate, StudentsCount = x.Count
            }).ToList();
    }

    public override List<FormField> BuildForm(int? id)
    {
        using var db = new AppDbContext();
        var g = id == null ? null : db.Groups.Find(id.Value);
        var cats = Opts(db.Categories.OrderBy(c => c.Code).ToList(), c => c.Id, c => c.Code);
        return new List<FormField>
        {
            new("Name", "Название", FieldKind.Text, g?.Name ?? "", Rules.GroupName, hint: "например B-26-04"),
            new("CategoryId", "Категория", FieldKind.Combo, g?.CategoryId.ToString() ?? cats.FirstOrDefault()?.Key ?? "",
                Rules.Selected, options: cats),
            new("StartDate", "Дата начала обучения", FieldKind.Date, g != null ? D(g.StartDate) : Today, Rules.Date, hint: "дд.мм.гггг"),
        };
    }

    public override SaveResult Save(int? id, FormValues v) => DirectoryService.SaveGroup(id, v);
    public override SaveResult Delete(int id) => DirectoryService.DeleteGroup(id);
}

// ============================ КАТЕГОРИИ ============================
public class CategoryItem : IRow
{
    public int Id { get; init; }
    public string Title { get; init; } = "";    // код
    public int TheoryHours { get; init; }
    public int DrivingHours { get; init; }
    public int GroupsCount { get; init; }
    public decimal Price { get; init; }
}

public class CategoriesDef : DirectoryDef
{
    public override string ItemName => "категорию";
    public override string NewTitle => "Новая категория";
    public override string EditTitle => "Редактирование категории";

    public override IReadOnlyList<Col> Columns { get; } = new List<Col>
    {
        new("Код", "Title", 1),
        new("Часы теории", "TheoryHours", 1),
        new("Часы вождения", "DrivingHours", 1),
        new("Стоимость, BYN", "Price", 1.2, "N2"),
        new("Групп", "GroupsCount", 1),
    };

    public override IReadOnlyList<IRow> Load()
    {
        using var db = new AppDbContext();
        return db.Categories.OrderBy(c => c.Code)
            .Select(c => new
            {
                c.Id, c.Code, c.TheoryHours, c.DrivingHours, c.PriceKop,
                Count = db.Groups.Count(g => g.CategoryId == c.Id)
            })
            .ToList()
            .Select(x => (IRow)new CategoryItem
            {
                Id = x.Id, Title = x.Code, TheoryHours = x.TheoryHours, DrivingHours = x.DrivingHours, GroupsCount = x.Count, Price = x.PriceKop / 100m
            }).ToList();
    }

    public override List<FormField> BuildForm(int? id)
    {
        using var db = new AppDbContext();
        var c = id == null ? null : db.Categories.Find(id.Value);
        return new List<FormField>
        {
            new("Code", "Код категории", FieldKind.Code, c?.Code ?? "", Rules.CategoryCode, hint: "например B"),
            new("TheoryHours", "Часы теории", FieldKind.Int, c?.TheoryHours.ToString() ?? "", s => Rules.IntRange(s, 1, 500)),
            new("DrivingHours", "Часы вождения", FieldKind.Int, c?.DrivingHours.ToString() ?? "", s => Rules.IntRange(s, 1, 500)),
            new("Price", "Стоимость обучения, BYN", FieldKind.Money, c != null ? (c.PriceKop / 100m).ToString("0.00") : "", Rules.Money),
        };
    }

    public override SaveResult Save(int? id, FormValues v) => DirectoryService.SaveCategory(id, v);
    public override SaveResult Delete(int id) => DirectoryService.DeleteCategory(id);
}

// ============================ ЭКЗАМЕНЫ ============================
public class ExamsDef : DirectoryDef
{
    public override string? FilterPath => "Result";
    public override string FilterAll => "Любой результат";
    public override string ItemName => "результат зачёта или экзамена";
    public override string NewTitle => "Результат зачёта или экзамена";
    public override string EditTitle => "Редактирование результата";

    public override IReadOnlyList<Col> Columns { get; } = new List<Col>
    {
        new("Курсант", "Student", 2.2),
        new("Этап", "StageTitle", 1.6),
        new("Попытка", "Attempt", 0.8),
        new("Дата", "Date", 1, "dd.MM.yyyy"),
        new("Баллы", "Score", 0.8),
        new("Результат", "Result", 1, null, true),
    };

    public override IReadOnlyList<IRow> Load() => ExamService.Load();

    public override List<FormField> BuildForm(int? id)
    {
        using var db = new AppDbContext();
        if (id == null)
        {
            var students = Opts(db.Students.OrderBy(s => s.FullName).ToList(), s => s.Id, s => s.FullName);
            var stages = ExamRules.AllStages.Select(st => new Option(st.ToString(), ExamRules.Title(st))).ToList();
            return new List<FormField>
            {
                new("StudentId", "Курсант", FieldKind.Combo, "", Rules.Selected, options: students),
                new("Stage", "Зачёт или экзамен", FieldKind.Combo, "", Rules.Selected, options: stages),
                new("Date", "Дата", FieldKind.Date, Today, Rules.Date, hint: "дд.мм.гггг"),
                new("Score", "Баллы", FieldKind.Int, "", s => Rules.IntRange(s, 0, 100),
                    hint: "теория 0–20, практика 0–100"),
            };
        }

        var ex = db.Exams.Find(id.Value);
        return new List<FormField>
        {
            new("Date", "Дата экзамена", FieldKind.Date, D(ex?.Date), Rules.Date, hint: "дд.мм.гггг"),
            new("Score", "Баллы", FieldKind.Int, ex?.Score.ToString() ?? "", s => Rules.IntRange(s, 0, 100),
                hint: "теория 0–20, практика 0–100"),
        };
    }

    public override SaveResult Save(int? id, FormValues v) => ExamService.Save(id, v);
    public override SaveResult Delete(int id) => ExamService.Delete(id);
}

// ============================ ДОПУСК (только просмотр) ============================
public class AdmissionItem : IRow
{
    public int Id { get; init; }
    public string Title { get; init; } = "";
    public string Group { get; init; } = "";
    public string Theory { get; init; } = "";
    public string Driving { get; init; } = "";
    public DateTime MedicalUntil { get; init; }
    public string NextStage { get; init; } = "";
    public string Status { get; init; } = "";
}

public class AdmissionDef : DirectoryDef
{
    public override string? FilterPath => "NextStage";
    public override string FilterAll => "Все этапы";
    public override string ItemName => "курсанта";
    public override string NewTitle => "";
    public override string EditTitle => "";
    public override bool CanEdit => false;

    public override IReadOnlyList<Col> Columns { get; } = new List<Col>
    {
        new("Курсант", "Title", 2),
        new("Группа", "Group", 0.9),
        new("Теория, ч", "Theory", 0.9),
        new("Вождение, ч", "Driving", 1),
        new("Медсправка до", "MedicalUntil", 1.1, "dd.MM.yyyy"),
        new("Следующий этап", "NextStage", 1.6),
        new("Допуск", "Status", 3.2, null, true),
    };

    public override IReadOnlyList<IRow> Load()
    {
        var u = Session.User!;
        using var db = new AppDbContext();
        IQueryable<Student> q = db.Students;
        if (u.Role == Role.Student) { var id = u.StudentId; q = q.Where(s => s.Id == id); }
        else if (u.Role == Role.Instructor) { var id = u.InstructorId; q = q.Where(s => s.InstructorId == id); }

        var rows = new List<IRow>();
        foreach (var sid in q.OrderBy(s => s.FullName).Select(s => s.Id).ToList())
        {
            var p = ProgressService.Evaluate(db, sid);
            string status;
            if (p.NextStage == null) status = "Все этапы сданы";
            else
            {
                var bad = ProgressService.Checklist(p.NextStage.Value, p, DateTime.Today).Where(c => !c.Ok).ToList();
                status = bad.Count == 0 ? "Допущен" : "Нет допуска: " + string.Join("; ", bad.Select(c => c.Detail));
            }
            rows.Add(new AdmissionItem
            {
                Id = p.StudentId,
                Title = p.FullName,
                Group = p.GroupName,
                Theory = $"{p.TheoryDone:0.#} / {p.TheoryRequired}",
                Driving = $"{p.DrivingDone:0.#} / {p.DrivingRequired}",
                MedicalUntil = p.MedicalUntil,
                NextStage = p.NextStage == null ? "—" : ExamRules.Title(p.NextStage.Value),
                Status = status
            });
        }
        return rows;
    }

    public override List<FormField> BuildForm(int? id) => new();
    public override SaveResult Save(int? id, FormValues v) => SaveResult.Fail("Только просмотр");
    public override SaveResult Delete(int id) => SaveResult.Fail("Только просмотр");
}
