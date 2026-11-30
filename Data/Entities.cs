namespace DriveDesk.Data;

public enum Role { Student, Instructor, Admin }
public enum LessonType { Theory, Driving }
public enum LessonStatus { Planned, Done, Cancelled, Missed }
public enum StaffKind { Instructor, Teacher }   // инструктор (вождение) или преподаватель (теория)
public enum ExamStage { InternalTheory, InternalDriving, GaiTheory, GaiTrack, GaiCity }

public class Category
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public int TheoryHours { get; set; }
    public int DrivingHours { get; set; }
    public long PriceKop { get; set; }          // стоимость обучения в копейках (BYN)
}

public class StudyGroup
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public int CategoryId { get; set; }
    public Category Category { get; set; } = null!;
    public DateTime StartDate { get; set; }
}

public class Vehicle
{
    public int Id { get; set; }
    public string Model { get; set; } = "";
    public string PlateNumber { get; set; } = "";
    public string Transmission { get; set; } = "";
    public int CategoryId { get; set; }
    public Category Category { get; set; } = null!;
}

public class Instructor
{
    public int Id { get; set; }
    public string FullName { get; set; } = "";
    public string Phone { get; set; } = "";
    public StaffKind Kind { get; set; } = StaffKind.Instructor;
    public int? VehicleId { get; set; }
    public Vehicle? Vehicle { get; set; }
}

public class Student
{
    public int Id { get; set; }
    public string FullName { get; set; } = "";
    public string Phone { get; set; } = "";
    public DateTime BirthDate { get; set; }
    public DateTime EnrollDate { get; set; }
    public DateTime MedicalValidUntil { get; set; }
    public int GroupId { get; set; }
    public StudyGroup Group { get; set; } = null!;
    public int? InstructorId { get; set; }
    public Instructor? Instructor { get; set; }
}

public class User
{
    public int Id { get; set; }
    public string Login { get; set; } = "";
    public byte[] PasswordHash { get; set; } = Array.Empty<byte>();
    public byte[] Salt { get; set; } = Array.Empty<byte>();
    public Role Role { get; set; }
    public bool IsActive { get; set; } = true;
    public int FailedAttempts { get; set; }
    public DateTime? LockoutUntil { get; set; }
    public bool MustChangePassword { get; set; }
    public int? StudentId { get; set; }
    public Student? Student { get; set; }
    public int? InstructorId { get; set; }
    public Instructor? Instructor { get; set; }
}

public class Lesson
{
    public int Id { get; set; }
    public int StudentId { get; set; }
    public Student Student { get; set; } = null!;
    public int? InstructorId { get; set; }
    public Instructor? Instructor { get; set; }
    public int? VehicleId { get; set; }
    public Vehicle? Vehicle { get; set; }
    public LessonType Type { get; set; }
    public DateTime StartTime { get; set; }
    public int DurationMin { get; set; }
    public LessonStatus Status { get; set; }
    public string? Comment { get; set; }
    public bool IsExtra { get; set; }          // дополнительное занятие сверх нормы часов (оформляет администратор)
}

public class Exam
{
    public int Id { get; set; }
    public int StudentId { get; set; }
    public Student Student { get; set; } = null!;
    public ExamStage Stage { get; set; }
    public DateTime Date { get; set; }
    public int Score { get; set; }
    public bool Passed { get; set; }
    public int Attempt { get; set; }
}

public class AuditLog
{
    public int Id { get; set; }
    public int? UserId { get; set; }
    public string Action { get; set; } = "";
    public string Entity { get; set; } = "";
    public string Details { get; set; } = "";
    public DateTime Timestamp { get; set; }
}

/// <summary>Платёж курсанта. Деньги хранятся в целых копейках: нет ошибок округления.</summary>
public class Payment
{
    public int Id { get; set; }
    public int StudentId { get; set; }
    public Student Student { get; set; } = null!;
    public DateTime Date { get; set; }
    public long AmountKop { get; set; }
    public string? Note { get; set; }
}

/// <summary>
/// Занятие теории. Проводится для одной или нескольких групп сразу, в единственной аудитории,
/// поэтому два занятия теории не могут пересекаться по времени.
/// </summary>
public class TheorySession
{
    public int Id { get; set; }
    public int TeacherId { get; set; }
    public Instructor Teacher { get; set; } = null!;
    public string Topic { get; set; } = "";
    public DateTime StartTime { get; set; }
    public int DurationMin { get; set; }
    public LessonStatus Status { get; set; }
    public string? Comment { get; set; }
    public List<TheorySessionGroup> Groups { get; set; } = new();
}

/// <summary>Связь «занятие теории — группа» (на занятии может быть несколько групп).</summary>
public class TheorySessionGroup
{
    public int SessionId { get; set; }
    public TheorySession Session { get; set; } = null!;
    public int GroupId { get; set; }
    public StudyGroup Group { get; set; } = null!;
}

/// <summary>Рабочий день сотрудника в недельном графике (DayOfWeek: 0 воскресенье … 6 суббота).</summary>
public class StaffWorkDay
{
    public int Id { get; set; }
    public int StaffId { get; set; }
    public Instructor Staff { get; set; } = null!;
    public int DayOfWeek { get; set; }
    public bool IsWorking { get; set; }
    public int StartMin { get; set; }      // минуты от начала суток
    public int EndMin { get; set; }
}

/// <summary>Блокировка времени сотрудника: отпуск, выходной, перерыв. Курсант её не видит, ему просто недоступно это время.</summary>
public class StaffBlock
{
    public int Id { get; set; }
    public int StaffId { get; set; }
    public Instructor Staff { get; set; } = null!;
    public DateTime StartTime { get; set; }
    public DateTime EndTime { get; set; }
    public string? Reason { get; set; }
}
