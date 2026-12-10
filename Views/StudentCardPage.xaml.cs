using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using DriveDesk.Data;
using DriveDesk.Infrastructure;
using DriveDesk.Services;
using DriveDesk.Services.Reports;
using DriveDesk.ViewModels;

namespace DriveDesk.Views;

/// <summary>
/// Карточка курсанта: профиль, прогресс, допуск, оплата, замечания, занятия и экзамены.
/// Администратор и инструктор открывают её из списка, курсант видит свою как «Мой кабинет» (personal).
/// </summary>
public partial class StudentCardPage : UserControl
{
    private readonly int _studentId;
    private readonly bool _personal;

    public StudentCardPage(int studentId, bool personal = false)
    {
        InitializeComponent();
        _studentId = studentId;
        _personal = personal;

        LessonsGrid.Columns.Add(new DataGridTextColumn
        {
            Header = "Дата и время",
            Binding = new Binding("Start") { StringFormat = "dd.MM.yyyy HH:mm" },
            Width = new DataGridLength(1.4, DataGridLengthUnitType.Star)
        });
        LessonsGrid.Columns.Add(new DataGridTextColumn
        {
            Header = "Тип",
            Binding = new Binding("Type"),
            Width = new DataGridLength(1, DataGridLengthUnitType.Star)
        });
        LessonsGrid.Columns.Add(Badges.Column("Статус", "Status", 1.4));
        LessonsGrid.Columns.Add(new DataGridTextColumn
        {
            Header = "Комментарий",
            Binding = new Binding("Comment"),
            Width = new DataGridLength(3, DataGridLengthUnitType.Star),
            ElementStyle = (Style)FindResource("CellText")
        });
        ExamsGrid.Columns.Add(Badges.Column("Результат", "Result", 1));

        Build();
    }

    private Window? OwnerWindow => Window.GetWindow(this);

    // ---------- построение страницы ----------
    private void Build()
    {
        var result = StudentCardService.Load(_studentId);
        if (result.Data == null)
        {
            BodyScroll.Visibility = Visibility.Collapsed;
            ErrorText.Visibility = Visibility.Visible;
            ErrorText.Text = result.Error ?? "Не удалось загрузить карточку";
            return;
        }
        var d = result.Data;
        var role = Session.User!.Role;
        var p = d.Progress;
        var now = DateTime.Now;
        bool showDetails = role == Role.Admin || _personal;   // суммы и подробности: не показываем инструктору

        // ----- шапка -----
        var parts = d.FullName.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        Initials.Text = string.Concat(parts.Take(2).Select(w => char.ToUpper(w[0])));
        NameText.Text = d.FullName;
        SubText.Text = $"Группа {d.GroupName} · категория {d.CategoryCode}";
        if (_personal)
        {
            Greeting.Visibility = Visibility.Visible;
            Greeting.Text = $"Здравствуйте, {(parts.Length > 1 ? parts[1] : d.FullName)}!";
        }

        Actions.Children.Clear();
        AddAction("Скачать PDF", (_, _) => Download(".pdf"));
        AddAction("Скачать Excel", (_, _) => Download(".xlsx"));
        if (role == Role.Admin) AddAction("Изменить", Edit_Click);

        // ----- данные -----
        InfoPanel.Children.Clear();
        int age = now.Year - d.BirthDate.Year - (d.BirthDate.Date > now.Date.AddYears(-(now.Year - d.BirthDate.Year)) ? 1 : 0);
        AddInfo("Телефон", d.Phone);
        AddInfo("Дата рождения", $"{d.BirthDate:dd.MM.yyyy} ({age} лет)");
        AddInfo("Инструктор", d.InstructorName.Length > 0 ? d.InstructorName : "не назначен");
        AddInfo("Зачислен", d.EnrollDate.ToString("dd.MM.yyyy"));
        int daysLeft = (p.MedicalUntil.Date - now.Date).Days;
        if (daysLeft < 0) AddInfo("Медсправка", $"просрочена ({p.MedicalUntil:dd.MM.yyyy})", "DangerBrush");
        else if (daysLeft <= 30) AddInfo("Медсправка", $"до {p.MedicalUntil:dd.MM.yyyy} (осталось {daysLeft} дн.)", "AccentTextBrush");
        else AddInfo("Медсправка", $"до {p.MedicalUntil:dd.MM.yyyy}");

        // ----- кольца прогресса -----
        Rings.Children.Clear();
        Rings.Children.Add(ProgressRings.Make(this, p.TheoryDone / Math.Max(1, p.TheoryRequired),
            $"{p.TheoryDone:0.#}/{p.TheoryRequired}", "Теория, часы", "InfoBrush"));
        Rings.Children.Add(ProgressRings.Make(this, p.DrivingDone / Math.Max(1, p.DrivingRequired),
            $"{p.DrivingDone:0.#}/{p.DrivingRequired}", "Вождение, часы", "AccentBrush"));
        int creditsPassed = new[] { ExamStage.InternalTheory, ExamStage.InternalDriving }.Count(s => p.Passed.Contains(s));
        int gaiPassedCount = new[] { ExamStage.GaiTheory, ExamStage.GaiTrack, ExamStage.GaiCity }.Count(s => p.Passed.Contains(s));
        Rings.Children.Add(ProgressRings.Make(this, creditsPassed / 2.0, $"{creditsPassed}/2", "Зачёты сданы", "SuccessBrush"));
        Rings.Children.Add(ProgressRings.Make(this, gaiPassedCount / 3.0, $"{gaiPassedCount}/3", "Экзамены ГАИ", "SuccessBrush"));
        Anim.Cascade(Rings.Children.OfType<FrameworkElement>(), 80);

        // ----- путь к экзамену: три шага, каждый открывается после предыдущего -----
        StepsPanel.Children.Clear();
        bool theoryDone = p.TheoryDone >= p.TheoryRequired;
        bool drivingDone = p.DrivingDone >= p.DrivingRequired;
        bool creditTheory = p.Passed.Contains(ExamStage.InternalTheory);
        bool creditDriving = p.Passed.Contains(ExamStage.InternalDriving);
        bool trainingDone = theoryDone && drivingDone && creditTheory && creditDriving;
        int gaiPassed = new[] { ExamStage.GaiTheory, ExamStage.GaiTrack, ExamStage.GaiCity }.Count(s => p.Passed.Contains(s));
        bool gaiDone = gaiPassed == 3;

        // обучение и зачёты идут параллельно; экзамены ГАИ открываются только после всего этого
        AddStep(1, "Обучение и зачёты",
                $"Теория {p.TheoryDone:0.#} из {p.TheoryRequired} ч · зачёт: {(creditTheory ? "сдан" : "не сдан")}\n" +
                $"Вождение {p.DrivingDone:0.#} из {p.DrivingRequired} ч · зачёт: {(creditDriving ? "сдан" : "не сдан")}",
                trainingDone ? StepState.Done : StepState.Current, null);
        AddStep(2, "Экзамены ГАИ", $"Теория, площадка, город: сдано {gaiPassed} из 3",
                gaiDone ? StepState.Done : trainingDone ? StepState.Current : StepState.Locked,
                "откроется после всего обучения и обоих зачётов");

        // ----- допуск -----
        CheckPanel.Children.Clear();
        bool admitted = false;
        if (p.NextStage == null)
        {
            AdmissionTitle.Text = "Все этапы экзаменов сданы";
            AdmissionTitle.SetResourceReference(TextBlock.ForegroundProperty, "SuccessBrush");
        }
        else
        {
            admitted = d.Checklist.All(c => c.Ok);
            string title = ExamRules.Title(p.NextStage.Value);
            string what = p.NextStage.Value is ExamStage.InternalTheory or ExamStage.InternalDriving ? "зачёту" : "экзамену";
            AdmissionTitle.Text = admitted ? $"Допущен к {what} «{title}»" : $"Следующий этап: «{title}». Допуска к {what} пока нет";
            AdmissionTitle.SetResourceReference(TextBlock.ForegroundProperty, admitted ? "SuccessBrush" : "AccentTextBrush");

            foreach (var c in d.Checklist)
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
                var mark = new TextBlock { Text = c.Ok ? "✓" : "✗", FontWeight = FontWeights.Bold, Width = 22 };
                mark.SetResourceReference(TextBlock.ForegroundProperty, c.Ok ? "SuccessBrush" : "DangerBrush");
                row.Children.Add(mark);
                row.Children.Add(new TextBlock { Text = c.Label });
                CheckPanel.Children.Add(row);
                if (!c.Ok && showDetails)
                    CheckPanel.Children.Add(new TextBlock
                    {
                        Text = c.Detail,
                        Style = (Style)FindResource("Caption"),
                        TextWrapping = TextWrapping.Wrap,
                        Margin = new Thickness(22, -2, 0, 8)
                    });
            }
        }

        // ----- правая карточка: подсказки курсанту или замечания инструкторов -----
        SidePanel.Children.Clear();
        if (_personal)
        {
            SideTitle.Text = "Подсказки";
            if (d.NextLessonStart is { } nl)
            {
                string day = nl.Date == now.Date ? "сегодня" : nl.Date == now.Date.AddDays(1) ? "завтра" : nl.ToString("dd.MM");
                AddSideLine($"Ближайшее занятие {day} в {nl:HH:mm} ({d.NextLessonType}), {(d.NextLessonType == "теория" ? "преподаватель" : "инструктор")} — {d.NextLessonInstructor}", "InfoBrush");
            }
            else AddSideLine("Ближайших занятий пока нет. Запишитесь в разделе «Моё расписание».", "MutedBrush");

            var gate = LessonService.DrivingGateMessage(_studentId);
            if (gate != null) AddSideLine(gate, "AccentTextBrush");

            if (gate == null) AddSideLine(d.Quota.RemainingMin >= LessonService.MinDuration
                    ? $"Осталось записаться на вождение: {d.Quota.RemainingMin / 60.0:0.#} из {d.Quota.RequiredMin / 60.0:0.#} ч"
                    : "Программа вождения полностью запланирована. Дополнительные занятия оформляет администратор.",
                d.Quota.RemainingMin >= LessonService.MinDuration ? "InfoBrush" : "SuccessBrush");
            if (admitted) AddSideLine("Для записи на зачёт или экзамен обратитесь к администратору автошколы.", "SuccessBrush");
            if (d.Remarks.Count > 0)
                AddSideLine($"Замечание инструктора ({d.Remarks[0].Date:dd.MM}): {d.Remarks[0].Text}", "InfoBrush");
        }
        else
        {
            SideTitle.Text = "Замечания инструкторов";
            if (d.Remarks.Count == 0)
                SidePanel.Children.Add(new TextBlock { Text = "Замечаний пока нет.", Style = (Style)FindResource("Caption") });
            foreach (var r in d.Remarks)
            {
                var item = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
                item.Children.Add(new TextBlock { Text = $"{r.Date:dd.MM.yyyy} · {r.Author}", Style = (Style)FindResource("Caption") });
                item.Children.Add(new TextBlock { Text = r.Text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
                SidePanel.Children.Add(item);
            }
        }

        // ----- оплата -----
        PayPanel.Children.Clear();
        if (d.Payments == null) PayCard.Visibility = Visibility.Collapsed;
        else
        {
            PayCard.Visibility = Visibility.Visible;
            long debt = p.DebtKop;
            AddPayLine("Стоимость обучения", $"{p.PriceKop / 100m:N2} BYN");
            AddPayLine("Оплачено", $"{p.PaidKop / 100m:N2} BYN");
            AddPayLine("Остаток к оплате", debt == 0 ? "нет, оплачено полностью" : $"{debt / 100m:N2} BYN", debt == 0 ? "SuccessBrush" : "DangerBrush");

            double frac = p.PriceKop <= 0 ? 1 : Math.Min(1.0, (double)p.PaidKop / p.PriceKop);
            var bar = new Grid { Height = 8, Margin = new Thickness(0, 6, 0, 10) };
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(frac, 0.0001), GridUnitType.Star) });
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(1 - frac, 0.0001), GridUnitType.Star) });
            var track = new Border { CornerRadius = new CornerRadius(4) };
            track.SetResourceReference(Border.BackgroundProperty, "LineBrush");
            Grid.SetColumnSpan(track, 2);
            var fill = new Border { CornerRadius = new CornerRadius(4) };
            fill.SetResourceReference(Border.BackgroundProperty, debt == 0 ? "SuccessBrush" : "AccentBrush");
            bar.Children.Add(track);
            bar.Children.Add(fill);
            PayPanel.Children.Add(bar);

            foreach (var pay in d.Payments.Take(5))
                PayPanel.Children.Add(new TextBlock
                {
                    Text = $"{pay.Date:dd.MM.yyyy} · {pay.AmountKop / 100m:N2} BYN" + (pay.Note.Length > 0 ? $" · {pay.Note}" : ""),
                    Style = (Style)FindResource("Caption"),
                    Margin = new Thickness(0, 0, 0, 3)
                });
        }

        // ----- занятия и экзамены -----
        LessonsGrid.ItemsSource = d.Lessons;
        NoLessons.Visibility = d.Lessons.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        LessonsGrid.Visibility = d.Lessons.Count == 0 ? Visibility.Collapsed : Visibility.Visible;

        ExamsGrid.ItemsSource = d.Exams;
        NoExams.Visibility = d.Exams.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ExamsGrid.Visibility = d.Exams.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    // ---------- вспомогательное ----------
    private enum StepState { Done, Current, Locked }

    private void AddStep(int number, string title, string detail, StepState state, string? lockedHint)
    {
        var row = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        string brush = state switch { StepState.Done => "SuccessBrush", StepState.Current => "AccentBrush", _ => "LineBrush" };
        var circle = new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(14), HorizontalAlignment = HorizontalAlignment.Left };
        circle.SetResourceReference(Border.BackgroundProperty, brush);
        circle.Child = new TextBlock
        {
            Text = state == StepState.Done ? "✓" : number.ToString(),
            FontWeight = FontWeights.Bold,
            Foreground = state == StepState.Locked ? null : System.Windows.Media.Brushes.Black,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        if (state == StepState.Locked)
            ((TextBlock)circle.Child).SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");

        var texts = new StackPanel();
        var titleBlock = new TextBlock { Text = title, FontWeight = FontWeights.SemiBold };
        if (state == StepState.Locked) titleBlock.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        texts.Children.Add(titleBlock);
        texts.Children.Add(new TextBlock
        {
            Text = state == StepState.Locked && lockedHint != null ? $"{detail} · {lockedHint}" : detail,
            Style = (Style)FindResource("Caption"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 0, 0)
        });

        var status = new TextBlock
        {
            Text = state switch { StepState.Done => "Пройден", StepState.Current => "Сейчас", _ => "Закрыт" },
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        };
        status.SetResourceReference(TextBlock.ForegroundProperty,
            state switch { StepState.Done => "SuccessBrush", StepState.Current => "AccentTextBrush", _ => "MutedBrush" });

        Grid.SetColumn(texts, 1);
        Grid.SetColumn(status, 2);
        row.Children.Add(circle);
        row.Children.Add(texts);
        row.Children.Add(status);
        StepsPanel.Children.Add(row);
    }

    private void AddAction(string text, RoutedEventHandler handler)
    {
        var b = new Button { Content = text, Margin = new Thickness(8, 0, 0, 0) };
        b.Click += handler;
        Actions.Children.Add(b);
    }

    private void AddInfo(string label, string value, string? brush = null)
    {
        var item = new StackPanel { Width = 210, Margin = new Thickness(0, 0, 18, 10) };
        item.Children.Add(new TextBlock { Text = label, Style = (Style)FindResource("Caption") });
        var text = new TextBlock { Text = value, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
        if (brush != null) text.SetResourceReference(TextBlock.ForegroundProperty, brush);
        item.Children.Add(text);
        InfoPanel.Children.Add(item);
    }

    private void AddSideLine(string text, string brush)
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
        SidePanel.Children.Add(row);
    }

    private void AddPayLine(string label, string value, string? brush = null)
    {
        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
        var v = new TextBlock { Text = value, FontWeight = FontWeights.SemiBold };
        if (brush != null) v.SetResourceReference(TextBlock.ForegroundProperty, brush);
        DockPanel.SetDock(v, Dock.Right);
        row.Children.Add(v);
        row.Children.Add(new TextBlock { Text = label, Style = (Style)FindResource("Caption"), VerticalAlignment = VerticalAlignment.Center });
        PayPanel.Children.Add(row);
    }

    // ---------- действия ----------
    private void Download(string ext)
    {
        var error = ReportSaver.Save(OwnerWindow, ReportService.StudentCard(_studentId), ext);
        if (error != null) MessageDialog.Show(OwnerWindow, "Отчёт", error);
    }

    private void Edit_Click(object sender, RoutedEventArgs e)
    {
        var def = new StudentsDef();
        var dlg = new EditDialog(def.EditTitle, def.BuildForm(_studentId), v => def.Save(_studentId, v))
        {
            Owner = OwnerWindow
        };
        if (dlg.ShowDialog() == true) Build();
    }
}
