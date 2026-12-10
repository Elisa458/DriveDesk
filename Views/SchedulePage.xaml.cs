using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DriveDesk.Data;
using DriveDesk.Infrastructure;
using DriveDesk.Services;
using DriveDesk.ViewModels;

namespace DriveDesk.Views;

/// <summary>Расписание на неделю: занятия по дням, запись прямо из заголовка дня, детали выбранного занятия.</summary>
public partial class SchedulePage : UserControl
{
    private static readonly CultureInfo Ru = CultureInfo.GetCultureInfo("ru-RU");

    private DateTime _weekStart;
    private readonly Dictionary<int, LessonItem> _items = new();
    private readonly Dictionary<int, Border> _cards = new();
    private int? _selectedId;
    private int? _myStudentId;
    private int? _myInstructorId;
    private DrivingQuota? _quota;
    private string? _gate;   // причина, по которой запись на вождение пока закрыта
    private int? _myStaffId;
    private readonly bool _ready;

    public SchedulePage(DateTime? focusDate = null, int? selectId = null, bool pendingOnly = false)
    {
        InitializeComponent();
        _weekStart = Monday(focusDate ?? DateTime.Today);   // переход из поиска: неделя найденного занятия
        _selectedId = selectId;

        var role = Session.User!.Role;
        AddBtn.Visibility = role is Role.Admin or Role.Student ? Visibility.Visible : Visibility.Collapsed;
        AddBtn.Content = role == Role.Admin ? "+ Вождение" : "+ Записаться";
        TheoryBtn.Visibility = role == Role.Admin ? Visibility.Visible : Visibility.Collapsed;
        EditBtn.Visibility = role == Role.Admin ? Visibility.Visible : Visibility.Collapsed;
        DoneBtn.Visibility = role is Role.Admin or Role.Instructor ? Visibility.Visible : Visibility.Collapsed;
        MissedBtn.Visibility = DoneBtn.Visibility;

        if (role == Role.Student)
        {
            using var db = new AppDbContext();
            var st = db.Students.Find(Session.User.StudentId ?? 0);
            _myStudentId = st?.Id;
            _myInstructorId = st?.InstructorId;
            if (st != null) _quota = LessonService.GetQuota(db, st.Id);
        }

        if (role == Role.Instructor) _myStaffId = Session.User.InstructorId;

        // администратору: фильтры по сотруднику, группе и «ждут отметки»
        if (role == Role.Admin)
        {
            AdminFilters.Visibility = Visibility.Visible;
            using var fdb = new AppDbContext();
            var staff = new List<Option> { new("", "Все сотрудники") };
            staff.AddRange(fdb.Instructors.OrderBy(i => i.FullName).ToList()
                .Select(i => new Option(i.Id.ToString(), (i.Kind == StaffKind.Teacher ? "Преподаватель · " : "") + i.FullName)));
            StaffFilter.ItemsSource = staff;
            StaffFilter.SelectedIndex = 0;

            var groups = new List<Option> { new("", "Все группы") };
            groups.AddRange(fdb.Groups.OrderBy(g => g.Name).ToList().Select(g => new Option(g.Name, g.Name)));
            GroupFilter.ItemsSource = groups;
            GroupFilter.SelectedIndex = 0;

            PendingOnly.IsChecked = pendingOnly;
        }

        _ready = true;
        Render();
    }

    private Window? OwnerWindow => Window.GetWindow(this);

    private static DateTime Monday(DateTime d) => d.Date.AddDays(-(((int)d.DayOfWeek + 6) % 7));

    /// <summary>Статус для показа: запланированное занятие, время которого уже наступило, ожидает отметки.</summary>
    private static (string Text, string Brush) StatusInfo(LessonItem it) => it.Status switch
    {
        LessonStatus.Done => ("Проведено", "SuccessBrush"),
        LessonStatus.Cancelled => ("Отменено", "MutedBrush"),
        LessonStatus.Missed => ("Пропущено", "DangerBrush"),
        _ => it.Start <= DateTime.Now ? ("Ожидает отметки", "AccentTextBrush") : ("Запланировано", "InfoBrush")
    };

    // ---------- отрисовка недели ----------
    private void Render()
    {
        var from = _weekStart;
        var to = from.AddDays(7);
        RangeText.Text = $"{from:dd.MM} – {to.AddDays(-1):dd.MM.yyyy}";
        ThisWeekBtn.IsEnabled = from != Monday(DateTime.Today);   // уже на текущей неделе: кнопка не нужна

        if (_myStudentId != null)
        {
            _quota = LessonService.GetQuota(_myStudentId.Value);
            _gate = LessonService.DrivingGateMessage(_myStudentId.Value);
        }

        var all = LessonService.LoadRange(from, to);
        IEnumerable<LessonItem> shown = TypeFilter.SelectedIndex switch
        {
            1 => all.Where(l => l.Type == LessonType.Theory),
            2 => all.Where(l => l.Type == LessonType.Driving),
            _ => all
        };
        var list = shown.ToList();

        // фильтры администратора
        if (StaffFilter.SelectedValue is string sf && int.TryParse(sf, out var staffId))
            list = list.Where(l => l.InstructorId == staffId).ToList();
        if (GroupFilter.SelectedValue is string gf && gf.Length > 0)
            list = list.Where(l => l.IsSession ? l.GroupsText.Split(", ").Contains(gf) : l.GroupName == gf).ToList();
        if (PendingOnly.IsChecked == true)
            list = list.Where(l => l.Status == LessonStatus.Planned && l.Start <= DateTime.Now).ToList();

        _items.Clear();
        _cards.Clear();
        Week.Children.Clear();
        foreach (var l in list) _items[l.Id] = l;
        if (_selectedId != null && !_items.ContainsKey(_selectedId.Value)) _selectedId = null;

        for (int d = 0; d < 7; d++)
        {
            var day = from.AddDays(d);
            bool isToday = day == DateTime.Today;

            var header = new DockPanel { Margin = new Thickness(0, d == 0 ? 0 : 6, 0, 8), LastChildFill = true };
            AddBookingControls(header, day);

            var title = day.ToString("dddd, d MMMM", Ru);
            title = char.ToUpper(title[0]) + title[1..];
            var titlePanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            titlePanel.Children.Add(new TextBlock { Text = title, Style = (Style)FindResource("H2"), FontSize = 15 });
            if (isToday)
            {
                var badge = new TextBlock { Text = "  сегодня", FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
                badge.SetResourceReference(TextBlock.ForegroundProperty, "AccentTextBrush");
                titlePanel.Children.Add(badge);
            }
            header.Children.Add(titlePanel);
            Week.Children.Add(header);

            // сотруднику показываем, почему день или время недоступны для записи
            if (_myStaffId != null)
                foreach (var note in AvailabilityService.DayNotes(_myStaffId.Value, day))
                {
                    var noteText = new TextBlock { Text = note, FontSize = 12, Margin = new Thickness(0, 0, 0, 6) };
                    noteText.SetResourceReference(TextBlock.ForegroundProperty, "AccentTextBrush");
                    Week.Children.Add(noteText);
                }

            var items = list.Where(l => l.Start.Date == day).ToList();
            if (items.Count == 0)
            {
                Week.Children.Add(new TextBlock
                {
                    Text = "Занятий нет",
                    Style = (Style)FindResource("Caption"),
                    Margin = new Thickness(0, 0, 0, 12)
                });
                continue;
            }
            var wrap = new WrapPanel();
            foreach (var it in items) wrap.Children.Add(MakeCard(it));
            Week.Children.Add(wrap);
        }

        UpdateButtons();
        if (_selectedId != null && _cards.TryGetValue(_selectedId.Value, out var selCard))
            Dispatcher.BeginInvoke(new Action(() => selCard.BringIntoView()),
                System.Windows.Threading.DispatcherPriority.Loaded);
        Anim.Cascade(_cards.Values, 25);
    }

    /// <summary>Кнопка записи в заголовке дня: открывает окно записи сразу на эту дату.</summary>
    private void AddBookingControls(DockPanel header, DateTime day)
    {
        var role = Session.User!.Role;
        if (role == Role.Instructor || day.Date < DateTime.Today) return;

        var btn = new Button
        {
            Content = role == Role.Admin ? "+ Вождение" : "+ Записаться",
            FontSize = 12,
            Padding = new Thickness(12, 5, 12, 5)
        };
        DockPanel.SetDock(btn, Dock.Right);
        btn.Click += (_, _) => OpenDialog(null, day);

        TextBlock? info = null;
        if (role == Role.Student)
        {
            if (_myStudentId == null || _myInstructorId == null)
            {
                btn.IsEnabled = false;
                btn.ToolTip = "За вами не закреплён инструктор";
            }
            else if (_gate != null)
            {
                btn.IsEnabled = false;
                btn.ToolTip = _gate;
                info = new TextBlock
                {
                    Text = "Запись откроется после части теории",
                    Style = (Style)FindResource("Caption"),
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 12, 0)
                };
            }
            else
            {
                // сколько свободных окон по часу у инструктора в этот день
                bool quotaDone = _quota != null && _quota.RemainingMin < LessonService.MinDuration;
                int free = quotaDone ? 0 : LessonService.FreeSlots(_myStudentId.Value, _myInstructorId.Value,
                                                   LessonType.Driving, day, Math.Min(60, _quota?.RemainingMin ?? 60), null).Slots.Count;
                info = new TextBlock
                {
                    Text = quotaDone ? "Норма вождения набрана" : free > 0 ? $"Свободно: {free}" : "Свободного времени нет",
                    Style = (Style)FindResource("Caption"),
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 12, 0)
                };
                if (free == 0)
                {
                    btn.IsEnabled = false;
                    btn.ToolTip = quotaDone
                        ? "Все часы вождения по программе проведены или запланированы. Дополнительные занятия оформляет администратор."
                        : "На этот день свободного времени нет";
                }
            }
        }

        header.Children.Add(btn);
        if (role == Role.Admin)
        {
            var theoryBtn = new Button { Content = "+ Теория", FontSize = 12, Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(0, 0, 8, 0) };
            DockPanel.SetDock(theoryBtn, Dock.Right);
            theoryBtn.Click += (_, _) => OpenTheoryDialog(null, day);
            header.Children.Add(theoryBtn);
        }
        if (info != null)
        {
            DockPanel.SetDock(info, Dock.Right);
            header.Children.Add(info);
        }
    }

    private static string SessionWho(LessonItem it, Role role) => role switch
    {
        Role.Student => TextHelper.ShortName(it.InstructorName),
        Role.Instructor => it.GroupsText,
        _ => $"{it.GroupsText} → {TextHelper.ShortName(it.InstructorName)}"
    };

    private Border MakeCard(LessonItem it)
    {
        var role = Session.User!.Role;
        var card = new Border
        {
            Width = 225,
            Margin = new Thickness(0, 0, 12, 12),
            Padding = new Thickness(12, 10, 12, 10),
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1.5),
            Cursor = Cursors.Hand
        };
        card.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
        card.SetResourceReference(Border.BorderBrushProperty, it.Id == _selectedId ? "AccentBrush" : "LineBrush");
        if (it.Status is LessonStatus.Cancelled or LessonStatus.Missed) card.Opacity = 0.65;

        var typeName = it.Type == LessonType.Theory ? "Теория" : "Вождение";

        var stack = new StackPanel();

        // цветная полоска типа занятия: вождение жёлтая, теория синяя
        var typeBar = new Border { Height = 4, Width = 34, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 8) };
        typeBar.SetResourceReference(Border.BackgroundProperty, it.Type == LessonType.Theory ? "InfoBrush" : "AccentBrush");
        stack.Children.Add(typeBar);

        var head = new DockPanel();
        var (statusText, statusBrush) = StatusInfo(it);
        var status = new TextBlock { Text = statusText, FontSize = 11, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        status.SetResourceReference(TextBlock.ForegroundProperty, statusBrush);
        DockPanel.SetDock(status, Dock.Right);
        head.Children.Add(status);
        head.Children.Add(new TextBlock { Text = $"{it.Start:HH:mm}–{it.End:HH:mm}", FontWeight = FontWeights.Bold, FontSize = 15 });
        stack.Children.Add(head);

        var typeLabel = new TextBlock
        {
            Text = $"{typeName.ToUpper()} · {it.DurationMin} мин" + (it.IsExtra ? " · ДОП." : ""),
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 3, 0, 6)
        };
        typeLabel.SetResourceReference(TextBlock.ForegroundProperty, it.Type == LessonType.Theory ? "InfoBrush" : "AccentTextBrush");
        stack.Children.Add(typeLabel);

        if (it.IsSession)
            stack.Children.Add(new TextBlock
            {
                Text = it.Topic,
                FontWeight = FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 0, 0, 3)
            });
        var who = it.IsSession ? SessionWho(it, role) : role switch
        {
            Role.Student => TextHelper.ShortName(it.InstructorName),
            Role.Instructor => TextHelper.ShortName(it.StudentName),
            _ => $"{TextHelper.ShortName(it.StudentName)} → {TextHelper.ShortName(it.InstructorName)}"
        };
        stack.Children.Add(new TextBlock { Text = who, TextTrimming = TextTrimming.CharacterEllipsis });

        if (!string.IsNullOrWhiteSpace(it.Comment))
        {
            var note = new TextBlock { Text = "Есть комментарий", FontSize = 11, Margin = new Thickness(0, 6, 0, 0) };
            note.SetResourceReference(TextBlock.ForegroundProperty, "AccentTextBrush");
            stack.Children.Add(note);
        }
        card.Child = stack;

        card.MouseLeftButtonDown += (_, _) => Select(it.Id);
        _cards[it.Id] = card;
        return card;
    }

    private void Select(int id)
    {
        _selectedId = id;
        foreach (var kv in _cards)
            kv.Value.SetResourceReference(Border.BorderBrushProperty, kv.Key == id ? "AccentBrush" : "LineBrush");
        UpdateButtons();
    }

    private LessonItem? Selected
        => _selectedId != null && _items.TryGetValue(_selectedId.Value, out var s) ? s : null;

    private void UpdateButtons()
    {
        var sel = Selected;
        EditBtn.IsEnabled = sel != null && LessonService.CanEdit(sel);
        DoneBtn.IsEnabled = sel != null && LessonService.CanMarkDone(sel);
        MissedBtn.IsEnabled = sel != null && LessonService.CanMarkMissed(sel);
        CancelBtn.IsEnabled = sel != null && LessonService.CanCancel(sel);
        // подсказка, почему отмена недоступна (например, до занятия меньше 12 часов)
        CancelBtn.ToolTip = sel != null && !CancelBtn.IsEnabled ? LessonService.WhyCannotCancel(sel) : null;
        UpdateDetails();
    }

    // ---------- детали занятия ----------
    private void AddRow(string label, string value, string? brush = null)
    {
        var row = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
        row.Children.Add(new TextBlock { Text = label, Style = (Style)FindResource("Caption") });
        var text = new TextBlock { Text = value, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
        if (brush != null)
        {
            text.FontWeight = FontWeights.SemiBold;
            text.SetResourceReference(TextBlock.ForegroundProperty, brush);
        }
        row.Children.Add(text);
        DetailsPanel.Children.Add(row);
    }

    private void UpdateDetails()
    {
        var sel = Selected;
        if (sel == null)
        {
            DetailsCard.Visibility = Visibility.Collapsed;
            Week.Margin = new Thickness(0, 0, 12, 0);
            return;
        }
        DetailsCard.Visibility = Visibility.Visible;
        Week.Margin = new Thickness(0, 0, 326, 0);   // освобождаем место справа под панель деталей
        DetailsPanel.Children.Clear();
        var role = Session.User!.Role;

        DetailsPanel.Children.Add(new TextBlock { Text = "Детали занятия", Style = (Style)FindResource("H2") });
        AddRow("Дата", sel.Start.ToString("dddd, d MMMM yyyy", Ru));
        AddRow("Время", $"{sel.Start:HH:mm}–{sel.End:HH:mm} ({sel.DurationMin} мин)");
        AddRow("Тип", sel.Type == LessonType.Theory ? "Теория" : "Вождение");
        if (sel.IsSession) AddRow("Тема", sel.Topic);
        var (stText, stBrush) = StatusInfo(sel);
        AddRow("Статус", stText, stBrush);
        if (sel.IsExtra) AddRow("Особенность", "Дополнительное занятие сверх нормы");
        if (sel.IsSession)
        {
            AddRow(sel.StudentName.Contains(',') ? "Группы" : "Группа", sel.GroupsText);
            if (role != Role.Instructor) AddRow("Преподаватель", sel.InstructorName);
        }
        else
        {
            if (role != Role.Student) AddRow("Курсант", sel.StudentName);
            if (role != Role.Instructor && sel.InstructorName.Length > 0) AddRow("Инструктор", sel.InstructorName);
        }
        if (sel.Vehicle.Length > 0) AddRow("Автомобиль", sel.Vehicle);

        // комментарий виден курсанту как замечания инструктора
        string title = role == Role.Student ? (sel.IsSession ? "Комментарий преподавателя" : "Замечания инструктора") : sel.Status == LessonStatus.Missed ? "Причина" : "Комментарий";
        string text = !string.IsNullOrWhiteSpace(sel.Comment) ? sel.Comment!
                    : sel.Status == LessonStatus.Planned ? "Появится после занятия."
                    : sel.Status == LessonStatus.Cancelled ? "Занятие отменено."
                    : "Комментария нет.";
        AddRow(title, text);
    }

    // ---------- навигация ----------
    private void Prev_Click(object sender, RoutedEventArgs e) { _weekStart = _weekStart.AddDays(-7); Render(); }
    private void Next_Click(object sender, RoutedEventArgs e) { _weekStart = _weekStart.AddDays(7); Render(); }
    private void Today_Click(object sender, RoutedEventArgs e) { _weekStart = Monday(DateTime.Today); Render(); }
    private void Filter_Changed(object sender, SelectionChangedEventArgs e) { if (_ready) Render(); }
    private void Pending_Changed(object sender, RoutedEventArgs e) { if (_ready) Render(); }

    // ---------- действия ----------
    private void Add_Click(object sender, RoutedEventArgs e) => OpenDialog(null, null);

    private void Edit_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } sel) return;
        if (sel.IsSession) OpenTheoryDialog(sel, null);
        else OpenDialog(sel, null);
    }

    private void Theory_Click(object sender, RoutedEventArgs e) => OpenTheoryDialog(null, null);

    private void OpenTheoryDialog(LessonItem? existing, DateTime? presetDate)
    {
        var dlg = new TheoryDialog(existing, presetDate) { Owner = OwnerWindow };
        if (dlg.ShowDialog() != true) return;
        if (dlg.ResultStart is { } start) _weekStart = Monday(start);
        Render();
    }

    private void OpenDialog(LessonItem? existing, DateTime? presetDate)
    {
        var dlg = new LessonDialog(existing, presetDate) { Owner = OwnerWindow };
        if (dlg.ShowDialog() != true) return;
        if (dlg.ResultStart is { } start) _weekStart = Monday(start);   // показываем неделю нового занятия
        Render();
    }

    private void Done_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } sel) return;
        var fields = new List<FormField>
        {
            new("Comment", "Комментарий для курсанта (необязательно)", FieldKind.Memo, sel.Comment ?? "")
        };
        var dlg = new EditDialog("Занятие проведено", fields, v => sel.IsSession ? TheoryService.MarkDone(sel.SessionId, v["Comment"]) : LessonService.MarkDone(sel.Id, v["Comment"]))
        {
            Owner = OwnerWindow
        };
        if (dlg.ShowDialog() == true) Render();
    }

    private void Missed_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } sel) return;
        var fields = new List<FormField>
        {
            new("Comment", "Причина (необязательно)", FieldKind.Memo, sel.Comment ?? "")
        };
        var dlg = new EditDialog("Занятие пропущено", fields, v => LessonService.MarkMissed(sel.Id, v["Comment"]))
        {
            Owner = OwnerWindow
        };
        if (dlg.ShowDialog() == true) Render();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } sel) return;
        var text = $"Отменить занятие {sel.Start:dd.MM.yyyy} в {sel.Start:HH:mm}?";
        if (Session.User!.Role == Role.Student)
            text += $"\n\nОтмена возможна не позднее чем за {AppSettings.Current.CancelHours} ч до начала.";

        if (!MessageDialog.Confirm(OwnerWindow, "Отмена занятия", text, "Отменить занятие", danger: true)) return;

        var result = sel.IsSession ? TheoryService.Cancel(sel.SessionId) : LessonService.Cancel(sel.Id);
        if (!result.Ok)
        {
            MessageDialog.Show(OwnerWindow, "Отмена невозможна", string.Join("\n", result.Errors));
            return;
        }
        Render();
    }
}
