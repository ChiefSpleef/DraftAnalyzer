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
    public IReadOnlyList<DamageCredit> Credits { get; internal set; } = Array.Empty<DamageCredit>();
    public Player? Source => Credits.Count == 0 ? Move?.User :
        Credits.All(credit => credit.Source == Credits[0].Source) ? Credits[0].Source : null;
    public bool IsFriendlyFire => Credits.Any(credit => credit.SourceTeam == TargetTeam);
    public bool IsSelfInflicted => Credits.Any(credit => credit.Source is not null)
        ? Credits.All(credit => credit.Source == Target)
        : !Event.Arguments.Any(argument => argument == "[of]" || argument.StartsWith("[of] ", StringComparison.Ordinal)) &&
            (string.Equals(Cause, "Recoil", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(Cause, "item: Life Orb", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(Cause, "ability: Dry Skin", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(Cause, "highjumpkick", StringComparison.OrdinalIgnoreCase));
    public double UnattributedAmount => Credits.Count == 0 ? Amount :
        Credits.Where(credit => credit.Source is null).Sum(credit => credit.Amount);
    public double RoundingDifference => Credits.Count == 0 ? 0 : Amount - Credits.Sum(credit => credit.Amount);
}
