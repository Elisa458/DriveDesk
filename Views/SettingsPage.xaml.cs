using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DriveDesk.Infrastructure;
using DriveDesk.Services;
using DriveDesk.Validation;

namespace DriveDesk.Views;

public partial class SettingsPage : UserControl
{
    private bool _loading = true;

    public SettingsPage()
    {
        InitializeComponent();
        bool dark = AppSettings.Current.Theme != "Light";
        DarkRadio.IsChecked = dark;
        LightRadio.IsChecked = !dark;
        NoAnim.IsChecked = !AppSettings.Current.AnimationsEnabled;

        if (Session.IsAdmin)
        {
            RulesCard.Visibility = Visibility.Visible;
            DataCard.Visibility = Visibility.Visible;
            MinAgeBox.Text = AppSettings.Current.MinStudentAge.ToString();
            CancelHoursBox.Text = AppSettings.Current.CancelHours.ToString();
            GateBox.Text = AppSettings.Current.DrivingAfterTheoryPercent.ToString();
            RequirePaymentBox.IsChecked = AppSettings.Current.RequirePayment;
        }
        _loading = false;
    }

    private void Theme_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        AppSettings.Current.Theme = LightRadio.IsChecked == true ? "Light" : "Dark";
        ThemeManager.Apply(AppSettings.Current.Theme);
        AppSettings.Save();
    }

    private void Anim_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        AppSettings.Current.AnimationsEnabled = NoAnim.IsChecked != true;
        AppSettings.Save();
    }

    private void ChangePassword_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new ChangePasswordWindow(forced: false) { Owner = Window.GetWindow(this) };
        if (dlg.ShowDialog() == true)
            MessageDialog.Show(Window.GetWindow(this), "Готово", "Пароль изменён.");
    }

    private void Pay_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading || !Session.IsAdmin) return;
        AppSettings.Current.RequirePayment = RequirePaymentBox.IsChecked == true;
        AppSettings.Save();
    }

    private void CheckData_Click(object sender, RoutedEventArgs e)
    {
        var owner = Window.GetWindow(this);
        var issues = ConsistencyService.Check();
        if (issues.Count == 0)
        {
            MessageDialog.Show(owner, "Проверка данных", "Несоответствий не найдено.");
            return;
        }

        int fixable = issues.Count(i => i.ExamId != null);
        var text = $"Найдено несоответствий: {issues.Count}.\n\n" +
                   string.Join("\n", issues.Take(9).Select(i => $"• {i.Student}: {i.Text}")) +
                   (issues.Count > 9 ? $"\n… и ещё {issues.Count - 9}" : "");

        if (fixable == 0)
        {
            MessageDialog.Show(owner, "Проверка данных", text + "\n\nИсправьте вручную или пересоздайте базу.");
            return;
        }
        if (MessageDialog.Confirm(owner, "Проверка данных",
                text + $"\n\nУдалить записи результатов, нарушающие порядок ({fixable})? Остальные пункты нужно исправить вручную.",
                "Удалить записи", danger: true))
        {
            int removed = ConsistencyService.FixExams();
            MessageDialog.Show(owner, "Готово", $"Удалено записей: {removed}. Запустите проверку ещё раз, чтобы убедиться.");
        }
    }

    private void Digits_Input(object sender, TextCompositionEventArgs e)
        => e.Handled = !e.Text.All(char.IsDigit);

    private void SaveRules_Click(object sender, RoutedEventArgs e)
    {
        if (!Session.IsAdmin) return;
        var err = Rules.IntRange(MinAgeBox.Text, 14, 30);
        if (err != null) err = "Возраст: " + err;
        else
        {
            err = Rules.IntRange(CancelHoursBox.Text, 1, 72);
            if (err != null) err = "Срок отмены: " + err;
            else
            {
                err = Rules.IntRange(GateBox.Text, 0, 100);
                if (err != null) err = "Порог теории: " + err;
            }
        }
        if (err != null)
        {
            RulesMsg.Text = err;
            RulesMsg.SetResourceReference(TextBlock.ForegroundProperty, "DangerBrush");
            return;
        }
        AppSettings.Current.MinStudentAge = int.Parse(MinAgeBox.Text);
        AppSettings.Current.CancelHours = int.Parse(CancelHoursBox.Text);
        AppSettings.Current.DrivingAfterTheoryPercent = int.Parse(GateBox.Text);
        AppSettings.Save();
        RulesMsg.Text = "Сохранено";
        RulesMsg.SetResourceReference(TextBlock.ForegroundProperty, "SuccessBrush");
    }
}
