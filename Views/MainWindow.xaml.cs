using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using DriveDesk.Data;
using DriveDesk.Infrastructure;
using DriveDesk.Services;
using DriveDesk.ViewModels;

namespace DriveDesk.Views;

public partial class MainWindow : Window
{
    private sealed record NavDef(string Key, string Icon, string Title, Func<UserControl> Factory, string? Group = null);

    private readonly Navigator _nav = new();
    private readonly List<(RadioButton Btn, NavDef Def)> _items = new();
    private readonly List<NavDef> _defs = new();
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(15) };
    private readonly DispatcherTimer _searchTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly string _roleName;
    private readonly Role _role;
    private Crumb _home = null!;
    private SearchHit? _firstHit;

    public MainWindow()
    {
        InitializeComponent();
        var user = Session.User!;
        _role = user.Role;
        _roleName = user.Role switch
        {
            Role.Admin => "Администратор",
            Role.Instructor => "Инструктор",
            _ => "Курсант"
        };
        UserLogin.Text = user.Login;
        UserRole.Text = _roleName;
        NavigationHub.Push = crumb => _nav.Push(crumb);
        NavigationHub.SetTab = crumb => _nav.SetTab(crumb);
        NavigationHub.Open = OpenTarget;

        // логотип ведёт на главную
        LogoPanel.MouseLeftButtonUp += (_, _) => _nav.Reset(_home);
        LogoPanel.MouseEnter += (_, _) => LogoPanel.Opacity = 0.85;
        LogoPanel.MouseLeave += (_, _) => LogoPanel.Opacity = 1;

        // курсанту общий поиск не нужен: у него мало данных, и все они на виду
        if (user.Role == Role.Student) SearchHost.Visibility = Visibility.Collapsed;

        BuildMenu(user.Role);
        FooterLeft.Text = $"DriveDesk v{AppInfo.Version} · БД: {(CheckDb() ? "подключена" : "нет связи")}";
        UpdateClock();
        _clock.Tick += (_, _) => UpdateClock();
        _clock.Start();

        _searchTimer.Tick += (_, _) => { _searchTimer.Stop(); RunSearch(); };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.K && Keyboard.Modifiers == ModifierKeys.Control)
            {
                SearchBox.Focus();
                SearchBox.SelectAll();
                e.Handled = true;
            }
        };

        _nav.Navigated += OnNavigated;
        _nav.StackChanged += () => BuildCrumbs(_nav.Stack);
        AppSettings.Changed += ApplyAnimationSetting;
        Closed += (_, _) =>
        {
            _clock.Stop();
            _searchTimer.Stop();
            NavigationHub.Push = null;
            NavigationHub.SetTab = null;
            NavigationHub.Open = null;
            AppSettings.Changed -= ApplyAnimationSetting;
        };
        Loaded += (_, _) => ApplyAnimationSetting();

        _nav.Reset(_home);
    }

    // ---------- меню ----------
    private void BuildMenu(Role role)
    {
        string home = role == Role.Student ? "Мой кабинет" : "Главная";
        void Add(string key, string icon, string title, Func<UserControl> factory, string? group = null)
            => _defs.Add(new NavDef(key, icon, title, factory, group));

        Add("home", "\uE80F", home,
            () => role == Role.Student
                ? (UserControl)new StudentCardPage(Session.User!.StudentId ?? 0, personal: true)
                : new DashboardPage());

        if (role == Role.Admin)
        {
            // у администратора пункты сгруппированы, у каждой группы свой подзаголовок
            Add("students", "\uE716", "Курсанты", () => new DirectoryPage(new StudentsDef()), "Люди");
            Add("instructors", "\uE77B", "Сотрудники", () => new DirectoryPage(new InstructorsDef()), "Люди");
            Add("users", "\uE72E", "Пользователи", () => new DirectoryPage(new UsersDef()), "Люди");

            Add("schedule", "\uE787", "Расписание", () => new SchedulePage(), "Обучение");
            Add("groups", "\uE8F1", "Группы", () => new DirectoryPage(new GroupsDef()), "Обучение");
            Add("categories", "\uE8EC", "Категории", () => new DirectoryPage(new CategoriesDef()), "Обучение");
            Add("vehicles", "\uE804", "Автомобили", () => new DirectoryPage(new VehiclesDef()), "Обучение");
            Add("exams", "\uE8A5", "Зачёты и экзамены", () => ExamsTabs(), "Обучение");

            Add("payments", "\uE8C7", "Оплаты и баланс", () => FinanceTabs(), "Финансы");

            Add("reports", "\uE896", "Отчёты", () => new ReportsPage(), "Система");
            Add("backup", "\uE74E", "Резервные копии", () => new BackupPage(), "Система");
            Add("audit", "\uE81C", "Журнал действий", () => new AuditPage(), "Система");
            Add("settings", "\uE713", "Настройки", () => new SettingsPage(), "Система");
        }
        else
        {
            Add("schedule", "\uE787", "Моё расписание", () => new SchedulePage());
            if (role == Role.Instructor)
                Add("availability", "\uE823", "Мой график", () => new StaffSchedulePage(Session.User!.InstructorId ?? 0));
            if (role == Role.Instructor && !Session.IsTeacher)
                Add("students", "\uE716", "Мои курсанты", () => new DirectoryPage(new StudentsDef()));
            if (role == Role.Instructor)
                Add("reports", "\uE896", "Отчёты", () => new ReportsPage());
            Add("settings", "\uE713", "Настройки", () => new SettingsPage());
        }

        _home = new Crumb(home, _defs[0].Factory);

        string? lastGroup = null;
        foreach (var d in _defs)
        {
            if (d.Group != null && d.Group != lastGroup)
            {
                var caption = new TextBlock
                {
                    Text = d.Group.ToUpper(),
                    FontSize = 10.5,
                    FontWeight = FontWeights.SemiBold,
                    Margin = new Thickness(26, 16, 0, 6)
                };
                caption.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
                NavPanel.Children.Add(caption);
            }
            lastGroup = d.Group;

            var rb = new RadioButton
            {
                Style = (Style)FindResource("NavItem"),
                GroupName = "Nav",
                Content = MakeNavContent(d)
            };
            rb.Click += (_, _) => OpenSection(d);
            NavPanel.Children.Add(rb);
            _items.Add((rb, d));
        }
    }

    // страницы с вкладками: активная вкладка показывается последней хлебной крошкой
    private static UserControl ExamsTabs(int? focusExamId = null, int tab = 0) => new TabsPage("Зачёты и экзамены", new[]
    {
        new TabsPage.TabDef("Результаты", () => new DirectoryPage(new ExamsDef(), focusExamId)),
        new TabsPage.TabDef("Допуск", () => new DirectoryPage(new AdmissionDef()))
    }, tab);

    private static UserControl FinanceTabs(int tab = 0) => new TabsPage("Оплаты и баланс", new[]
    {
        new TabsPage.TabDef("Платежи", () => new DirectoryPage(new PaymentsDef())),
        new TabsPage.TabDef("Баланс", () => new DirectoryPage(new BalanceDef()))
    }, tab);

    private UIElement MakeNavContent(NavDef d)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        sp.Children.Add(new TextBlock
        {
            Text = d.Icon,
            FontFamily = (System.Windows.Media.FontFamily)FindResource("IconFont"),
            FontSize = 16,
            Width = 28,
            VerticalAlignment = VerticalAlignment.Center
        });
        sp.Children.Add(new TextBlock { Text = d.Title, VerticalAlignment = VerticalAlignment.Center });
        return sp;
    }

    private void OpenSection(NavDef d)
    {
        if (d.Key == "home") _nav.Reset(_home);
        else _nav.Reset(_home, new Crumb(d.Title, d.Factory));
    }

    /// <summary>Открывает раздел по ключу с нужной страницей (используется сквозным поиском).</summary>
    /// <summary>Ссылки из блока «Требует внимания» на главной.</summary>
    private void OpenTarget(string target)
    {
        switch (target)
        {
            case "pending": Go("schedule", () => new SchedulePage(pendingOnly: true)); break;
            case "admission": Go("exams", () => ExamsTabs(null, 1)); break;
            case "debts": Go("payments", () => FinanceTabs(1)); break;
            case "students": Go("students", () => new DirectoryPage(new StudentsDef())); break;
        }
    }

    private void Go(string key, Func<UserControl> factory)
    {
        var d = _defs.FirstOrDefault(x => x.Key == key);
        if (d == null) return;
        if (key == "home") _nav.Reset(_home);
        else _nav.Reset(_home, new Crumb(d.Title, factory));
    }

    // ---------- навигация и крошки ----------
    private void OnNavigated(UserControl page, IReadOnlyList<Crumb> stack)
    {
        PageHost.Content = page;
        Anim.SlideFadeIn(page);
        BuildCrumbs(stack);

        var active = stack.Count > 1 ? stack[1].Title : stack[0].Title;
        foreach (var (btn, def) in _items) btn.IsChecked = def.Title == active;
    }

    private void BuildCrumbs(IReadOnlyList<Crumb> stack)
    {
        Crumbs.Children.Clear();
        for (int i = 0; i < stack.Count; i++)
        {
            int idx = i;
            if (i == stack.Count - 1)
            {
                Crumbs.Children.Add(new TextBlock
                {
                    Text = stack[i].Title,
                    Style = (Style)FindResource("H2"),
                    VerticalAlignment = VerticalAlignment.Center
                });
            }
            else
            {
                var link = new Button { Content = stack[i].Title, Style = (Style)FindResource("LinkButton") };
                link.Click += (_, _) => _nav.GoTo(idx);
                Crumbs.Children.Add(link);

                var sep = new TextBlock
                {
                    Text = "›",
                    FontSize = 18,
                    Margin = new Thickness(10, 0, 10, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                sep.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
                Crumbs.Children.Add(sep);
            }
        }
    }

    // ---------- сквозной поиск ----------
    private void Search_TextChanged(object sender, TextChangedEventArgs e)
    {
        SearchHint.Visibility = SearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        _searchTimer.Stop();
        if (SearchBox.Text.Trim().Length < 2)
        {
            SearchPopup.IsOpen = false;
            return;
        }
        _searchTimer.Start();   // небольшая задержка: ищем, когда человек остановился печатать
    }

    private void Search_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            SearchBox.Clear();
            SearchPopup.IsOpen = false;
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && SearchPopup.IsOpen && _firstHit != null)
        {
            OpenHit(_firstHit);
            e.Handled = true;
        }
    }

    private void RunSearch()
    {
        List<SearchGroup> groups;
        try { groups = SearchService.Search(SearchBox.Text); }
        catch (Exception ex)
        {
            AppPaths.Log(ex);
            groups = new List<SearchGroup>();
        }

        _firstHit = groups.FirstOrDefault()?.Hits.FirstOrDefault();
        SearchResults.Children.Clear();

        if (groups.Count == 0)
        {
            SearchResults.Children.Add(new TextBlock
            {
                Text = "Ничего не найдено",
                Style = (Style)FindResource("Caption"),
                Margin = new Thickness(10, 8, 10, 8)
            });
        }
        foreach (var g in groups)
        {
            var title = new TextBlock
            {
                Text = g.Title.ToUpper(),
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(10, 8, 10, 4)
            };
            title.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
            SearchResults.Children.Add(title);
            foreach (var hit in g.Hits) SearchResults.Children.Add(MakeHitRow(hit));
        }
        SearchPopup.IsOpen = true;
    }

    private UIElement MakeHitRow(SearchHit hit)
    {
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock { Text = hit.Title, TextTrimming = TextTrimming.CharacterEllipsis });
        stack.Children.Add(new TextBlock
        {
            Text = hit.Subtitle,
            Style = (Style)FindResource("Caption"),
            TextTrimming = TextTrimming.CharacterEllipsis
        });

        var row = new Border
        {
            Child = stack,
            Padding = new Thickness(10, 7, 10, 7),
            CornerRadius = new CornerRadius(8),
            Background = Brushes.Transparent,
            Cursor = Cursors.Hand
        };
        row.MouseEnter += (_, _) => row.SetResourceReference(Border.BackgroundProperty, "OverlayBrush");
        row.MouseLeave += (_, _) => row.Background = Brushes.Transparent;
        row.MouseLeftButtonUp += (_, _) => OpenHit(hit);
        return row;
    }

    /// <summary>Открывает карточку курсанта с хлебными крошками: Главная › Курсанты › Имя.</summary>
    private void OpenStudentCard(int studentId, string fullName)
    {
        var list = _defs.FirstOrDefault(x => x.Key == "students");
        if (list == null) return;
        _nav.Reset(_home, new Crumb(list.Title, list.Factory),
                   new Crumb(TextHelper.ShortName(fullName), () => new StudentCardPage(studentId)));
    }

    /// <summary>Переход к найденной записи: открывается нужный раздел, запись выделяется.</summary>
    private void OpenHit(SearchHit h)
    {
        SearchPopup.IsOpen = false;
        SearchBox.Text = "";

        switch (h.Kind)
        {
            case HitKind.Student: OpenStudentCard(h.Id, h.Title); break;
            case HitKind.Instructor: Go("instructors", () => new DirectoryPage(new InstructorsDef(), h.Id)); break;
            case HitKind.Vehicle: Go("vehicles", () => new DirectoryPage(new VehiclesDef(), h.Id)); break;
            case HitKind.Group: Go("groups", () => new DirectoryPage(new GroupsDef(), h.Id)); break;
            case HitKind.Category: Go("categories", () => new DirectoryPage(new CategoriesDef(), h.Id)); break;
            case HitKind.Lesson: Go("schedule", () => new SchedulePage(h.Date, h.Id)); break;
            case HitKind.Exam:
                if (_role == Role.Admin) Go("exams", () => ExamsTabs(h.Id));
                else if (_role == Role.Student) Go("home", () => new DashboardPage());   // свои экзамены курсант видит в кабинете
                else if (h.RelatedId != null) OpenStudentCard(h.RelatedId.Value, h.RelatedTitle ?? "Карточка");
                break;
        }
    }

    // ---------- фон ----------
    private void ApplyAnimationSetting()
    {
        var sb = (Storyboard)FindResource("RoadAnim");
        if (AppSettings.Current.AnimationsEnabled)
        {
            RoadLayer.Visibility = Visibility.Visible;
            sb.Begin(this, true);
        }
        else
        {
            sb.Stop(this);
            RoadLayer.Visibility = Visibility.Collapsed;
        }
    }

    // ---------- подвал ----------
    private static bool CheckDb()
    {
        try
        {
            using var db = new AppDbContext();
            return db.Database.CanConnect();
        }
        catch { return false; }
    }

    private void UpdateClock() => FooterRight.Text = $"{DateTime.Now:dd.MM.yyyy HH:mm} · {_roleName}";

    // ---------- кнопки ----------
    private void About_Click(object sender, RoutedEventArgs e)
        => new AboutWindow { Owner = this }.ShowDialog();

    private void Logout_Click(object sender, RoutedEventArgs e)
    {
        AuditService.Write(Session.User?.Id, "Logout", "User", "Выход");
        Session.User = null;
        new LoginWindow().Show();
        Close();
    }
}
