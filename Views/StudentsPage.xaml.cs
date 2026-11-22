using System.Windows.Controls;
using DriveDesk.Data;
using DriveDesk.Infrastructure;

namespace DriveDesk.Views;

public class StudentRow
{
    public string FullName { get; init; } = "";
    public string Phone { get; init; } = "";
    public string Group { get; init; } = "";
    public string Instructor { get; init; } = "";
}

public partial class StudentsPage : UserControl
{
    public StudentsPage()
    {
        InitializeComponent();
        var user = Session.User!;

        using var db = new AppDbContext();
        IQueryable<Student> q = db.Students;
        if (user.Role == Role.Student)
        {
            var id = user.StudentId;
            q = q.Where(s => s.Id == id);
        }
        else if (user.Role == Role.Instructor)
        {
            var id = user.InstructorId;
            q = q.Where(s => s.InstructorId == id);
        }

        StudentsGrid.ItemsSource = q.OrderBy(s => s.FullName).Select(s => new StudentRow
        {
            FullName = s.FullName,
            Phone = s.Phone,
            Group = s.Group.Name,
            Instructor = s.Instructor != null ? s.Instructor.FullName : "—"
        }).ToList();
    }
}
