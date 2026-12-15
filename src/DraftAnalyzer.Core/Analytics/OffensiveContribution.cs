using DraftAnalyzer.Core.Models;

namespace DraftAnalyzer.Core.Analytics;

// Source is causal ownership; the original scoring-event snapshot determines on-field credit.
public sealed record OffensiveContribution(
    BattleReplay Replay, int Turn, GameEvent Event, Player Source, Team SourceTeam, OffensiveOutput Output)
{
    public GameKey Game => Replay.Game;
}
