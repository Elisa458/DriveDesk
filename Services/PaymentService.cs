using DriveDesk.Data;
using DriveDesk.Infrastructure;
using DriveDesk.Validation;
using Microsoft.EntityFrameworkCore;

namespace DriveDesk.Services;

/// <summary>Платежи курсантов. Деньги хранятся в копейках, баланс = платежи − стоимость обучения категории.</summary>
public static class PaymentService
{
    private static SaveResult NoRights => SaveResult.Fail("Недостаточно прав для этого действия");
    private static SaveResult Gone => SaveResult.Fail("Запись не найдена: возможно, её уже удалили");

    private static void Check(List<string> e, string label, string? err)
    {
        if (err != null) e.Add($"{label}: {err}");
    }

    public static SaveResult Save(int? id, FormValues v)
    {
        if (!Session.IsAdmin) return NoRights;
        var e = new List<string>();
        if (!int.TryParse(v["StudentId"], out var studentId)) e.Add("Курсант: выберите курсанта");
        Check(e, "Дата", Rules.Date(v["Date"]));
        Check(e, "Сумма", Rules.Money(v["Amount"]));
        var note = v["Note"].Trim();
        if (note.Length > 50) e.Add("Примечание: не более 50 символов");
        if (e.Count > 0) return new(e);

        var date = Rules.ParseDate(v["Date"])!.Value;
        long kop = Rules.ParseKop(v["Amount"]);
        if (date > DateTime.Today) e.Add("Дата платежа не может быть в будущем");

        using var db = new AppDbContext();
        var st = db.Students.Include(s => s.Group).ThenInclude(g => g.Category).FirstOrDefault(s => s.Id == studentId);
        if (st == null) return SaveResult.Fail("Курсант не найден");
        if (date < st.EnrollDate.Date.AddDays(-30)) e.Add("Дата платежа слишком ранняя: больше чем за 30 дней до зачисления");

        int self = id ?? 0;
        long others = db.Payments.Where(p => p.StudentId == studentId && p.Id != self)
                                 .Select(p => p.AmountKop).ToList().Sum();
        long price = st.Group.Category.PriceKop;
        if (price > 0 && others + kop > price)
            e.Add($"Сумма платежей превысит стоимость обучения ({Rules.FormatBYN(price)} BYN) на {Rules.FormatBYN(others + kop - price)} BYN");
        if (e.Count > 0) return new(e);

        Payment? pay;
        if (id == null) { pay = new Payment(); db.Payments.Add(pay); }
        else
        {
            pay = db.Payments.Find(id.Value);
            if (pay == null) return Gone;
        }
        pay.StudentId = studentId;
        pay.Date = date;
        pay.AmountKop = kop;
        pay.Note = note.Length == 0 ? null : note;

        try { db.SaveChanges(); }
        catch (DbUpdateException ex)
        {
            AppPaths.Log(ex);
            return SaveResult.Fail("Не удалось сохранить платёж: данные нарушают ограничения базы.");
        }
        AuditService.Write(Session.User?.Id, id == null ? "Create" : "Update", "Payment",
            $"{st.FullName}: {Rules.FormatBYN(kop)} BYN, {date:dd.MM.yyyy}");
        return SaveResult.Success();
    }

    public static SaveResult Delete(int id)
    {
        if (!Session.IsAdmin) return NoRights;
        using var db = new AppDbContext();
        var pay = db.Payments.Include(p => p.Student).FirstOrDefault(p => p.Id == id);
        if (pay == null) return Gone;
        db.Payments.Remove(pay);
        db.SaveChanges();
        AuditService.Write(Session.User?.Id, "Delete", "Payment",
            $"{pay.Student.FullName}: {Rules.FormatBYN(pay.AmountKop)} BYN, {pay.Date:dd.MM.yyyy}");
        return SaveResult.Success();
    }
}
