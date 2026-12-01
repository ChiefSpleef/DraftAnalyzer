namespace DraftAnalyzer.Core.Models;

public sealed record DamageCredit(double Amount, MoveAction? Move = null, DamagingEffect? Effect = null)
{
    public Player? Source => Effect is null ? Move?.User : Effect.Source;
    public Team? SourceTeam => Effect is null ? Move?.Team : Effect.SourceTeam;
}
