using System.IO;
using DriveDesk.Infrastructure;
using Microsoft.Data.Sqlite;

namespace DriveDesk.Services;

public record BackupInfo(string Name, string Path, DateTime Created, long SizeBytes)
{
    public int SizeKb => (int)Math.Max(1, SizeBytes / 1024);
}

/// <summary>
/// Резервное копирование на SQLite Backup API: копия корректна даже при открытом соединении
/// (в отличие от простого копирования файла, когда часть данных лежит в журнале -wal).
/// </summary>
public static class BackupService
{
    public static string BackupDir => System.IO.Path.Combine(AppPaths.DataDir, "Backups");

    private static string Conn(string path, SqliteOpenMode mode = SqliteOpenMode.ReadWrite)
        => new SqliteConnectionStringBuilder { DataSource = path, Mode = mode, Pooling = false }.ToString();

    private static void CopyDatabase(string sourcePath, string destPath, bool sourceReadOnly)
    {
        using var src = new SqliteConnection(Conn(sourcePath, sourceReadOnly ? SqliteOpenMode.ReadOnly : SqliteOpenMode.ReadWrite));
        using var dst = new SqliteConnection(Conn(destPath, SqliteOpenMode.ReadWriteCreate));
        src.Open();
        dst.Open();
        src.BackupDatabase(dst);
    }

    private static string NewName(string prefix)
    {
        var baseName = $"{prefix}_{DateTime.Now:yyyyMMdd_HHmm}";
        var path = System.IO.Path.Combine(BackupDir, baseName + ".db");
        if (File.Exists(path))
            path = System.IO.Path.Combine(BackupDir, $"{baseName}{DateTime.Now:ss}.db");
        return path;
    }

    /// <summary>Создаёт копию. Без targetPath: в папку Backups с именем drivedesk_ГГГГММДД_ЧЧММ.db.</summary>
    public static BackupInfo CreateBackup(string? targetPath = null, string prefix = "drivedesk")
    {
        Directory.CreateDirectory(BackupDir);
        var path = targetPath ?? NewName(prefix);
        CopyDatabase(AppPaths.DbPath, path, sourceReadOnly: false);

        if (targetPath == null) Prune(prefix, prefix == "drivedesk" ? AppSettings.Current.BackupKeep : 3);
        AuditService.Write(Session.User?.Id, "Backup", "Database", $"Копия базы: {System.IO.Path.GetFileName(path)}");
        var fi = new FileInfo(path);
        return new BackupInfo(fi.Name, fi.FullName, fi.LastWriteTime, fi.Length);
    }

    /// <summary>Список копий в папке Backups, новые сверху.</summary>
    public static List<BackupInfo> List()
    {
        if (!Directory.Exists(BackupDir)) return new List<BackupInfo>();
        return new DirectoryInfo(BackupDir).GetFiles("*.db")
            .OrderByDescending(f => f.LastWriteTime)
            .Select(f => new BackupInfo(f.Name, f.FullName, f.LastWriteTime, f.Length))
            .ToList();
    }

    /// <summary>Хранятся только последние keep копий с этим префиксом.</summary>
    private static void Prune(string prefix, int keep)
    {
        keep = Math.Max(1, keep);
        var old = new DirectoryInfo(BackupDir).GetFiles(prefix + "_*.db")
            .OrderByDescending(f => f.LastWriteTime).Skip(keep);
        foreach (var f in old)
        {
            try { f.Delete(); } catch (Exception ex) { AppPaths.Log(ex); }
        }
    }

    /// <summary>Проверяет, что файл это корректная база DriveDesk. Возвращает текст ошибки или null.</summary>
    public static string? Validate(string path)
    {
        try
        {
            using var c = new SqliteConnection(Conn(path, SqliteOpenMode.ReadOnly));
            c.Open();
            using (var cmd = c.CreateCommand())
            {
                cmd.CommandText = "PRAGMA integrity_check";
                if (!string.Equals(cmd.ExecuteScalar()?.ToString(), "ok", StringComparison.OrdinalIgnoreCase))
                    return "Файл повреждён (проверка целостности не пройдена).";
            }
            foreach (var table in new[] { "Users", "Students", "Lessons", "Exams" })
            {
                using var cmd = c.CreateCommand();
                cmd.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name=$n";
                cmd.Parameters.AddWithValue("$n", table);
                if (Convert.ToInt32(cmd.ExecuteScalar()) == 0)
                    return "Это не копия базы DriveDesk: нет нужных таблиц.";
            }
            return null;
        }
        catch (Exception ex)
        {
            AppPaths.Log(ex);
            return "Файл не удалось прочитать как базу данных SQLite.";
        }
    }

    /// <summary>Восстановление. Перед заменой автоматически сохраняется копия текущей базы.</summary>
    public static string? Restore(string backupPath)
    {
        if (!Session.IsAdmin) return "Недостаточно прав для этого действия";
        var error = Validate(backupPath);
        if (error != null) return error;

        try
        {
            CreateBackup(prefix: "prerestore");            // страховка: можно вернуться
            SqliteConnection.ClearAllPools();              // отпускаем файл базы
            CopyDatabase(backupPath, AppPaths.DbPath, sourceReadOnly: true);
            SqliteConnection.ClearAllPools();
            AuditService.Write(Session.User?.Id, "Restore", "Database", $"Восстановление из {System.IO.Path.GetFileName(backupPath)}");
            return null;
        }
        catch (Exception ex)
        {
            AppPaths.Log(ex);
            return "Не удалось восстановить базу. Подробности записаны в журнал.";
        }
    }
}
