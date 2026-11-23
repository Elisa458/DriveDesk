using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using DriveDesk.Data;
using DriveDesk.Infrastructure;
using DriveDesk.Services;
using DriveDesk.ViewModels;

namespace DriveDesk.Views;

public partial class MainWindow : Window
{
    private sealed record NavDef(string Icon, string Title, Func<UserControl> Factory);

    private readonly Navigator _nav = new();
    private readonly List<(RadioButton Btn, NavDef Def)> _items = new();
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(15) };
    private readonly string _roleName;
    private Crumb _home = null!;

    public MainWindow()
    {
        InitializeComponent();
        var user = Session.User!;
        _roleName = user.Role switch
        {
            Role.Admin => "Администратор",
            Role.Instructor => "Инструктор",
            _ => "Курсант"
        };
        UserLogin.Text = user.Login;
        UserRole.Text = _roleName;

        BuildMenu(user.Role);
        FooterLeft.Text = $"DriveDesk v{AppInfo.Version} · БД: {(CheckDb() ? "подключена" : "нет связи")}";
        UpdateClock();
        _clock.Tick += (_, _) => UpdateClock();
        _clock.Start();

        _nav.Navigated += OnNavigated;
        AppSettings.Changed += ApplyAnimationSetting;
        Closed += (_, _) =>
        {
            _clock.Stop();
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

        var defs = new List<NavDef>
        {
            new("\uE80F", home, () => role == Role.Student ? (UserControl)new CabinetPage() : new DashboardPage()),
            new("\uE787", role == Role.Admin ? "Расписание" : "Моё расписание", () => new SchedulePage())
        };
        if (role == Role.Admin)
        {
            defs.Add(new("\uE716", "Курсанты", () => new DirectoryPage(new StudentsDef())));
            defs.Add(new("\uE77B", "Инструкторы", () => new DirectoryPage(new InstructorsDef())));
            defs.Add(new("\uE804", "Машины", () => new DirectoryPage(new VehiclesDef())));
            defs.Add(new("\uE8F1", "Группы", () => new DirectoryPage(new GroupsDef())));
            defs.Add(new("\uE8EC", "Категории", () => new DirectoryPage(new CategoriesDef())));
            defs.Add(new("\uE8A5", "Экзамены", () => new DirectoryPage(new ExamsDef())));
            defs.Add(new("\uE73E", "Допуск", () => new DirectoryPage(new AdmissionDef())));
        }
        else
        {
            defs.Add(new("\uE716", students, () => new DirectoryPage(new StudentsDef())));
            if (role == Role.Instructor)
            {
                defs.Add(new("\uE8A5", "Экзамены", () => new DirectoryPage(new ExamsDef())));
                defs.Add(new("\uE73E", "Допуск", () => new DirectoryPage(new AdmissionDef())));
            }
        }
        defs.Add(new("\uE713", "Настройки", () => new SettingsPage()));
        _home = new Crumb(home, defs[0].Factory);

        foreach (var d in defs)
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
        if (d.Title == _home.Title) _nav.Reset(_home);
        else _nav.Reset(_home, new Crumb(d.Title, d.Factory));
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
