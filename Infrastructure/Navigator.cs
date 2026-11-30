using System.Windows.Controls;

namespace DriveDesk.Infrastructure;

public record Crumb(string Title, Func<UserControl> Factory, bool IsTab = false);

/// <summary>Стек навигации: из него строятся «хлебные крошки», каждая крошка кликабельна.</summary>
public class Navigator
{
    private readonly List<Crumb> _stack = new();

    public IReadOnlyList<Crumb> Stack => _stack;
    public event Action<UserControl, IReadOnlyList<Crumb>>? Navigated;

    /// <summary>Изменился только стек крошек (например, переключена вкладка), страница не пересоздаётся.</summary>
    public event Action? StackChanged;

    /// <summary>Вкладка страницы показывается последней крошкой: при переключении она заменяется.</summary>
    public void SetTab(Crumb tab)
    {
        if (_stack.Count > 0 && _stack[^1].IsTab) _stack[^1] = tab;
        else _stack.Add(tab);
        StackChanged?.Invoke();
    }

    public void Reset(params Crumb[] crumbs)
    {
        _stack.Clear();
        _stack.AddRange(crumbs);
        Raise();
    }

    /// <summary>Переход вглубь (например, список → карточка курсанта).</summary>
    public void Push(Crumb crumb)
    {
        _stack.Add(crumb);
        Raise();
    }

    public void GoTo(int index)
    {
        if (index < 0 || index >= _stack.Count) return;
        _stack.RemoveRange(index + 1, _stack.Count - index - 1);
        Raise();
    }

    private void Raise() => Navigated?.Invoke(_stack[^1].Factory(), _stack);
}
