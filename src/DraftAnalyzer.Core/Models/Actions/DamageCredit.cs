namespace DraftAnalyzer.Core.Models;

public sealed record DamageCredit(double Amount, MoveAction? Move = null, DamagingEffect? Effect = null,
    Player? ExplicitSource = null, Team? ExplicitSourceTeam = null)
{
    public Player? Source => HasExplicitSource ? ExplicitSource : Effect is null ? Move?.User : Effect.Source;
    public Team? SourceTeam => HasExplicitSource ? ExplicitSourceTeam : Effect is null ? Move?.Team : Effect.SourceTeam;
    private bool HasExplicitSource => ExplicitSource is not null || ExplicitSourceTeam is not null;
}
