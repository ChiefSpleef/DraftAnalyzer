using DraftAnalyzer.Core.Models;

namespace DraftAnalyzer.Core.Analytics;

public static class OffensiveAnalytics
{
    public static IEnumerable<OutputContribution> Contributions(IEnumerable<BattleReplay> games) =>
        BattleOutputAnalytics.Contributions(games);

    public static IReadOnlyList<PlayerOutputTurn> PlayerTurns(IEnumerable<BattleReplay> games)
    {
        ArgumentNullException.ThrowIfNull(games);
        BattleReplay[] selected = games.ToArray();
        return PlayerTurns(selected, Contributions(selected));
    }

    public static IReadOnlyList<PlayerOutputTurn> PlayerTurns(IEnumerable<BattleReplay> games,
        IEnumerable<OutputContribution> contributions) =>
        BattleOutputAnalytics.PlayerTurns(games, contributions, contribution => contribution.SourceTeam);

    public static CalculatedStat<Player> Rating(IEnumerable<PlayerOutputTurn> turns) =>
        BattleOutputAnalytics.Rating(turns, "Offensive rating", higherIsBetter: true);
}
