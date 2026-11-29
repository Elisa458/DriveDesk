using System.Windows;
using System.Windows.Controls;
using DriveDesk.Data;
using DriveDesk.Infrastructure;
using DriveDesk.Services;
using DriveDesk.Validation;
using DriveDesk.ViewModels;

namespace DriveDesk.Views;

/// <summary>
/// Назначение занятия теории для одной или нескольких групп. Свободное время подбирается с учётом
/// единственной аудитории, преподавателя, групп и вождения курсантов.
/// </summary>
public partial class TheoryDialog : Window
{
    private readonly LessonItem? _existing;
    private readonly List<CheckBox> _boxes = new();
    private bool _loading = true;

    public DateTime? ResultStart { get; private set; }

    public TheoryDialog(LessonItem? existing = null, DateTime? presetDate = null)
    {
        InitializeComponent();
        _existing = existing;
        TitleText.Text = existing == null ? "Новое занятие теории" : "Перенос занятия теории";
        Title = TitleText.Text;
        SaveBtn.Content = existing == null ? "Назначить" : "Сохранить";

        InputMasks.AttachDate(TbDate);
        TbDate.TextChanged += (_, _) => Refresh();

        CbDuration.ItemsSource = new[] { 45, 60, 90, 120 }.Select(m => new Option(m.ToString(), $"{m} мин")).ToList();

        using (var db = new AppDbContext())
        {
            CbTeacher.ItemsSource = db.Instructors.Where(i => i.Kind == StaffKind.Teacher)
                .OrderBy(i => i.FullName).ToList().Select(i => new Option(i.Id.ToString(), i.FullName)).ToList();

            HashSet<int> selected = new();
            if (existing != null)
                selected = db.TheorySessionGroups.Where(x => x.SessionId == existing.SessionId)
                             .Select(x => x.GroupId).ToList().ToHashSet();

            foreach (var g in db.Groups.OrderBy(g => g.Name).ToList())
            {
                var cb = new CheckBox { Content = g.Name, Tag = g.Id, IsChecked = selected.Contains(g.Id), Margin = new Thickness(0, 0, 16, 6) };
                cb.Checked += (_, _) => Refresh();
                cb.Unchecked += (_, _) => Refresh();
                GroupsPanel.Children.Add(cb);
                _boxes.Add(cb);
            }
        }

        string? preferTime = null;
        if (existing != null)
        {
            TbTopic.Text = existing.Topic;
            CbTeacher.SelectedValue = existing.InstructorId?.ToString();
            CbDuration.SelectedValue = existing.DurationMin.ToString();
            TbDate.Text = existing.Start.ToString("dd.MM.yyyy");
            preferTime = existing.Start.ToString("HH:mm");
        }
        else
        {
            CbDuration.SelectedValue = "90";
            TbDate.Text = (presetDate ?? DateTime.Today.AddDays(1)).ToString("dd.MM.yyyy");
            if (CbTeacher.Items.Count == 1) CbTeacher.SelectedIndex = 0;
        }

        _loading = false;
        Refresh(preferTime);
    }

    private List<int> SelectedGroups => _boxes.Where(b => b.IsChecked == true).Select(b => (int)b.Tag).ToList();
    private int? TeacherId => int.TryParse(CbTeacher.SelectedValue as string, out var n) ? n : null;
    private int Duration => int.TryParse(CbDuration.SelectedValue as string, out var n) ? n : 90;

    private void Topic_Changed(object sender, TextChangedEventArgs e)
    {
        var err = Rules.Topic(TbTopic.Text);
        TopicError.Text = TbTopic.Text.Length == 0 ? "" : err ?? "";
        UpdateSave();
    }

    private void Param_Changed(object sender, SelectionChangedEventArgs e) => Refresh();

    private void AllGroups_Click(object sender, RoutedEventArgs e)
    {
        foreach (var b in _boxes) b.IsChecked = true;
    }

    private void NoGroups_Click(object sender, RoutedEventArgs e)
    {
        foreach (var b in _boxes) b.IsChecked = false;
    }

    private void Time_Changed(object sender, SelectionChangedEventArgs e) => UpdateSave();

    private void UpdateSave()
    {
        if (_loading) return;
        SaveBtn.IsEnabled = Rules.Topic(TbTopic.Text) == null && TeacherId != null
                            && SelectedGroups.Count > 0 && CbTime.SelectedValue is string;
    }

    // ---------- подбор свободного времени ----------
    private void Refresh(string? preferKey = null)
    {
        if (_loading) return;

        var keep = preferKey ?? CbTime.SelectedValue as string;
        CbTime.ItemsSource = null;
        SlotsHint.Text = "";
        DateError.Text = "";

        var date = Rules.ParseDate(TbDate.Text);
        if (string.IsNullOrWhiteSpace(TbDate.Text)) { UpdateSave(); return; }
        if (date == null)
        {
            if (TbDate.Text.Length >= 10) DateError.Text = "Формат дд.мм.гггг";
            UpdateSave();
            return;
        }
        if (date.Value.Date < DateTime.Today)
        {
            DateError.Text = "Дата не может быть в прошлом";
            UpdateSave();
            return;
        }

        var res = TheoryService.FreeSlots(date.Value, Duration, TeacherId, SelectedGroups, _existing?.SessionId);
        if (res.Problem != null) { SlotsHint.Text = res.Problem; UpdateSave(); return; }

        var len = TimeSpan.FromMinutes(Duration);
        var options = res.Slots
            .Select(t => new Option(t.ToString(@"hh\:mm"), $"{t:hh\\:mm} – {(t + len):hh\\:mm}"))
            .ToList();
        CbTime.ItemsSource = options;
        if (keep != null && options.Any(o => o.Key == keep)) CbTime.SelectedValue = keep;

        SlotsHint.Text = options.Count == 0
            ? "На эту дату свободного времени нет: выберите другой день или другую длительность"
            : $"Свободных вариантов: {options.Count}";
        UpdateSave();
    }

    // ---------- сохранение ----------
    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var date = Rules.ParseDate(TbDate.Text);
        if (date == null || CbTime.SelectedValue is not string time || TeacherId is null) return;

        var draft = new TheoryDraft(TeacherId.Value, TbTopic.Text.Trim(), SelectedGroups,
                                    date.Value.Date + TimeSpan.Parse(time), Duration);
        SaveResult result;
        try
        {
            result = _existing == null ? TheoryService.Create(draft) : TheoryService.Update(_existing.SessionId, draft);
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
