using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DriveDesk.Data;
using DriveDesk.Infrastructure;
using DriveDesk.Services;

namespace DriveDesk.Views;

/// <summary>
/// Блок «Требует внимания» на главной администратора: занятия без отметки, допуски, долги, медсправки.
/// Каждая строка открывает нужный раздел. Другим ролям блок не показывается.
/// </summary>
public partial class AttentionPanel : UserControl
{
    public AttentionPanel()
    {
        InitializeComponent();
        if (Session.User?.Role != Role.Admin)
        {
            Visibility = Visibility.Collapsed;
            return;
        }
        Build();
    }

    private void Build()
    {
        using var db = new AppDbContext();
        var now = DateTime.Now;
        var soon = DateTime.Today.AddDays(30);

        int pending = db.Lessons.Count(l => l.Status == LessonStatus.Planned && l.StartTime <= now)
                    + db.TheorySessions.Count(s => s.Status == LessonStatus.Planned && s.StartTime <= now);

        int admitted = 0, debts = 0, medical = 0;
        foreach (var id in db.Students.Select(s => s.Id).ToList())
        {
            var p = ProgressService.Evaluate(db, id);
            if (p.NextStage != null && ProgressService.Checklist(p.NextStage.Value, p, DateTime.Today).All(c => c.Ok)) admitted++;
            if (p.DebtKop > 0) debts++;
            if (p.MedicalUntil.Date < soon) medical++;   // просрочена или истекает в ближайшие 30 дней
        }

        ItemsPanel.Children.Clear();
        if (pending > 0) AddItem($"Занятия ждут отметки: {pending}", "pending", "AccentTextBrush");
        if (admitted > 0) AddItem($"Допущены к зачёту или экзамену: {admitted}", "admission", "SuccessBrush");
        if (debts > 0) AddItem($"Есть задолженность по оплате: {debts}", "debts", "DangerBrush");
        if (medical > 0) AddItem($"Медсправка просрочена или истекает в течение 30 дней: {medical}", "students", "AccentTextBrush");

        if (ItemsPanel.Children.Count == 0)
        {
            var ok = new TextBlock { Text = "Всё в порядке: срочных задач нет." };
            ok.SetResourceReference(TextBlock.ForegroundProperty, "SuccessBrush");
            ItemsPanel.Children.Add(ok);
        }
    }

    private void AddItem(string text, string target, string brush)
    {
        var row = new Border
        {
            Padding = new Thickness(10, 7, 10, 7),
            CornerRadius = new CornerRadius(8),
            Cursor = Cursors.Hand,
            Background = System.Windows.Media.Brushes.Transparent
        };
        var line = new DockPanel();

        var arrow = new TextBlock { Text = "›", FontSize = 18, VerticalAlignment = VerticalAlignment.Center };
        arrow.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        DockPanel.SetDock(arrow, Dock.Right);
        line.Children.Add(arrow);

        var dot = new Border { Width = 9, Height = 9, CornerRadius = new CornerRadius(5), Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
        dot.SetResourceReference(Border.BackgroundProperty, brush);
        DockPanel.SetDock(dot, Dock.Left);
        line.Children.Add(dot);

        line.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
        row.Child = line;

        row.MouseEnter += (_, _) => row.SetResourceReference(Border.BackgroundProperty, "ElevatedBrush");
        row.MouseLeave += (_, _) => row.Background = System.Windows.Media.Brushes.Transparent;
        row.MouseLeftButtonUp += (_, _) => NavigationHub.Open?.Invoke(target);
        ItemsPanel.Children.Add(row);
    }
}
