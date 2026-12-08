using DraftAnalyzer.Core.Models;

namespace DraftAnalyzer.Core.Analytics;

// One occupied side at a turn boundary, irrespective of how many Pokemon are active.
public sealed record TeamTurnParticipation(
    BattleReplay Replay, TurnSnapshot Turn, Team Team, string Side,
    PlayerState? SlotA, PlayerState? SlotB)
{
    public GameKey Game => Replay.Game;
    public BattleState State => Turn.StartState;
    public int ActiveCount => (SlotA is null ? 0 : 1) + (SlotB is null ? 0 : 1);
    public bool IsSolo => ActiveCount == 1;
    public bool IsDuo => ActiveCount == 2;
}
