using System.Windows;
using System.Windows.Controls;
using DriveDesk.Infrastructure;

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
            MessageBox.Show("Пароль изменён.", "DriveDesk", MessageBoxButton.OK, MessageBoxImage.Information);
    }
}
