using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using DriveDesk.Data;
using DriveDesk.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace DriveDesk.Views;

public class LessonRow
{
    public string When { get; init; } = "";
    public string Type { get; init; } = "";
    public string Student { get; init; } = "";
    public string Instructor { get; init; } = "";
    public string Duration { get; init; } = "";
}

public partial class DashboardPage : UserControl
{
    public DashboardPage()
    {
        InitializeComponent();
        var u = Session.User!;
        var now = DateTime.Now;
        var weekEnd = now.AddDays(7);

        using var db = new AppDbContext();
        IQueryable<Lesson> lessons = db.Lessons;
        IQueryable<Student> students = db.Students;
        IQueryable<Exam> exams = db.Exams;
        string? name = null;

        // Данные ограничиваются ролью: курсант видит своё, инструктор своих курсантов, админ всё
        if (u.Role == Role.Student)
        {
            var id = u.StudentId;
            lessons = lessons.Where(l => l.StudentId == id);
            students = students.Where(s => s.Id == id);
            exams = exams.Where(e => e.StudentId == id);
            name = FirstName(db.Students.Where(s => s.Id == id).Select(s => s.FullName).FirstOrDefault());
        }
        else if (u.Role == Role.Instructor)
        {
            var id = u.InstructorId;
            lessons = lessons.Where(l => l.InstructorId == id);
            students = students.Where(s => s.InstructorId == id);
            exams = exams.Where(e => e.Student.InstructorId == id);
            name = FirstName(db.Instructors.Where(i => i.Id == id).Select(i => i.FullName).FirstOrDefault());
        }
        else name = "Администратор";

        Greeting.Text = $"Здравствуйте, {name ?? u.Login}!";
        SubGreeting.Text = now.ToString("dddd, d MMMM", CultureInfo.GetCultureInfo("ru-RU"));

        int plannedWeek = lessons.Count(l => l.Status == LessonStatus.Planned && l.StartTime >= now && l.StartTime < weekEnd);
        int done = lessons.Count(l => l.Status == LessonStatus.Done);
        int passed = exams.Count(e => e.Passed);
        int attempts = exams.Count();
        int pending = lessons.Count(l => l.Status == LessonStatus.Planned && l.StartTime <= now);   // прошли, но не отмечены
        int plannedToday = lessons.Count(l => l.Status == LessonStatus.Planned && l.StartTime >= now && l.StartTime < now.Date.AddDays(1));

        // занятия теории: преподавателю его, администратору все; инструкторы по вождению теорию не видят
        IQueryable<TheorySession> sessions = db.TheorySessions;
        if (u.Role == Role.Instructor)
        {
            if (Session.IsTeacher) { var tid = u.InstructorId; sessions = sessions.Where(s => s.TeacherId == tid); }
            else sessions = sessions.Where(s => false);
        }
        plannedWeek += sessions.Count(s => s.Status == LessonStatus.Planned && s.StartTime >= now && s.StartTime < weekEnd);
        plannedToday += sessions.Count(s => s.Status == LessonStatus.Planned && s.StartTime >= now && s.StartTime < now.Date.AddDays(1));
        pending += sessions.Count(s => s.Status == LessonStatus.Planned && s.StartTime <= now);
        done += sessions.Count(s => s.Status == LessonStatus.Done);

        switch (u.Role)
        {
            case Role.Admin:
                AddCard("Курсанты", students.Count().ToString(), "в базе");
                AddCard("Сотрудники", db.Instructors.Count().ToString(), "инструкторы и преподаватели");
                AddCard("Занятий на неделе", plannedWeek.ToString(), "запланировано");
                AddCard("Экзамены сданы", passed.ToString(), $"из {attempts} попыток");
                break;
            case Role.Instructor:
                if (!Session.IsTeacher) AddCard("Мои курсанты", students.Count().ToString(), "в работе");
                AddCard("Занятий сегодня", plannedToday.ToString(), "ещё впереди");
                AddCard("Ждут отметки", pending.ToString(), "прошли, не закрыты");
                AddCard("Занятий на неделе", plannedWeek.ToString(), "запланировано");
                AddCard("Проведено занятий", done.ToString(), "всего");
                break;
            default:
                DateTime? next = lessons
                    .Where(l => l.Status == LessonStatus.Planned && l.StartTime >= now)
                    .OrderBy(l => l.StartTime)
                    .Select(l => (DateTime?)l.StartTime)
                    .FirstOrDefault();
                AddCard("Ближайшее занятие", next?.ToString("dd.MM HH:mm") ?? "—", "по расписанию");
                AddCard("Проведено занятий", done.ToString(), "всего");
                AddCard("Экзамены сданы", passed.ToString(), $"из {attempts} попыток");
                break;
        }

        var rows = lessons
            .Where(l => l.Status == LessonStatus.Planned && l.StartTime >= now)
            .OrderBy(l => l.StartTime)
            .Take(10)
            .Select(l => new
            {
                l.StartTime,
                l.Type,
                l.DurationMin,
                Student = l.Student.FullName,
                Instructor = l.Instructor != null ? l.Instructor.FullName : "—"
            })
            .ToList();

        var upcoming = rows.Select(x => (x.StartTime, Row: new LessonRow
        {
            When = x.StartTime.ToString("dd.MM.yyyy HH:mm"),
            Type = x.Type == LessonType.Theory ? "Теория" : "Вождение",
            Student = x.Student,
            Instructor = x.Instructor,
            Duration = $"{x.DurationMin} мин"
        })).ToList();

        var upcomingSessions = sessions.Include(s => s.Teacher).Include(s => s.Groups).ThenInclude(g => g.Group)
            .Where(s => s.Status == LessonStatus.Planned && s.StartTime >= now)
            .OrderBy(s => s.StartTime).Take(10).ToList();
        foreach (var s in upcomingSessions)
            upcoming.Add((s.StartTime, new LessonRow
            {
                When = s.StartTime.ToString("dd.MM.yyyy HH:mm"),
                Type = $"Теория · {s.Topic}",
                Student = string.Join(", ", s.Groups.Select(g => g.Group.Name).OrderBy(n => n)),
                Instructor = s.Teacher.FullName,
                Duration = $"{s.DurationMin} мин"
            }));
        var upcomingRows = upcoming.OrderBy(x => x.StartTime).Take(10).Select(x => x.Row).ToList();
        LessonsGrid.ItemsSource = upcomingRows;
        LessonsGrid.Visibility = upcomingRows.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        NoUpcoming.Visibility = upcomingRows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        // инструктору не нужна колонка «Инструктор»: все занятия его
        if (u.Role == Role.Instructor) LessonsGrid.Columns[3].Visibility = Visibility.Collapsed;

        // Карточки появляются каскадом с шагом 50 мс
        Anim.Cascade(Cards.Children.OfType<FrameworkElement>());
    }

    private static string? FirstName(string? fullName)
    {
        var parts = fullName?.Split(' ');
        return parts is { Length: > 1 } ? parts[1] : null;
    }

    private void AddCard(string title, string value, string hint)
    {
        var card = new Border { Style = (Style)FindResource("Card"), Margin = new Thickness(6, 0, 6, 0) };
        var sp = new StackPanel();
        sp.Children.Add(new TextBlock { Text = title, Style = (Style)FindResource("Caption") });
        sp.Children.Add(new TextBlock { Text = value, Style = (Style)FindResource("Metric") });
        sp.Children.Add(new TextBlock { Text = hint, Style = (Style)FindResource("Caption") });
        card.Child = sp;
        Cards.Children.Add(card);
    }
}
