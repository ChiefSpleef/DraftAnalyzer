namespace DraftAnalyzer.Core.Models;

public sealed record EffectContributor(
    Player? Source, Team? SourceTeam, MoveAction? Move = null, GameEvent? SourceEvent = null)
{
    // Frozen when the child application begins, even if these hazards later end.
    public IReadOnlyList<DamagingEffect> OriginEffects { get; init; } = Array.Empty<DamagingEffect>();
}
