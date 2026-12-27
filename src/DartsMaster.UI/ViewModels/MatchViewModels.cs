using System.Collections.ObjectModel;
using Avalonia.Input;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DartsMaster.Application;
using DartsMaster.Application.Games;
using DartsMaster.Application.Statistics;
using DartsMaster.Domain;
using DartsMaster.Domain.Play;
using DartsMaster.UI.Resources;

namespace DartsMaster.UI.ViewModels;

public sealed partial class PlayerItem(MatchSetupViewModel owner, Guid? profileId, string name, BotLevel? bot = null) : ObservableObject
{
    public Guid? ProfileId { get; } = profileId;

    public string Name { get; } = name;

    public BotLevel? Bot { get; } = bot;

    public string Kind => Bot is not null ? Texts.Format(Strings.Player_BotKind, Bot.Average, Bot.CheckoutPercent)
        : ProfileId is null ? Strings.Player_Guest : Strings.Player_Profile;

    [RelayCommand]
    private void Remove() => owner.Players.Remove(this);

    [RelayCommand]
    private void MoveUp()
    {
        var index = owner.Players.IndexOf(this);
        if (index > 0)
        {
            owner.Players.Move(index, index - 1);
        }
    }
}

public sealed partial class ActiveItem(Func<Task> resume, Func<Task> abort, string label)
{
    public string Label { get; } = label;

    [RelayCommand]
    private Task Resume() => resume();

    [RelayCommand]
    private Task Abort() => abort();
}

public sealed partial class MatchSetupViewModel(MainViewModel main) : PageViewModel(main)
{
    private readonly HashSet<Guid> _known = [];

    [ObservableProperty]
    private decimal _startScore = 501;

    [ObservableProperty]
    private Option<InRule> _in = Choices.In[0];

    [ObservableProperty]
    private Option<OutRule> _out = Choices.Out[1];

    [ObservableProperty]
    private Option<GoalType> _setsType = GoalTypes[0];

    [ObservableProperty]
    private decimal _sets = 3;

    [ObservableProperty]
    private Option<GoalType> _legsType = GoalTypes[0];

    [ObservableProperty]
    private decimal _legs = 3;

    [ObservableProperty]
    private bool _twoClearLegs;

    [ObservableProperty]
    private Option<int>? _preset;

    [ObservableProperty]
    private Option<Guid>? _profileToAdd;

    [ObservableProperty]
    private string _guestName = "";

    [ObservableProperty]
    private decimal _botAverage = new BotLevel().Average;

    [ObservableProperty]
    private decimal _botCheckout = new BotLevel().CheckoutPercent;

    [ObservableProperty]
    private bool _hasActive;

    public override string Title => Strings.MatchSetup_Title;

    public static IReadOnlyList<Option<GoalType>> GoalTypes => [new(GoalType.FirstTo, Strings.Goal_FirstTo), new(GoalType.BestOf, Strings.Goal_BestOf)];

    public IReadOnlyList<Option<GoalType>> GoalOptions => GoalTypes;

    public IReadOnlyList<Option<InRule>> InOptions => Choices.In;

    public IReadOnlyList<Option<OutRule>> OutOptions => Choices.Out;

    public IReadOnlyList<int> CommonScores { get; } = [301, 501, 701];

    public IReadOnlyList<Option<int>> Presets { get; } =
    [
        .. X01Config.WorldChampionshipSets.Select((sets, i) => new Option<int>(i + 1, Texts.Format(Strings.Preset_Label, i switch
        {
            4 => Strings.Preset_Quarter,
            5 => Strings.Preset_Semi,
            6 => Strings.Preset_Final,
            _ => Texts.Format(Strings.Preset_Round, i + 1),
        }, sets))),
    ];

    public ObservableCollection<PlayerItem> Players { get; } = [];

    public ObservableCollection<Option<Guid>> Available { get; } = [];

    public ObservableCollection<ActiveItem> Active { get; } = [];

    public override async Task LoadAsync()
    {
        Apply(await Services.Settings.GetAsync<X01Config>(SettingScope.Profile, SettingKeys.Setup + ModeKeys.X01, ProfileId) ?? new X01Config());
        var bot = await Services.Settings.GetAsync<BotLevel>(SettingScope.Profile, SettingKeys.Bot, ProfileId) ?? new BotLevel();
        BotAverage = bot.Average;
        BotCheckout = bot.CheckoutPercent;
        Players.Clear();
        Players.Add(new PlayerItem(this, ProfileId, Main.Profile!.Name));
        Players.CollectionChanged += (_, _) => _ = Main.TryAsync(LoadAvailableAsync);
        await LoadAvailableAsync();
        await LoadActiveAsync();
        Services.Matches.Changed += OnMatchChanged;
    }

    public override void Leave() => Services.Matches.Changed -= OnMatchChanged;

    /// <summary>Another device has started or ended a match.</summary>
    private void OnMatchChanged(MatchUpdate update) => Dispatcher.UIThread.Post(() =>
    {
        if (Main.Page == this && update.Match is null == _known.Contains(update.SessionId))
        {
            _ = Main.TryAsync(LoadActiveAsync);
        }
    });

    private async Task LoadAvailableAsync()
    {
        var used = Players.Select(p => p.ProfileId).ToHashSet();
        Available.Clear();
        foreach (var profile in (await Services.Profiles.ListAsync()).Where(p => !used.Contains(p.Id)))
        {
            Available.Add(new Option<Guid>(profile.Id, profile.Name));
        }
    }

    private async Task LoadActiveAsync()
    {
        var sessions = await Services.Matches.ListActiveAsync(ProfileId);
        Active.Clear();
        _known.Clear();
        foreach (var session in sessions)
        {
            _known.Add(session.SessionId);
            Active.Add(new ActiveItem(
                () => Main.TryAsync(async () => await Main.GoAsync(new MatchPlayViewModel(Main, await Services.Matches.GetAsync(session.SessionId)))),
                () => Main.TryAsync(async () =>
                {
                    await Services.Matches.AbortAsync(session.SessionId);
                    await LoadActiveAsync();
                }),
                Texts.Format("{0:g}: {1}", session.StartedAt.LocalDateTime, string.Join(" – ", session.Names.Select(Texts.Player)))));
        }

        HasActive = Active.Count > 0;
    }

    private void Apply(X01Config config)
    {
        StartScore = config.StartScore;
        In = Choices.In.First(o => o.Value == config.In);
        Out = Choices.Out.First(o => o.Value == config.Out);
        SetsType = GoalTypes.First(o => o.Value == config.Sets.Type);
        Sets = config.Sets.Count;
        LegsType = GoalTypes.First(o => o.Value == config.Legs.Type);
        Legs = config.Legs.Count;
        TwoClearLegs = config.FinalSet.WinBy > 1;
    }

    partial void OnPresetChanged(Option<int>? value)
    {
        if (value is not null)
        {
            Apply(X01Config.WorldChampionship(value.Value));
        }
    }

    [RelayCommand]
    private void SetScore(int score) => StartScore = score;

    [RelayCommand]
    private void AddProfile()
    {
        if (ProfileToAdd is { } profile)
        {
            Players.Add(new PlayerItem(this, profile.Value, profile.Label));
        }
    }

    [RelayCommand]
    private void AddGuest()
    {
        var name = GuestName.Trim();
        Players.Add(new PlayerItem(this, null, name.Length > 0 ? name : Texts.Format(Strings.Player_GuestName, Players.Count(p => p.ProfileId is null && p.Bot is null) + 1)));
        GuestName = "";
    }

    [RelayCommand]
    private void AddBot()
    {
        var level = new BotLevel((int)BotAverage, (int)BotCheckout);
        Players.Add(new PlayerItem(this, null, Texts.Player("", level), level));
    }

    [RelayCommand]
    private Task Start() => Main.TryAsync(async () =>
    {
        var legs = new Goal(LegsType.Value, (int)Legs);
        var config = new X01Config
        {
            StartScore = (int)StartScore,
            In = In.Value,
            Out = Out.Value,
            Sets = new Goal(SetsType.Value, (int)Sets),
            Legs = legs,
            FinalSet = new FinalSetRule(TwoClearLegs ? 2 : 1, Math.Max(5, legs.Target + 2)),
        };
        var view = await Services.Matches.CreateAsync(config, [.. Players.Select(p => new NewPlayer(p.ProfileId, p.Name, p.Bot))]);
        await Services.Settings.SetAsync(SettingScope.Profile, SettingKeys.Setup + ModeKeys.X01, config, ProfileId);
        if (Players.LastOrDefault(p => p.Bot is not null)?.Bot is { } bot)
        {
            await Services.Settings.SetAsync(SettingScope.Profile, SettingKeys.Bot, bot, ProfileId);
        }

        await Main.GoAsync(new MatchPlayViewModel(Main, view));
    });
}

/// <summary>Line of a player on the scoreboard.</summary>
public sealed record PlayerPanel(PlayerView Player, bool IsCurrent, bool ShowSets, bool IsWinner)
{
    public string Name => Texts.Player(Player.Name, Player.Bot);

    public string Starter => Player.IsStarter ? "●" : "";

    public string Remaining => $"{Player.Remaining}";

    public string Average => Texts.Format(Strings.Match_Average, Texts.Number(Player.Average, MetricFormat.Decimal));

    public string Checkout => Texts.Format(Strings.Match_Checkout, Texts.Number(Player.CheckoutRate, MetricFormat.Percent, Player.CheckoutRatio));

    public string Last => Texts.Format(Strings.Match_Last, Player.LastVisit?.ToString(Texts.Culture) ?? "–", Player.DartsInLeg);
}

/// <summary>Line in the table of visits.</summary>
public sealed record VisitRow(string Name, bool ShowName, IReadOnlyList<string> Darts, string Points, bool IsBust, string Remaining)
{
    public static VisitRow From(VisitView visit, string name, bool showName) => new(
        name,
        showName,
        [.. visit.Darts.Select(Texts.Darts)],
        visit.IsBust ? Strings.Match_Bust : visit.Points.ToString(Texts.Culture),
        visit.IsBust,
        visit.Remaining.ToString(Texts.Culture));
}

public sealed partial class MatchPlayViewModel : PageViewModel
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly IMatchService _matches;
    private MatchView _match;
    private bool _isLeft;

    [ObservableProperty]
    private IReadOnlyList<PlayerPanel> _players = [];

    [ObservableProperty]
    private IReadOnlyList<string> _slots = [];

    [ObservableProperty]
    private string _position = "";

    [ObservableProperty]
    private string? _hint;

    [ObservableProperty]
    private IReadOnlyList<VisitRow> _history = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFinished))]
    private string? _winner;

    public MatchPlayViewModel(MainViewModel main, MatchView match)
        : base(main)
    {
        _match = match;
        _matches = Services.Matches;
        Pad = new DartPadViewModel(
            d => _ = ChangeAsync(m => _matches.ThrowAsync(m.SessionId, m.DartIndex, d.ToString())),
            () => _ = ChangeAsync(m => m.DartIndex == 0 ? Task.FromResult(m) : _matches.UndoAsync(m.SessionId, m.DartIndex)));
        Refresh();
        _matches.Changed += OnMatchChanged;
        Services.Client.Changed += OnConnectionChanged;
    }

    /// <summary>Pause before every dart of a simulated opponent, so that people can follow.</summary>
    public static TimeSpan BotDelay { get; set; } = TimeSpan.FromMilliseconds(700);

    public override string Title => $"{_match.Config.StartScore}, {Texts.WithoutBrackets(Choices.Out.First(o => o.Value == _match.Config.Out).Label)}";

    /// <summary>What it takes to win, like on television: "First to 3 sets · First to 3 legs".</summary>
    public string Goal
    {
        get
        {
            var (sets, legs) = (_match.Config.Sets, _match.Config.Legs);
            var text = legs.Target == 1
                ? Strings.Match_FirstToLeg
                : Texts.Format(legs.Type == GoalType.FirstTo ? Strings.Match_FirstToLegs : Strings.Match_BestOfLegs, legs.Count);
            return ShowSets
                ? Texts.Format(sets.Type == GoalType.FirstTo ? Strings.Match_FirstToSets : Strings.Match_BestOfSets, sets.Count) + "  ·  " + text
                : text;
        }
    }

    public bool ShowSets => _match.Config.Sets.Target > 1;

    public DartPadViewModel Pad { get; }

    public bool IsFinished => Winner is not null;

    public override bool OnKey(Key key, string? symbol) => Pad.OnKey(key, symbol);

    public override void Leave()
    {
        _isLeft = true;
        _matches.Changed -= OnMatchChanged;
        Services.Client.Changed -= OnConnectionChanged;
    }

    /// <summary>Interrupts the match. It can be resumed later.</summary>
    public override Task GoBackAsync() => Main.GoAsync(new MatchSetupViewModel(Main));

    [RelayCommand]
    private async Task Abort()
    {
        if (await Main.ConfirmAsync(
            Strings.Match_AbortConfirm,
            Strings.Match_AbortAction))
        {
            await Main.TryAsync(async () =>
            {
                _matches.Changed -= OnMatchChanged;
                await _matches.AbortAsync(_match.SessionId);
                await Main.ShowMenuAsync();
            });
        }
    }

    [RelayCommand]
    private Task Complete() => Main.TryAsync(async () =>
    {
        _matches.Changed -= OnMatchChanged;
        await _matches.CompleteAsync(_match.SessionId);
        await Main.ShowMenuAsync();
    });

    private async Task ChangeAsync(Func<MatchView, Task<MatchView>> change)
    {
        // Quick inputs are processed in order.
        await _gate.WaitAsync();
        try
        {
            await Main.TryAsync(async () =>
            {
                try
                {
                    Show(await change(_match));
                }
                catch (AppException e) when (e.Error == AppError.Conflict)
                {
                    // Another device was faster.
                    await ReloadAsync();
                    throw;
                }
            });
        }
        finally
        {
            _gate.Release();
        }
    }

    // Changes also come from other devices and therefore from other threads.
    private void OnMatchChanged(MatchUpdate update)
    {
        if (update.SessionId == _match.SessionId)
        {
            Dispatcher.UIThread.Post(() => _ = ReceiveAsync(update.Match));
        }
    }

    /// <summary>Changes made while the connection was interrupted have not been announced.</summary>
    private void OnConnectionChanged() => Dispatcher.UIThread.Post(() =>
    {
        if (!_isLeft && Services.Client.IsConnected)
        {
            _ = Main.TryAsync(ReloadAsync);
        }
    });

    private async Task ReloadAsync()
    {
        MatchView? match = null;
        try
        {
            match = await _matches.GetAsync(_match.SessionId);
        }
        catch (AppException e) when (e.Error == AppError.NotFound)
        {
        }

        await ReceiveAsync(match);
    }

    private async Task ReceiveAsync(MatchView? match)
    {
        if (_isLeft)
        {
            return;
        }

        if (match is not null)
        {
            Show(match);
            return;
        }

        if (await Main.TryAsync(Main.ShowMenuAsync))
        {
            Main.Message = Strings.Match_ClosedElsewhere;
        }
    }

    /// <summary>Shows a state unless a more recent one is already visible.</summary>
    private void Show(MatchView match)
    {
        if (match.Revision > _match.Revision)
        {
            _match = match;
            Refresh();
        }
    }

    private async Task PlayBotAsync(MatchView match)
    {
        await Task.Delay(BotDelay);
        if (!_isLeft && _match == match)
        {
            await ChangeAsync(m => _matches.ThrowBotAsync(m.SessionId, m.DartIndex));
        }
    }

    private void Refresh()
    {
        var match = _match;
        Pad.IsEnabled = match.WinnerSeat is null && !match.IsBotTurn;
        Players = [.. match.Players.Select(p => new PlayerPanel(p, p.Seat == match.CurrentSeat && match.WinnerSeat is null, ShowSets, p.Seat == match.WinnerSeat))];
        Slots = [.. Enumerable.Range(0, 3).Select(i => i < match.CurrentDarts.Count ? Texts.Darts(match.CurrentDarts[i]) : "·")];
        Position = ShowSets
            ? Texts.Format(Strings.Match_PositionSet, match.SetNo, match.LegNo)
            : Texts.Format(Strings.Match_PositionLeg, match.LegNo);
        Hint = match.CheckoutHint.Count == 0 ? null : Texts.Ltr(Texts.Darts(string.Join("   ", match.CheckoutHint)));
        var names = match.Players.ToDictionary(p => p.Seat, p => Texts.Player(p.Name, p.Bot));
        History =
        [
            .. match.LegVisits.Reverse().Take(30).Select(v => VisitRow.From(v, names[v.Seat], names.Count > 1)),
        ];
        Winner = match.WinnerSeat is { } seat
            ? match.Players.Count > 1 ? Texts.Format(Strings.Match_Winner, names[seat]) : Strings.Match_Done
            : null;
        if (match.IsBotTurn)
        {
            _ = PlayBotAsync(match);
        }
    }
}
