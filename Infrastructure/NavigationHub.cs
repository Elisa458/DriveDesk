namespace DriveDesk.Infrastructure;

/// <summary>Точка входа для страниц, которым нужно открыть вложенный экран (например, карточку курсанта из списка).</summary>
public static class NavigationHub
{
    public static Action<Crumb>? Push { get; set; }

    /// <summary>Страница с вкладками сообщает, какая вкладка открыта (для хлебных крошек).</summary>
    public static Action<Crumb>? SetTab { get; set; }

    /// <summary>Открыть раздел по ключу: «pending», «admission», «debts», «students» (для ссылок на главной).</summary>
    public static Action<string>? Open { get; set; }
}
