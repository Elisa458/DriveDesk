using System.Data;
using Microsoft.EntityFrameworkCore;

namespace DriveDesk.Data;

/// <summary>
/// Обновляет схему уже существующей базы: EnsureCreated создаёт только пустую базу и не добавляет
/// новые таблицы и столбцы. Для новой базы все шаги ничего не делают.
/// </summary>
public static class SchemaUpgrader
{
    public static void Apply(AppDbContext db)
    {
        db.Database.ExecuteSqlRaw(
            "CREATE TABLE IF NOT EXISTS \"Payments\" (" +
            "\"Id\" INTEGER NOT NULL CONSTRAINT \"PK_Payments\" PRIMARY KEY AUTOINCREMENT, " +
            "\"StudentId\" INTEGER NOT NULL, " +
            "\"Date\" TEXT NOT NULL, " +
            "\"AmountKop\" INTEGER NOT NULL, " +
            "\"Note\" TEXT NULL, " +
            "CONSTRAINT \"CK_Payments_Amount\" CHECK (AmountKop > 0), " +
            "CONSTRAINT \"FK_Payments_Students_StudentId\" FOREIGN KEY (\"StudentId\") REFERENCES \"Students\" (\"Id\") ON DELETE RESTRICT)");
        db.Database.ExecuteSqlRaw("CREATE INDEX IF NOT EXISTS \"IX_Payments_StudentId\" ON \"Payments\" (\"StudentId\")");

        db.Database.ExecuteSqlRaw(
            "CREATE TABLE IF NOT EXISTS \"TheorySessions\" (" +
            "\"Id\" INTEGER NOT NULL CONSTRAINT \"PK_TheorySessions\" PRIMARY KEY AUTOINCREMENT, " +
            "\"TeacherId\" INTEGER NOT NULL, " +
            "\"Topic\" TEXT NOT NULL, " +
            "\"StartTime\" TEXT NOT NULL, " +
            "\"DurationMin\" INTEGER NOT NULL, " +
            "\"Status\" TEXT NOT NULL, " +
            "\"Comment\" TEXT NULL, " +
            "CONSTRAINT \"CK_TheorySessions_Duration\" CHECK (DurationMin BETWEEN 45 AND 120), " +
            "CONSTRAINT \"FK_TheorySessions_Instructors_TeacherId\" FOREIGN KEY (\"TeacherId\") REFERENCES \"Instructors\" (\"Id\") ON DELETE RESTRICT)");
        db.Database.ExecuteSqlRaw(
            "CREATE TABLE IF NOT EXISTS \"TheorySessionGroups\" (" +
            "\"SessionId\" INTEGER NOT NULL, " +
            "\"GroupId\" INTEGER NOT NULL, " +
            "CONSTRAINT \"PK_TheorySessionGroups\" PRIMARY KEY (\"SessionId\", \"GroupId\"), " +
            "CONSTRAINT \"FK_TheorySessionGroups_TheorySessions_SessionId\" FOREIGN KEY (\"SessionId\") REFERENCES \"TheorySessions\" (\"Id\") ON DELETE CASCADE, " +
            "CONSTRAINT \"FK_TheorySessionGroups_Groups_GroupId\" FOREIGN KEY (\"GroupId\") REFERENCES \"Groups\" (\"Id\") ON DELETE RESTRICT)");
        db.Database.ExecuteSqlRaw("CREATE INDEX IF NOT EXISTS \"IX_TheorySessionGroups_GroupId\" ON \"TheorySessionGroups\" (\"GroupId\")");

        if (!HasColumn(db, "Lessons", "IsExtra"))
            db.Database.ExecuteSqlRaw("ALTER TABLE \"Lessons\" ADD COLUMN \"IsExtra\" INTEGER NOT NULL DEFAULT 0");

        if (!HasColumn(db, "Categories", "PriceKop"))
        {
            db.Database.ExecuteSqlRaw("ALTER TABLE \"Categories\" ADD COLUMN \"PriceKop\" INTEGER NOT NULL DEFAULT 0");
            db.Database.ExecuteSqlRaw(
                "UPDATE \"Categories\" SET \"PriceKop\" = CASE \"Code\" " +
                "WHEN 'A' THEN 60000 WHEN 'B' THEN 120000 WHEN 'C' THEN 160000 WHEN 'D' THEN 180000 ELSE 100000 END " +
                "WHERE \"PriceKop\" = 0");
        }
    }

    /// <summary>Устарела ли структура базы (создана старой версией программы): нужны категории у автомобилей и должность сотрудника.</summary>
    public static bool IsOutdated(AppDbContext db)
        => !HasColumn(db, "Vehicles", "CategoryId") || !HasColumn(db, "Instructors", "Kind");

    public static bool HasColumn(AppDbContext db, string table, string column)
    {
        var conn = db.Database.GetDbConnection();
        bool wasClosed = conn.State != ConnectionState.Open;
        if (wasClosed) conn.Open();
        try
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = $"PRAGMA table_info(\"{table}\")";
            using var r = cmd.ExecuteReader();
            while (r.Read())
                if (string.Equals(r.GetString(1), column, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
        finally { if (wasClosed) conn.Close(); }
    }
}
