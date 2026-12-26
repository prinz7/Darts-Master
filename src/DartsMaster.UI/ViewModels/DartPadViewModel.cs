using Avalonia.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DartsMaster.Domain;
using DartsMaster.UI.Resources;

namespace DartsMaster.UI.ViewModels;

public sealed partial class PadKey(DartPadViewModel pad, int segment) : ObservableObject
{
    [ObservableProperty]
    private string _label = $"{segment}";

    public int Segment { get; } = segment;

    [RelayCommand]
    private void Press() => pad.Press(Segment);
}

/// <summary>
/// Dart entry by mouse, touch or keyboard.
/// Keyboard: optional D or T, then the number, then Enter. B = bull, 0 = miss, Backspace = undo.
/// </summary>
public sealed partial class DartPadViewModel : ObservableObject
{
    private readonly Action<Dart> _throw;
    private readonly Action _undo;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDouble), nameof(IsTriple))]
    private int _multiplier = 1;

    [ObservableProperty]
    private string _typed = "";

    [ObservableProperty]
    private bool _isEnabled = true;

    public DartPadViewModel(Action<Dart> onThrow, Action onUndo)
    {
        _throw = onThrow;
        _undo = onUndo;
        Keys = [.. Enumerable.Range(1, 20).Select(s => new PadKey(this, s))];
    }

    public IReadOnlyList<PadKey> Keys { get; }

    public bool IsDouble
    {
        get => Multiplier == 2;
        set => Multiplier = value ? 2 : 1;
    }

    public bool IsTriple
    {
        get => Multiplier == 3;
        set => Multiplier = value ? 3 : 1;
    }

    public void Press(int segment) => Throw(new Dart(segment, Multiplier));

    public bool OnKey(Key key, string? symbol)
    {
        switch (key)
        {
            case Key.Back:
                if (Typed.Length > 0 || Multiplier > 1)
                {
                    Clear();
                }
                else
                {
                    Undo();
                }

                return true;
            case Key.Enter when Typed.Length > 0:
                Commit();
                return true;
            case Key.Enter:
                return false;
        }

        switch (symbol?.ToUpperInvariant())
        {
            case "D":
                Multiplier = Multiplier == 2 ? 1 : 2;
                return true;
            case "T":
                Multiplier = Multiplier == 3 ? 1 : 3;
                return true;
            case "S":
                Multiplier = 1;
                return true;
            case "B":
                Throw(Dart.Bull);
                return true;
            case "0" when Typed.Length == 0:
                Throw(Dart.Miss);
                return true;
            case [>= '0' and <= '9'] digit when Typed.Length < 2:
                Typed += digit;
                return true;
            default:
                return false;
        }
    }

    partial void OnMultiplierChanged(int value)
    {
        foreach (var key in Keys)
        {
            key.Label = value switch { 2 => $"D{key.Segment}", 3 => $"T{key.Segment}", _ => $"{key.Segment}" };
        }
    }

    [RelayCommand]
    private void Bull() => Throw(Dart.Bull);

    [RelayCommand]
    private void OuterBull() => Throw(new Dart(25, 1));

    [RelayCommand]
    private void Miss() => Throw(Dart.Miss);

    [RelayCommand]
    private void Undo()
    {
        Clear();
        _undo();
    }

    private void Commit()
    {
        var text = Multiplier switch { 2 => "D", 3 => "T", _ => "" } + Typed;
        if (Dart.TryParse(text == "D25" ? "BULL" : text, out var dart))
        {
            Throw(dart);
        }
        else
        {
            Clear();
        }
    }

    private void Throw(Dart dart)
    {
        Clear();
        if (IsEnabled)
        {
            _throw(dart);
        }
    }

    private void Clear()
    {
        Typed = "";
        Multiplier = 1;
    }
}
