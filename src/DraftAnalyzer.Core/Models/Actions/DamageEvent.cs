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
    public double UnattributedAmount => Credits.Count == 0 ? Amount :
        Credits.Where(credit => credit.Source is null).Sum(credit => credit.Amount);
    public double RoundingDifference => Credits.Count == 0 ? 0 : Amount - Credits.Sum(credit => credit.Amount);
}
