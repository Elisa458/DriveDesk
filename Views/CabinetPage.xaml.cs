using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using DriveDesk.Data;
using DriveDesk.Infrastructure;
using DriveDesk.Services;

namespace DriveDesk.Views;

/// <summary>Личный кабинет курсанта: прогресс, допуск к экзамену, подсказки, история экзаменов.</summary>
public partial class CabinetPage : UserControl
{
    public CabinetPage()
    {
        InitializeComponent();
        ExamsGrid.Columns.Add(Badges.Column("Результат", "Result", 1));
        var u = Session.User!;
        var now = DateTime.Now;

        using var db = new AppDbContext();
        int sid = u.StudentId ?? 0;
        if (!db.Students.Any(s => s.Id == sid))
        {
            Greeting.Text = "Карточка курсанта не найдена";
            SubGreeting.Text = "Обратитесь к администратору.";
            AdmissionCard.Visibility = Visibility.Collapsed;
            HintsCard.Visibility = Visibility.Collapsed;
            return;
        }

        var p = ProgressService.Evaluate(db, sid);
        var parts = p.FullName.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        Greeting.Text = $"Здравствуйте, {(parts.Length > 1 ? parts[1] : p.FullName)}!";
        SubGreeting.Text = $"Группа {p.GroupName} · категория {p.CategoryCode} · " +
                           now.ToString("d MMMM", CultureInfo.GetCultureInfo("ru-RU"));

        // ----- кольца прогресса -----
        Rings.Children.Add(MakeRing(p.TheoryDone / Math.Max(1, p.TheoryRequired),
            $"{p.TheoryDone:0.#}/{p.TheoryRequired}", "Теория, часы", "InfoBrush"));
        Rings.Children.Add(MakeRing(p.DrivingDone / Math.Max(1, p.DrivingRequired),
            $"{p.DrivingDone:0.#}/{p.DrivingRequired}", "Вождение, часы", "AccentBrush"));
        int stages = ExamRules.AllStages.Length;
        Rings.Children.Add(MakeRing((double)p.Passed.Count / stages,
            $"{p.Passed.Count}/{stages}", "Экзамены сданы", "SuccessBrush"));

        // ----- допуск по чек-листу -----
        var hints = new List<(string Text, string Brush)>();
        var next = db.Lessons
            .Where(l => l.StudentId == sid && l.Status == LessonStatus.Planned && l.StartTime >= now)
            .OrderBy(l => l.StartTime)
            .Select(l => new { l.StartTime, l.Type, Instructor = l.Instructor != null ? l.Instructor.FullName : "" })
            .FirstOrDefault();
        if (next != null)
        {
            string day = next.StartTime.Date == now.Date ? "сегодня"
                       : next.StartTime.Date == now.Date.AddDays(1) ? "завтра"
                       : next.StartTime.ToString("dd.MM");
            string kind = next.Type == LessonType.Theory ? "теория" : "вождение";
            hints.Add(($"Ближайшее занятие {day} в {next.StartTime:HH:mm} ({kind}), инструктор — {TextHelper.ShortName(next.Instructor)}", "InfoBrush"));
        }
        else hints.Add(("Запланированных занятий нет. Запишитесь в разделе «Моё расписание».", "MutedBrush"));

        var remark = db.Lessons
            .Where(l => l.StudentId == sid && l.Status == LessonStatus.Done && l.Comment != null)
            .OrderByDescending(l => l.StartTime)
            .Select(l => new { l.StartTime, l.Comment })
            .FirstOrDefault();
        if (remark != null)
            hints.Add(($"Замечание инструктора ({remark.StartTime:dd.MM}): {remark.Comment}", "InfoBrush"));

        var quota = LessonService.GetQuota(db, sid);
        hints.Add(quota.RemainingMin >= LessonService.MinDuration
            ? ($"Осталось записаться на вождение: {quota.RemainingMin / 60.0:0.#} из {quota.RequiredMin / 60.0:0.#} ч", "InfoBrush")
            : ("Программа вождения полностью запланирована. Дополнительные занятия оформляет администратор.", "SuccessBrush"));

        if (p.NextStage == null)
        {
            AdmissionTitle.Text = "Все этапы экзаменов сданы. Поздравляем!";
            AdmissionTitle.SetResourceReference(TextBlock.ForegroundProperty, "SuccessBrush");
        }
        else
        {
            var items = ProgressService.Checklist(p.NextStage.Value, p, DateTime.Today);
            bool admitted = items.All(c => c.Ok);
            string title = ExamRules.Title(p.NextStage.Value);
            AdmissionTitle.Text = admitted ? $"Вы допущены к экзамену «{title}»" : $"Следующий этап: «{title}». Допуска пока нет";
            AdmissionTitle.SetResourceReference(TextBlock.ForegroundProperty, admitted ? "SuccessBrush" : "AccentTextBrush");

            foreach (var c in items)
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
                var mark = new TextBlock { Text = c.Ok ? "✓" : "✗", FontWeight = FontWeights.Bold, Width = 22 };
                mark.SetResourceReference(TextBlock.ForegroundProperty, c.Ok ? "SuccessBrush" : "DangerBrush");
                row.Children.Add(mark);
                row.Children.Add(new TextBlock { Text = c.Label });
                CheckPanel.Children.Add(row);
                if (!c.Ok) hints.Add((c.Detail, "AccentTextBrush"));
            }
            if (admitted)
                hints.Add(("Для назначения даты экзамена обратитесь к администратору автошколы.", "SuccessBrush"));
        }

        int daysLeft = (p.MedicalUntil.Date - now.Date).Days;
        if (daysLeft < 0) hints.Add(($"Медсправка просрочена ({p.MedicalUntil:dd.MM.yyyy}). Нужна новая.", "DangerBrush"));
        else if (daysLeft <= 30) hints.Add(($"Медсправка истекает через {daysLeft} дн. ({p.MedicalUntil:dd.MM.yyyy})", "AccentTextBrush"));

        foreach (var (text, brush) in hints)
        {
            var row = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var dot = new TextBlock { Text = "•", FontWeight = FontWeights.Bold };
            dot.SetResourceReference(TextBlock.ForegroundProperty, brush);
            var tb = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap };
            Grid.SetColumn(tb, 1);
            row.Children.Add(dot);
            row.Children.Add(tb);
            HintsPanel.Children.Add(row);
        }

        // ----- история экзаменов -----
        var exams = ExamService.Load(sid);
        ExamsGrid.ItemsSource = exams;
        if (exams.Count == 0)
        {
            ExamsGrid.Visibility = Visibility.Collapsed;
            NoExams.Visibility = Visibility.Visible;
        }

        Anim.Cascade(Rings.Children.OfType<FrameworkElement>(), 80);
    }

    /// <summary>Кольцо прогресса: окружность с пунктиром, заполнение анимируется смещением пунктира.</summary>
    private UIElement MakeRing(double fraction, string center, string caption, string brushKey)
    {
        const double D = 112, T = 11;
        fraction = Math.Max(0, Math.Min(1, fraction));

        var card = new Border { Style = (Style)FindResource("Card"), Margin = new Thickness(6, 0, 6, 0) };
        var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
        var ring = new Grid { Width = D, Height = D, Margin = new Thickness(0, 4, 0, 10) };

        var back = new Ellipse { Width = D - T, Height = D - T, StrokeThickness = T };
        back.SetResourceReference(Shape.StrokeProperty, "LineBrush");
        ring.Children.Add(back);

        if (fraction > 0)
        {
            double c = Math.PI * (D - T) / T;   // длина окружности в единицах толщины линии
            var front = new Ellipse
            {
                Width = D - T,
                Height = D - T,
                StrokeThickness = T,
                StrokeDashArray = new DoubleCollection { c, c },
                StrokeDashCap = PenLineCap.Round,
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = new RotateTransform(-90)   // старт сверху
            };
            front.SetResourceReference(Shape.StrokeProperty, brushKey);
            double target = c * (1 - fraction);
            if (AppSettings.Current.AnimationsEnabled)
            {
                front.StrokeDashOffset = c;
                front.BeginAnimation(Shape.StrokeDashOffsetProperty,
                    new DoubleAnimation(c, target, TimeSpan.FromMilliseconds(900))
                    { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            }
            else front.StrokeDashOffset = target;
            ring.Children.Add(front);
        }

        ring.Children.Add(new TextBlock
        {
            Text = center,
            FontFamily = (System.Windows.Media.FontFamily)FindResource("HeadingFont"),
            FontWeight = FontWeights.Bold,
            FontSize = 20,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        });

        stack.Children.Add(ring);
        var cap = new TextBlock { Text = caption, Style = (Style)FindResource("Caption"), HorizontalAlignment = HorizontalAlignment.Center };
        stack.Children.Add(cap);
        card.Child = stack;
        return card;
    }
}
