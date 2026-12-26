using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using Avalonia.Input;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DartsMaster.Application;
using DartsMaster.Application.Games;
using DartsMaster.Domain;
using DartsMaster.Domain.Mental;
using DartsMaster.UI.Resources;

namespace DartsMaster.UI.ViewModels;

public sealed partial class MentalSetupViewModel(MainViewModel main) : PageViewModel(main)
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRemaining), nameof(MaxLimit))]
    private Option<string> _mode = new("", "");

    [ObservableProperty]
    private decimal _tasks = 10;

    [ObservableProperty]
    private decimal _minutes;

    [ObservableProperty]
    private decimal _min = 101;

    [ObservableProperty]
    private decimal _max = 501;

    [ObservableProperty]
    private Option<AskFor> _ask = AskOptions[0];

    [ObservableProperty]
    private decimal _maxDarts = 3;

    [ObservableProperty]
    private Option<OutRule> _out = Choices.Out[1];

    public override string Title => Strings.MentalSetup_Title;

    public static IReadOnlyList<Option<AskFor>> AskOptions =>
    [
        new(AskFor.Remaining, Strings.Ask_Remaining),
        new(AskFor.Sum, Strings.Ask_Sum),
        new(AskFor.Both, Strings.Ask_Both),
    ];

    public IReadOnlyList<Option<string>> Modes { get; } =
        [new(ModeKeys.MentalRemaining, Texts.Mode(ModeKeys.MentalRemaining)), new(ModeKeys.MentalCheckout, Texts.Mode(ModeKeys.MentalCheckout))];

    public IReadOnlyList<Option<OutRule>> OutOptions => Choices.Out;

    public bool IsRemaining => Mode.Value == ModeKeys.MentalRemaining;

    public decimal MaxLimit => IsRemaining ? 1001 : 180;

    public override Task LoadAsync() => SelectAsync(Modes[0]);

    partial void OnModeChanged(Option<string>? oldValue, Option<string> newValue)
    {
        if (oldValue?.Value is { Length: > 0 } && newValue is not null)
        {
            _ = Main.TryAsync(() => SelectAsync(newValue));
        }
    }

    private async Task SelectAsync(Option<string> mode)
    {
        var fallback = mode.Value == ModeKeys.MentalRemaining ? new MentalConfig() : new MentalConfig { MinScore = 2, MaxScore = 170 };
        var config = await Services.Settings.GetAsync<MentalConfig>(SettingScope.Profile, SettingKeys.Setup + mode.Value, ProfileId) ?? fallback;
        Mode = mode;
        Tasks = config.Tasks;
        Minutes = config.TimeLimitSeconds / 60m;
        Max = config.MaxScore;
        Min = config.MinScore;
        Ask = AskOptions.First(o => o.Value == config.Ask);
        MaxDarts = config.MaxDarts;
        Out = Choices.Out.First(o => o.Value == config.Out);
    }

    [RelayCommand]
    private Task Start() => Main.TryAsync(async () =>
    {
        var config = new MentalConfig
        {
            Tasks = (int)Tasks,
            TimeLimitSeconds = (int)(Minutes * 60),
            MinScore = (int)Min,
            MaxScore = (int)Max,
            Ask = Ask.Value,
            MaxDarts = (int)MaxDarts,
            Out = Out.Value,
        };
        var task = await Services.Mental.StartAsync(ProfileId, Mode.Value, config);
        await Services.Settings.SetAsync(SettingScope.Profile, SettingKeys.Setup + Mode.Value, config, ProfileId);
        await Main.GoAsync(new MentalPlayViewModel(Main, Mode.Value, config, task));
    });
}

public sealed partial class MentalPlayViewModel : PageViewModel
{
    private readonly string _mode;
    private readonly MentalConfig _config;
    private readonly Stopwatch _taskTime = Stopwatch.StartNew();
    private readonly Stopwatch _totalTime = Stopwatch.StartNew();
    private readonly DispatcherTimer _timer;
    private readonly List<Dart> _route = [];
    private MentalTask _task;
    private bool _isBusy;

    [ObservableProperty]
    private string _prompt = "";

    [ObservableProperty]
    private IReadOnlyList<string> _darts = [];

    [ObservableProperty]
    private string _progress = "";

    [ObservableProperty]
    private string _clock = "";

    [ObservableProperty]
    private string _sum = "";

    [ObservableProperty]
    private string _remaining = "";

    [ObservableProperty]
    private string? _feedback;

    [ObservableProperty]
    private bool _isGoodFeedback;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRunning))]
    private bool _isPaused;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRunning), nameof(CanPause))]
    private string? _summary;

    public MentalPlayViewModel(MainViewModel main, string mode, MentalConfig config, MentalTask task)
        : base(main)
    {
        _mode = mode;
        _config = config;
        _task = task;
        Pad = new DartPadViewModel(AddDart, RemoveDart);
        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(200), DispatcherPriority.Background, (_, _) => Tick());
        Show(task);
        _timer.Start();
    }

    /// <summary>Asks the view to place the cursor in the first input field.</summary>
    public event Action? FocusRequested;

    public static string SubmitText => Texts.WithKey(Strings.Mental_Submit);

    public override string Title => Texts.Mode(_mode);

    public bool IsRemaining => _mode == ModeKeys.MentalRemaining;

    public bool IsCheckout => !IsRemaining;

    public bool AsksSum => IsRemaining && _config.Ask != AskFor.Remaining;

    public bool AsksRemaining => IsRemaining && _config.Ask != AskFor.Sum;

    public bool IsRunning => !IsPaused && Summary is null;

    public bool CanPause => Summary is null;

    public DartPadViewModel Pad { get; }

    public ObservableCollection<string> Route { get; } = [];

    public override void Leave() => _timer.Stop();

    public override async Task GoBackAsync()
    {
        if (Summary is null)
        {
            await Services.Mental.AbortAsync(_task.SessionId);
        }

        await Main.GoAsync(new MentalSetupViewModel(Main));
    }

    public override bool OnKey(Key key, string? symbol)
    {
        if (Summary is not null)
        {
            return false;
        }

        if (key == Key.Enter && (Pad.Typed.Length == 0 || IsRemaining))
        {
            _ = SubmitAsync();
            return true;
        }

        return IsCheckout && IsRunning && Pad.OnKey(key, symbol);
    }

    [RelayCommand]
    private Task Submit() => SubmitAsync();

    [RelayCommand]
    private Task Skip() => StepAsync(() => Services.Mental.SkipAsync(_task.SessionId, _task.No, _taskTime.Elapsed));

    [RelayCommand]
    private void Pause()
    {
        IsPaused = !IsPaused;
        if (IsPaused)
        {
            _taskTime.Stop();
            _totalTime.Stop();
        }
        else
        {
            _taskTime.Start();
            _totalTime.Start();
            FocusRequested?.Invoke();
        }
    }

    [RelayCommand]
    private Task Again() => Main.TryAsync(async () =>
        await Main.GoAsync(new MentalPlayViewModel(Main, _mode, _config, await Services.Mental.StartAsync(ProfileId, _mode, _config))));

    private async Task SubmitAsync()
    {
        if (!IsRunning)
        {
            return;
        }

        MentalAnswer answer;
        if (IsCheckout)
        {
            if (Route.Count == 0)
            {
                return;
            }

            answer = new MentalAnswer(Checkout: new CheckoutAnswer([.. _route.Select(d => d.ToString())]));
        }
        else
        {
            var sum = Parse(Sum);
            var remaining = Parse(Remaining);
            if ((AsksSum && sum is null) || (AsksRemaining && remaining is null))
            {
                FocusRequested?.Invoke();
                return;
            }

            answer = new MentalAnswer(new RemainingAnswer(sum, remaining));
        }

        await StepAsync(() => Services.Mental.AnswerAsync(_task.SessionId, _task.No, answer, _taskTime.Elapsed));
    }

    private async Task StepAsync(Func<Task<MentalStep>> action)
    {
        if (_isBusy || !IsRunning)
        {
            return;
        }

        _isBusy = true;
        try
        {
            await Main.TryAsync(async () => Handle(await action()));
        }
        finally
        {
            _isBusy = false;
        }
    }

    private void Handle(MentalStep step)
    {
        IsGoodFeedback = step.IsCorrect;
        if (step.Solution.Count == 0)
        {
            Feedback = Strings.Mental_Wrong;
            Reset();
            return;
        }

        var solution = IsRemaining
            ? Texts.Format(Strings.Mental_SolutionRemaining, step.Solution[0], step.Solution[1])
            : Texts.Format(Strings.Mental_SolutionCheckout, _task.Checkout!.Score, Texts.Ltr(Texts.Darts(string.Join("  ", step.Solution))));
        Feedback = $"{(step.IsCorrect ? Strings.Mental_Right : Strings.Mental_Skipped)} {solution}";
        if (step.Summary is { } summary)
        {
            Finish(summary);
        }
        else
        {
            Show(step.Next!);
        }
    }

    private void Show(MentalTask task)
    {
        _task = task;
        Prompt = $"{task.Remaining?.ScoreBefore ?? task.Checkout!.Score}";
        Darts = [.. (task.Remaining?.Darts ?? []).Select(Texts.Darts)];
        Progress = _config.Tasks > 0
            ? Texts.Format(Strings.Mental_Progress, task.No, _config.Tasks)
            : Texts.Format(Strings.Mental_ProgressOpen, task.No);
        Reset();
        _taskTime.Restart();
    }

    private void Reset()
    {
        Sum = "";
        Remaining = "";
        _route.Clear();
        Route.Clear();
        FocusRequested?.Invoke();
    }

    private void Finish(MentalSummary summary)
    {
        _timer.Stop();
        Summary = Texts.Format(
            Strings.Mental_Summary,
            summary.Solved,
            summary.Tasks,
            Texts.Number(summary.FirstTryRate, Application.Statistics.MetricFormat.Percent),
            summary.Errors,
            Texts.Number(summary.MeanSeconds, Application.Statistics.MetricFormat.Seconds));
    }

    private void Tick()
    {
        if (_config.TimeLimitSeconds == 0)
        {
            Clock = _totalTime.Elapsed.ToString(@"m\:ss", CultureInfo.InvariantCulture);
            return;
        }

        var left = TimeSpan.FromSeconds(_config.TimeLimitSeconds) - _totalTime.Elapsed;
        Clock = (left < TimeSpan.Zero ? TimeSpan.Zero : left).ToString(@"m\:ss", CultureInfo.InvariantCulture);
        if (left <= TimeSpan.Zero && !_isBusy && Summary is null)
        {
            _isBusy = true;
            _timer.Stop();
            _ = Main.TryAsync(async () => Finish(await Services.Mental.FinishAsync(_task.SessionId, _taskTime.Elapsed)));
        }
    }

    private void AddDart(Dart dart)
    {
        if (IsRunning && Route.Count < _config.MaxDarts)
        {
            _route.Add(dart);
            Route.Add(Texts.Darts(dart.ToString()));
        }
    }

    private void RemoveDart()
    {
        if (Route.Count > 0)
        {
            _route.RemoveAt(_route.Count - 1);
            Route.RemoveAt(Route.Count - 1);
        }
    }

    private static int? Parse(string text) => int.TryParse(text, NumberStyles.Integer, Texts.Culture, out var value) ? value : null;
}

/// <summary>Option lists used by several pages.</summary>
public static class Choices
{
    public static IReadOnlyList<Option<OutRule>> Out =>
        [new(OutRule.Single, Strings.Out_Single), new(OutRule.Double, Strings.Out_Double), new(OutRule.Master, Strings.Out_Master)];

    public static IReadOnlyList<Option<InRule>> In => [new(InRule.Straight, Strings.In_Straight), new(InRule.Double, Strings.In_Double)];
}
