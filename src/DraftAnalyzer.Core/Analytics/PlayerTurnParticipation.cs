using DraftAnalyzer.Core.Models;

namespace DraftAnalyzer.Core.Analytics;

// Active and Ally are the original turn-start snapshots, even after a switch or faint.
public sealed record PlayerTurnParticipation(
    TeamTurnParticipation TeamTurn, string Slot, PlayerState Active, PlayerState? Ally)
{
    public BattleReplay Replay => TeamTurn.Replay;
    public GameKey Game => TeamTurn.Game;
    public TurnSnapshot Turn => TeamTurn.Turn;
    public BattleState State => TeamTurn.State;
    public Team Team => TeamTurn.Team;
    public string Side => TeamTurn.Side;
    public Player Player => Active.Player;
    public bool IsSolo => Ally is null;
    public bool IsDuo => Ally is not null;
}
