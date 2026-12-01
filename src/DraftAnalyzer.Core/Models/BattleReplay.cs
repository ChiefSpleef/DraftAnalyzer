namespace DraftAnalyzer.Core.Models;

public sealed record BattleReplay(
    GameKey Game,
    GameRoster Roster1,
    GameRoster Roster2,
    IReadOnlyList<TurnSnapshot> Turns,
    Team? Winner)
{
    public IReadOnlyList<GameEvent> SetupEvents { get; init; } = Array.Empty<GameEvent>();
    public IReadOnlyList<MoveAction> Moves { get; init; } = Array.Empty<MoveAction>();
    public IReadOnlyList<DamageEvent> Damage { get; init; } = Array.Empty<DamageEvent>();
}
