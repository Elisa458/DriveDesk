using System.Collections;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace DriveDesk.ViewModels;

public enum FieldKind { Text, Name, Phone, Date, Plate, Code, Int, Money, Time, Memo, Combo, Check }

public record Option(string Key, string Title);

/// <summary>
/// Поле формы. Реализует INotifyDataErrorInfo: ошибка пересчитывается при каждом изменении значения.
/// Текст ошибки показывается только после первого ввода, а HasErrors сразу блокирует кнопку «Сохранить».
/// </summary>
public class FormField : ObservableObject, INotifyDataErrorInfo
{
    private readonly Func<string, string?>? _validator;
    private string _value;
    private string? _error;
    private bool _touched;

    public FormField(string key, string label, FieldKind kind, string initial = "",
                     Func<string, string?>? validator = null,
                     IEnumerable<Option>? options = null, string? hint = null)
    {
        Key = key;
        Label = label;
        Kind = kind;
        Hint = hint;
        Options = options?.ToList();
        _validator = validator;
        _value = initial;
        _error = _validator?.Invoke(_value);
    }

    public string Key { get; }
    public string Label { get; }
    public FieldKind Kind { get; }
    public string? Hint { get; }
    public List<Option>? Options { get; }

    public string Value
    {
        get => _value;
        set
        {
            value ??= "";
            if (_value == value) return;
            _value = value;
            _touched = true;
            _error = _validator?.Invoke(_value);
            OnPropertyChanged();
            OnPropertyChanged(nameof(Checked));
            OnPropertyChanged(nameof(ErrorText));
            OnPropertyChanged(nameof(IsInvalid));
            OnPropertyChanged(nameof(HasErrors));
            ErrorsChanged?.Invoke(this, new DataErrorsChangedEventArgs(nameof(Value)));
        }
    }

    public bool Checked
    {
        get => _value == "1";
        set => Value = value ? "1" : "0";
    }

    public string? ErrorText => _touched ? _error : null;
    public bool IsInvalid => _touched && _error != null;

    // INotifyDataErrorInfo
    public bool HasErrors => _error != null;
    public event EventHandler<DataErrorsChangedEventArgs>? ErrorsChanged;
    public IEnumerable GetErrors(string? propertyName)
        => _error != null && (string.IsNullOrEmpty(propertyName) || propertyName == nameof(Value))
            ? new[] { _error }
            : Array.Empty<string>();
}
