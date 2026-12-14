namespace DraftAnalyzer.Core.Models;

public sealed record KnockoutCredit(double Amount, DamageCredit DamageCredit)
{
    public Player? Source => DamageCredit.Source;
    public Team? SourceTeam => DamageCredit.SourceTeam;
}
