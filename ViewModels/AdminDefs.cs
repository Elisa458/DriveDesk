using DriveDesk.Data;
using DriveDesk.Infrastructure;
using DriveDesk.Services;
using DriveDesk.Validation;
using Microsoft.EntityFrameworkCore;

namespace DriveDesk.ViewModels;

// ============================ ОПЛАТЫ ============================
public class PaymentItem : IRow
{
    public int Id { get; init; }
    public string Title { get; init; } = "";
    public string Student { get; init; } = "";
    public DateTime Date { get; init; }
    public decimal Amount { get; init; }
    public string Note { get; init; } = "";
}

public class PaymentsDef : DirectoryDef
{
    public override string ItemName => "платёж";
    public override string NewTitle => "Новый платёж";
    public override string EditTitle => "Редактирование платежа";

    public override IReadOnlyList<Col> Columns { get; } = new List<Col>
    {
        new("Дата", "Date", 1, "dd.MM.yyyy"),
        new("Курсант", "Student", 2.4),
        new("Сумма, BYN", "Amount", 1.1, "N2"),
        new("Примечание", "Note", 2.5),
    };

    public override IReadOnlyList<IRow> Load()
    {
        using var db = new AppDbContext();
        return db.Payments.OrderByDescending(p => p.Date)
            .Select(p => new { p.Id, p.Date, p.AmountKop, p.Note, Student = p.Student.FullName })
            .ToList()
            .Select(x => (IRow)new PaymentItem
            {
                Id = x.Id,
                Title = $"{TextHelper.ShortName(x.Student)}, {Rules.FormatBYN(x.AmountKop)} BYN, {x.Date:dd.MM.yyyy}",
                Student = x.Student,
                Date = x.Date,
                Amount = x.AmountKop / 100m,
                Note = x.Note ?? ""
            }).ToList();
    }

    public override List<FormField> BuildForm(int? id)
    {
        using var db = new AppDbContext();
        var p = id == null ? null : db.Payments.Find(id.Value);
        var students = Opts(db.Students.OrderBy(s => s.FullName).ToList(), s => s.Id, s => s.FullName);
        return new List<FormField>
        {
            new("StudentId", "Курсант", FieldKind.Combo, p?.StudentId.ToString() ?? "", Rules.Selected, options: students),
            new("Date", "Дата платежа", FieldKind.Date, p != null ? D(p.Date) : Today, Rules.Date, hint: "дд.мм.гггг"),
            new("Amount", "Сумма, BYN", FieldKind.Money, p != null ? (p.AmountKop / 100m).ToString("0.00") : "", Rules.Money,
                hint: "например 250 или 250,50"),
            new("Note", "Примечание (необязательно)", FieldKind.Text, p?.Note ?? ""),
        };
    }

    public override SaveResult Save(int? id, FormValues v) => PaymentService.Save(id, v);
    public override SaveResult Delete(int id) => PaymentService.Delete(id);
}

// ============================ БАЛАНС КУРСАНТОВ (только просмотр) ============================
public class BalanceItem : IRow
{
    public int Id { get; init; }
    public string Title { get; init; } = "";
    public string Group { get; init; } = "";
    public decimal Price { get; init; }
    public decimal Paid { get; init; }
    public decimal Debt { get; init; }
    public string Status { get; init; } = "";
}

public class BalanceDef : DirectoryDef
{
    public override string ItemName => "курсанта";
    public override string NewTitle => "";
    public override string EditTitle => "";
    public override bool CanEdit => false;
    public override string? FilterPath => "Status";
    public override string FilterAll => "Любой статус";

    public override IReadOnlyList<Col> Columns { get; } = new List<Col>
    {
        new("Курсант", "Title", 2.4),
        new("Группа", "Group", 1),
        new("Стоимость, BYN", "Price", 1.2, "N2"),
        new("Оплачено, BYN", "Paid", 1.2, "N2"),
        new("Долг, BYN", "Debt", 1, "N2"),
        new("Статус", "Status", 1, null, true),
    };

    public override IReadOnlyList<IRow> Load()
    {
        using var db = new AppDbContext();
        var students = db.Students.Include(s => s.Group).ThenInclude(g => g.Category)
                         .OrderBy(s => s.FullName).ToList();
        var paid = db.Payments.GroupBy(p => p.StudentId)
                     .Select(g => new { g.Key, Sum = g.Sum(p => p.AmountKop) })
                     .ToDictionary(x => x.Key, x => x.Sum);

        return students.Select(s =>
        {
            long price = s.Group.Category.PriceKop;
            long p = paid.TryGetValue(s.Id, out var v) ? v : 0;
            long debt = Math.Max(0, price - p);
            return (IRow)new BalanceItem
            {
                Id = s.Id,
                Title = s.FullName,
                Group = s.Group.Name,
                Price = price / 100m,
                Paid = p / 100m,
                Debt = debt / 100m,
                Status = debt == 0 ? "Оплачено" : "Есть долг"
            };
        }).ToList();
    }

    public override List<FormField> BuildForm(int? id) => new();
    public override SaveResult Save(int? id, FormValues v) => SaveResult.Fail("Только просмотр");
    public override SaveResult Delete(int id) => SaveResult.Fail("Только просмотр");
}

// ============================ ПОЛЬЗОВАТЕЛИ ============================
public class UserItem : IRow
{
    public int Id { get; init; }
    public string Title { get; init; } = "";       // логин
    public string Role { get; init; } = "";
    public string Owner { get; init; } = "";
    public string Status { get; init; } = "";
    public string MustChange { get; init; } = "";
}

public class UsersDef : DirectoryDef
{
    public override string ItemName => "учётную запись";
    public override string NewTitle => "Новая учётная запись";
    public override string EditTitle => "";
    public override bool AllowEdit => false;
    public override string? FilterPath => "Role";
    public override string FilterAll => "Все роли";

    public override IReadOnlyList<Col> Columns { get; } = new List<Col>
    {
        new("Логин", "Title", 1.4),
        new("Роль", "Role", 1.1),
        new("Владелец", "Owner", 2.4),
        new("Статус", "Status", 2.2, null, true),
        new("Смена пароля", "MustChange", 1.2),
    };

    public override IReadOnlyList<RowAction> Actions { get; } = new List<RowAction>
    {
        new("Сбросить пароль", r => UserService.ResetPassword(r.Id),
            r => $"Сбросить пароль пользователя «{r.Title}»?\nБудет создан новый временный пароль, старый перестанет работать."),
        new("Заблокировать", r => UserService.SetActive(r.Id, false),
            r => $"Заблокировать учётную запись «{r.Title}»?\nВойти в программу будет нельзя.", Danger: true),
        new("Разблокировать", r => UserService.SetActive(r.Id, true)),
    };

    public override IReadOnlyList<IRow> Load()
    {
        var now = DateTime.Now;
        using var db = new AppDbContext();
        return db.Users.OrderBy(u => u.Login)
            .Select(u => new
            {
                u.Id, u.Login, u.Role, u.IsActive, u.MustChangePassword, u.LockoutUntil,
                Student = u.Student != null ? u.Student.FullName : null,
                Instructor = u.Instructor != null ? u.Instructor.FullName : null
            })
            .ToList()
            .Select(u => (IRow)new UserItem
            {
                Id = u.Id,
                Title = u.Login,
                Role = u.Role switch { Role.Admin => "Администратор", Role.Instructor => "Инструктор", _ => "Курсант" },
                Owner = u.Student ?? u.Instructor ?? "—",
                Status = !u.IsActive ? "Заблокирована"
                       : u.LockoutUntil is { } until && until > now ? $"Вход закрыт до {until:HH:mm} (неверные пароли)"
                       : "Активна",
                MustChange = u.MustChangePassword ? "Требуется" : "—"
            }).ToList();
    }

    public override List<FormField> BuildForm(int? id)
    {
        using var db = new AppDbContext();
        var options = new List<Option>();
        options.AddRange(db.Students.Where(s => !db.Users.Any(u => u.StudentId == s.Id))
            .OrderBy(s => s.FullName).ToList().Select(s => new Option($"S:{s.Id}", $"Курсант: {s.FullName}")));
        options.AddRange(db.Instructors.Where(i => !db.Users.Any(u => u.InstructorId == i.Id))
            .OrderBy(i => i.FullName).ToList().Select(i => new Option($"I:{i.Id}", $"Инструктор: {i.FullName}")));
        return new List<FormField>
        {
            new("Person", "Для кого создать учётную запись", FieldKind.Combo, "", Rules.Selected, options: options)
        };
    }

    public override SaveResult Save(int? id, FormValues v) => UserService.Create(v);
    public override SaveResult Delete(int id) => UserService.Delete(id);
}
