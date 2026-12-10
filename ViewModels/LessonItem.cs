using DriveDesk.Data;

namespace DriveDesk.ViewModels;

/// <summary>Занятие для отображения в расписании.</summary>
public class LessonItem
{
    public int Id { get; init; }
    public DateTime Start { get; init; }
    public int DurationMin { get; init; }
    public DateTime End => Start.AddMinutes(DurationMin);
    public LessonType Type { get; init; }
    public LessonStatus Status { get; init; }
    public int StudentId { get; init; }
    public string StudentName { get; init; } = "";
    public int? InstructorId { get; init; }
    public string InstructorName { get; init; } = "";
    public string Vehicle { get; init; } = "";
    public string? Comment { get; init; }
    public bool IsExtra { get; init; }

    // занятие теории (для групп)
    public bool IsSession { get; init; }
    public int SessionId { get; init; }
    public string Topic { get; init; } = "";
    public string GroupsText { get; init; } = "";

    /// <summary>Группа курсанта (для занятий по вождению), нужна для фильтра расписания.</summary>
    public string GroupName { get; init; } = "";
}
