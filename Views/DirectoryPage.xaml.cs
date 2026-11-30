using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using DriveDesk.Infrastructure;
using DriveDesk.ViewModels;

namespace DriveDesk.Views;

/// <summary>
/// Универсальная страница справочника: таблица, добавление, правка, удаление,
/// фильтр по тексту и по значению, сортировка кликом по заголовку колонки.
/// </summary>
public partial class DirectoryPage : UserControl
{
    private readonly DirectoryDef _def;
    private readonly ObservableCollection<IRow> _rows = new();   // одна коллекция: сортировка и фильтр сохраняются при обновлении
    private readonly ICollectionView _view;
    private bool _updatingFilter;
    private int _total;

    public DirectoryPage(DirectoryDef def, int? focusId = null)
    {
        InitializeComponent();
        _def = def;

        foreach (var c in def.Columns)
        {
            if (c.Badge)
            {
                Table.Columns.Add(Badges.Column(c.Header, c.Path, c.Width));
                continue;
            }
            Table.Columns.Add(new DataGridTextColumn
            {
                Header = c.Header,
                Binding = new Binding(c.Path) { StringFormat = c.Format },
                Width = new DataGridLength(c.Width, DataGridLengthUnitType.Star),
                ElementStyle = (Style)FindResource("CellText")
            });
        }

        _view = CollectionViewSource.GetDefaultView(_rows);
        _view.Filter = Match;
        Table.ItemsSource = _rows;

        bool editable = def.CanEdit;
        Toolbar.Visibility = editable || def.DetailsButton != null ? Visibility.Visible : Visibility.Collapsed;
        FilterRow.Visibility = def.ShowFilters ? Visibility.Visible : Visibility.Collapsed;
        CountText.Visibility = def.ShowFilters ? Visibility.Visible : Visibility.Collapsed;
        AddBtn.Visibility = editable && def.AllowAdd ? Visibility.Visible : Visibility.Collapsed;
        EditBtn.Visibility = editable && def.AllowEdit ? Visibility.Visible : Visibility.Collapsed;
        DeleteBtn.Visibility = editable && def.AllowDelete ? Visibility.Visible : Visibility.Collapsed;

        if (def.DetailsButton != null)
        {
            var open = new Button { Content = def.DetailsButton, Margin = new Thickness(0, 0, 8, 0) };
            if (!editable) open.Style = (Style)FindResource("AccentButton");   // единственная кнопка: выделяем
            open.Click += (_, _) => OpenDetails();
            Toolbar.Children.Insert(0, open);
        }
        if (editable)
            foreach (var action in def.Actions)
            {
                var a = action;
                var b = new Button { Content = a.Title, Margin = new Thickness(8, 0, 0, 0) };
                b.Click += (_, _) => RunAction(a);
                Toolbar.Children.Add(b);
            }
        FilterCombo.Visibility = def.FilterPath != null ? Visibility.Visible : Visibility.Collapsed;
        Reload();

        // переход из сквозного поиска: выделяем найденную запись
        if (focusId != null)
        {
            var row = _rows.FirstOrDefault(r => r.Id == focusId);
            if (row != null)
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    Table.SelectedItem = row;
                    Table.ScrollIntoView(row);
                }), DispatcherPriority.Loaded);
        }
    }

    private Window? Owner => Window.GetWindow(this);

    // ---------- загрузка ----------
    private void Reload()
    {
        var data = _def.Load();
        _rows.Clear();
        foreach (var r in data) _rows.Add(r);
        _total = data.Count;
        RebuildFilterOptions();
        _view.Refresh();
        UpdateCount();
    }

    private void RebuildFilterOptions()
    {
        if (_def.FilterPath == null) return;
        _updatingFilter = true;
        var keep = FilterCombo.SelectedItem as string;
        var values = _rows.Select(r => Get(r, _def.FilterPath)).Where(v => v.Length > 0)
                          .Distinct().OrderBy(v => v).ToList();
        var items = new List<string> { _def.FilterAll };
        items.AddRange(values);
        FilterCombo.ItemsSource = items;
        FilterCombo.SelectedItem = keep != null && items.Contains(keep) ? keep : _def.FilterAll;
        _updatingFilter = false;
    }

    // ---------- фильтрация ----------
    private static string Get(object o, string path, string? format = null)
    {
        var v = o.GetType().GetProperty(path)?.GetValue(o);
        return v switch
        {
            null => "",
            DateTime d => d.ToString(format ?? "dd.MM.yyyy"),
            IFormattable f when format != null => f.ToString(format, null),
            _ => v.ToString() ?? ""
        };
    }

    private bool Match(object o)
    {
        if (_def.FilterPath != null && FilterCombo.SelectedIndex > 0
            && FilterCombo.SelectedItem is string chosen
            && !string.Equals(Get(o, _def.FilterPath), chosen, StringComparison.Ordinal))
            return false;

        var text = FilterBox.Text.Trim();
        if (text.Length == 0) return true;
        foreach (var c in _def.Columns)
            if (Get(o, c.Path, c.Format).Contains(text, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    private void ApplyFilter()
    {
        _view.Refresh();
        UpdateCount();
        bool active = FilterBox.Text.Length > 0 || (_def.FilterPath != null && FilterCombo.SelectedIndex > 0);
        ResetBtn.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateCount()
    {
        int shown = _view.Cast<object>().Count();
        CountText.Text = shown == _total ? $"Записей: {_total}" : $"Показано {shown} из {_total}";
    }

    private void FilterBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        FilterHint.Visibility = FilterBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        ApplyFilter();
    }

    private void FilterCombo_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_updatingFilter) ApplyFilter();
    }

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        FilterBox.Clear();
        if (_def.FilterPath != null) FilterCombo.SelectedIndex = 0;
        ApplyFilter();
    }

    // ---------- действия ----------
    private void Add_Click(object sender, RoutedEventArgs e) => OpenEditor(null);

    private void Edit_Click(object sender, RoutedEventArgs e)
    {
        if (Table.SelectedItem is IRow row) OpenEditor(row.Id);
        else MessageDialog.Show(Owner, "Изменение", "Выберите запись в таблице.");
    }

    private void Table_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (!IsInRow(e.OriginalSource as DependencyObject) || Table.SelectedItem is not IRow row) return;

        // двойной клик: сначала подробный экран (карточка), иначе редактирование
        if (_def.Details(row) is { } crumb)
        {
            NavigationHub.Push?.Invoke(crumb);
            return;
        }
        if (_def.CanEdit && _def.AllowEdit) OpenEditor(row.Id);
    }

    private void OpenDetails()
    {
        if (Table.SelectedItem is not IRow row)
        {
            MessageDialog.Show(Owner, "Карточка", "Выберите запись в таблице.");
            return;
        }
        if (_def.Details(row) is { } crumb) NavigationHub.Push?.Invoke(crumb);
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

    private void RunAction(RowAction a)
    {
        if (Table.SelectedItem is not IRow row)
        {
            MessageDialog.Show(Owner, a.Title, "Выберите запись в таблице.");
            return;
        }
        if (a.Confirm != null && !MessageDialog.Confirm(Owner, a.Title, a.Confirm(row), a.Title, a.Danger))
            return;

        var result = a.Run(row);
        if (!result.Ok)
        {
            MessageDialog.Show(Owner, "Действие невозможно", string.Join("\n", result.Errors));
            return;
        }
        Reload();
        if (!string.IsNullOrEmpty(result.Info))
            MessageDialog.Show(Owner, "Готово", result.Info);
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
