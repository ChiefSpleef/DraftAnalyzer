using DraftAnalyzer.Core.Models;

namespace DraftAnalyzer.Core.Analytics;

// One game/turn per Pokemon with any on-field presence, including entry or departure.
// Output is the side's production or allowance while this Pokemon was actually on the field.
public sealed record PlayerOutputTurn(
    BattleReplay Replay, TurnSnapshot Turn, Team Team, Player Player, BattleOutput Output)
{
    public GameKey Game => Replay.Game;
    public double Points => Output.Points;
}
