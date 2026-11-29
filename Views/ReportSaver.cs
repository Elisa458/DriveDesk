using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using DriveDesk.Infrastructure;
using DriveDesk.Services;
using DriveDesk.Services.Reports;
using Microsoft.Win32;

namespace DriveDesk.Views;

/// <summary>Сохранение готового отчёта в файл: выбор места, подтверждение перезаписи, предложение открыть.</summary>
public static class ReportSaver
{
    /// <summary>Возвращает текст ошибки или null (успех или пользователь отказался от сохранения).</summary>
    public static string? Save(Window? owner, ReportResult result, string ext)
    {
        if (result.Data == null) return result.Error ?? "Не удалось сформировать отчёт";

        var dlg = new SaveFileDialog
        {
            Title = "Сохранить отчёт",
            FileName = result.Data.FileBaseName + ext,
            DefaultExt = ext,
            AddExtension = true,
            OverwritePrompt = true,   // перезапись существующего файла только с подтверждением
            Filter = ext switch
            {
                ".xlsx" => "Книга Excel (*.xlsx)|*.xlsx",
                ".csv" => "CSV (*.csv)|*.csv",
                _ => "PDF-документ (*.pdf)|*.pdf"
            }
        };
        if (dlg.ShowDialog(owner) != true) return null;

        Mouse.OverrideCursor = Cursors.Wait;
        try
        {
            ReportExporter.Export(result.Data, dlg.FileName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppPaths.Log(ex);
            return "Не удалось записать файл: он открыт в другой программе или нет доступа к папке. " +
                   "Закройте файл или выберите другое место.";
        }
        catch (Exception ex)
        {
            AppPaths.Log(ex);
            return "Не удалось сохранить отчёт. Подробности записаны в журнал.";
        }
        finally { Mouse.OverrideCursor = null; }

        AuditService.Write(Session.User?.Id, "Report", "Report", $"{result.Data.Title}: {Path.GetFileName(dlg.FileName)}");

        if (MessageDialog.Confirm(owner, "Отчёт сохранён", $"Файл сохранён:\n{dlg.FileName}\n\nОткрыть его сейчас?", "Открыть"))
        {
            try { Process.Start(new ProcessStartInfo { FileName = dlg.FileName, UseShellExecute = true }); }
            catch (Exception ex)
            {
                AppPaths.Log(ex);
                return "Файл сохранён, но открыть его не удалось.";
            }
        }
        return null;
    }
}
