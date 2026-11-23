using System.Security.Cryptography;
using DriveDesk.Data;

namespace DriveDesk.Services;

/// <summary>Генерация логина и временного пароля для новой учётной записи.</summary>
public static class AccountGenerator
{
    private static readonly Dictionary<char, string> Map = new()
    {
        ['а'] = "a", ['б'] = "b", ['в'] = "v", ['г'] = "g", ['д'] = "d", ['е'] = "e", ['ё'] = "e",
        ['ж'] = "zh", ['з'] = "z", ['и'] = "i", ['й'] = "y", ['к'] = "k", ['л'] = "l", ['м'] = "m",
        ['н'] = "n", ['о'] = "o", ['п'] = "p", ['р'] = "r", ['с'] = "s", ['т'] = "t", ['у'] = "u",
        ['ф'] = "f", ['х'] = "kh", ['ц'] = "ts", ['ч'] = "ch", ['ш'] = "sh", ['щ'] = "shch",
        ['ъ'] = "", ['ы'] = "y", ['ь'] = "", ['э'] = "e", ['ю'] = "yu", ['я'] = "ya",
        ['і'] = "i", ['ў'] = "u"
    };

    private static string Translit(string s)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var c in s.ToLowerInvariant())
        {
            if (Map.TryGetValue(c, out var lat)) sb.Append(lat);
            else if (c is (>= 'a' and <= 'z') or (>= '0' and <= '9')) sb.Append(c);
        }
        return sb.ToString();
    }

    private static string MakeLogin(AppDbContext db, string fullName)
    {
        var p = fullName.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var initials = string.Concat(p.Skip(1).Select(w => Translit(w.Substring(0, 1))));
        var baseLogin = Translit(p[0]) + (initials.Length > 0 ? "_" + initials : "");
        if (baseLogin.Length < 3) baseLogin = "user_" + baseLogin;
        if (baseLogin.Length > 28) baseLogin = baseLogin[..28];

        var login = baseLogin;
        int n = 2;
        while (db.Users.Any(u => u.Login == login)) login = baseLogin + n++;
        return login;
    }

    private static string MakePassword()
    {
        const string letters = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnpqrstuvwxyz";
        const string digits = "23456789";
        var chars = new List<char>();
        for (int i = 0; i < 7; i++) chars.Add(letters[RandomNumberGenerator.GetInt32(letters.Length)]);
        for (int i = 0; i < 3; i++) chars.Add(digits[RandomNumberGenerator.GetInt32(digits.Length)]);
        for (int i = chars.Count - 1; i > 0; i--)
        {
            int j = RandomNumberGenerator.GetInt32(i + 1);
            (chars[i], chars[j]) = (chars[j], chars[i]);
        }
        return new string(chars.ToArray());
    }

    /// <summary>Добавляет пользователя в контекст (сохранение выполняет вызывающий код).</summary>
    public static (string Login, string Password) AddAccount(
        AppDbContext db, string fullName, Role role, Student? student, Instructor? instructor)
    {
        var login = MakeLogin(db, fullName);
        var password = MakePassword();
        var (hash, salt) = PasswordHasher.Hash(password);
        db.Users.Add(new User
        {
            Login = login,
            PasswordHash = hash,
            Salt = salt,
            Role = role,
            MustChangePassword = true,
            Student = student,
            Instructor = instructor
        });
        return (login, password);
    }
}
