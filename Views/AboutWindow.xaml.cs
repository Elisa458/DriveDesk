using System.Diagnostics;
using System.Windows;
using DriveDesk.Infrastructure;

namespace DriveDesk.Views;

public partial class AboutWindow : Window
{
    public AboutWindow()
    {
        InitializeComponent();
        Subtitle.Text = $"Учёт курсантов, занятий и экзаменов · версия {AppInfo.Version}";
        DbPath.Text = AppPaths.DbPath;
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo { FileName = AppPaths.DataDir, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppPaths.Log(ex);
            MessageBox.Show("Не удалось открыть папку.", "DriveDesk", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
