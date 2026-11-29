using System.Windows;
using System.Windows.Controls;
using DriveDesk.Infrastructure;
using DriveDesk.Services;
using DriveDesk.Validation;

namespace DriveDesk.Views;

/// <summary>Журнал действий: кто, что и когда сделал. Фильтры по пользователю, действию, дате и тексту.</summary>
public partial class AuditPage : UserControl
{
    private const int Limit = 1000;
    private readonly bool _ready;

    public AuditPage()
    {
        InitializeComponent();
        InputMasks.AttachDate(TbFrom);
        InputMasks.AttachDate(TbTo);

        CbUser.ItemsSource = AuditViewService.UserOptions();
        CbUser.SelectedIndex = 0;
        CbAction.ItemsSource = AuditViewService.ActionOptions();
        CbAction.SelectedIndex = 0;

        _ready = true;
        Refresh();
    }

    private void Refresh()
    {
        if (!_ready) return;

        // пустая или недописанная дата = фильтр по дате не применяется
        DateTime? from = Rules.ParseDate(TbFrom.Text);
        DateTime? to = Rules.ParseDate(TbTo.Text);
        int? userId = int.TryParse(CbUser.SelectedValue as string, out var u) ? u : null;
        var action = CbAction.SelectedValue as string;
        if (string.IsNullOrEmpty(action)) action = null;

        var result = AuditViewService.Query(userId, action, from, to, TbText.Text, Limit);
        Table.ItemsSource = result.Rows;
        CountText.Text = result.Total > result.Rows.Count
            ? $"Показано {result.Rows.Count} из {result.Total}"
            : $"Записей: {result.Total}";
    }

    private void Filter_Changed(object sender, SelectionChangedEventArgs e) => Refresh();
    private void Filter_TextChanged(object sender, TextChangedEventArgs e) => Refresh();

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        TbFrom.Clear();
        TbTo.Clear();
        TbText.Clear();
        CbUser.SelectedIndex = 0;
        CbAction.SelectedIndex = 0;
        Refresh();
    }
}
