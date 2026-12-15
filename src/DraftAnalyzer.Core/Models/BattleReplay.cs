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
    public IReadOnlyList<SubstituteHit> SubstituteHits { get; init; } = Array.Empty<SubstituteHit>();
    public IReadOnlyList<FaintEvent> Faints { get; init; } = Array.Empty<FaintEvent>();
    public IReadOnlyList<DamagingEffect> DamagingEffects { get; init; } = Array.Empty<DamagingEffect>();
    public IReadOnlyList<ReplayReviewIssue> ReviewIssues { get; init; } = Array.Empty<ReplayReviewIssue>();
    public bool NeedsManualReview => ReviewIssues.Count > 0;
}
