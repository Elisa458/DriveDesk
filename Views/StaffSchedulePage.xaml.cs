using System.Windows;
using System.Windows.Controls;
using DriveDesk.Data;
using DriveDesk.Infrastructure;
using DriveDesk.Services;
using DriveDesk.Validation;
using DriveDesk.ViewModels;

namespace DriveDesk.Views;

/// <summary>Рабочий график и блокировки сотрудника. Сотрудник управляет своим, администратор любым.</summary>
public partial class StaffSchedulePage : UserControl
{
    private static readonly string[] DayNames = { "Понедельник", "Вторник", "Среда", "Четверг", "Пятница", "Суббота", "Воскресенье" };

    private readonly int _staffId;
    private readonly List<(CheckBox Work, TextBox From, TextBox To, TextBlock Error)> _rows = new();

    public StaffSchedulePage(int staffId)
    {
        InitializeComponent();
        _staffId = staffId;

        using (var db = new AppDbContext())
        {
            var staff = db.Instructors.Find(staffId);
            bool own = Session.User!.Role == Role.Instructor && Session.User.InstructorId == staffId;
            if (staff == null)
            {
                TitleText.Text = "Сотрудник не найден";
                return;
            }
            TitleText.Text = own ? "Мой график" : $"График: {staff.FullName}";
            SubText.Text = staff.Kind == StaffKind.Teacher ? "Преподаватель (теория)" : "Инструктор (вождение)";
        }

        BuildWeek();
        ReloadBlocks();
    }

    private Window? OwnerWindow => Window.GetWindow(this);

    // ---------- рабочая неделя ----------
    private void BuildWeek()
    {
        WeekPanel.Children.Clear();
        _rows.Clear();
        var week = AvailabilityService.GetWeek(_staffId);

        for (int i = 0; i < 7; i++)
        {
            var d = week[i];
            var row = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var name = new TextBlock { Text = DayNames[i], VerticalAlignment = VerticalAlignment.Center };
            var work = new CheckBox { Content = "Работает", IsChecked = d.Working, VerticalAlignment = VerticalAlignment.Center };
            var from = new TextBox { Text = AvailabilityService.Fmt(d.From), Padding = new Thickness(8, 6, 8, 6), HorizontalContentAlignment = HorizontalAlignment.Center };
            var to = new TextBox { Text = AvailabilityService.Fmt(d.To), Padding = new Thickness(8, 6, 8, 6), HorizontalContentAlignment = HorizontalAlignment.Center };
            var dash = new TextBlock { Text = "–", HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            var error = new TextBlock { FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
            error.SetResourceReference(TextBlock.ForegroundProperty, "DangerBrush");

            // ввод времени: только цифры и «:», двоеточие подставляется само
            foreach (var tb in new[] { from, to })
            {
                tb.MaxLength = 5;
                int prev = tb.Text.Length;
                tb.PreviewTextInput += (_, e) => e.Handled = !e.Text.All(c => char.IsDigit(c) || c == ':');
                var box = tb;
                tb.TextChanged += (_, _) =>
                {
                    var t = box.Text;
                    if (t.Length > prev && t.Length == 2 && char.IsDigit(t[^1]))
                    {
                        box.Text = t + ":";
                        box.CaretIndex = box.Text.Length;
                    }
                    prev = box.Text.Length;
                    Validate(work, from, to, error);
                };
            }
            work.Checked += (_, _) => { from.IsEnabled = to.IsEnabled = true; Validate(work, from, to, error); };
            work.Unchecked += (_, _) => { from.IsEnabled = to.IsEnabled = false; Validate(work, from, to, error); };
            from.IsEnabled = to.IsEnabled = d.Working;

            Grid.SetColumn(work, 1);
            Grid.SetColumn(from, 2);
            Grid.SetColumn(dash, 3);
            Grid.SetColumn(to, 4);
            Grid.SetColumn(error, 5);
            foreach (UIElement el in new UIElement[] { name, work, from, dash, to, error }) row.Children.Add(el);
            WeekPanel.Children.Add(row);
            _rows.Add((work, from, to, error));
        }
    }

    /// <summary>Проверка строки при вводе: красная рамка поля и текст ошибки справа.</summary>
    private static bool Validate(CheckBox work, TextBox from, TextBox to, TextBlock error)
    {
        error.Text = "";
        from.SetResourceReference(Control.BorderBrushProperty, "LineBrush");
        to.SetResourceReference(Control.BorderBrushProperty, "LineBrush");
        if (work.IsChecked != true) return true;

        var f = Rules.ParseTime(from.Text);
        var t = Rules.ParseTime(to.Text);
        if (f == null) { from.SetResourceReference(Control.BorderBrushProperty, "DangerBrush"); error.Text = "Время начала: чч:мм"; return false; }
        if (t == null) { to.SetResourceReference(Control.BorderBrushProperty, "DangerBrush"); error.Text = "Время конца: чч:мм"; return false; }
        if (f >= t) { to.SetResourceReference(Control.BorderBrushProperty, "DangerBrush"); error.Text = "Конец позже начала"; return false; }
        if (f < TimeSpan.FromHours(LessonService.OpenHour) || t > TimeSpan.FromHours(LessonService.CloseHour))
        { from.SetResourceReference(Control.BorderBrushProperty, "DangerBrush"); error.Text = $"Школа работает с {LessonService.OpenHour}:00 до {LessonService.CloseHour}:00"; return false; }
        if (t - f < TimeSpan.FromHours(1)) { to.SetResourceReference(Control.BorderBrushProperty, "DangerBrush"); error.Text = "Не короче часа"; return false; }
        return true;
    }

    private void SaveWeek_Click(object sender, RoutedEventArgs e)
    {
        bool ok = true;
        foreach (var r in _rows) ok &= Validate(r.Work, r.From, r.To, r.Error);
        if (!ok)
        {
            SetMessage("Исправьте отмеченные поля.", true);
            return;
        }

        var days = _rows.Select(r => new DayInput(r.Work.IsChecked == true, r.From.Text, r.To.Text)).ToArray();
        var result = AvailabilityService.SaveWeek(_staffId, days);
        if (!result.Ok)
        {
            SetMessage(string.Join("\n", result.Errors), true);
            return;
        }
        SetMessage("График сохранён", false);
    }

    private void SetMessage(string text, bool error)
    {
        WeekMsg.Text = text;
        WeekMsg.SetResourceReference(TextBlock.ForegroundProperty, error ? "DangerBrush" : "SuccessBrush");
    }

    // ---------- блокировки ----------
    private void ReloadBlocks()
    {
        var items = AvailabilityService.GetBlocks(_staffId);
        BlocksGrid.ItemsSource = items;
        BlocksGrid.Visibility = items.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        NoBlocks.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void AddDays_Click(object sender, RoutedEventArgs e)
    {
        var today = DateTime.Today.ToString("dd.MM.yyyy");
        var fields = new List<FormField>
        {
            new("DateFrom", "С даты", FieldKind.Date, today, Rules.Date, hint: "дд.мм.гггг"),
            new("DateTo", "По дату (включительно)", FieldKind.Date, today, Rules.Date, hint: "дд.мм.гггг"),
            new("Reason", "Причина (видна только вам и администратору)", FieldKind.Text, "", s => s.Trim().Length > 60 ? "Не более 60 символов" : null),
        };
        OpenForm("Выходной или отпуск", fields, v => AvailabilityService.AddDaysBlock(_staffId, v));
    }

    private void AddPart_Click(object sender, RoutedEventArgs e)
    {
        var fields = new List<FormField>
        {
            new("Date", "Дата", FieldKind.Date, DateTime.Today.ToString("dd.MM.yyyy"), Rules.Date, hint: "дд.мм.гггг"),
            new("TimeFrom", "С", FieldKind.Time, "", Rules.Time, hint: "чч:мм"),
            new("TimeTo", "До", FieldKind.Time, "", Rules.Time, hint: "чч:мм"),
            new("Reason", "Причина (видна только вам и администратору)", FieldKind.Text, "", s => s.Trim().Length > 60 ? "Не более 60 символов" : null),
        };
        OpenForm("Перерыв", fields, v => AvailabilityService.AddPartBlock(_staffId, v));
    }

    private void OpenForm(string title, List<FormField> fields, Func<FormValues, SaveResult> save)
    {
        var dlg = new EditDialog(title, fields, save) { Owner = OwnerWindow };
        if (dlg.ShowDialog() == true) ReloadBlocks();
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (BlocksGrid.SelectedItem is not BlockItem item)
        {
            MessageDialog.Show(OwnerWindow, "Удаление", "Выберите блокировку в таблице.");
            return;
        }
        if (!MessageDialog.Confirm(OwnerWindow, "Удаление блокировки",
                $"Удалить блокировку «{item.Period}»?\nЭто время снова станет доступным для записи.", "Удалить", danger: true))
            return;

        var result = AvailabilityService.DeleteBlock(item.Id);
        if (!result.Ok)
        {
            MessageDialog.Show(OwnerWindow, "Удаление невозможно", string.Join("\n", result.Errors));
            return;
        }
        ReloadBlocks();
    }
}
