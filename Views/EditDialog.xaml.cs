using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using DriveDesk.Infrastructure;
using DriveDesk.Services;
using DriveDesk.Validation;
using DriveDesk.ViewModels;

namespace DriveDesk.Views;

/// <summary>
/// Универсальное окно редактирования: строится из списка полей FormField.
/// Первый уровень валидации: фильтрация символов, маски, ошибка под полем, блокировка «Сохранить».
/// </summary>
public partial class EditDialog : Window
{
    private readonly List<FormField> _fields;
    private readonly Func<FormValues, SaveResult> _save;

    public string? Info { get; private set; }

    public EditDialog(string title, List<FormField> fields, Func<FormValues, SaveResult> save)
    {
        InitializeComponent();
        Title = title;
        TitleText.Text = title;
        _fields = fields;
        _save = save;

        foreach (var f in fields)
        {
            FieldsPanel.Children.Add(CreateRow(f));
            f.PropertyChanged += (_, _) => UpdateSave();
        }
        UpdateSave();
    }

    private void UpdateSave() => SaveBtn.IsEnabled = _fields.All(f => !f.HasErrors);

    // ---------- построение строки поля ----------
    private UIElement CreateRow(FormField f)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 0, 0, 6) };

        if (f.Kind == FieldKind.Check)
        {
            var chk = new CheckBox { Content = f.Label, Margin = new Thickness(0, 6, 0, 10) };
            chk.SetBinding(ToggleButton.IsCheckedProperty,
                new Binding(nameof(FormField.Checked)) { Source = f, ValidatesOnNotifyDataErrors = false, Mode = BindingMode.TwoWay });
            panel.Children.Add(chk);
            return panel;
        }

        panel.Children.Add(new TextBlock
        {
            Text = f.Hint == null ? f.Label : $"{f.Label} ({f.Hint})",
            Style = (Style)FindResource("Caption"),
            Margin = new Thickness(0, 0, 0, 4)
        });
        panel.Children.Add(f.Kind == FieldKind.Combo ? CreateCombo(f) : CreateTextBox(f));

        var err = new TextBlock { FontSize = 12, MinHeight = 16, Margin = new Thickness(0, 3, 0, 0), TextWrapping = TextWrapping.Wrap };
        err.SetResourceReference(TextBlock.ForegroundProperty, "DangerBrush");
        err.SetBinding(TextBlock.TextProperty, new Binding(nameof(FormField.ErrorText)) { Source = f, ValidatesOnNotifyDataErrors = false });
        panel.Children.Add(err);
        return panel;
    }

    private static ComboBox CreateCombo(FormField f)
    {
        var cb = new ComboBox
        {
            ItemsSource = f.Options,
            ItemTemplate = (DataTemplate)Application.Current.FindResource("OptionTemplate"),
            SelectedValuePath = nameof(Option.Key)
        };
        cb.SetBinding(Selector.SelectedValueProperty,
            new Binding(nameof(FormField.Value)) { Source = f, ValidatesOnNotifyDataErrors = false, Mode = BindingMode.TwoWay });
        return cb;
    }

    private static TextBox CreateTextBox(FormField f)
    {
        var kind = f.Kind;
        var tb = new TextBox { MaxLength = MaxLen(kind) };
        if (kind is FieldKind.Plate or FieldKind.Code) tb.CharacterCasing = CharacterCasing.Upper;
        if (kind == FieldKind.Memo)
        {
            tb.TextWrapping = TextWrapping.Wrap;
            tb.AcceptsReturn = true;
            tb.MinHeight = 90;
            tb.VerticalContentAlignment = VerticalAlignment.Top;
        }

        tb.SetBinding(TextBox.TextProperty, new Binding(nameof(FormField.Value))
        {
            Source = f, ValidatesOnNotifyDataErrors = false,
            Mode = BindingMode.TwoWay,
            UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged
        });
        // красная рамка при ошибке
        tb.SetBinding(Control.BorderBrushProperty, new Binding(nameof(FormField.IsInvalid))
        {
            Source = f, ValidatesOnNotifyDataErrors = false,
            Converter = InvalidBrushConverter.Instance
        });

        // фильтрация символов при вводе и вставке
        tb.PreviewTextInput += (_, e) => e.Handled = !Allowed(kind, e.Text);
        DataObject.AddPastingHandler(tb, (_, e) =>
        {
            if (e.DataObject.GetData(DataFormats.UnicodeText) is string t && !Allowed(kind, t))
                e.CancelCommand();
        });

        // маска даты: точки подставляются сами после дня и месяца
        if (kind == FieldKind.Date)
        {
            int prev = 0;
            tb.TextChanged += (_, _) =>
            {
                var t = tb.Text;
                if (t.Length > prev && (t.Length == 2 || t.Length == 5) && char.IsDigit(t[^1]))
                {
                    tb.Text = t + ".";
                    tb.CaretIndex = tb.Text.Length;
                }
                prev = tb.Text.Length;
            };
        }
        // маска времени: двоеточие подставляется после часов
        if (kind == FieldKind.Time)
        {
            int prevT = 0;
            tb.TextChanged += (_, _) =>
            {
                var t = tb.Text;
                if (t.Length > prevT && t.Length == 2 && char.IsDigit(t[^1]))
                {
                    tb.Text = t + ":";
                    tb.CaretIndex = tb.Text.Length;
                }
                prevT = tb.Text.Length;
            };
        }
        // красивый формат при уходе из поля
        if (kind == FieldKind.Phone)
            tb.LostFocus += (_, _) =>
            {
                var n = Rules.NormalizePhone(tb.Text);
                if (n != null) f.Value = Rules.FormatPhone(n);
            };
        if (kind == FieldKind.Plate)
            tb.LostFocus += (_, _) => f.Value = Rules.NormalizePlate(tb.Text);

        return tb;
    }

    private static int MaxLen(FieldKind k) => k switch
    {
        FieldKind.Name => 100,
        FieldKind.Phone => 20,
        FieldKind.Date => 10,
        FieldKind.Plate => 10,
        FieldKind.Code => 3,
        FieldKind.Int => 4,
        FieldKind.Money => 10,
        FieldKind.Time => 5,
        FieldKind.Memo => 200,
        _ => 50
    };

    private static bool Allowed(FieldKind k, string text) => k switch
    {
        FieldKind.Name => text.All(c => char.IsLetter(c) || c == ' ' || c == '-'),
        FieldKind.Phone => text.All(c => char.IsDigit(c) || "+ ()-".Contains(c)),
        FieldKind.Date => text.All(c => char.IsDigit(c) || c == '.'),
        FieldKind.Int => text.All(char.IsDigit),
        FieldKind.Money => text.All(c => char.IsDigit(c) || c == ',' || c == '.'),
        FieldKind.Time => text.All(c => char.IsDigit(c) || c == ':'),
        FieldKind.Plate => text.All(c => char.IsLetterOrDigit(c) || c == ' ' || c == '-'),
        FieldKind.Code => text.All(char.IsLetterOrDigit),
        _ => true
    };

    // ---------- сохранение ----------
    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var values = new FormValues();
        foreach (var f in _fields) values[f.Key] = f.Value;

        SaveResult result;
        try { result = _save(values); }
        catch (Exception ex)
        {
            AppPaths.Log(ex);
            result = SaveResult.Fail("Не удалось сохранить данные. Подробности записаны в журнал.");
        }

        if (!result.Ok)
        {
            // второй уровень: ошибки бизнес-правил показываем списком
            ServerErrors.Text = string.Join("\n", result.Errors.Select(x => "• " + x));
            ServerErrors.Visibility = Visibility.Visible;
            return;
        }
        Info = result.Info;
        DialogResult = true;
    }
}
