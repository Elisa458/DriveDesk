using DriveDesk.Data;
using DriveDesk.Infrastructure;
using DriveDesk.Services;
using DriveDesk.Validation;

namespace DriveDesk.ViewModels;

public interface IRow
{
    int Id { get; }
    string Title { get; }
}

/// <summary>Колонка таблицы: заголовок, свойство строки, вес ширины, формат.</summary>
public record Col(string Header, string Path, double Width = 1, string? Format = null);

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
        instr.AddRange(Opts(db.Instructors.OrderBy(i => i.FullName).ToList(), i => i.Id, i => i.FullName));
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

// ============================ ИНСТРУКТОРЫ ============================
public class InstructorItem : IRow
{
    public int Id { get; init; }
    public string Title { get; init; } = "";
    public string Phone { get; init; } = "";
    public string Car { get; init; } = "";
    public int StudentsCount { get; init; }
}

public class InstructorsDef : DirectoryDef
{
    public override string ItemName => "инструктора";
    public override string NewTitle => "Новый инструктор";
    public override string EditTitle => "Редактирование инструктора";

    public override IReadOnlyList<Col> Columns { get; } = new List<Col>
    {
        new("ФИО", "Title", 2.2),
        new("Телефон", "Phone", 1.3),
        new("Автомобиль", "Car", 2),
        new("Курсантов", "StudentsCount", 0.8),
    };

    public override IReadOnlyList<IRow> Load()
    {
        using var db = new AppDbContext();
        return db.Instructors.OrderBy(i => i.FullName)
            .Select(i => new
            {
                i.Id, i.FullName, i.Phone,
                Car = i.Vehicle != null ? i.Vehicle.Model + " · " + i.Vehicle.PlateNumber : "—",
                Count = db.Students.Count(s => s.InstructorId == i.Id)
            })
            .ToList()
            .Select(x => (IRow)new InstructorItem
            {
                Id = x.Id, Title = x.FullName, Phone = x.Phone, Car = x.Car, StudentsCount = x.Count
            }).ToList();
    }

    public override List<FormField> BuildForm(int? id)
    {
        using var db = new AppDbContext();
        var ins = id == null ? null : db.Instructors.Find(id.Value);
        var cars = new List<Option> { new("", "— не закреплён —") };
        cars.AddRange(Opts(db.Vehicles.OrderBy(v => v.Model).ToList(), v => v.Id, v => $"{v.Model} · {v.PlateNumber}"));

        var fields = new List<FormField>
        {
            new("FullName", "ФИО", FieldKind.Name, ins?.FullName ?? "", Rules.FullName),
            new("Phone", "Телефон", FieldKind.Phone,
                ins != null ? (Rules.NormalizePhone(ins.Phone) is { } n ? Rules.FormatPhone(n) : ins.Phone) : "",
                Rules.Phone, hint: "+375 (29) 123-45-67"),
            new("VehicleId", "Автомобиль", FieldKind.Combo, ins?.VehicleId?.ToString() ?? "", null, options: cars),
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
    public string Plate { get; init; } = "";
    public string Transmission { get; init; } = "";
    public string Owner { get; init; } = "";
}

public class VehiclesDef : DirectoryDef
{
    public override string ItemName => "автомобиль";
    public override string NewTitle => "Новый автомобиль";
    public override string EditTitle => "Редактирование автомобиля";

    public override IReadOnlyList<Col> Columns { get; } = new List<Col>
    {
        new("Модель", "Title", 2),
        new("Госномер", "Plate", 1.2),
        new("КПП", "Transmission", 0.8),
        new("Инструктор", "Owner", 2),
    };

    public override IReadOnlyList<IRow> Load()
    {
        using var db = new AppDbContext();
        return db.Vehicles.OrderBy(v => v.Model)
            .Select(v => new
            {
                v.Id, v.Model, v.PlateNumber, v.Transmission,
                Owner = db.Instructors.Where(i => i.VehicleId == v.Id).Select(i => i.FullName).FirstOrDefault()
            })
            .ToList()
            .Select(x => (IRow)new VehicleItem
            {
                Id = x.Id, Title = x.Model, Plate = x.PlateNumber, Transmission = x.Transmission, Owner = x.Owner ?? "—"
            }).ToList();
    }

    public override List<FormField> BuildForm(int? id)
    {
        using var db = new AppDbContext();
        var v = id == null ? null : db.Vehicles.Find(id.Value);
        var kpp = new List<Option> { new("МКПП", "МКПП (механика)"), new("АКПП", "АКПП (автомат)") };
        return new List<FormField>
        {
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
        new("Групп", "GroupsCount", 1),
    };

    public override IReadOnlyList<IRow> Load()
    {
        using var db = new AppDbContext();
        return db.Categories.OrderBy(c => c.Code)
            .Select(c => new
            {
                c.Id, c.Code, c.TheoryHours, c.DrivingHours,
                Count = db.Groups.Count(g => g.CategoryId == c.Id)
            })
            .ToList()
            .Select(x => (IRow)new CategoryItem
            {
                Id = x.Id, Title = x.Code, TheoryHours = x.TheoryHours, DrivingHours = x.DrivingHours, GroupsCount = x.Count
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
        };
    }

    public override SaveResult Save(int? id, FormValues v) => DirectoryService.SaveCategory(id, v);
    public override SaveResult Delete(int id) => DirectoryService.DeleteCategory(id);
}
