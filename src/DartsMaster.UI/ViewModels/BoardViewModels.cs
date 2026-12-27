using System.Collections.ObjectModel;
using Avalonia.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DartsMaster.Application;
using DartsMaster.Application.Games;
using DartsMaster.Application.Statistics;
using DartsMaster.Domain;
using DartsMaster.Domain.Board;
using DartsMaster.UI.Resources;

namespace DartsMaster.UI.ViewModels;

/// <summary>Remembered settings of an exercise.</summary>
public sealed record BoardSetup(BoardConfig Config, CheckoutRange? Range);

public sealed partial class BoardSetupViewModel(MainViewModel main) : PageViewModel(main)
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSequence), nameof(IsSingles), nameof(IsScoring), nameof(IsCheckout), nameof(IsLadder), nameof(Description))]
    private Option<string> _mode = new("", "");

    [ObservableProperty]
    private Option<AdvanceRule> _advance = AdvanceRules[0];

    [ObservableProperty]
    private bool _includeBull = true;

    [ObservableProperty]
    private bool _anyRing;

    [ObservableProperty]
    private decimal _visits = 10;

    [ObservableProperty]
    private decimal _startScore = 21;

    [ObservableProperty]
    private Option<string> _target = TargetList[0];

    [ObservableProperty]
    private decimal _count = 10;

    [ObservableProperty]
    private decimal _min = 2;

    [ObservableProperty]
    private decimal _max = 60;

    [ObservableProperty]
    private decimal _visitsPerScore = 1;

    [ObservableProperty]
    private Option<OutRule> _out = Choices.Out[1];

    [ObservableProperty]
    private bool _hasActive;

    public override string Title => Strings.BoardSetup_Title;

    public static IReadOnlyList<Option<AdvanceRule>> AdvanceRules =>
        [new(AdvanceRule.UntilHit, Strings.Advance_UntilHit), new(AdvanceRule.ThreeDarts, Strings.Advance_ThreeDarts)];

    public static IReadOnlyList<Option<string>> TargetList =>
        [.. Dart.Fields.OrderByDescending(d => d.Multiplier).ThenByDescending(d => d.Segment).Select(d => new Option<string>(d.ToString(), Texts.Darts(d.ToString())))];

    public IReadOnlyList<Option<AdvanceRule>> AdvanceOptions => AdvanceRules;

    public IReadOnlyList<Option<string>> TargetOptions => TargetList;

    public IReadOnlyList<Option<OutRule>> OutOptions => Choices.Out;

    public IReadOnlyList<Option<string>> Modes { get; } = [.. BoardMode.All.Select(m => new Option<string>(m.Key, Texts.Mode(m.Key)))];

    public ObservableCollection<ActiveItem> Active { get; } = [];

    public bool IsSequence => Mode.Value is ModeKeys.BoardSingles or ModeKeys.BoardDoubles;

    public bool IsSingles => Mode.Value == ModeKeys.BoardSingles;

    public bool IsScoring => Mode.Value == ModeKeys.BoardScoring;

    public bool IsCheckout => Mode.Value == ModeKeys.BoardCheckout;

    public bool IsLadder => Mode.Value == ModeKeys.BoardLadder;

    public string Description => Texts.Get("Description_" + Mode.Value.Replace('.', '_'));

    public override async Task LoadAsync()
    {
        await SelectAsync(Modes[0]);
        await LoadActiveAsync();
    }

    partial void OnModeChanged(Option<string>? oldValue, Option<string> newValue)
    {
        if (oldValue?.Value is { Length: > 0 } && newValue is not null)
        {
            _ = Main.TryAsync(() => SelectAsync(newValue));
        }
    }

    private async Task LoadActiveAsync()
    {
        Active.Clear();
        foreach (var session in await Services.Board.ListActiveAsync(ProfileId))
        {
            Active.Add(new ActiveItem(
                () => Main.TryAsync(async () => await Main.GoAsync(new BoardPlayViewModel(Main, await Services.Board.GetAsync(session.SessionId)))),
                () => Main.TryAsync(async () =>
                {
                    await Services.Board.AbortAsync(session.SessionId);
                    await LoadActiveAsync();
                }),
                Texts.Format("{0:g}: {1}", session.StartedAt.LocalDateTime, Texts.Mode(session.ModeKey))));
        }

        HasActive = Active.Count > 0;
    }

    private async Task SelectAsync(Option<string> mode)
    {
        var setup = await Services.Settings.GetAsync<BoardSetup>(SettingScope.Profile, SettingKeys.Setup + mode.Value, ProfileId);
        var config = setup?.Config ?? new BoardConfig { Visits = mode.Value == ModeKeys.BoardLadder ? 20 : 10 };
        Mode = mode;
        Advance = AdvanceRules.First(o => o.Value == config.Advance);
        IncludeBull = config.IncludeBull;
        AnyRing = config.AnyRing;
        Visits = config.Visits;
        StartScore = config.StartScore;
        Target = TargetList.First(t => t.Value == new Dart(config.TargetSegment, config.TargetMultiplier).ToString());
        VisitsPerScore = config.VisitsPerScore;
        Out = Choices.Out.First(o => o.Value == config.Out);
        if (setup?.Range is { } range)
        {
            (Count, Min, Max) = (range.Count, range.Min, range.Max);
        }
    }

    [RelayCommand]
    private Task Start() => Main.TryAsync(async () =>
    {
        var target = Dart.Parse(Target.Value);
        var config = new BoardConfig
        {
            Advance = Advance.Value,
            IncludeBull = IncludeBull,
            AnyRing = AnyRing,
            Visits = (int)Visits,
            StartScore = (int)StartScore,
            TargetSegment = target.Segment,
            TargetMultiplier = target.Multiplier,
            VisitsPerScore = (int)VisitsPerScore,
            Out = Out.Value,
        };
        var range = IsCheckout ? new CheckoutRange((int)Count, (int)Min, (int)Max) : null;
        var view = await Services.Board.StartAsync(ProfileId, Mode.Value, config, range);
        await Services.Settings.SetAsync(SettingScope.Profile, SettingKeys.Setup + Mode.Value, new BoardSetup(config, range), ProfileId);
        await Main.GoAsync(new BoardPlayViewModel(Main, view));
    });
}

public sealed partial class BoardPlayViewModel : PageViewModel
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private BoardView _board;

    [ObservableProperty]
    private string _goal = "";

    [ObservableProperty]
    private string _progress = "";

    [ObservableProperty]
    private double _progressValue;

    [ObservableProperty]
    private IReadOnlyList<string> _slots = [];

    [ObservableProperty]
    private string? _hint;

    [ObservableProperty]
    private string _score = "";

    [ObservableProperty]
    private bool _isFinished;

    public BoardPlayViewModel(MainViewModel main, BoardView board)
        : base(main)
    {
        _board = board;
        Pad = new DartPadViewModel(
            d => _ = ChangeAsync(b => Services.Board.ThrowAsync(b.SessionId, b.DartIndex, d.ToString())),
            () => _ = ChangeAsync(b => b.DartIndex == 0 ? Task.FromResult(b) : Services.Board.UndoAsync(b.SessionId, b.DartIndex)));
        Show(board);
    }

    public static string HitText => Texts.WithKey(Strings.Board_Hit);

    public override string Title => Texts.Mode(_board.ModeKey);

    public string GoalLabel => _board.ModeKey is ModeKeys.BoardCheckout or ModeKeys.BoardLadder ? Strings.Board_Rest : Strings.Board_Target;

    public DartPadViewModel Pad { get; }

    public override bool OnKey(Key key, string? symbol)
    {
        // Enter without a number throws at the target: the quickest way to record a hit.
        if (key == Key.Enter && Pad.Typed.Length == 0 && _board.Target is not null && !IsFinished)
        {
            HitCommand.Execute(null);
            return true;
        }

        return Pad.OnKey(key, symbol);
    }

    public override Task GoBackAsync() => Main.GoAsync(new BoardSetupViewModel(Main));

    public bool CanHit => _board.ModeKey is not (ModeKeys.BoardCheckout or ModeKeys.BoardLadder);

    [RelayCommand]
    private Task Hit() => ChangeAsync(b => b.Target is null
        ? Task.FromResult(b)
        : Services.Board.ThrowAsync(b.SessionId, b.DartIndex, b.Target == "Bull/25" ? "S25" : b.Target));

    [RelayCommand]
    private async Task Abort()
    {
        if (await Main.ConfirmAsync(
            Strings.Board_AbortConfirm, Strings.Board_AbortAction))
        {
            await Main.TryAsync(async () =>
            {
                await Services.Board.AbortAsync(_board.SessionId);
                await GoBackAsync();
            });
        }
    }

    [RelayCommand]
    private Task Complete() => Main.TryAsync(async () =>
    {
        await Services.Board.CompleteAsync(_board.SessionId);
        await GoBackAsync();
    });

    private async Task ChangeAsync(Func<BoardView, Task<BoardView>> change)
    {
        await _gate.WaitAsync();
        try
        {
            await Main.TryAsync(async () => Show(await change(_board)));
        }
        finally
        {
            _gate.Release();
        }
    }

    private void Show(BoardView board)
    {
        _board = board;
        IsFinished = board.IsFinished;
        Pad.IsEnabled = !board.IsFinished;
        Goal = board.IsFinished ? "✓" : board.Rest?.ToString(Texts.Culture) ?? board.Target?.Replace("D25", "Bull", StringComparison.Ordinal) ?? "";
        Progress = Texts.Ltr($"{Math.Min(board.Index + 1, board.Total)} / {board.Total}");
        ProgressValue = 100.0 * board.Index / board.Total;
        Slots = [.. Enumerable.Range(0, 3).Select(i => i < board.CurrentDarts.Count ? Texts.Darts(board.CurrentDarts[i]) : "·")];
        Hint = board.CheckoutHint.Count == 0 ? null : Texts.Ltr(Texts.Darts(string.Join("   ", board.CheckoutHint)));
        var rate = Texts.Number(board.DartIndex == 0 ? null : (double)board.Hits / board.DartIndex, MetricFormat.Percent);
        Score = board.ModeKey switch
        {
            ModeKeys.BoardScoring => Texts.Format(
                Strings.Board_ScoreScoring,
                board.Points,
                Texts.Number(board.DartIndex == 0 ? null : board.Points * 3.0 / board.DartIndex, MetricFormat.Decimal),
                rate),
            ModeKeys.BoardCheckout => Texts.Format(Strings.Board_ScoreCheckout, board.Successes, board.DartIndex),
            ModeKeys.BoardLadder => Texts.Format(
                Strings.Board_ScoreLadder, board.Level, Texts.Number(board.HighFinish, MetricFormat.Integer), board.Successes, board.DartIndex),
            _ => Texts.Format(Strings.Board_ScoreHits, board.Hits, board.DartIndex, rate),
        };
    }
}
