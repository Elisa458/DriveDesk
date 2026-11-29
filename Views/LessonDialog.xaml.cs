using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DriveDesk.Data;
using DriveDesk.Infrastructure;
using DriveDesk.Services;
using DriveDesk.Validation;
using DriveDesk.ViewModels;

namespace DriveDesk.Views;

/// <summary>
/// Запись на занятие / перенос. Свободное время подбирается автоматически
/// с учётом занятости курсанта, инструктора и автомобиля.
/// </summary>
public partial class LessonDialog : Window
{
    private readonly LessonItem? _existing;
    private readonly bool _admin;
    private readonly Dictionary<int, int?> _studentInstructor = new();
    private int? _fixedStudentId;
    private int? _fixedInstructorId;
    private bool _loading = true;
    private int _prevDateLen;

    public DateTime? ResultStart { get; private set; }

    public LessonDialog(LessonItem? existing = null, DateTime? presetDate = null)
    {
        InitializeComponent();
        _existing = existing;
        var user = Session.User!;
        _admin = user.Role == Role.Admin;

        TitleText.Text = existing != null ? "Перенос занятия" : _admin ? "Новое занятие" : "Запись на занятие";
        SaveBtn.Content = existing != null ? "Сохранить" : _admin ? "Добавить" : "Записаться";
        Title = TitleText.Text;

        CbType.ItemsSource = new List<Option> { new("Driving", "Вождение"), new("Theory", "Теория") };
        if (!_admin) CbType.IsEnabled = false;   // курсант записывается только на вождение
        CbDuration.ItemsSource = new[] { 45, 60, 90, 120 }.Select(m => new Option(m.ToString(), $"{m} мин")).ToList();

        using (var db = new AppDbContext())
        {
            if (_admin)
            {
                var students = db.Students.OrderBy(s => s.FullName).ToList();
                foreach (var s in students) _studentInstructor[s.Id] = s.InstructorId;
                CbStudent.ItemsSource = students.Select(s => new Option(s.Id.ToString(), s.FullName)).ToList();
                CbInstructor.ItemsSource = db.Instructors.OrderBy(i => i.FullName).ToList()
                    .Select(i => new Option(i.Id.ToString(), i.FullName)).ToList();
            }
            else
            {
                // Курсант записывается только сам и только к своему инструктору
                var me = db.Students.Find(user.StudentId ?? 0);
                _fixedStudentId = me?.Id;
                _fixedInstructorId = me?.InstructorId;
                CbStudent.Visibility = Visibility.Collapsed;
                TxtStudent.Visibility = Visibility.Visible;
                TxtStudent.Text = me?.FullName ?? "—";
                CbInstructor.Visibility = Visibility.Collapsed;
                TxtInstructor.Visibility = Visibility.Visible;
                TxtInstructor.Text = me?.InstructorId == null
                    ? "Инструктор не назначен. Обратитесь к администратору."
                    : db.Instructors.Find(me.InstructorId.Value)?.FullName ?? "—";
            }
        }

        string? preferTime = null;
        if (existing != null)
        {
            CbStudent.SelectedValue = existing.StudentId.ToString();
            CbInstructor.SelectedValue = existing.InstructorId?.ToString();
            CbType.SelectedValue = existing.Type.ToString();
            CbDuration.SelectedValue = existing.DurationMin.ToString();
            TbDate.Text = existing.Start.ToString("dd.MM.yyyy");
            preferTime = existing.Start.ToString("HH:mm");
        }
        else
        {
            CbType.SelectedValue = "Driving";
            CbDuration.SelectedValue = "60";
            TbDate.Text = (presetDate ?? DateTime.Today.AddDays(1)).ToString("dd.MM.yyyy");
            if (_admin && CbStudent.Items.Count > 0)
            {
                CbStudent.SelectedIndex = 0;
                SetInstructorFromStudent();
            }
        }

        _prevDateLen = TbDate.Text.Length;
        _loading = false;
        Refresh(preferTime);
    }

    // ---------- текущие значения ----------
    private static int? Key(object? v) => v is string s && int.TryParse(s, out var n) ? n : null;
    private int? StudentIdValue => _admin ? Key(CbStudent.SelectedValue) : _fixedStudentId;
    private int? InstructorIdValue => _admin ? Key(CbInstructor.SelectedValue) : _fixedInstructorId;
    private LessonType TypeValue => (CbType.SelectedValue as string) == "Theory" ? LessonType.Theory : LessonType.Driving;
    private int DurationValue => Key(CbDuration.SelectedValue) ?? 60;

    private void SetInstructorFromStudent()
    {
        if (StudentIdValue is { } sid && _studentInstructor.TryGetValue(sid, out var iid))
            CbInstructor.SelectedValue = iid?.ToString();
    }

    // ---------- реакция на изменения ----------
    private void Student_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        SetInstructorFromStudent();
        Refresh();
    }

    private void Param_Changed(object sender, SelectionChangedEventArgs e) => Refresh();

    private void Date_Input(object sender, TextCompositionEventArgs e)
        => e.Handled = !e.Text.All(c => char.IsDigit(c) || c == '.');

    private void Date_Changed(object sender, TextChangedEventArgs e)
    {
        var t = TbDate.Text;
        if (t.Length > _prevDateLen && (t.Length == 2 || t.Length == 5) && char.IsDigit(t[^1]))
        {
            TbDate.Text = t + ".";
            TbDate.CaretIndex = TbDate.Text.Length;
        }
        _prevDateLen = TbDate.Text.Length;
        Refresh();
    }

    private void Time_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_loading) SaveBtn.IsEnabled = CbTime.SelectedValue is string;
    }

    // ---------- подбор свободного времени ----------
    private void Refresh(string? preferKey = null)
    {
        if (_loading) return;

        var keep = preferKey ?? CbTime.SelectedValue as string;
        CbTime.ItemsSource = null;
        SlotsHint.Text = "";
        DateError.Text = "";
        QuotaHint.Text = "";
        SaveBtn.IsEnabled = false;

        if (string.IsNullOrWhiteSpace(TbDate.Text)) return;
        var date = Rules.ParseDate(TbDate.Text);
        if (date == null)
        {
            if (TbDate.Text.Length >= 10) DateError.Text = "Формат дд.мм.гггг";
            return;
        }
        if (date.Value.Date < DateTime.Today)
        {
            DateError.Text = "Дата не может быть в прошлом";
            return;
        }

        var sid = StudentIdValue;
        var iid = InstructorIdValue;

        // остаток часов вождения по программе
        if (sid != null && TypeValue == LessonType.Driving)
        {
            var q = LessonService.GetQuota(sid.Value, _existing?.Id);
            string rest = $"{q.RemainingMin / 60.0:0.#} из {q.RequiredMin / 60.0:0.#} ч";
            QuotaHint.Text = DurationValue <= q.RemainingMin
                ? $"Осталось записаться на вождение: {rest}"
                : _admin && _existing == null ? "Норма часов исчерпана: занятие будет добавлено как дополнительное"
                : $"Осталось записаться на вождение: {rest}";
        }
        if (sid == null) { SlotsHint.Text = "Выберите курсанта"; return; }
        if (iid == null)
        {
            SlotsHint.Text = _admin ? "Выберите инструктора"
                                    : "За вами не закреплён инструктор. Обратитесь к администратору.";
            return;
        }

        var res = LessonService.FreeSlots(sid.Value, iid.Value, TypeValue, date.Value, DurationValue, _existing?.Id);
        if (res.Problem != null) { SlotsHint.Text = res.Problem; return; }

        var len = TimeSpan.FromMinutes(DurationValue);
        var options = res.Slots
            .Select(t => new Option(t.ToString(@"hh\:mm"), $"{t:hh\\:mm} – {(t + len):hh\\:mm}"))
            .ToList();
        CbTime.ItemsSource = options;
        if (keep != null && options.Any(o => o.Key == keep)) CbTime.SelectedValue = keep;

        SlotsHint.Text = options.Count == 0
            ? "На эту дату свободного времени нет: выберите другой день"
            : $"Свободных вариантов: {options.Count}";
        SaveBtn.IsEnabled = CbTime.SelectedValue is string;
    }

    // ---------- сохранение ----------
    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var date = Rules.ParseDate(TbDate.Text);
        if (date == null || CbTime.SelectedValue is not string time || StudentIdValue is null || InstructorIdValue is null)
            return;

        var draft = new LessonDraft(StudentIdValue.Value, InstructorIdValue.Value, TypeValue,
                                    date.Value.Date + TimeSpan.Parse(time), DurationValue);
        SaveResult result;
        try
        {
            result = _existing == null ? LessonService.Create(draft) : LessonService.Update(_existing.Id, draft);
        }
        catch (Exception ex)
        {
            AppPaths.Log(ex);
            result = SaveResult.Fail("Не удалось сохранить занятие. Подробности записаны в журнал.");
        }

        if (!result.Ok)
        {
            ServerErrors.Text = string.Join("\n", result.Errors.Select(x => "• " + x));
            ServerErrors.Visibility = Visibility.Visible;
            Refresh();   // список свободного времени мог измениться
            return;
        }
        ResultStart = draft.Start;
        DialogResult = true;
    }
}
