namespace DartsMaster.Domain.Play;

public enum GoalType
{
    FirstTo,
    BestOf,
}

/// <summary>Target for sets or legs.</summary>
public sealed record Goal(GoalType Type, int Count)
{
    /// <summary>Number of wins required.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public int Target => Type == GoalType.FirstTo ? Count : (Count / 2) + 1;
}

/// <summary>Rule for the deciding set: required margin and the tie at which one last leg decides.</summary>
public sealed record FinalSetRule(int WinBy = 1, int SuddenDeathAt = 5);

public sealed record X01Config
{
    public int StartScore { get; init; } = 501;

    public InRule In { get; init; } = InRule.Straight;

    public OutRule Out { get; init; } = OutRule.Double;

    public Goal Sets { get; init; } = new(GoalType.FirstTo, 3);

    public Goal Legs { get; init; } = new(GoalType.FirstTo, 3);

    public FinalSetRule FinalSet { get; init; } = new();

    /// <summary>Simulated opponents by seat.</summary>
    public IReadOnlyDictionary<int, BotLevel> Bots { get; init; } = new Dictionary<int, BotLevel>();

    /// <summary>Sets to win per round of the PDC World Championship, from round 1 to the final.</summary>
    public static IReadOnlyList<int> WorldChampionshipSets { get; } = [3, 3, 4, 4, 5, 6, 7];

    /// <summary>Format of the PDC World Championship. In round 1 the last set needs no minimum margin.</summary>
    public static X01Config WorldChampionship(int round) => new()
    {
        Sets = new Goal(GoalType.FirstTo, WorldChampionshipSets[round - 1]),
        FinalSet = new FinalSetRule(round == 1 ? 1 : 2),
    };

    public void Validate()
    {
        if (StartScore is < 2 or > 10001)
        {
            throw new GameRuleException(GameRule.StartScoreRange);
        }

        foreach (var goal in new[] { Sets, Legs })
        {
            if (goal.Count is < 1 or > 99)
            {
                throw new GameRuleException(GameRule.GoalRange);
            }

            if (goal.Type == GoalType.BestOf && goal.Count % 2 == 0)
            {
                throw new GameRuleException(GameRule.BestOfEven);
            }
        }

        if (FinalSet.WinBy is < 1 or > 2 || (FinalSet.WinBy > 1 && FinalSet.SuddenDeathAt < Legs.Target - 1))
        {
            throw new GameRuleException(GameRule.FinalSetInvalid);
        }

        if (Bots.Values.Any(b => !b.IsValid))
        {
            throw new GameRuleException(GameRule.BotRange);
        }
    }
}
