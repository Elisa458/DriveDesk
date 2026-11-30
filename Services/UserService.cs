using DriveDesk.Data;
using DriveDesk.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace DriveDesk.Services;

/// <summary>Учётные записи: сброс пароля, блокировка, создание, удаление (только администратор).</summary>
public static class UserService
{
    private static SaveResult NoRights => SaveResult.Fail("Недостаточно прав для этого действия");
    private static SaveResult Gone => SaveResult.Fail("Учётная запись не найдена: возможно, её уже удалили");

    private static bool IsLastActiveAdmin(AppDbContext db, User u)
        => u.Role == Role.Admin && u.IsActive && db.Users.Count(x => x.Role == Role.Admin && x.IsActive) <= 1;

    private static void Log(string action, string details)
        => AuditService.Write(Session.User?.Id, action, "User", details);

    public static SaveResult ResetPassword(int id)
    {
        if (!Session.IsAdmin) return NoRights;
        using var db = new AppDbContext();
        var u = db.Users.Find(id);
        if (u == null) return Gone;

        var password = AccountGenerator.MakePassword();
        (u.PasswordHash, u.Salt) = PasswordHasher.Hash(password);
        u.MustChangePassword = true;     // при входе пользователь обязан задать свой пароль
        u.FailedAttempts = 0;
        u.LockoutUntil = null;
        db.SaveChanges();
        Log("PasswordReset", $"Сброс пароля: {u.Login}");
        return SaveResult.Success(
            $"Новый временный пароль для «{u.Login}»:\n\n{password}\n\n" +
            "Пароль показывается один раз. При входе пользователь задаст свой пароль.");
    }

    public static SaveResult SetActive(int id, bool active)
    {
        if (!Session.IsAdmin) return NoRights;
        using var db = new AppDbContext();
        var u = db.Users.Find(id);
        if (u == null) return Gone;

        if (!active)
        {
            if (u.Id == Session.User!.Id) return SaveResult.Fail("Нельзя заблокировать свою учётную запись");
            if (IsLastActiveAdmin(db, u)) return SaveResult.Fail("Нельзя заблокировать последнего администратора");
        }
        if (u.IsActive == active)
            return SaveResult.Fail(active ? "Учётная запись уже активна" : "Учётная запись уже заблокирована");

        u.IsActive = active;
        if (active) { u.FailedAttempts = 0; u.LockoutUntil = null; }
        db.SaveChanges();
        Log(active ? "Unblock" : "Block", $"{(active ? "Разблокировка" : "Блокировка")}: {u.Login}");
        return SaveResult.Success();
    }

    /// <summary>Создание учётной записи для курсанта или инструктора, у которого её ещё нет.</summary>
    public static SaveResult Create(FormValues v)
    {
        if (!Session.IsAdmin) return NoRights;
        var key = v["Person"];
        var parts = key.Split(':');
        if (parts.Length != 2 || !int.TryParse(parts[1], out var pid)) return SaveResult.Fail("Выберите человека из списка");

        using var db = new AppDbContext();
        string login, password;
        if (parts[0] == "S")
        {
            var s = db.Students.Find(pid);
            if (s == null) return SaveResult.Fail("Курсант не найден");
            if (db.Users.Any(u => u.StudentId == pid)) return SaveResult.Fail("У курсанта уже есть учётная запись");
            (login, password) = AccountGenerator.AddAccount(db, s.FullName, Role.Student, s, null);
        }
        else
        {
            var i = db.Instructors.Find(pid);
            if (i == null) return SaveResult.Fail("Инструктор не найден");
            if (db.Users.Any(u => u.InstructorId == pid)) return SaveResult.Fail("У инструктора уже есть учётная запись");
            (login, password) = AccountGenerator.AddAccount(db, i.FullName, Role.Instructor, null, i);
        }

        try { db.SaveChanges(); }
        catch (DbUpdateException ex)
        {
            AppPaths.Log(ex);
            return SaveResult.Fail("Не удалось создать учётную запись.");
        }
        Log("Create", $"Учётная запись: {login}");
        return SaveResult.Success(
            $"Учётная запись создана.\n\nЛогин: {login}\nВременный пароль: {password}\n\n" +
            "Пароль показывается один раз. При первом входе потребуется задать свой пароль.");
    }

    public static SaveResult Delete(int id)
    {
        if (!Session.IsAdmin) return NoRights;
        using var db = new AppDbContext();
        var u = db.Users.Find(id);
        if (u == null) return Gone;
        if (u.Id == Session.User!.Id) return SaveResult.Fail("Нельзя удалить свою учётную запись");
        if (IsLastActiveAdmin(db, u)) return SaveResult.Fail("Нельзя удалить последнего администратора");

        db.Users.Remove(u);
        db.SaveChanges();
        Log("Delete", $"Учётная запись удалена: {u.Login}");
        return SaveResult.Success();
    }
}
