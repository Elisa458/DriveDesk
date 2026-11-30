using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DriveDesk.Infrastructure;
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
            MinAgeBox.Text = AppSettings.Current.MinStudentAge.ToString();
            CancelHoursBox.Text = AppSettings.Current.CancelHours.ToString();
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
        }
        if (err != null)
        {
            RulesMsg.Text = err;
            RulesMsg.SetResourceReference(TextBlock.ForegroundProperty, "DangerBrush");
            return;
        }
        AppSettings.Current.MinStudentAge = int.Parse(MinAgeBox.Text);
        AppSettings.Current.CancelHours = int.Parse(CancelHoursBox.Text);
        AppSettings.Save();
        RulesMsg.Text = "Сохранено";
        RulesMsg.SetResourceReference(TextBlock.ForegroundProperty, "SuccessBrush");
    }
}
