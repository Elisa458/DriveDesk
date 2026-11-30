using System.Windows;
using DriveDesk.Infrastructure;
using DriveDesk.Services;

namespace DriveDesk.Views;

public partial class ChangePasswordWindow : Window
{
    public ChangePasswordWindow(bool forced = true)
    {
        InitializeComponent();
        Hint.Text = forced
            ? "Вы вошли с временным паролем. Задайте свой: от 8 символов, буква и цифра."
            : "Новый пароль: от 8 символов, буква и цифра, не совпадает с логином.";
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (NewPwd.Password != RepeatPwd.Password)
        {
            Err.Text = "Пароли не совпадают";
            return;
        }
        var error = new AuthService().ChangePassword(Session.User!.Id, NewPwd.Password);
        if (error != null)
        {
            Err.Text = error;
            return;
        }
        Session.User.MustChangePassword = false;
        DialogResult = true;
    }
}
