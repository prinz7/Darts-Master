using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DartsMaster.Application.Statistics;
using DartsMaster.Domain;
using DartsMaster.UI.Resources;

namespace DartsMaster.UI.ViewModels;

public sealed record MetricCard(string Label, string Value, string? Ratio, string? Change, bool IsBetter, bool IsWorse)
{
    public static MetricCard From(Metric metric)
    {
        var delta = metric is { Value: { } value, Previous: { } previous } ? value - previous : (double?)null;
        var text = delta is not { } d ? null
            : Math.Abs(d) < 0.0005 ? Strings.Metric_Unchanged
            : Texts.Ltr($"{(d > 0 ? "▲ +" : "▼ −")}{Texts.Number(Math.Abs(d), metric.Format)}");
        var isBetter = delta is not null && Math.Abs(delta.Value) >= 0.0005 && metric.HigherIsBetter == (delta > 0);
        var isWorse = delta is not null && Math.Abs(delta.Value) >= 0.0005 && metric.HigherIsBetter == (delta < 0);
        return new MetricCard(Texts.Metric(metric.Key), Texts.Number(metric.Value, metric.Format), metric.Ratio?.ToString(), text, isBetter, isWorse);
    }
}

public sealed record TrendItem(string Title, Trend Trend);

public sealed record TableItem(string Title, IReadOnlyList<string> Columns, IReadOnlyList<IReadOnlyList<string>> Rows);

public sealed record ReportItem(IReadOnlyList<MetricCard> Metrics, IReadOnlyList<TrendItem> Trends, IReadOnlyList<TableItem> Tables)
{
    public static ReportItem From(StatisticsReport report) => new(
        [.. report.Metrics.Select(MetricCard.From)],
        [.. report.Trends.Where(t => t.Points.Count > 0).Select(t => new TrendItem(Texts.Metric(t.Key), t))],
        [
            .. report.Tables.Where(t => t.Rows.Count > 0).Select(t => new TableItem(
                Texts.Get("Table_" + t.Key),
                [.. t.Columns.Select(c => Texts.Get("Column_" + c))],
                [.. t.Rows.Select(r => (IReadOnlyList<string>)[.. r.Select(c => (c.Text is null ? null : Texts.Ltr(Texts.Darts(c.Text))) ?? Texts.Number(c.Value, c.Format))])])),
        ]);
}

public sealed record HistoryItem(
    Guid SessionId, string Title, string Date, string Summary, IReadOnlyList<string> Details, string OtherProfiles)
{
    public bool HasDetails => Details.Count > 0;

    public static HistoryItem From(HistoryEntry entry)
    {
        var opponents = entry.Opponents.Select(o => Texts.Player(o) is { Length: > 0 } name ? name : Strings.History_Guest).ToList();
        var result = entry.Result switch
        {
            SessionResult.Won => Strings.History_Won,
            SessionResult.Lost => Strings.History_Lost,
            SessionResult.Aborted => Strings.History_Aborted,
            _ => null,
        };
        var title = Texts.Mode(entry.ModeKey);
        title += opponents.Count > 0 ? Texts.Format(Strings.History_Against, string.Join(", ", opponents)) : "";
        title += result is null ? "" : $" – {result}";
        return new HistoryItem(
            entry.SessionId,
            title,
            Texts.Format("{0:g}", entry.StartedAt.LocalDateTime),
            string.Join("   ", entry.Metrics.Where(m => m.Value is not null).Select(m => $"{Texts.Metric(m.Key)} {Texts.Number(m.Value, m.Format, m.Ratio)}")),
            [.. entry.Details.Select(d => Texts.Ltr(Texts.Darts(d)))],
            string.Join(", ", entry.Opponents.Select(o => o.Name).Where(n => n.Length > 0)));
    }
}

/// <summary>Either a number of days or a number of sessions, or neither for everything.</summary>
public sealed record StatisticsPeriod(int? Days = null, int? Last = null);

public sealed partial class StatisticsViewModel(MainViewModel main) : PageViewModel(main)
{
    private const int OverviewTab = 0;
    private const int PlayTab = 1;
    private const int BoardTab = 2;
    private const int MentalTab = 3;
    private const int HistoryTab = 4;

    private int _version;
    private IStatisticsService? _source;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPlay), nameof(IsBoard), nameof(IsMental), nameof(IsHistory))]
    private int _tab;

    [ObservableProperty]
    private Option<StatisticsPeriod> _period = PeriodList.Single(p => p.Value.Last == 20);

    [ObservableProperty]
    private Option<int?> _startScore = ScoreList[0];

    [ObservableProperty]
    private Option<OpponentFilter> _opponents = OpponentList[0];

    [ObservableProperty]
    private Option<string?> _boardMode = BoardList[0];

    [ObservableProperty]
    private Option<string?> _mentalMode = MentalList[0];

    [ObservableProperty]
    private ReportItem? _report;

    [ObservableProperty]
    private IReadOnlyList<HistoryItem> _history = [];

    [ObservableProperty]
    private bool _isEmpty;

    public override string Title => Strings.Statistics_Title;

    public static IReadOnlyList<Option<StatisticsPeriod>> PeriodList =>
    [
        new(new(7), Strings.Period_Week),
        new(new(30), Strings.Period_Month),
        new(new(90), Strings.Period_Quarter),
        new(new(365), Strings.Period_Year),
        new(new(), Strings.Period_All),
        .. new[] { 10, 20, 50, 100 }.Select(n => new Option<StatisticsPeriod>(new(Last: n), Texts.Format(Strings.Period_Sessions, n))),
    ];

    public static IReadOnlyList<Option<int?>> ScoreList => [new(null, Strings.Score_All), new(301, "301"), new(501, "501"), new(701, "701")];

    public static IReadOnlyList<Option<OpponentFilter>> OpponentList =>
    [
        new(OpponentFilter.All, Strings.Opponents_All),
        new(OpponentFilter.Solo, Strings.Opponents_Solo),
        new(OpponentFilter.Versus, Strings.Opponents_Versus),
        new(OpponentFilter.Bots, Strings.Opponents_Bots),
    ];

    public static IReadOnlyList<Option<string?>> BoardList =>
        [new(null, Strings.Board_All), .. Domain.Board.BoardMode.All.Select(m => new Option<string?>(m.Key, Texts.Mode(m.Key)))];

    public static IReadOnlyList<Option<string?>> MentalList =>
        [new(ModeKeys.MentalRemaining, Texts.Mode(ModeKeys.MentalRemaining)), new(ModeKeys.MentalCheckout, Texts.Mode(ModeKeys.MentalCheckout))];

    public IReadOnlyList<Option<StatisticsPeriod>> Periods => PeriodList;

    public IReadOnlyList<Option<int?>> Scores => ScoreList;

    public IReadOnlyList<Option<OpponentFilter>> OpponentOptions => OpponentList;

    public IReadOnlyList<Option<string?>> BoardModes => BoardList;

    public IReadOnlyList<Option<string?>> MentalModes => MentalList;

    public bool IsPlay => Tab == PlayTab;

    public bool IsBoard => Tab == BoardTab;

    public bool IsMental => Tab == MentalTab;

    public bool IsHistory => Tab == HistoryTab;

    public override async Task LoadAsync()
    {
        if (_source is null)
        {
            _source = Services.Statistics;
            _source.Changed += OnDataChanged;
        }

        var version = ++_version;
        var filter = new StatisticsFilter(
            Period.Value.Days,
            IsPlay ? StartScore.Value : null,
            IsPlay ? Opponents.Value : OpponentFilter.All,
            Tab switch { BoardTab => BoardMode.Value, MentalTab => MentalMode.Value, _ => null },
            Period.Value.Last);
        if (IsHistory)
        {
            var history = await Services.Statistics.GetHistoryAsync(ProfileId, filter);
            if (version == _version)
            {
                History = [.. history.Select(HistoryItem.From)];
                Report = null;
                IsEmpty = history.Count == 0;
            }

            return;
        }

        // Evaluating a long history should not block the user interface.
        var tab = Tab;
        var report = await Task.Run(() => tab switch
        {
            PlayTab => Services.Statistics.GetPlayAsync(ProfileId, filter),
            BoardTab => Services.Statistics.GetBoardAsync(ProfileId, filter),
            MentalTab => Services.Statistics.GetMentalAsync(ProfileId, filter),
            _ => Services.Statistics.GetOverviewAsync(ProfileId, filter),
        });

        // Only show the result of the latest selection.
        if (version == _version)
        {
            Report = ReportItem.From(report);
            History = [];
            IsEmpty = report.Metrics.All(m => m.Value is null or 0);
        }
    }

    public override void Leave()
    {
        if (_source is { } source)
        {
            source.Changed -= OnDataChanged;
        }
    }

    /// <summary>A session was closed, deleted or received, possibly on another device.</summary>
    private void OnDataChanged() => Dispatcher.UIThread.Post(() =>
    {
        if (Main.Page == this)
        {
            Reload();
        }
    });

    [RelayCommand]
    private async Task Delete(HistoryItem item)
    {
        var text = Texts.Format(Strings.History_DeleteConfirm, item.Title, item.Date);
        if (item.OtherProfiles.Length > 0)
        {
            text += "\n\n" + Texts.Format(Strings.History_DeleteShared, item.OtherProfiles);
        }

        if (await Main.ConfirmAsync(text, Strings.Profile_PurgeAction))
        {
            await Main.TryAsync(async () =>
            {
                await Services.Statistics.DeleteSessionAsync(item.SessionId);
                await LoadAsync();
            });
        }
    }

    partial void OnTabChanged(int value) => Reload();

    partial void OnPeriodChanged(Option<StatisticsPeriod> value) => Reload();

    partial void OnStartScoreChanged(Option<int?> value) => Reload();

    partial void OnOpponentsChanged(Option<OpponentFilter> value) => Reload();

    partial void OnBoardModeChanged(Option<string?> value) => Reload();

    partial void OnMentalModeChanged(Option<string?> value) => Reload();

    private void Reload() => _ = Main.TryAsync(LoadAsync);
}
