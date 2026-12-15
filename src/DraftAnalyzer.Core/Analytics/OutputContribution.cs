using DraftAnalyzer.Core.Models;

namespace DraftAnalyzer.Core.Analytics;

// Source is causal ownership; the original scoring-event snapshot determines on-field credit.
public sealed record OutputContribution(
    BattleReplay Replay, int Turn, GameEvent Event, Player Source, Team SourceTeam,
    Player Target, Team TargetTeam, BattleOutput Output)
{
    public GameKey Game => Replay.Game;
}
