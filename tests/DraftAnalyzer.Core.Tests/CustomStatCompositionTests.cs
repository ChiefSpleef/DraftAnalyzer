using DraftAnalyzer.Core.Analytics;
using DraftAnalyzer.Core.Models;

internal static class CustomStatCompositionTests
{
    public static (string Name, Action Run)[] Cases =>
    [
        ("Custom KO/damage and terrain output functions compose filters and both qualifiers", CombinedQueries),
        ("KO/damage qualifiers include exactly fifty damage and one KO", InclusiveThresholds)
    ];

    private static void Check(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static void CombinedQueries()
    {
        using var season = new TestSeason();
        League league = season.Import("""
            |turn|1
            |move|p1b: Psyduck|Water Gun|p2b: Sandshrew
            |-damage|p2b: Sandshrew|10/100
            |move|p2a: Pidgey|Gust|p1b: Psyduck
            |-damage|p1b: Psyduck|90/100
            |-fieldstart|move: Electric Terrain
            |move|p1a: Squirtle|Tackle|p2a: Pidgey
            |-damage|p2a: Pidgey|0 fnt
            |faint|p2a: Pidgey
            |-fieldstart|move: Grassy Terrain
            |move|p1a: Squirtle|Tackle|p2b: Sandshrew
            |-damage|p2b: Sandshrew|0 fnt
            |faint|p2b: Sandshrew
            |switch|p2a: Abra|Abra|100/100
            |-sethp|p1b: Psyduck|10/100
            |move|p2a: Abra|Psybeam|p1b: Psyduck
            |-damage|p1b: Psyduck|0 fnt
            |faint|p1b: Psyduck
            |-fieldend|move: Grassy Terrain
            |move|p2a: Abra|Psybeam|p1a: Squirtle
            |-damage|p1a: Squirtle|90/100
            """);
        var games = league.GetGames(1).Take(1).ToArray();
        var damage = DamageAnalytics.OpponentDamage(games).ToArray();
        var kos = KnockoutAnalytics.OpponentKnockouts(games).ToArray();
        var d = damage.ToLookup(context => context.Source!);
        var k = kos.ToLookup(context => context.Source!);
        double Damage(Player player) => d[player].Sum(context => context.Amount);
        double KOs(Player player) => k[player].Sum(context => context.Amount);
        var ratio = new CalculatedStat<Player>("KOs per damage", "KO / HP percentage point",
            player => Damage(player) == 0 ? null : KOs(player) / Damage(player), DecimalPlaces: 6);
        var minimumDamage = new StatQualifier<Player>("At least 50 damage", player => Damage(player) >= 50);
        var minimumKOs = new StatQualifier<Player>("At least 1 KO", player => KOs(player) >= 1);
        var ranked = StatLeaderboard.Rank(league.Players.Values, ratio, minimumDamage, minimumKOs);
        Check(ranked.Count == 1 && ranked[0].Subject.Species == "Squirtle" &&
            Math.Abs(ranked[0].Value - 2.0 / 110) < 1e-9,
            "Independent damage and KO qualification did not apply to the same evidence.");

        var anyTerrain = DamageConditions.FieldHas(FieldEffectKind.Terrain);
        var terrainDamage = damage.Where(anyTerrain).ToLookup(context => context.Source!);
        var terrainKOs = kos.Where(context => anyTerrain(context.DamageContext)).ToLookup(context => context.Source!);
        var output = new CalculatedStat<Player>("Basic Output in terrain", "output points", player =>
            100 * terrainKOs[player].Sum(context => context.Amount) + terrainDamage[player].Sum(context => context.Amount));
        Check(output.Calculate(league.Players["Squirtle"]) == 310 && output.Calculate(league.Players["Abra"]) == 110 &&
            output.Calculate(league.Players["Psyduck"]) == 0, "Terrain output omitted a terrain or included outside events.");
        Check(damage.Where(anyTerrain).All(context => context.State.FieldEffects.Count(effect => effect.Kind == FieldEffectKind.Terrain) == 1),
            "Terrain replacement duplicated condition membership.");
        Check(!games[0].NeedsManualReview, "Valid composition fixture produced review flags.");
    }

    private static void InclusiveThresholds()
    {
        using var season = new TestSeason();
        League league = season.Import("""
            |turn|1
            |-sethp|p2a: Pidgey|50/100
            |move|p1a: Squirtle|Tackle|p2a: Pidgey
            |-damage|p2a: Pidgey|0 fnt
            |faint|p2a: Pidgey
            """);
        var games = league.GetGames(1).Take(1).ToArray();
        var d = DamageAnalytics.OpponentDamage(games).ToLookup(context => context.Source!);
        var k = KnockoutAnalytics.OpponentKnockouts(games).ToLookup(context => context.Source!);
        double Damage(Player player) => d[player].Sum(context => context.Amount);
        double KOs(Player player) => k[player].Sum(context => context.Amount);
        var stat = new CalculatedStat<Player>("KOs per damage", "KO / HP percentage point",
            player => Damage(player) == 0 ? null : KOs(player) / Damage(player), DecimalPlaces: 6);
        var rows = StatLeaderboard.Rank(league.Players.Values, stat,
            new StatQualifier<Player>("At least 50 damage", player => Damage(player) >= 50),
            new StatQualifier<Player>("At least 1 KO", player => KOs(player) >= 1));
        Check(rows.Count == 1 && rows[0].Subject.Species == "Squirtle" && rows[0].Value == .02,
            "Exact qualification boundary was excluded.");
    }
}
