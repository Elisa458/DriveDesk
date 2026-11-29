using DriveDesk.Data;

namespace DriveDesk.Infrastructure;

/// <summary>Текущий вошедший пользователь.</summary>
public static class Session
{
    public static User? User { get; set; }

    /// <summary>Был ли в этом запуске успешный вход (нужно для автокопии при выходе).</summary>
    public static bool HadLogin { get; set; }

    /// <summary>Вошедший сотрудник это преподаватель теории (у него нет курсантов и автомобиля).</summary>
    public static bool IsTeacher { get; set; }
    public static bool IsAdmin => User?.Role == Role.Admin;
}
