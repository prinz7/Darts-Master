namespace DartsMaster.Domain.Statistics;

/// <summary>A closed mental task.</summary>
public sealed record MentalResult(string Label, int Score, bool IsSolved, int WrongAnswers, bool IsFirstTry, long DurationMs);

public sealed record MentalRange(int From, int To, int Tasks, double FirstTryRate, double? MedianSeconds);

public sealed record MentalStatistics
{
    public int Tasks { get; init; }

    public int Solved { get; init; }

    public double? FirstTryRate { get; init; }

    public double? ErrorsPerTask { get; init; }

    public double? MeanSeconds { get; init; }

    public double? MedianSeconds { get; init; }

    public IReadOnlyList<MentalRange> Ranges { get; init; } = [];

    /// <summary>Tasks with the most errors.</summary>
    public IReadOnlyList<(string Label, int Errors)> Hardest { get; init; } = [];

    public static MentalStatistics Calculate(IReadOnlyCollection<MentalResult> results, int rangeSize)
    {
        if (results.Count == 0)
        {
            return new MentalStatistics();
        }

        var solved = results.Where(r => r.IsSolved).Select(r => r.DurationMs / 1000.0).ToList();
        return new MentalStatistics
        {
            Tasks = results.Count,
            Solved = solved.Count,
            FirstTryRate = results.Average(r => r.IsFirstTry ? 1.0 : 0),
            ErrorsPerTask = results.Average(r => r.WrongAnswers),
            MeanSeconds = solved.Count == 0 ? null : solved.Average(),
            MedianSeconds = Median(solved),
            Ranges =
            [
                .. results.GroupBy(r => r.Score / rangeSize).OrderBy(g => g.Key).Select(g => new MentalRange(
                    g.Key * rangeSize,
                    ((g.Key + 1) * rangeSize) - 1,
                    g.Count(),
                    g.Average(r => r.IsFirstTry ? 1.0 : 0),
                    Median([.. g.Where(r => r.IsSolved).Select(r => r.DurationMs / 1000.0)]))),
            ],
            Hardest =
            [
                .. results.GroupBy(r => r.Label)
                    .Select(g => (Label: g.Key, Errors: g.Sum(r => r.WrongAnswers + (r.IsSolved ? 0 : 1))))
                    .Where(e => e.Errors > 0)
                    .OrderByDescending(e => e.Errors).ThenBy(e => e.Label, StringComparer.Ordinal)
                    .Take(5),
            ],
        };
    }

    private static double? Median(List<double> values)
    {
        if (values.Count == 0)
        {
            return null;
        }

        values.Sort();
        var middle = values.Count / 2;
        return values.Count % 2 == 1 ? values[middle] : (values[middle - 1] + values[middle]) / 2;
    }
}
