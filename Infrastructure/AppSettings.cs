using System.IO;
using System.Text.Json;

namespace DriveDesk.Infrastructure;

/// <summary>Настройки (тема, анимации, правила школы), хранятся в settings.json.</summary>
public class AppSettings
{
    public string Theme { get; set; } = "Dark";
    public bool AnimationsEnabled { get; set; } = true;
    public int MinStudentAge { get; set; } = 14;
    public int CancelHours { get; set; } = 12;
    public bool RequirePayment { get; set; } = true;          // для допуска к экзамену нужна полная оплата
    public int DrivingAfterTheoryPercent { get; set; } = 50;  // вождение открывается после этой доли часов теории
    public int BackupKeep { get; set; } = 10;                 // сколько последних копий хранить
    public bool AutoBackupOnExit { get; set; } = true;        // копия базы при выходе из программы   // отмена курсантом не позднее чем за N часов

    public static AppSettings Current { get; private set; } = Load();
    public static event Action? Changed;

    private static AppSettings Load()
    {
        try
        {
            if (File.Exists(AppPaths.SettingsPath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(AppPaths.SettingsPath)) ?? new AppSettings();
        }
        catch { /* битый файл настроек: берём значения по умолчанию */ }
        return new AppSettings();
    }

    public static void Save()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.DataDir);
            File.WriteAllText(AppPaths.SettingsPath, JsonSerializer.Serialize(Current));
        }
        catch (Exception ex) { AppPaths.Log(ex); }
        Changed?.Invoke();
    }
}
