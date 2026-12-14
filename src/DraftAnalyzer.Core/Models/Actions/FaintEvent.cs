namespace DraftAnalyzer.Core.Models;

// One confirmed faint announcement, including self-caused and unresolved deaths.
public sealed record FaintEvent(GameKey Game, int Turn, GameEvent Event, Player? Target,
    Team TargetTeam, DamageEvent? Damage, MoveAction? SelfSacrifice = null)
{
    public IReadOnlyList<KnockoutCredit> Credits { get; internal init; } = Array.Empty<KnockoutCredit>();
    public bool IsSelfInflicted => SelfSacrifice is not null || Damage?.IsSelfInflicted == true;
    public bool IsFriendlyFire => Credits.Any(credit => credit.Source is not null &&
        credit.Source != Target && credit.SourceTeam == TargetTeam);
    public string? Cause => Damage?.Cause ?? SelfSacrifice?.Name;
    public double UnattributedAmount => IsSelfInflicted ? 0 : Credits.Count == 0 ? 1 :
        Credits.Where(credit => credit.Source is null || credit.SourceTeam is null).Sum(credit => credit.Amount);
}
