using DartsMaster.Domain;
using DartsMaster.Domain.Mental;
using DartsMaster.Domain.Statistics;

namespace DartsMaster.Application.Games;

/// <summary>A task shown to the player. Either Remaining or Checkout is set, depending on the exercise.</summary>
public sealed record MentalTask(Guid SessionId, int No, RemainingPrompt? Remaining, CheckoutPrompt? Checkout);

/// <summary>Answer to a task. Only the part belonging to the exercise is set.</summary>
public sealed record MentalAnswer(RemainingAnswer? Remaining = null, CheckoutAnswer? Checkout = null);

public sealed record MentalSummary(int Tasks, int Solved, double? FirstTryRate, int Errors, double? MeanSeconds);

/// <param name="IsCorrect">Whether the answer is correct. False for skipped tasks.</param>
/// <param name="Solution">Solution or recommended route, available once the task is closed.</param>
/// <param name="Next">Next task; null while the current one is open or when the run ends.</param>
/// <param name="Summary">Set when the run is finished.</param>
public sealed record MentalStep(bool IsCorrect, IReadOnlyList<string> Solution, MentalTask? Next, MentalSummary? Summary);

public interface IMentalService
{
    Task<MentalTask> StartAsync(Guid profileId, string modeKey, MentalConfig config);

    /// <param name="sessionId">Run in progress.</param>
    /// <param name="taskNo">Number of the task shown.</param>
    /// <param name="answer">Answer matching the exercise.</param>
    /// <param name="elapsed">Active time since the task was shown, excluding pauses.</param>
    Task<MentalStep> AnswerAsync(Guid sessionId, int taskNo, MentalAnswer answer, TimeSpan elapsed);

    Task<MentalStep> SkipAsync(Guid sessionId, int taskNo, TimeSpan elapsed);

    /// <summary>Ends the run, for example when time is up. The open task does not count as an error.</summary>
    Task<MentalSummary> FinishAsync(Guid sessionId, TimeSpan elapsed);

    Task AbortAsync(Guid sessionId);
}

public sealed class MentalService(IGameRepository repository, SessionNotifier notifier, Random random) : IMentalService
{
    public async Task<MentalTask> StartAsync(Guid profileId, string modeKey, MentalConfig config)
    {
        config.Validate(modeKey);

        // A run left open by a crash cannot be resumed in a meaningful way.
        foreach (var open in await repository.ListActiveAsync(profileId, SessionCategory.Mental))
        {
            await repository.CloseAsync(open.Id, SessionStatus.Aborted, null);
        }

        var id = await repository.CreateAsync(
            SessionCategory.Mental, modeKey, Domain.Mental.MentalTraining.Version, Json.Write(config), [new SeatInfo(1, profileId, null)]);
        return await NextAsync(id, modeKey, config, 1);
    }

    public async Task<MentalStep> AnswerAsync(Guid sessionId, int taskNo, MentalAnswer answer, TimeSpan elapsed)
    {
        var (header, config, task) = await LoadOpenAsync(sessionId, taskNo);
        var isCorrect = (header.ModeKey, answer) switch
        {
            (ModeKeys.MentalRemaining, { Remaining: { } a }) =>
                Domain.Mental.MentalTraining.IsCorrect(Json.Read<RemainingPrompt>(task.PromptJson), a, config.Ask),
            (ModeKeys.MentalCheckout, { Checkout: { } a }) =>
                Domain.Mental.MentalTraining.IsCorrect(Json.Read<CheckoutPrompt>(task.PromptJson), a),
            _ => throw new ArgumentException("The answer does not match the exercise.", nameof(answer)),
        };

        var stored = new StoredAnswer(task.Answers.Count + 1, answer.Remaining is { } remaining ? Json.Write(remaining) : Json.Write(answer.Checkout), isCorrect, (long)elapsed.TotalMilliseconds);
        await repository.AddAnswerAsync(sessionId, taskNo, stored, isCorrect ? TaskOutcome.Solved : null);
        return isCorrect
            ? await ContinueAsync(header, config, task, true)
            : new MentalStep(false, [], null, null);
    }

    public async Task<MentalStep> SkipAsync(Guid sessionId, int taskNo, TimeSpan elapsed)
    {
        var (header, config, task) = await LoadOpenAsync(sessionId, taskNo);
        await repository.CloseTaskAsync(sessionId, taskNo, TaskOutcome.Skipped, (long)elapsed.TotalMilliseconds);
        return await ContinueAsync(header, config, task, false);
    }

    public async Task<MentalSummary> FinishAsync(Guid sessionId, TimeSpan elapsed)
    {
        var open = (await repository.LoadTasksAsync(sessionId)).LastOrDefault(t => t.Outcome is null);
        if (open is not null)
        {
            await repository.CloseTaskAsync(sessionId, open.No, TaskOutcome.Timeout, (long)elapsed.TotalMilliseconds);
        }

        return await CloseAsync(sessionId);
    }

    public async Task AbortAsync(Guid sessionId)
    {
        await repository.CloseAsync(sessionId, SessionStatus.Aborted, null);
        notifier.Raise();
    }

    /// <summary>Evaluates closed tasks. Tasks ended by the time limit are not counted.</summary>
    internal static IReadOnlyList<MentalResult> ToResults(string modeKey, IEnumerable<StoredTask> tasks) =>
    [
        .. tasks.Where(t => t.Outcome is TaskOutcome.Solved or TaskOutcome.Skipped).Select(t =>
        {
            var (label, score) = modeKey == ModeKeys.MentalCheckout
                ? Describe(Json.Read<CheckoutPrompt>(t.PromptJson))
                : Describe(Json.Read<RemainingPrompt>(t.PromptJson));
            return new MentalResult(
                label,
                score,
                t.Outcome == TaskOutcome.Solved,
                t.Answers.Count(a => !a.IsCorrect),
                t.Answers is [{ IsCorrect: true }, ..],
                t.DurationMs ?? 0);
        }),
    ];

    private static (string, int) Describe(CheckoutPrompt prompt) => ($"{prompt.Score}", prompt.Score);

    private static (string, int) Describe(RemainingPrompt prompt) =>
        ($"{prompt.ScoreBefore} − {string.Join(" ", prompt.Darts)}", prompt.ScoreBefore);

    private static IReadOnlyList<string> Solution(string modeKey, string promptJson)
    {
        if (modeKey == ModeKeys.MentalRemaining)
        {
            var remaining = Json.Read<RemainingPrompt>(promptJson);
            var sum = Domain.Mental.MentalTraining.Sum(remaining);
            return [$"{sum}", $"{remaining.ScoreBefore - sum}"];
        }

        var checkout = Json.Read<CheckoutPrompt>(promptJson);
        return [.. (Checkout.Recommend(checkout.Score, checkout.MaxDarts, checkout.Out) ?? []).Select(d => d.ToString())];
    }

    private async Task<(SessionHeader Header, MentalConfig Config, StoredTask Task)> LoadOpenAsync(Guid sessionId, int taskNo)
    {
        var header = (await repository.LoadAsync(sessionId)).Header;
        var task = (await repository.LoadTasksAsync(sessionId)).LastOrDefault();
        return header.Status == SessionStatus.Active && task is { Outcome: null } && task.No == taskNo
            ? (header, Json.Read<MentalConfig>(header.ConfigJson), task)
            : throw new AppException(AppError.Conflict);
    }

    private async Task<MentalStep> ContinueAsync(SessionHeader header, MentalConfig config, StoredTask task, bool isCorrect)
    {
        var solution = Solution(header.ModeKey, task.PromptJson);
        return config.Tasks > 0 && task.No >= config.Tasks
            ? new MentalStep(isCorrect, solution, null, await CloseAsync(header.Id))
            : new MentalStep(isCorrect, solution, await NextAsync(header.Id, header.ModeKey, config, task.No + 1), null);
    }

    private async Task<MentalTask> NextAsync(Guid sessionId, string modeKey, MentalConfig config, int no)
    {
        var remaining = modeKey == ModeKeys.MentalRemaining ? Domain.Mental.MentalTraining.NextRemaining(random, config) : null;
        var checkout = modeKey == ModeKeys.MentalCheckout ? Domain.Mental.MentalTraining.NextCheckout(random, config) : null;
        await repository.AddTaskAsync(sessionId, no, remaining is not null ? Json.Write(remaining) : Json.Write(checkout));
        return new MentalTask(sessionId, no, remaining, checkout);
    }

    private async Task<MentalSummary> CloseAsync(Guid sessionId)
    {
        var header = (await repository.LoadAsync(sessionId)).Header;
        var stats = MentalStatistics.Calculate(ToResults(header.ModeKey, await repository.LoadTasksAsync(sessionId)), 50);
        await repository.CloseAsync(sessionId, SessionStatus.Finished, null);
        notifier.Raise();
        return new MentalSummary(stats.Tasks, stats.Solved, stats.FirstTryRate, (int)Math.Round((stats.ErrorsPerTask ?? 0) * stats.Tasks), stats.MeanSeconds);
    }
}
