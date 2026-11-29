namespace DriveDesk.Infrastructure;

/// <summary>Точка входа для страниц, которым нужно открыть вложенный экран (например, карточку курсанта из списка).</summary>
public static class NavigationHub
{
    public static Action<Crumb>? Push { get; set; }
}
