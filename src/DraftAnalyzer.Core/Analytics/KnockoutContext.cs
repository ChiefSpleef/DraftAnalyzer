using DraftAnalyzer.Core.Models;

namespace DraftAnalyzer.Core.Analytics;

public sealed record KnockoutContext(
    BattleReplay Replay, FaintEvent Faint, KnockoutCredit Credit, ConditionTiming Timing)
{
    public Player? Source => Credit.Source;
    public Team? SourceTeam => Credit.SourceTeam;
    public double Amount => Credit.Amount;
    public DamageContext DamageContext => new(Replay,
        Faint.Damage ?? throw new InvalidOperationException("Attributed KO credit requires causal damage."),
        Credit.DamageCredit, Timing);
    public bool IsDirect => DamageContext.IsDirect;
    public bool IsDefensive => DamageContext.IsDefensive;
    public BattleState State => DamageContext.State;
}
