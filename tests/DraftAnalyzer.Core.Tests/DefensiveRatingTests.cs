using DraftAnalyzer.Core.Analytics;
using DraftAnalyzer.Core.Models;

internal static class DefensiveRatingTests
{
    public static (string Name, Action Run)[] Cases =>
    [
        ("Defensive output mirrors scoring on the receiving pair and stops after fainting", ReceivingPair),
        ("Defensive substitute hits and breaks retain the same component weights", Substitutes),
        ("Defensive credit follows incoming and departing targets on either replay side", LiveLineups),
        ("Defensive output includes opponent reactions and poison but excludes self and friendly loss", Exclusions),
        ("Defensive shared delayed output does not multiply hit and KO units", SharedDelayed),
        ("Defensive rating ranks lower first and includes the exact twenty-turn boundary", Qualification),
        ("KO allowance belongs to the lethal-hit pair rather than a replacement", Replacements)
    ];

    private static void Check(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static void Near(double expected, double actual) =>
        Check(Math.Abs(expected - actual) < 1e-9, $"Expected {expected}, got {actual}.");

    private static BattleReplay Game(TestSeason season, string events) => season.Import(events).GetGames(1)[0];
    private static BattleOutput Total(IEnumerable<OutputContribution> contributions) =>
        contributions.Aggregate(BattleOutput.Zero, (sum, contribution) => sum + contribution.Output);

    private static void ReceivingPair()
    {
        using var season = new TestSeason();
        BattleReplay game = Game(season, """
            |turn|1
            |move|p1a: Squirtle|Fury Attack|p2a: Pidgey
            |-damage|p2a: Pidgey|70/100
            |-damage|p2a: Pidgey|30/100
            |-damage|p2a: Pidgey|0 fnt
            |faint|p2a: Pidgey
            |move|p1b: Psyduck|Water Gun|p2b: Sandshrew
            |-damage|p2b: Sandshrew|80/100
            """);
        var contributions = DefensiveAnalytics.Contributions([game]).ToArray();
        Near(230, Total(contributions).Points);
        Check(contributions.All(entry => entry.SourceTeam.Code == "ALPHA" && entry.TargetTeam.Code == "BETA" &&
            entry.Target.Species is "Pidgey" or "Sandshrew"), "Receiving evidence lost its source or target.");
        var turns = DefensiveAnalytics.PlayerTurns([game], contributions);
        Near(190, turns.Single(turn => turn.Player.Species == "Pidgey").Points);
        Near(230, turns.Single(turn => turn.Player.Species == "Sandshrew").Points);
        Check(turns.Where(turn => turn.Team.Code == "ALPHA").All(turn => turn.Points == 0), "Attacker received defensive allowance.");
    }

    private static void Substitutes()
    {
        using var season = new TestSeason();
        BattleReplay game = Game(season, """
            |turn|1
            |-start|p2a: Pidgey|Substitute
            |move|p1a: Squirtle|Bullet Seed|p2a: Pidgey
            |-activate|p2a: Pidgey|move: Substitute|[damage]
            |-end|p2a: Pidgey|Substitute
            |-damage|p2a: Pidgey|80/100
            |-hitcount|p2a: Pidgey|3
            """);
        var turns = DefensiveAnalytics.PlayerTurns([game]);
        foreach (var turn in turns.Where(turn => turn.Team.Code == "BETA"))
        {
            Near(70, turn.Points);
            Near(20, turn.Output.Damage);
            Near(1, turn.Output.Hits);
            Near(1, turn.Output.Breaks);
            Near(2, turn.Output.SubstituteHits);
            Near(1, turn.Output.SubstituteBreaks);
        }
    }

    private static void LiveLineups()
    {
        using var season = new TestSeason();
        const string events = """
            |turn|1
            |move|p1a: Squirtle|Tackle|p2a: Pidgey
            |-damage|p2a: Pidgey|90/100
            |switch|p2a: Abra|Abra|100/100
            |move|p1b: Psyduck|Water Gun|p2a: Abra
            |-damage|p2a: Abra|80/100
            |swap|p2a: Abra|1
            |turn|2
            |move|p1b: Psyduck|Water Gun|p2a: Sandshrew
            |-damage|p2a: Sandshrew|70/100
            """;
        foreach (bool reverse in new[] { false, true })
        {
            string log = reverse ? events.Replace("p1", "px").Replace("p2", "p1").Replace("px", "p2") : events;
            BattleReplay game = season.Import(log, reverseSides: reverse).GetGames(1)[0];
            var turns = DefensiveAnalytics.PlayerTurns([game]);
            Near(30, turns.Single(turn => turn.Player.Species == "Pidgey").Points);
            Near(90, turns.Where(turn => turn.Player.Species == "Abra").Sum(turn => turn.Points));
            Near(120, turns.Where(turn => turn.Player.Species == "Sandshrew").Sum(turn => turn.Points));
            Check(turns.Count(turn => turn.Player.Species == "Abra") == 2 &&
                turns.Where(turn => turn.Player.Species == "Abra").All(turn => turn.Team.Code == "BETA"),
                "Incoming presence or historical receiving team was lost.");
            var filtered = DefensiveAnalytics.PlayerTurns([game], Array.Empty<OutputContribution>());
            Check(filtered.Count == turns.Count && filtered.All(turn => turn.Points == 0), "Filtering allowance changed participation.");
        }
    }

    private static void Exclusions()
    {
        using var season = new TestSeason();
        BattleReplay game = Game(season, """
            |turn|1
            |move|p1a: Squirtle|Poison Powder|p2a: Pidgey
            |-status|p2a: Pidgey|psn
            |move|p1a: Squirtle|Tackle|p2a: Pidgey
            |-damage|p2a: Pidgey|90/100
            |-damage|p1a: Squirtle|80/100|[from] item: Rocky Helmet|[of] p2a: Pidgey
            |-damage|p1a: Squirtle|70/100|[from] item: Life Orb
            |move|p1a: Squirtle|Tackle|p1b: Psyduck
            |-damage|p1b: Psyduck|80/100
            |turn|2
            |-damage|p2a: Pidgey|0 fnt|[from] psn
            |faint|p2a: Pidgey
            """);
        var contributions = DefensiveAnalytics.Contributions([game]).ToArray();
        Near(200, Total(contributions).Points);
        Near(20, Total(contributions.Where(entry => entry.TargetTeam.Code == "ALPHA")).Points);
        Near(180, Total(contributions.Where(entry => entry.TargetTeam.Code == "BETA")).Points);
        Check(Total(contributions) == Total(OffensiveAnalytics.Contributions([game])), "Offense and defense use different point evidence.");
        Check(!game.NeedsManualReview, "Known reactive or poison attribution was lost.");
    }

    private static void SharedDelayed()
    {
        using var season = new TestSeason();
        BattleReplay game = Game(season, """
            |turn|1
            |move|p1a: Squirtle|Future Sight|p2a: Pidgey
            |-start|p1a: Squirtle|move: Future Sight
            |move|p1b: Psyduck|Future Sight|p2b: Sandshrew
            |-start|p1b: Psyduck|move: Future Sight
            |turn|2
            |turn|3
            |-end|p2a: Pidgey|move: Future Sight
            |-damage|p2a: Pidgey|0 fnt
            |faint|p2a: Pidgey
            |-end|p2b: Sandshrew|move: Future Sight
            |-damage|p2b: Sandshrew|0 fnt
            |faint|p2b: Sandshrew
            """);
        BattleOutput total = Total(DefensiveAnalytics.Contributions([game]));
        Near(2, total.Hits);
        Near(2, total.Breaks);
        Near(2, total.Knockouts);
        Near(360, total.Points);
        var turns = DefensiveAnalytics.PlayerTurns([game]);
        Near(180, turns.Single(turn => turn.Player.Species == "Pidgey" && turn.Turn.Number == 3).Points);
        Near(360, turns.Single(turn => turn.Player.Species == "Sandshrew" && turn.Turn.Number == 3).Points);
    }

    private static void Qualification()
    {
        using var season = new TestSeason();
        string Markers(int count) => string.Join('\n', Enumerable.Range(2, count - 1).Select(number => $"|turn|{number}"));
        League league = season.Import("|turn|1\n|move|p1a: Squirtle|Tackle|p2a: Pidgey\n|-damage|p2a: Pidgey|90/100\n" + Markers(20),
            secondGameEvents: "|turn|1\n" + Markers(19));
        var games = league.GetGames(1);
        var turns = DefensiveAnalytics.PlayerTurns(games.Take(1));
        var counts = turns.GroupBy(turn => turn.Player).ToDictionary(group => group.Key, group => group.Count());
        var minimum = new StatQualifier<Player>("At least 20 on-field turns", player => counts.GetValueOrDefault(player) >= 20);
        var stat = DefensiveAnalytics.Rating(turns);
        Check(!stat.HigherIsBetter, "Defensive rating ranked high allowance first.");
        var ranked = StatLeaderboard.Rank(league.Players.Values, stat, minimum);
        Check(ranked.Count == 4 && ranked.Take(2).All(row => row.Value == 0 && row.Rank == 1) &&
            ranked.Skip(2).All(row => row.Value == 1.5 && row.Rank == 3), "Zeroes, ranking direction or exact cutoff failed.");
        Check(stat.Calculate(league.Players["Eevee"]) is null, "A benched player acquired a defensive rating.");
        var below = DefensiveAnalytics.PlayerTurns(games.Skip(1));
        Check(below.GroupBy(turn => turn.Player).All(group => group.Count() == 19), "A selected nineteen-turn game was changed.");
        Check(DefensiveAnalytics.PlayerTurns(games).Count == 4 * 39 &&
            DefensiveAnalytics.PlayerTurns(Array.Empty<BattleReplay>()).Count == 0, "Game boundaries or empty scopes were lost.");
    }

    private static void Replacements()
    {
        using var season = new TestSeason();
        BattleReplay game = Game(season, """
            |turn|1
            |move|p1a: Squirtle|Tackle|p2a: Pidgey
            |-damage|p2a: Pidgey|0 fnt
            |faint|p2a: Pidgey
            |switch|p2a: Abra|Abra|100/100
            |turn|2
            """);
        var turns = DefensiveAnalytics.PlayerTurns([game]);
        Near(180, turns.Single(turn => turn.Player.Species == "Pidgey").Points);
        Near(0, turns.Where(turn => turn.Player.Species == "Abra").Sum(turn => turn.Points));
        Near(180, turns.Where(turn => turn.Player.Species == "Sandshrew").Sum(turn => turn.Points));
        Check(turns.Count(turn => turn.Player.Species == "Abra") == 2, "End-turn replacement presence was omitted.");
    }
}
