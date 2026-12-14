using DraftAnalyzer.Core.Analytics;
using DraftAnalyzer.Core.Models;

internal static class CalculatedStatTests
{
    public static (string Name, Action Run)[] Cases =>
    [
        ("Damage per turn counts misses, protection and inability to move in its denominator", DamageFreeTurns),
        ("Zero-turn rates are undefined while participating zero-damage players receive zero", UndefinedRates),
        ("Minimum turns is inclusive and composes with other qualifiers", MinimumTurns),
        ("Rates divide combined totals and qualifiers use the selected game scope", ScopedTotals),
        ("Damage per active turn retains residual credit after the setter leaves", OffFieldDamage),
        ("Damage rates preserve shared credits and their rounding", SharedCredits),
        ("Damage rates include defensive credit and exclude friendly and self damage", OpponentCredit),
        ("Stat functions rank any subject type with qualifiers, ties and either direction", GenericRanking)
    ];

    private static void Check(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static void Near(double expected, double? actual) =>
        Check(actual.HasValue && Math.Abs(expected - actual.Value) < 1e-9, $"Expected {expected}, got {actual}.");

    private static CalculatedStat<Player> Rate(IEnumerable<BattleReplay> games) => DamageAnalytics.DamagePerTurn(
        DamageAnalytics.OpponentDamage(games), TurnParticipation.PlayerTurns(games));

    private static string HitAndTurns(int count) => """
        |turn|1
        |move|p1a: Squirtle|Water Gun|p2a: Pidgey
        |-damage|p2a: Pidgey|20/100
        """ + "\n" + string.Join("\n", Enumerable.Range(2, count - 1).Select(number => $"|turn|{number}"));

    private static void DamageFreeTurns()
    {
        using var season = new TestSeason();
        League league = season.Import("""
            |turn|1
            |move|p1a: Squirtle|Water Gun|p2a: Pidgey
            |-damage|p2a: Pidgey|70/100
            |turn|2
            |move|p1a: Squirtle|Tackle|p2a: Pidgey
            |-miss|p1a: Squirtle|p2a: Pidgey
            |turn|3
            |move|p1a: Squirtle|Protect|p1a: Squirtle
            |-singleturn|p1a: Squirtle|Protect
            |turn|4
            |cant|p1a: Squirtle|par
            """);
        Near(7.5, Rate(league.GetGames(1).Take(1)).Calculate(league.Players["Squirtle"]));
        Near(7.5, Rate(league.GetGames(1)).Calculate(league.Players["Squirtle"]));
    }

    private static void UndefinedRates()
    {
        using var season = new TestSeason();
        League league = season.Import("""
            |turn|1
            |switch|p1a: Eevee|Eevee|100/100
            |move|p1a: Eevee|Tackle|p2a: Pidgey
            |-damage|p2a: Pidgey|70/100
            """);
        var stat = Rate(league.GetGames(1));
        Check(stat.Calculate(league.Players["Eevee"]) is null, "Mid-turn damage fabricated a denominator.");
        Check(stat.Calculate(league.Players["Bulbasaur"]) is null, "Rostered bench player received a rate.");
        Near(0, stat.Calculate(league.Players["Psyduck"]));
        var ranked = StatLeaderboard.Rank(league.Players.Values, stat);
        Check(ranked.Count == 4 && ranked.All(entry => entry.Value == 0), "Undefined rates were ranked or genuine zeroes were lost.");
        Check(StatLeaderboard.Rank(league.Players.Values,
            DamageAnalytics.DamagePerTurn(DamageAnalytics.OpponentDamage(league.GetGames(1)),
                Array.Empty<PlayerTurnParticipation>())).Count == 0, "Empty turn selection fabricated rates.");
    }

    private static void MinimumTurns()
    {
        using var season = new TestSeason();
        string events = string.Join("\n", Enumerable.Range(1, 10).Select(number => $"|turn|{number}" + (number switch
        {
            1 => "\n|move|p1a: Squirtle|Water Gun|p2a: Pidgey\n|-damage|p2a: Pidgey|70/100",
            9 => "\n|faint|p1b: Psyduck",
            _ => ""
        })));
        League league = season.Import(events);
        var games = league.GetGames(1).Take(1).ToArray();
        var turns = TurnParticipation.PlayerTurns(games).ToArray();
        var qualifier = TurnParticipation.MinimumPlayerTurns(turns, 10);
        var stat = Rate(games);
        Check(qualifier.Test(league.Players["Squirtle"]) && !qualifier.Test(league.Players["Psyduck"]),
            "The ten-turn boundary was not inclusive or a nine-turn player qualified.");
        Check(!qualifier.Test(league.Players["Eevee"]), "A rostered bench player qualified.");
        var subjects = league.Players.Values.OrderBy(player => player.Species).ToArray();
        var ranked = StatLeaderboard.Rank(subjects, stat, qualifier);
        Check(ranked.Count == 3 && ranked[0].Subject.Species == "Squirtle" &&
            ranked[1].Rank == 2 && ranked[2].Rank == 2, "Qualified zero-damage players or ties were lost.");
        Near(3, ranked[0].Value);
        var custom = new StatQualifier<Player>("Species starts with S", player => player.Species.StartsWith('S'));
        Check(StatLeaderboard.Rank(subjects, stat, qualifier, custom).Count == 2,
            "Qualifiers were not combined with AND.");
    }

    private static void ScopedTotals()
    {
        using var season = new TestSeason();
        League league = season.Import(HitAndTurns(4), secondGameEvents: HitAndTurns(8));
        var games = league.GetGames(1);
        Player squirtle = league.Players["Squirtle"];
        Near(20, Rate(games.Take(1)).Calculate(squirtle));
        Near(10, Rate(games.Skip(1)).Calculate(squirtle));
        Near(160.0 / 12, Rate(games).Calculate(squirtle));
        Check(TurnParticipation.MinimumPlayerTurns(TurnParticipation.PlayerTurns(games), 10).Test(squirtle),
            "Selected games did not combine for qualification.");
        Check(!TurnParticipation.MinimumPlayerTurns(TurnParticipation.PlayerTurns(games.Take(1)), 10).Test(squirtle) &&
            !TurnParticipation.MinimumPlayerTurns(TurnParticipation.PlayerTurns(games.Skip(1)), 10).Test(squirtle),
            "Qualification leaked turns outside the selected scope.");
    }

    private static void OffFieldDamage()
    {
        using var season = new TestSeason();
        League league = season.Import("""
            |turn|1
            |move|p1a: Squirtle|Toxic Spikes|p2a: Pidgey
            |-sidestart|p2: TestCoachBeta|move: Toxic Spikes
            |turn|2
            |switch|p1a: Eevee|Eevee|100/100
            |switch|p2a: Abra|Abra|100/100
            |-status|p2a: Abra|psn
            |turn|3
            |-damage|p2a: Abra|88/100|[from] psn
            """);
        var games = league.GetGames(1).Take(1).ToArray();
        Check(!games[0].NeedsManualReview, "Valid hazard poison was flagged.");
        Near(6, Rate(games).Calculate(league.Players["Squirtle"]));
        Near(0, Rate(games).Calculate(league.Players["Eevee"]));
    }

    private static void SharedCredits()
    {
        using var season = new TestSeason();
        League league = season.Import("""
            |turn|1
            |move|p1a: Squirtle|Spikes|p2a: Pidgey
            |-sidestart|p2: TestCoachBeta|Spikes
            |move|p1b: Psyduck|Spikes|p2a: Pidgey
            |-sidestart|p2: TestCoachBeta|Spikes
            |move|p1a: Squirtle|Spikes|p2a: Pidgey
            |-sidestart|p2: TestCoachBeta|Spikes
            |turn|2
            |switch|p2a: Abra|Abra|100/100
            |-damage|p2a: Abra|90/100|[from] Spikes
            """);
        var games = league.GetGames(1).Take(1).ToArray();
        var hit = games[0].Damage.Single();
        var originalCredit = hit.Credits[0];
        var stat = Rate(games);
        Near(3.33, stat.Calculate(league.Players["Squirtle"]));
        Near(1.665, stat.Calculate(league.Players["Psyduck"]));
        Near(9.99, hit.Credits.Sum(credit => credit.Amount));
        Check(ReferenceEquals(hit.Credits[0], originalCredit), "Stat calculation replaced a credit.");
    }

    private static void OpponentCredit()
    {
        using var season = new TestSeason();
        League league = season.Import("""
            |turn|1
            |move|p1a: Squirtle|Surf|p2a: Pidgey
            |-damage|p1b: Psyduck|80/100
            |-damage|p2a: Pidgey|70/100
            |-damage|p2b: Sandshrew|50/100
            |-damage|p1a: Squirtle|95/100|[from] item: Life Orb
            |-damage|p2a: Pidgey|65/100|[from] item: Rocky Helmet|[of] p1b: Psyduck
            |-damage|p1a: Squirtle|90/100|[of] p1a: Squirtle
            |turn|2
            """);
        var game = league.GetGames(1)[0];
        var allCredits = game.Damage.SelectMany(hit => hit.Credits.Select(credit =>
            new DamageContext(game, hit, credit, ConditionTiming.Dealt)));
        var stat = DamageAnalytics.DamagePerTurn(allCredits, TurnParticipation.PlayerTurns([game]));
        Near(40, stat.Calculate(league.Players["Squirtle"]));
        Near(2.5, stat.Calculate(league.Players["Psyduck"]));
    }

    private static void GenericRanking()
    {
        var values = new Dictionary<string, double?>
        {
            ["B"] = 10.002, ["A"] = 10.001, ["missing"] = null,
            ["nan"] = double.NaN, ["infinity"] = double.PositiveInfinity, ["low"] = 5
        };
        var stat = new CalculatedStat<string>("Example stat", "Example units", subject => values[subject]);
        var qualifier = new StatQualifier<string>("Exclude skip", subject => subject != "skip");
        string[] subjects = ["B", "A", "missing", "nan", "infinity", "low", "skip"];
        var ranked = StatLeaderboard.Rank(subjects, stat, qualifier);
        Check(ranked.Count == 3 && ranked[0].Subject == "B" && ranked[1].Subject == "A" &&
            ranked[0].Rank == 1 && ranked[1].Rank == 1 && ranked[2].Rank == 3,
            "Generic ranking lost stable ties, evaluated an excluded subject, or ranked an unavailable value.");
        Near(10.002, ranked[0].Value);
        var lower = StatLeaderboard.Rank(subjects, stat with { HigherIsBetter = false }, qualifier);
        Check(lower[0].Subject == "low" && lower[0].Rank == 1 && lower[1].Rank == 2 && lower[2].Rank == 2,
            "Lower-is-better ranking did not preserve competition ties.");
        var ratio = new CalculatedStat<string>("Ratio", "KO / damage",
            subject => subject == "A" ? .010051 : .010049, DecimalPlaces: 6);
        var precise = StatLeaderboard.Rank(new[] { "B", "A" }, ratio);
        Check(precise[0].Subject == "A" && precise[0].Rank == 1 && precise[1].Rank == 2,
            "Ratio precision created false ties or reversed the ranking.");
        foreach (int invalid in new[] { -1, 16 })
        {
            bool rejected = false;
            try { StatLeaderboard.Rank(new[] { "A" }, ratio with { DecimalPlaces = invalid }); }
            catch (ArgumentOutOfRangeException) { rejected = true; }
            Check(rejected, "Unsupported stat precision was accepted.");
        }
    }
}
