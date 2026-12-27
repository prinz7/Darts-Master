namespace DartsMaster.Domain;

/// <summary>
/// A game mode as a pure function: the state follows solely from configuration and inputs.
/// Resume and undo replay the stored inputs.
/// </summary>
public interface IGameMode<in TConfig, TState, in TInput>
{
    /// <summary>Permanent key, never renamed.</summary>
    string Key { get; }

    /// <summary>Increases when the rules or the JSON format of the configuration change.</summary>
    int Version { get; }

    TState Start(TConfig config, int seatCount);

    TState Apply(TState state, TInput input);
}

public static class GameModeExtensions
{
    public static TState Replay<TConfig, TState, TInput>(
        this IGameMode<TConfig, TState, TInput> mode, TConfig config, int seatCount, IEnumerable<TInput> inputs) =>
        inputs.Aggregate(mode.Start(config, seatCount), mode.Apply);
}

public static class ModeKeys
{
    public const string X01 = "play.x01";
    public const string BoardSingles = "board.singles";
    public const string BoardDoubles = "board.doubles";
    public const string BoardScoring = "board.scoring";
    public const string BoardCheckout = "board.checkout";
    public const string BoardLadder = "board.ladder";
    public const string MentalRemaining = "mental.remaining";
    public const string MentalCheckout = "mental.checkout";
}
