using System.Windows;

namespace DriveDesk.Views;

/// <summary>Окно сообщения в стиле приложения (вместо системного MessageBox).</summary>
public partial class MessageDialog : Window
{
    private MessageDialog(string title, string message, string okText, bool withCancel, bool danger, Window? owner)
    {
        InitializeComponent();
        Owner = owner;
        WindowStartupLocation = owner == null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner;
        TitleText.Text = title;
        MessageText.Text = message;
        OkBtn.Content = okText;
        OkBtn.Style = (Style)FindResource(danger ? "DangerButton" : "AccentButton");
        if (!withCancel)
        {
            CancelBtn.Visibility = Visibility.Collapsed;
            OkBtn.IsCancel = true;
        }
    }

    private void Ok_Click(object sender, RoutedEventArgs e) => DialogResult = true;

    public static void Show(Window? owner, string title, string message)
        => new MessageDialog(title, message, "OK", false, false, owner).ShowDialog();

    public static bool Confirm(Window? owner, string title, string message, string okText = "OK", bool danger = false)
        => new MessageDialog(title, message, okText, true, danger, owner).ShowDialog() == true;
}
