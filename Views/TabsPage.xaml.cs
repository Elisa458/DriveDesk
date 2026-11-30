using System.Windows;
using System.Windows.Controls;
using DriveDesk.Infrastructure;

namespace DriveDesk.Views;

/// <summary>Страница с вкладками (например, «Экзамены» и «Допуск»). Открытая вкладка показывается последней хлебной крошкой.</summary>
public partial class TabsPage : UserControl
{
    public record TabDef(string Header, Func<UserControl> Factory);

    private readonly string _section;
    private readonly TabDef[] _tabs;
    private readonly int _initial;
    private readonly List<RadioButton> _buttons = new();
    private bool _started;

    public TabsPage(string section, TabDef[] tabs, int selected = 0)
    {
        InitializeComponent();
        _section = section;
        _tabs = tabs;
        _initial = Math.Clamp(selected, 0, tabs.Length - 1);

        for (int i = 0; i < tabs.Length; i++)
        {
            int index = i;
            var rb = new RadioButton { Content = tabs[i].Header, Style = (Style)FindResource("SegmentRadio") };
            rb.Click += (_, _) => Select(index, animate: true);
            TabBar.Children.Add(rb);
            _buttons.Add(rb);
        }

        // вкладка выбирается после загрузки, когда страница уже в стеке навигации
        Loaded += (_, _) =>
        {
            if (_started) return;
            _started = true;
            Select(_initial, animate: false);
        };
    }

    private void Select(int index, bool animate)
    {
        _buttons[index].IsChecked = true;
        var content = _tabs[index].Factory();
        Host.Content = content;
        if (animate) Anim.SlideFadeIn(content, 8, 200);

        int i = index;
        NavigationHub.SetTab?.Invoke(new Crumb(_tabs[index].Header, () => new TabsPage(_section, _tabs, i), IsTab: true));
    }
}
