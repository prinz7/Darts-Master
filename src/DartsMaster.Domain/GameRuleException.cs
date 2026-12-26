namespace DartsMaster.Domain;

/// <summary>Violated rule. The user interface provides the text.</summary>
public enum GameRule
{
    StartScoreRange,
    GoalRange,
    BestOfEven,
    FinalSetInvalid,
    PlayerCount,
    AlreadyFinished,
    TargetInvalid,
    NoCheckoutInRange,
    NoTaskLimit,
    RangeInvalid,
    DuplicatePlayer,
    MergeWithSelf,
    NameLength,
    UnknownMode,
    BotRange,
    HumanRequired,
}

/// <summary>An input or configuration violates the rules of the mode.</summary>
public sealed class GameRuleException(GameRule rule) : Exception(rule.ToString())
{
    public GameRule Rule { get; } = rule;
}
