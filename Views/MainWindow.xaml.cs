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
    private sealed record NavDef(string Key, string Icon, string Title, Func<UserControl> Factory);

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
        AppSettings.Changed += ApplyAnimationSetting;
        Closed += (_, _) =>
        {
            _clock.Stop();
            _searchTimer.Stop();
            NavigationHub.Push = null;
            AppSettings.Changed -= ApplyAnimationSetting;
        };
        Loaded += (_, _) => ApplyAnimationSetting();

        _nav.Reset(_home);
    }

    // ---------- меню ----------
    private void BuildMenu(Role role)
    {
        string home = role == Role.Student ? "Мой кабинет" : "Главная";
        string students = role switch
        {
            Role.Student => "Моя карточка",
            Role.Instructor => "Мои курсанты",
            _ => "Курсанты"
        };

        _defs.Add(new("home", "\uE80F", home,
            () => role == Role.Student
                ? (UserControl)new StudentCardPage(Session.User!.StudentId ?? 0, personal: true)
                : new DashboardPage()));
        _defs.Add(new("schedule", "\uE787", role == Role.Admin ? "Расписание" : "Моё расписание",
            () => new SchedulePage()));
        // сотрудник сам управляет своим рабочим графиком и блокировками
        if (role == Role.Instructor)
            _defs.Add(new("availability", "\uE823", "Мой график", () => new StaffSchedulePage(Session.User!.InstructorId ?? 0)));

        // у курсанта своя карточка совпадает с кабинетом, отдельный пункт не нужен
        if (role != Role.Student && !Session.IsTeacher)
            _defs.Add(new("students", "\uE716", students, () => new DirectoryPage(new StudentsDef())));

        if (role == Role.Admin)
        {
            _defs.Add(new("instructors", "\uE77B", "Инструкторы", () => new DirectoryPage(new InstructorsDef())));
            _defs.Add(new("vehicles", "\uE804", "Машины", () => new DirectoryPage(new VehiclesDef())));
            _defs.Add(new("groups", "\uE8F1", "Группы", () => new DirectoryPage(new GroupsDef())));
            _defs.Add(new("categories", "\uE8EC", "Категории", () => new DirectoryPage(new CategoriesDef())));
            _defs.Add(new("payments", "\uE8C7", "Оплаты", () => new DirectoryPage(new PaymentsDef())));
            _defs.Add(new("balance", "\uE9D2", "Баланс", () => new DirectoryPage(new BalanceDef())));
        }
        if (role == Role.Admin)   // у инструктора экзамены и допуск видны в карточке курсанта
        {
            _defs.Add(new("exams", "\uE8A5", "Экзамены", () => new DirectoryPage(new ExamsDef())));
            _defs.Add(new("admission", "\uE73E", "Допуск", () => new DirectoryPage(new AdmissionDef())));
        }
        if (role != Role.Student)   // курсант скачивает свою карточку прямо в кабинете
            _defs.Add(new("reports", "\uE896", "Отчёты", () => new ReportsPage()));
        if (role == Role.Admin)
        {
            _defs.Add(new("backup", "\uE74E", "Резервные копии", () => new BackupPage()));
            _defs.Add(new("users", "\uE72E", "Пользователи", () => new DirectoryPage(new UsersDef())));
            _defs.Add(new("audit", "\uE81C", "Журнал действий", () => new AuditPage()));
        }
        _defs.Add(new("settings", "\uE713", "Настройки", () => new SettingsPage()));

        _home = new Crumb(home, _defs[0].Factory);

        foreach (var d in _defs)
        {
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
                if (_role == Role.Admin) Go("exams", () => new DirectoryPage(new ExamsDef(), h.Id));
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
