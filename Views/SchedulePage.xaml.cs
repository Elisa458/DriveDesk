using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DriveDesk.Data;
using DriveDesk.Infrastructure;
using DriveDesk.Services;
using DriveDesk.ViewModels;

namespace DriveDesk.Views;

/// <summary>Расписание на неделю: занятия сгруппированы по дням, карточку можно выбрать и действовать над ней.</summary>
public partial class SchedulePage : UserControl
{
    private static readonly CultureInfo Ru = CultureInfo.GetCultureInfo("ru-RU");

    private DateTime _weekStart;
    private readonly Dictionary<int, LessonItem> _items = new();
    private readonly Dictionary<int, Border> _cards = new();
    private int? _selectedId;
    private readonly bool _ready;

    public SchedulePage(DateTime? focusDate = null, int? selectId = null)
    {
        InitializeComponent();
        _weekStart = Monday(focusDate ?? DateTime.Today);   // переход из сквозного поиска: неделя найденного занятия
        _selectedId = selectId;
        var role = Session.User!.Role;
        AddBtn.Visibility = role is Role.Admin or Role.Student ? Visibility.Visible : Visibility.Collapsed;
        AddBtn.Content = role == Role.Admin ? "+ Добавить занятие" : "+ Записаться";
        EditBtn.Visibility = role == Role.Admin ? Visibility.Visible : Visibility.Collapsed;
        DoneBtn.Visibility = role is Role.Admin or Role.Instructor ? Visibility.Visible : Visibility.Collapsed;
        _ready = true;
        Render();
    }

    private Window? OwnerWindow => Window.GetWindow(this);

    private static DateTime Monday(DateTime d) => d.Date.AddDays(-(((int)d.DayOfWeek + 6) % 7));

    // ---------- отрисовка ----------
    private void Render()
    {
        var from = _weekStart;
        var to = from.AddDays(7);
        RangeText.Text = $"{from:dd.MM} – {to.AddDays(-1):dd.MM.yyyy}";

        var all = LessonService.LoadRange(from, to);
        IEnumerable<LessonItem> shown = TypeFilter.SelectedIndex switch
        {
            1 => all.Where(l => l.Type == LessonType.Theory),
            2 => all.Where(l => l.Type == LessonType.Driving),
            _ => all
        };
        var list = shown.ToList();

        _items.Clear();
        _cards.Clear();
        Week.Children.Clear();
        foreach (var l in list) _items[l.Id] = l;
        if (_selectedId != null && !_items.ContainsKey(_selectedId.Value)) _selectedId = null;

        for (int d = 0; d < 7; d++)
        {
            var day = from.AddDays(d);
            bool isToday = day == DateTime.Today;

            var title = day.ToString("dddd, d MMMM", Ru);
            title = char.ToUpper(title[0]) + title[1..];
            var header = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, d == 0 ? 0 : 6, 0, 8) };
            var head = new TextBlock { Text = title, Style = (Style)FindResource("H2"), FontSize = 15 };
            header.Children.Add(head);
            if (isToday)
            {
                var badge = new TextBlock { Text = "  сегодня", FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
                badge.SetResourceReference(TextBlock.ForegroundProperty, "AccentTextBrush");
                header.Children.Add(badge);
            }
            Week.Children.Add(header);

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
        if (it.Status == LessonStatus.Cancelled) card.Opacity = 0.6;

        var statusText = it.Status switch
        {
            LessonStatus.Done => "Проведено",
            LessonStatus.Cancelled => "Отменено",
            _ => "Запланировано"
        };
        var statusBrush = it.Status switch
        {
            LessonStatus.Done => "SuccessBrush",
            LessonStatus.Cancelled => "MutedBrush",
            _ => "InfoBrush"
        };
        var typeName = it.Type == LessonType.Theory ? "Теория" : "Вождение";

        var stack = new StackPanel();
        var head = new DockPanel();
        var status = new TextBlock { Text = statusText, FontSize = 11, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        status.SetResourceReference(TextBlock.ForegroundProperty, statusBrush);
        DockPanel.SetDock(status, Dock.Right);
        head.Children.Add(status);
        head.Children.Add(new TextBlock { Text = $"{it.Start:HH:mm}–{it.End:HH:mm}", FontWeight = FontWeights.Bold, FontSize = 15 });
        stack.Children.Add(head);

        stack.Children.Add(new TextBlock
        {
            Text = $"{typeName} · {it.DurationMin} мин",
            Style = (Style)FindResource("Caption"),
            Margin = new Thickness(0, 3, 0, 6)
        });

        var who = role switch
        {
            Role.Student => TextHelper.ShortName(it.InstructorName),
            Role.Instructor => TextHelper.ShortName(it.StudentName),
            _ => $"{TextHelper.ShortName(it.StudentName)} → {TextHelper.ShortName(it.InstructorName)}"
        };
        stack.Children.Add(new TextBlock { Text = who, TextTrimming = TextTrimming.CharacterEllipsis });
        card.Child = stack;

        var tip = $"{it.Start:dd.MM.yyyy HH:mm}, {typeName.ToLower()}\nКурсант: {it.StudentName}\nИнструктор: {it.InstructorName}";
        if (it.Vehicle.Length > 0) tip += $"\nАвтомобиль: {it.Vehicle}";
        if (!string.IsNullOrEmpty(it.Comment)) tip += $"\nКомментарий: {it.Comment}";
        card.ToolTip = tip;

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
        CancelBtn.IsEnabled = sel != null && LessonService.CanCancel(sel);
    }

    // ---------- навигация ----------
    private void Prev_Click(object sender, RoutedEventArgs e) { _weekStart = _weekStart.AddDays(-7); Render(); }
    private void Next_Click(object sender, RoutedEventArgs e) { _weekStart = _weekStart.AddDays(7); Render(); }
    private void Today_Click(object sender, RoutedEventArgs e) { _weekStart = Monday(DateTime.Today); Render(); }
    private void Filter_Changed(object sender, SelectionChangedEventArgs e) { if (_ready) Render(); }

    // ---------- действия ----------
    private void Add_Click(object sender, RoutedEventArgs e) => OpenDialog(null);

    private void Edit_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is { } sel) OpenDialog(sel);
    }

    private void OpenDialog(LessonItem? existing)
    {
        var dlg = new LessonDialog(existing) { Owner = OwnerWindow };
        if (dlg.ShowDialog() != true) return;
        if (dlg.ResultStart is { } start) _weekStart = Monday(start);   // показываем неделю нового занятия
        Render();
    }

    private void Done_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } sel) return;
        var fields = new List<FormField>
        {
            new("Comment", "Комментарий (необязательно)", FieldKind.Memo, sel.Comment ?? "")
        };
        var dlg = new EditDialog("Занятие проведено", fields, v => LessonService.MarkDone(sel.Id, v["Comment"]))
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

        var result = LessonService.Cancel(sel.Id);
        if (!result.Ok)
        {
            MessageDialog.Show(OwnerWindow, "Отмена невозможна", string.Join("\n", result.Errors));
            return;
        }
        Render();
    }
}
