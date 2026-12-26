using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace DartsMaster.Domain;

/// <summary>A dart at a field. Segment 0 = miss, 1-20, 25 = bull.</summary>
public readonly record struct Dart
{
    public static readonly Dart Miss = default;
    public static readonly Dart Bull = new(25, 2);

    public Dart(int segment, int multiplier)
    {
        if (!IsValid(segment, multiplier))
        {
            throw new ArgumentOutOfRangeException(nameof(segment), $"Invalid field: {segment} x {multiplier}");
        }

        Segment = segment;
        Multiplier = multiplier;
    }

    public int Segment { get; }

    public int Multiplier { get; }

    public int Value => Segment * Multiplier;

    public bool IsMiss => Multiplier == 0;

    public bool IsDouble => Multiplier == 2;

    public bool IsTriple => Multiplier == 3;

    /// <summary>All fields of the board, excluding a miss.</summary>
    public static IReadOnlyList<Dart> Fields { get; } =
    [
        .. from segment in Enumerable.Range(1, 20) from multiplier in Enumerable.Range(1, 3) select new Dart(segment, multiplier),
        new Dart(25, 1),
        new Dart(25, 2),
    ];

    public static bool IsValid(int segment, int multiplier) => segment switch
    {
        0 => multiplier == 0,
        >= 1 and <= 20 => multiplier is >= 1 and <= 3,
        25 => multiplier is 1 or 2,
        _ => false,
    };

    /// <summary>Reads notations such as T20, D16, S5, 5, BULL, 25, 50 and 0.</summary>
    public static bool TryParse([NotNullWhen(true)] string? text, out Dart dart)
    {
        dart = default;
        var input = text?.Trim().ToUpperInvariant();
        switch (input)
        {
            case null or "":
                return false;
            case "0" or "MISS" or "M" or "-":
                return true;
            case "BULL" or "50" or "DB" or "BE":
                dart = Bull;
                return true;
            case "SB":
                dart = new Dart(25, 1);
                return true;
        }

        var multiplier = input[0] switch { 'S' => 1, 'D' => 2, 'T' => 3, _ => 0 };
        var digits = multiplier == 0 ? input : input[1..];
        multiplier = multiplier == 0 ? 1 : multiplier;
        if (!int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var segment)
            || segment == 0
            || !IsValid(segment, multiplier))
        {
            return false;
        }

        dart = new Dart(segment, multiplier);
        return true;
    }

    public static Dart Parse(string text) =>
        TryParse(text, out var dart) ? dart : throw new FormatException($"Not a valid dart: {text}");

    public override string ToString() => Multiplier switch
    {
        0 => "0",
        1 => $"S{Segment}",
        2 => $"D{Segment}",
        _ => $"T{Segment}",
    };
}
