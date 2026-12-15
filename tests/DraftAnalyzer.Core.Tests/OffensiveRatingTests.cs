using DraftAnalyzer.Core.Analytics;
using DraftAnalyzer.Core.Models;

internal static class OffensiveRatingTests
{
    public static (string Name, Action Run)[] Cases =>
    [
        ("Offensive output stacks HP loss, finishing, per-hit and full-HP bonuses", HitScoring),
        ("Substitute hits and breaks score without inventing hidden HP damage", Substitutes),
        ("Substitute tracking respects action boundaries and excludes blocks and silent removal", SubstituteBoundaries),
        ("Offensive output follows live allies through switches and counts any presence once", LiveLineups),
        ("Finisher output uses the lethal hit lineup rather than a later faint announcement", LethalLineup),
        ("Shared delayed attacks preserve one total hit, break and KO per target", SharedDelayed),
        ("Indirect and defensive output receives damage and KO points without attack bonuses", IndirectOutput),
        ("Off-field sources benefit the current pair on either replay side", OffFieldSources),
        ("Offensive rating includes zeroes, game boundaries and the exact twenty-turn cutoff", Qualification)
    ];

    private static void Check(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static void Near(double expected, double actual) =>
        Check(Math.Abs(expected - actual) < 1e-9, $"Expected {expected}, got {actual}.");

    private static BattleReplay Game(TestSeason season, string events) => season.Import(events).GetGames(1)[0];
    private static OffensiveOutput Total(IEnumerable<OffensiveContribution> contributions) =>
        contributions.Aggregate(OffensiveOutput.Zero, (sum, contribution) => sum + contribution.Output);

    private static void HitScoring()
    {
        using var season = new TestSeason();
        BattleReplay game = Game(season, """
            |turn|1
            |move|p1a: Squirtle|Fury Attack|p2a: Pidgey
            |-damage|p2a: Pidgey|70/100
            |-damage|p2a: Pidgey|30/100
            |-damage|p2a: Pidgey|0 fnt
            |faint|p2a: Pidgey
            |-hitcount|p2: Pidgey|3
            |move|p1b: Psyduck|Water Gun|p2b: Sandshrew
            |-damage|p2b: Sandshrew|80/100
            """);
        OffensiveOutput total = Total(OffensiveAnalytics.Contributions([game]));
        Near(120, total.Damage);
        Near(1, total.Knockouts);
        Near(4, total.Hits);
        Near(2, total.Breaks);
        Near(230, total.Points);
        var turns = OffensiveAnalytics.PlayerTurns([game]);
        Check(turns.Where(turn => turn.Team.Code == "ALPHA").All(turn => turn.Points == 230),
            "The pair did not receive its combined production.");
        Check(turns.Where(turn => turn.Team.Code == "BETA").All(turn => turn.Points == 0), "Opponent output leaked.");
        Near(230, OffensiveAnalytics.Rating(turns).Calculate(game.Roster1.Players.Single(player => player.Species == "Squirtle"))!.Value);
        Check(!game.NeedsManualReview, "Hit fixture produced a review issue.");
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
        Check(game.SubstituteHits.Count == 2 && game.SubstituteHits.Count(hit => hit.BreaksSubstitute) == 1,
            "A substitute strike was omitted or duplicated.");
        Check(game.SubstituteHits.All(hit => ReferenceEquals(hit.Move, game.Moves.Single()) &&
            game.Turns[0].Events.Any(gameEvent => ReferenceEquals(gameEvent, hit.Event))), "Substitute evidence was copied.");
        Near(20, game.Damage.Sum(damage => damage.Amount));
        OffensiveOutput total = Total(OffensiveAnalytics.Contributions([game]));
        Near(20, total.Damage);
        Near(1, total.Hits);
        Near(1, total.Breaks);
        Near(2, total.SubstituteHits);
        Near(1, total.SubstituteBreaks);
        Near(70, total.Points); // Two substitute hits = 30; full-HP 20% hit = 40.
    }

    private static void SubstituteBoundaries()
    {
        using var season = new TestSeason();
        BattleReplay game = Game(season, """
            |turn|1
            |-end|p2a: Pidgey|Substitute
            |move|p1a: Squirtle|Thunder Wave|p2a: Pidgey
            |-activate|p2a: Pidgey|move: Substitute|[block] Thunder Wave
            |-end|p2a: Pidgey|Substitute|[silent]
            |move|p1a: Squirtle|Tackle|p2a: Pidgey
            |
            |-end|p2a: Pidgey|Substitute
            |move|p1a: Squirtle|Tackle|p2a: Pidgey
            |switch|p2a: Abra|Abra|100/100
            |-end|p2a: Abra|Substitute
            |move|p1a: Squirtle|Tackle|p2b: Sandshrew
            |-activate|p2b: Sandshrew|ability: Ice Face
            |move|p1a: Squirtle|Tackle|p1b: Psyduck
            |-activate|p1b: Psyduck|Substitute|[damage]
            |-end|p1b: Psyduck|Substitute
            """);
        Check(game.SubstituteHits.Count == 2 && game.SubstituteHits.All(hit => hit.Target.Species == "Psyduck"),
            "A block, passive removal or stale action acquired substitute damage credit.");
        Near(0, Total(OffensiveAnalytics.Contributions([game])).Points);
    }

    private static void LiveLineups()
    {
        using var season = new TestSeason();
        BattleReplay game = Game(season, """
            |turn|1
            |move|p1a: Squirtle|U-turn|p2a: Pidgey
            |-damage|p2a: Pidgey|90/100
            |switch|p1a: Eevee|Eevee|100/100
            |move|p1b: Psyduck|Water Gun|p2a: Pidgey
            |-damage|p2a: Pidgey|80/100
            |swap|p1a: Eevee|1
            |turn|2
            |switch|p1b: Squirtle|Squirtle|100/100
            |move|p1a: Psyduck|Water Gun|p2b: Sandshrew
            |-damage|p2b: Sandshrew|90/100
            |upkeep
            |switch|p1b: Eevee|Eevee|100/100
            """);
        var turns = OffensiveAnalytics.PlayerTurns([game]).Where(turn => turn.Team.Code == "ALPHA").ToArray();
        Check(turns.Length == 6 && turns.GroupBy(turn => turn.Player).All(group => group.Count() == 2),
            "Incoming, departing, swapped or end-turn occupants acquired duplicate or missing turns.");
        double Points(string species, int turn) => turns.Single(entry => entry.Player.Species == species && entry.Turn.Number == turn).Points;
        Near(30, Points("Squirtle", 1));
        Near(15, Points("Eevee", 1));
        Near(45, Points("Psyduck", 1));
        Near(30, Points("Squirtle", 2));
        Near(0, Points("Eevee", 2));
        Near(30, Points("Psyduck", 2));
        var noContributions = OffensiveAnalytics.PlayerTurns([game], Array.Empty<OffensiveContribution>());
        Check(noContributions.Count == 10 && noContributions.All(turn => turn.Points == 0),
            "Filtering production changed the participation denominator.");
    }

    private static void LethalLineup()
    {
        using var season = new TestSeason();
        BattleReplay game = Game(season, """
            |turn|1
            |move|p1a: Squirtle|Tackle|p2a: Pidgey
            |-damage|p2a: Pidgey|0 fnt
            |switch|p1a: Eevee|Eevee|100/100
            |faint|p2a: Pidgey
            """);
        var turns = OffensiveAnalytics.PlayerTurns([game]);
        Near(180, turns.Single(turn => turn.Player.Species == "Squirtle").Points);
        Near(180, turns.Single(turn => turn.Player.Species == "Psyduck").Points);
        Near(0, turns.Single(turn => turn.Player.Species == "Eevee").Points);
        Check(!game.NeedsManualReview, "A confirmed lethal cause was lost after its source switched.");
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
        var contributions = OffensiveAnalytics.Contributions([game]).ToArray();
        OffensiveOutput total = Total(contributions);
        Near(200, total.Damage);
        Near(2, total.Hits);
        Near(2, total.Breaks);
        Near(2, total.Knockouts);
        Near(360, total.Points);
        Check(contributions.All(contribution => contribution.Turn == 3), "Delayed output was scored on its application turn.");
        var turns = OffensiveAnalytics.PlayerTurns([game], contributions);
        Near(120, OffensiveAnalytics.Rating(turns).Calculate(game.Roster1.Players.Single(player => player.Species == "Squirtle"))!.Value);
        Check(!game.NeedsManualReview, "Shared delayed fixture was flagged.");
    }

    private static void IndirectOutput()
    {
        using var season = new TestSeason();
        BattleReplay game = Game(season, """
            |turn|1
            |move|p1a: Squirtle|Poison Powder|p2a: Pidgey
            |-status|p2a: Pidgey|psn
            |move|p2a: Pidgey|Tackle|p1a: Squirtle
            |-damage|p1a: Squirtle|90/100
            |-damage|p2a: Pidgey|80/100|[from] item: Rocky Helmet|[of] p1a: Squirtle
            |-damage|p2a: Pidgey|75/100|[from] psn
            |-damage|p2a: Pidgey|65/100|[from] item: Life Orb
            |move|p1a: Squirtle|Tackle|p1b: Psyduck
            |-damage|p1b: Psyduck|90/100
            |turn|2
            |-damage|p2a: Pidgey|0 fnt|[from] psn
            |faint|p2a: Pidgey
            """);
        OffensiveOutput alpha = Total(OffensiveAnalytics.Contributions([game]).Where(entry => entry.SourceTeam.Code == "ALPHA"));
        Near(90, alpha.Damage); // 20 Helmet + 5 poison + 65 poison.
        Near(1, alpha.Knockouts);
        Near(0, alpha.Hits);
        Near(0, alpha.Breaks);
        Near(150, alpha.Points);
        Check(!game.NeedsManualReview, "Known indirect ownership was lost.");
    }

    private static void OffFieldSources()
    {
        using var season = new TestSeason();
        const string events = """
            |turn|1
            |move|p1a: Squirtle|Poison Powder|p2a: Pidgey
            |-status|p2a: Pidgey|psn
            |switch|p1a: Eevee|Eevee|100/100
            |-damage|p2a: Pidgey|90/100|[from] psn
            |turn|2
            |move|p2a: Pidgey|Tackle|p1a: Eevee
            |-damage|p1a: Eevee|95/100
            |-damage|p2a: Pidgey|80/100|[from] item: Rocky Helmet|[of] p1a: Eevee
            """;
        foreach (bool reverse in new[] { false, true })
        {
            string log = reverse ? events.Replace("p1", "px").Replace("p2", "p1").Replace("px", "p2") : events;
            BattleReplay game = season.Import(log, reverseSides: reverse).GetGames(1)[0];
            var contributions = OffensiveAnalytics.Contributions([game]).ToArray();
            Check(contributions.Any(entry => entry.Source.Species == "Squirtle" && entry.Output.Damage == 10),
                "Poison lost its original source after switching.");
            var turns = OffensiveAnalytics.PlayerTurns([game], contributions);
            Near(0, turns.Single(turn => turn.Player.Species == "Squirtle").Points);
            Near(20, turns.Where(turn => turn.Player.Species == "Eevee").Sum(turn => turn.Points));
            Near(20, turns.Where(turn => turn.Player.Species == "Psyduck").Sum(turn => turn.Points));
            Check(turns.Where(turn => turn.Player.Species == "Eevee").All(turn => turn.Team.Code == "ALPHA"),
                "Sorted matchup teams replaced actual replay-side ownership.");
            Check(!game.NeedsManualReview, "Off-field poison ownership was flagged.");
        }
    }

    private static void Qualification()
    {
        using var season = new TestSeason();
        string Markers(int count) => string.Join('\n', Enumerable.Range(1, count).Select(number => $"|turn|{number}"));
        League league = season.Import(Markers(20), secondGameEvents: Markers(19));
        var games = league.GetGames(1);
        var exact = OffensiveAnalytics.PlayerTurns(games.Take(1));
        var counts = exact.GroupBy(turn => turn.Player).ToDictionary(group => group.Key, group => group.Count());
        var minimum = new StatQualifier<Player>("At least 20 on-field turns", player => counts.GetValueOrDefault(player) >= 20);
        var ranked = StatLeaderboard.Rank(league.Players.Values, OffensiveAnalytics.Rating(exact), minimum);
        Check(ranked.Count == 4 && ranked.All(row => row.Rank == 1 && row.Value == 0), "Exact twenty-turn zeroes failed qualification.");
        Check(OffensiveAnalytics.Rating(exact).Calculate(league.Players["Eevee"]) is null, "A benched Pokemon acquired a rating.");
        var below = OffensiveAnalytics.PlayerTurns(games.Skip(1));
        Check(below.GroupBy(turn => turn.Player).All(group => group.Count() == 19), "Selected game boundaries were ignored.");
        Check(OffensiveAnalytics.PlayerTurns(games).Count == 4 * 39, "Same-numbered turns from separate games were merged.");
        var belowCounts = below.GroupBy(turn => turn.Player).ToDictionary(group => group.Key, group => group.Count());
        Check(StatLeaderboard.Rank(league.Players.Values, OffensiveAnalytics.Rating(below),
            new StatQualifier<Player>("At least 20 on-field turns", player => belowCounts.GetValueOrDefault(player) >= 20)).Count == 0,
            "Nineteen-turn players passed the cutoff.");
        Check(OffensiveAnalytics.PlayerTurns(Array.Empty<BattleReplay>()).Count == 0, "Empty selection created evidence.");
    }
}
