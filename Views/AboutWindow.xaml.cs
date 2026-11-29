using System.Windows;
using DriveDesk.Infrastructure;

namespace DriveDesk.Views;

public partial class AboutWindow : Window
{
    public AboutWindow()
    {
        InitializeComponent();
        Subtitle.Text = $"Учёт курсантов, занятий и экзаменов · версия {AppInfo.Version}";

        // служебные сведения о базе нужны только администратору
        if (Session.IsAdmin) DbPath.Text = AppPaths.DbPath;
        else
        {
            DbLabel.Visibility = Visibility.Collapsed;
            DbPath.Visibility = Visibility.Collapsed;
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
