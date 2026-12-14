namespace DraftAnalyzer.Core.Models;

public sealed record DamageCredit(double Amount, MoveAction? Move = null, DamagingEffect? Effect = null,
    Player? ExplicitSource = null, Team? ExplicitSourceTeam = null, EffectContributor? Contributor = null)
{
    // Causal allocation before HP rounding; shared KO credit uses this exact fraction.
    public double Fraction { get; internal init; } = 1;
    public Player? Source => HasExplicitSource ? ExplicitSource : Contributor is not null ? Contributor.Source :
        Effect is null ? Move?.User : Effect.Source;
    public Team? SourceTeam => HasExplicitSource ? ExplicitSourceTeam : Contributor is not null ? Contributor.SourceTeam :
        Effect is null ? Move?.Team : Effect.SourceTeam;
    private bool HasExplicitSource => ExplicitSource is not null || ExplicitSourceTeam is not null;
}
