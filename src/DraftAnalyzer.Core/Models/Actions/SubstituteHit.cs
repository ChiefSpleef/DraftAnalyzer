namespace DraftAnalyzer.Core.Models;

// A confirmed hit to a substitute, whose hidden HP is not a Pokemon HP measurement.
public sealed record SubstituteHit(
    GameKey Game, int Turn, GameEvent Event, MoveAction Move,
    Player Target, Team TargetTeam, bool BreaksSubstitute)
{
    public Player Source => Move.User;
    public Team SourceTeam => Move.Team;
}
