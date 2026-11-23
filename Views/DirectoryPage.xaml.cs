using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using DriveDesk.ViewModels;

namespace DriveDesk.Views;

/// <summary>Универсальная страница справочника: таблица + добавление, правка, удаление.</summary>
public partial class DirectoryPage : UserControl
{
    private readonly DirectoryDef _def;

    public DirectoryPage(DirectoryDef def)
    {
        InitializeComponent();
        _def = def;

        foreach (var c in def.Columns)
        {
            Table.Columns.Add(new DataGridTextColumn
            {
                Header = c.Header,
                Binding = new Binding(c.Path) { StringFormat = c.Format },
                Width = new DataGridLength(c.Width, DataGridLengthUnitType.Star),
                ElementStyle = (Style)FindResource("CellText")
            });
        }

        Toolbar.Visibility = def.CanEdit ? Visibility.Visible : Visibility.Collapsed;
        Reload();
    }

    private Window? Owner => Window.GetWindow(this);

    private void Reload()
    {
        var rows = _def.Load();
        Table.ItemsSource = rows;
        CountText.Text = $"Записей: {rows.Count}";
    }

    private void Add_Click(object sender, RoutedEventArgs e) => OpenEditor(null);

    private void Edit_Click(object sender, RoutedEventArgs e)
    {
        if (Table.SelectedItem is IRow row) OpenEditor(row.Id);
        else MessageDialog.Show(Owner, "Изменение", "Выберите запись в таблице.");
    }

    private void Table_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (_def.CanEdit && Table.SelectedItem is IRow row && IsInRow(e.OriginalSource as DependencyObject))
            OpenEditor(row.Id);
    }

    private void OpenEditor(int? id)
    {
        var fields = _def.BuildForm(id);
        var dlg = new EditDialog(id == null ? _def.NewTitle : _def.EditTitle, fields, v => _def.Save(id, v))
        {
            Owner = Owner
        };
        if (dlg.ShowDialog() != true) return;

        Reload();
        if (!string.IsNullOrEmpty(dlg.Info))
            MessageDialog.Show(Owner, "Готово", dlg.Info);
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (Table.SelectedItem is not IRow row)
        {
            MessageDialog.Show(Owner, "Удаление", "Выберите запись в таблице.");
            return;
        }

        // подтверждение удаления
        if (!MessageDialog.Confirm(Owner, "Подтверждение удаления",
                $"Удалить {_def.ItemName} «{row.Title}»?\nДействие нельзя отменить.", "Удалить", danger: true))
            return;

        var result = _def.Delete(row.Id);
        if (!result.Ok)
        {
            MessageDialog.Show(Owner, "Удаление невозможно", string.Join("\n", result.Errors));
            return;
        }
        Reload();
    }

    private static bool IsInRow(DependencyObject? d)
    {
        while (d != null)
        {
            if (d is DataGridRow) return true;
            d = d is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(d)
                : LogicalTreeHelper.GetParent(d);
        }
        return false;
    }
}
