namespace DriveDesk.ViewModels;

/// <summary>Результат экзамена для таблиц.</summary>
public class ExamItem : IRow
{
    public int Id { get; init; }
    public string Title { get; init; } = "";      // для подтверждения удаления
    public string Student { get; init; } = "";
    public string StageTitle { get; init; } = "";
    public int Attempt { get; init; }
    public DateTime Date { get; init; }
    public int Score { get; init; }
    public string Result { get; init; } = "";
}
