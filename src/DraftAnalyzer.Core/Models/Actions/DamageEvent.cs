namespace DraftAnalyzer.Core.Models;

// Amount is observed HP loss in percentage points, including a separate record for each hit.
public sealed record DamageEvent(
    GameKey Game,
    int Turn,
    GameEvent Event,
    Player Target,
    Team TargetTeam,
    double Amount,
    MoveAction? Move,
    string? Cause)
{
    public Player? Source => Move?.User;
    public bool IsFriendlyFire => Move is not null && Move.Team == TargetTeam;
}
