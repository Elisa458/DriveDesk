using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using DriveDesk.Infrastructure;
using DriveDesk.Services;
using DriveDesk.Validation;
using Microsoft.Win32;

namespace DriveDesk.Views;

/// <summary>Резервные копии базы: создание, восстановление (с подтверждением), настройки хранения.</summary>
public partial class BackupPage : UserControl
{
    private bool _loading = true;

    public BackupPage()
    {
        InitializeComponent();
        AutoBox.IsChecked = AppSettings.Current.AutoBackupOnExit;
        KeepBox.Text = AppSettings.Current.BackupKeep.ToString();
        InputMasks.AttachDigits(KeepBox, 2);
        _loading = false;
        Reload();
    }

    private Window? OwnerWindow => Window.GetWindow(this);

    private void Reload() => Table.ItemsSource = BackupService.List();

    private void Info(string text, bool error = false)
    {
        SettingsMsg.Text = text;
        SettingsMsg.SetResourceReference(TextBlock.ForegroundProperty, error ? "DangerBrush" : "SuccessBrush");
    }

    // ---------- настройки ----------
    private void Settings_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        AppSettings.Current.AutoBackupOnExit = AutoBox.IsChecked == true;
        AppSettings.Save();
    }

    private void SaveKeep_Click(object sender, RoutedEventArgs e)
    {
        var err = Rules.IntRange(KeepBox.Text, 1, 50);
        if (err != null) { Info("Количество копий: " + err, true); return; }
        AppSettings.Current.BackupKeep = int.Parse(KeepBox.Text);
        AppSettings.Save();
        Info("Сохранено");
    }

    // ---------- создание ----------
    private void Create_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var b = BackupService.CreateBackup();
            Reload();
            Info($"Копия создана: {b.Name}");
        }
        catch (Exception ex)
        {
            AppPaths.Log(ex);
            Info("Не удалось создать копию. Подробности записаны в журнал.", true);
        }
    }

    private void SaveAs_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new SaveFileDialog
        {
            Title = "Сохранить копию базы",
            FileName = $"drivedesk_{DateTime.Now:yyyyMMdd_HHmm}.db",
            Filter = "База SQLite (*.db)|*.db",
            DefaultExt = ".db",
            OverwritePrompt = true
        };
        if (dlg.ShowDialog(OwnerWindow) != true) return;
        try
        {
            BackupService.CreateBackup(dlg.FileName);
            Info($"Копия сохранена: {dlg.FileName}");
        }
        catch (Exception ex)
        {
            AppPaths.Log(ex);
            Info("Не удалось сохранить копию: проверьте доступ к папке.", true);
        }
    }

    // ---------- восстановление ----------
    private void RestoreSelected_Click(object sender, RoutedEventArgs e)
    {
        if (Table.SelectedItem is not BackupInfo b)
        {
            MessageDialog.Show(OwnerWindow, "Восстановление", "Выберите копию в таблице.");
            return;
        }
        Restore(b.Path, b.Name);
    }

    private void RestoreFile_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Выберите копию базы",
            Filter = "База SQLite (*.db)|*.db",
            CheckFileExists = true
        };
        if (dlg.ShowDialog(OwnerWindow) != true) return;
        Restore(dlg.FileName, System.IO.Path.GetFileName(dlg.FileName));
    }

    private void Restore(string path, string name)
    {
        // сначала проверяем файл, и только потом спрашиваем подтверждение
        var bad = BackupService.Validate(path);
        if (bad != null)
        {
            MessageDialog.Show(OwnerWindow, "Восстановление невозможно", bad);
            return;
        }
        if (!MessageDialog.Confirm(OwnerWindow, "Восстановление базы",
                $"Текущие данные будут заменены данными из копии «{name}».\n\n" +
                "Перед этим программа автоматически сохранит копию текущей базы. " +
                "После восстановления нужно войти заново.\n\nПродолжить?",
                "Восстановить", danger: true))
            return;

        var error = BackupService.Restore(path);
        if (error != null)
        {
            MessageDialog.Show(OwnerWindow, "Восстановление невозможно", error);
            return;
        }

        MessageDialog.Show(OwnerWindow, "Готово", "База восстановлена. Войдите в программу заново.");
        var main = Window.GetWindow(this);
        Session.User = null;
        new LoginWindow().Show();
        main?.Close();
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            System.IO.Directory.CreateDirectory(BackupService.BackupDir);
            Process.Start(new ProcessStartInfo { FileName = BackupService.BackupDir, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppPaths.Log(ex);
            Info("Не удалось открыть папку.", true);
        }
    }
}
