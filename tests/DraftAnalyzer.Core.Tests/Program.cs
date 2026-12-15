using DraftAnalyzer.Core.Models;

var checks = new (string Name, Action Run)[]
{
    ("Spread moves, repeated hits, friendly fire, and original event links", SpreadAndRepeatedHits),
    ("Tagged damage stays separate without interrupting the attack", TaggedDamage),
    ("Action boundaries clear the current move", ActionBoundaries),
    ("Misses, protection, and healing produce no damage records", NoDamage),
    ("Normalized HP, sethp, and zero observed loss", HpChanges),
    ("Faints preserve the attacker and remaining spread targets", Faints),
    ("Delayed attacks do not inherit the current move", DelayedDamage),
    ("Setup damage and game boundaries", SetupDamage)
}.Concat(EffectTrackingTests.Cases).Concat(ExplicitDamageOwnerTests.Cases)
    .Concat(PersistentMoveTests.Cases).Concat(StatusAttributionTests.Cases)
    .Concat(DamageAnalyticsTests.Cases).Concat(TurnParticipationTests.Cases)
    .Concat(CalculatedStatTests.Cases).Concat(FreeAgentTests.Cases)
    .Concat(LeaderboardLabelTests.Cases).Concat(KnockoutTests.Cases)
    .Concat(CustomStatCompositionTests.Cases).Concat(OffensiveRatingTests.Cases)
    .Concat(DefensiveRatingTests.Cases).Concat(NetRatingTests.Cases).ToArray();

foreach (var check in checks)
{
    try
    {
        check.Run();
        Console.WriteLine($"PASS {check.Name}");
    }
    catch (Exception error)
    {
        Console.Error.WriteLine($"FAIL {check.Name}: {error.Message}");
        return 1;
    }
}
Console.WriteLine($"All {checks.Length} analyzer checks passed.");
return 0;

static BattleReplay FirstGame(League league) => league.GetGames(1)[0];

static void Check(bool condition, string message)
{
    if (!condition)
        throw new InvalidOperationException(message);
}

static void Near(double expected, double actual)
{
    Check(Math.Abs(expected - actual) < 1e-9, $"Expected {expected}, got {actual}.");
}

static void SpreadAndRepeatedHits()
{
    using var season = new TestSeason();
    League league = season.Import("""
        |turn|1
        |move|p1a: Squirtle|Surf|p2a: Pidgey|[spread] p1b,p2a,p2b
        |-damage|p1b: Psyduck|80/100
        |-damage|p2a: Pidgey|70/100
        |-damage|p2b: Sandshrew|50/100
        |move|p2a: Pidgey|Fury Attack|p1a: Squirtle
        |-damage|p1a: Squirtle|90/100
        |-damage|p1a: Squirtle|80/100
        |-hitcount|p1a: Squirtle|2
        """);
    BattleReplay game = FirstGame(league);
    Check(game.Moves.Count == 2 && game.Damage.Count == 5, "Wrong action or damage count.");
    Near(100, game.Damage.Where(damage => damage.Source == league.Players["Squirtle"])
        .Sum(damage => damage.Amount));
    Near(20, game.Damage.Where(damage => damage.Source == league.Players["Pidgey"])
        .Sum(damage => damage.Amount));
    Near(20, game.Damage.Where(damage => damage.IsFriendlyFire).Sum(damage => damage.Amount));
    Check(game.Damage.Take(3).All(damage => ReferenceEquals(damage.Move, game.Moves[0])),
        "Spread targets lost their common move.");
    Check(game.Damage.Skip(3).All(damage => ReferenceEquals(damage.Move, game.Moves[1])),
        "Repeated hits lost their common move.");
    foreach (DamageEvent damage in game.Damage)
    {
        Check(damage.Game == game.Game && damage.Turn == 1, "Wrong game or turn.");
        Check(game.Turns[0].Events.Any(gameEvent => ReferenceEquals(gameEvent, damage.Event)),
            "Damage does not link to the original event.");
    }
    Check(ReferenceEquals(game.Moves[0].Event, game.Turns[0].Events[0]), "Move event was copied.");
    Near(100, game.Moves[0].Event.Before.P1a!.Hp);
    Near(80, game.Damage[^1].Event.After.P1a!.Hp);
    Check(game.Damage[0].TargetTeam == game.Roster1.Team, "Wrong target team.");
}

static void TaggedDamage()
{
    using var season = new TestSeason();
    BattleReplay game = FirstGame(season.Import("""
        |turn|1
        |move|p1a: Squirtle|Fury Attack|p2a: Pidgey
        |-damage|p2a: Pidgey|90/100
        |-damage|p1a: Squirtle|90/100|[from] item: Rocky Helmet|[of] p2a: Pidgey
        |-damage|p2a: Pidgey|80/100
        |-damage|p1a: Squirtle|80/100|[from] Recoil
        |-damage|p1a: Squirtle|70/100|[from] item: Life Orb
        |-damage|p1a: Squirtle|60/100|[from] brn
        |-damage|p1a: Squirtle|50/100|[from] psn
        |-damage|p1a: Squirtle|40/100|[from] Sandstorm
        |-damage|p1a: Squirtle|30/100|[from] confusion
        |-damage|p1a: Squirtle|20/100|[from] move: Fire Spin|[partiallytrapped]
        |-damage|p1a: Squirtle|10/100|[silent]
        """));
    Check(game.Damage.Count == 11, "Tagged damage was dropped.");
    Near(20, game.Damage.Where(damage => damage.Move is not null).Sum(damage => damage.Amount));
    Check(ReferenceEquals(game.Damage[0].Move, game.Damage[2].Move),
        "An item reaction interrupted the attack.");
    Check(game.Damage.Where(damage => damage.Cause is not null && damage.Cause != "item: Rocky Helmet")
        .All(damage => damage.Source is null && damage.Move is null && !damage.IsFriendlyFire),
        "Tagged damage was credited to the attack.");
    Check(game.Damage[1].Source!.Species == "Pidgey" && game.Damage[1].Move is null,
        "Rocky Helmet damage was not credited to its explicit owner.");
    Check(game.Damage[1].Cause == "item: Rocky Helmet", "Cause label was lost.");
    Check(game.Damage[^1].Move is null, "Unexplained optional tags were treated as direct damage.");
}

static void ActionBoundaries()
{
    string[] boundaries =
    [
        "|", "|upkeep", "|turn|2", "|cant|p2a: Pidgey|par",
        "|switch|p2a: Pidgey|Pidgey|90/100",
        "|drag|p2a: Pidgey|Pidgey|90/100",
        "|replace|p2a: Pidgey|Pidgey|90/100"
    ];
    using var season = new TestSeason();
    foreach (string boundary in boundaries)
    {
        BattleReplay game = FirstGame(season.Import($"""
            |turn|1
            |move|p1a: Squirtle|Tackle|p2a: Pidgey
            |-damage|p2a: Pidgey|90/100
            {boundary}
            |-damage|p2a: Pidgey|80/100
            """));
        Check(game.Damage.Count == 2 && game.Damage[0].Move is not null && game.Damage[1].Move is null,
            $"Stale current move survived {boundary}.");
        Check(game.Damage[1].Turn == (boundary == "|turn|2" ? 2 : 1), "Wrong boundary turn.");
    }
}

static void NoDamage()
{
    using var season = new TestSeason();
    BattleReplay game = FirstGame(season.Import("""
        |turn|1
        |move|p1a: Squirtle|Tackle|p2a: Pidgey
        |-miss|p1a: Squirtle|p2a: Pidgey
        |move|p1b: Psyduck|Water Gun|p2b: Sandshrew
        |-activate|p2b: Sandshrew|move: Protect
        |-heal|p1a: Squirtle|100/100|[from] item: Leftovers
        """));
    Check(game.Moves.Count == 2 && game.Damage.Count == 0, "An announcement created phantom damage.");
}

static void HpChanges()
{
    using var season = new TestSeason();
    BattleReplay game = FirstGame(season.Import("""
        |turn|1
        |-sethp|p1a: Squirtle|1/2|p2a: Pidgey|2/3
        |move|p1a: Squirtle|Tackle|p2a: Pidgey
        |-damage|p2a: Pidgey|1/3
        |-heal|p2a: Pidgey|2/3
        |-damage|p2a: Pidgey|2/3
        """));
    Check(game.Damage.Count == 2, "sethp or healing was counted as damage.");
    Near(100.0 / 3, game.Damage[0].Amount);
    Near(0, game.Damage[1].Amount);
    Near(50, game.Moves[0].Event.Before.P1a!.Hp);
}

static void Faints()
{
    using var season = new TestSeason();
    BattleReplay game = FirstGame(season.Import("""
        |turn|1
        |-sethp|p2a: Pidgey|35/100
        |move|p1a: Squirtle|Surf|p2a: Pidgey|[spread] p2a,p2b
        |-damage|p2a: Pidgey|0 fnt
        |faint|p2a: Pidgey
        |faint|p1a: Squirtle
        |-damage|p2b: Sandshrew|50/100
        """));
    Near(35, game.Damage[0].Amount);
    Near(85, game.Damage.Sum(damage => damage.Amount));
    Check(game.Damage.All(damage => ReferenceEquals(damage.Move, game.Moves[0])),
        "A faint broke remaining move attribution.");
    Check(game.Damage[1].Source!.Species == "Squirtle", "Attacker was looked up after leaving the field.");
}

static void DelayedDamage()
{
    using var season = new TestSeason();
    foreach (string delayedMove in new[] { "Future Sight", "Doom Desire" })
    {
        BattleReplay game = FirstGame(season.Import($"""
            |turn|1
            |move|p1a: Squirtle|Tackle|p2a: Pidgey
            |-damage|p2a: Pidgey|90/100
            |-end|p1b: Psyduck|move: {delayedMove}
            |-damage|p1b: Psyduck|50/100
            """));
        Check(game.Damage[0].Source is not null && game.Damage[1].Source is null,
            $"{delayedMove} was credited to an unrelated move.");
        Check(game.NeedsManualReview, "An unmatched delayed resolution was not flagged.");
        Near(50, game.Damage[1].Amount);
    }
}

static void SetupDamage()
{
    using var season = new TestSeason();
    League league = season.Import("""
        |-damage|p1a: Squirtle|90/100|[from] Stealth Rock
        |turn|1
        |move|p1a: Squirtle|Tackle|p2a: Pidgey
        |-damage|p2a: Pidgey|70/100
        """);
    foreach (BattleReplay game in league.Games.Values)
    {
        Check(game.Damage.Count == 2, "Setup damage was lost.");
        Check(game.Damage[0].Turn == 0 && game.Damage[0].Source is null,
            "Setup damage inherited a move from another game.");
        Check(ReferenceEquals(game.Damage[0].Event, game.SetupEvents[^1]), "Wrong setup event.");
        Near(10, game.Damage[0].Amount);
        Near(30, game.Damage[1].Amount);
    }
}
