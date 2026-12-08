using DraftAnalyzer.Core.Analytics;
using DraftAnalyzer.Core.Models;

internal static class TurnParticipationTests
{
    public static (string Name, Action Run)[] Cases =>
    [
        ("Active turns count protection, misses and inability to move", NoDamageTurns),
        ("Mid-turn switches and drags take effect at the next participation boundary", Switches),
        ("Faints and replacements preserve turn-start solo and duo classification", FaintsAndReplacements),
        ("Slot swaps preserve player identity and the original turn-start positions", SlotSwaps),
        ("Participation excludes rostered bench players and retains game boundaries", GameScope),
        ("Participation assigns historical teams using replay sides rather than sorted game keys", ReplaySides),
        ("Empty sides do not acquire team turns or phantom players", EmptySides),
        ("Turn condition queries use the starting snapshot rather than mid-turn changes", FieldConditions)
    ];

    private static void Check(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static BattleReplay Game(TestSeason season, string events) => season.Import(events).GetGames(1)[0];

    private static void Reconcile(BattleReplay game)
    {
        var players = TurnParticipation.PlayerTurns([game]).ToArray();
        var teams = TurnParticipation.TeamTurns([game]).ToArray();
        Check(players.Length == players.Count(turn => turn.IsSolo) + players.Count(turn => turn.IsDuo),
            "Player solo and duo turns do not reconcile.");
        Check(players.Length == teams.Sum(turn => turn.ActiveCount), "Team occupancy does not reconcile with player turns.");
        Check(players.Count(turn => turn.IsSolo) == teams.Count(turn => turn.IsSolo), "Solo counts differ.");
        Check(players.Count(turn => turn.IsDuo) == 2 * teams.Count(turn => turn.IsDuo), "Duo counts differ.");
        Check(players.Select(turn => (turn.Game, turn.Turn.Number, turn.Player)).Distinct().Count() == players.Length,
            "A player was counted more than once in a turn.");
        Check(teams.Select(turn => (turn.Game, turn.Turn.Number, turn.Team)).Distinct().Count() == teams.Length,
            "A team was counted more than once in a turn.");
    }

    private static void NoDamageTurns()
    {
        using var season = new TestSeason();
        BattleReplay game = Game(season, """
            |turn|1
            |move|p1a: Squirtle|Protect|p1a: Squirtle
            |-singleturn|p1a: Squirtle|Protect
            |turn|2
            |move|p1a: Squirtle|Tackle|p2a: Pidgey
            |-miss|p1a: Squirtle|p2a: Pidgey
            |turn|3
            |cant|p1a: Squirtle|par
            """);
        var players = TurnParticipation.PlayerTurns([game]).ToArray();
        Check(game.Damage.Count == 0 && players.Length == 12, "Damage-free turns were omitted.");
        Check(players.GroupBy(turn => turn.Player).All(group => group.Count() == 3), "Wrong player denominator.");
        Check(TurnParticipation.TeamTurns([game]).Count() == 6, "Duo players doubled the team denominator.");
        Check(players.All(turn => turn.IsDuo && !turn.IsSolo), "Full sides were not duo turns.");
        var first = players.First(turn => turn.Slot == "p1a");
        Check(ReferenceEquals(first.Replay, game) && ReferenceEquals(first.Turn, game.Turns[0]) &&
            ReferenceEquals(first.State, game.Turns[0].StartState) &&
            ReferenceEquals(first.Active, game.Turns[0].P1a) && ReferenceEquals(first.Ally, game.Turns[0].P1b),
            "Participation copied or replaced original evidence.");
        Reconcile(game);
    }

    private static void Switches()
    {
        using var season = new TestSeason();
        BattleReplay game = Game(season, """
            |turn|1
            |switch|p1a: Eevee|Eevee|100/100
            |drag|p1b: Bulbasaur|Bulbasaur|100/100
            |turn|2
            |switch|p1a: Squirtle|Squirtle|100/100
            |switch|p1b: Psyduck|Psyduck|100/100
            |turn|3
            """);
        var players = TurnParticipation.PlayerTurns([game]).Where(turn => turn.Side == "p1").ToArray();
        Check(players.Where(turn => turn.Turn.Number == 1).Select(turn => turn.Player.Species)
            .SequenceEqual(new[] { "Squirtle", "Psyduck" }), "Switches changed the turn-start participants.");
        Check(players.Where(turn => turn.Turn.Number == 2).Select(turn => turn.Player.Species)
            .SequenceEqual(new[] { "Eevee", "Bulbasaur" }), "Incoming players were not counted next turn.");
        Check(players.Count(turn => turn.Player.Species == "Squirtle") == 2 &&
            players.Count(turn => turn.Player.Species == "Eevee") == 1, "Wrong switching denominators.");
        Reconcile(game);
    }

    private static void FaintsAndReplacements()
    {
        using var season = new TestSeason();
        BattleReplay game = Game(season, """
            |turn|1
            |faint|p1b: Psyduck
            |turn|2
            |switch|p1b: Eevee|Eevee|100/100
            |turn|3
            |faint|p1b: Eevee
            |turn|4
            """);
        var squirtle = TurnParticipation.PlayerTurns([game]).Where(turn => turn.Player.Species == "Squirtle").ToArray();
        Check(squirtle.Length == 4 && squirtle.Count(turn => turn.IsSolo) == 2 &&
            squirtle.Count(turn => turn.IsDuo) == 2, "Solo/duo denominators changed during the turn.");
        Check(squirtle[0].Ally!.Player.Species == "Psyduck" && squirtle[1].Ally is null &&
            squirtle[2].Ally!.Player.Species == "Eevee" && squirtle[3].Ally is null, "Ally history was lost.");
        var players = TurnParticipation.PlayerTurns([game]).ToArray();
        Check(players.Count(turn => turn.Player.Species == "Psyduck") == 1 &&
            players.Count(turn => turn.Player.Species == "Eevee") == 1, "Fainted or incoming players acquired extra turns.");
        var teams = TurnParticipation.TeamTurns([game]).Where(turn => turn.Side == "p1").ToArray();
        Check(teams.Select(turn => turn.ActiveCount).SequenceEqual(new[] { 2, 1, 2, 1 }), "Wrong team occupancy.");
        Reconcile(game);

        BattleReplay onlyB = Game(season, """
            |turn|1
            |faint|p1a: Squirtle
            |turn|2
            """);
        var survivor = TurnParticipation.PlayerTurns([onlyB])
            .Single(turn => turn.Side == "p1" && turn.Turn.Number == 2);
        Check(survivor.Slot == "p1b" && survivor.Player.Species == "Psyduck" && survivor.IsSolo && survivor.Ally is null,
            "A lone Pokemon in slot B lost its solo turn.");
        Reconcile(onlyB);
    }

    private static void SlotSwaps()
    {
        using var season = new TestSeason();
        BattleReplay game = Game(season, """
            |turn|1
            |swap|p1a: Squirtle|1
            |turn|2
            """);
        var squirtle = TurnParticipation.PlayerTurns([game]).Where(turn => turn.Player.Species == "Squirtle").ToArray();
        Check(squirtle.Length == 2 && squirtle[0].Slot == "p1a" && squirtle[1].Slot == "p1b",
            "Swap changed identity or retroactively moved the starting slot.");
        Check(squirtle.All(turn => turn.Ally!.Player.Species == "Psyduck" && turn.IsDuo), "Swap changed ally identity.");
        Reconcile(game);
    }

    private static void GameScope()
    {
        using var season = new TestSeason();
        League league = season.Import("""
            |turn|1
            """);
        var games = league.GetGames(1);
        var players = TurnParticipation.PlayerTurns(games).ToArray();
        Check(players.Length == 8 && TurnParticipation.TeamTurns(games).Count() == 4,
            "Different games with the same turn number were merged.");
        Check(players.Count(turn => turn.Player == league.Players["Eevee"]) == 0,
            "A rostered bench player acquired participation.");
        Check(players.Where(turn => turn.Team.Code == "ALPHA").Count() == 4 &&
            TurnParticipation.TeamTurns(games).Count(turn => turn.Team.Code == "ALPHA") == 2,
            "Player and team counts were mixed.");
        Check(TurnParticipation.PlayerTurns(games.Take(1)).Count() == 4, "Selected game scope was ignored.");
        Check(!TurnParticipation.PlayerTurns(Array.Empty<BattleReplay>()).Any() &&
            !TurnParticipation.TeamTurns(Array.Empty<BattleReplay>()).Any(), "Empty game scope produced participation.");
    }

    private static void ReplaySides()
    {
        using var season = new TestSeason();
        BattleReplay game = season.Import("""
            |turn|1
            """, reverseSides: true).GetGames(1)[0];
        var pidgey = TurnParticipation.PlayerTurns([game]).Single(turn => turn.Player.Species == "Pidgey");
        Check(game.Game.Team1 == "ALPHA" && pidgey.Team.Code == "BETA" && pidgey.Slot == "p1a",
            "Historical team was inferred from the sorted matchup key.");
        Check(pidgey.Team == pidgey.Replay.Roster1.Team && pidgey.TeamTurn.Team == pidgey.Team,
            "Player and team records disagree about ownership.");
        Reconcile(game);
    }

    private static void EmptySides()
    {
        using var season = new TestSeason();
        BattleReplay game = Game(season, """
            |turn|1
            |faint|p2a: Pidgey
            |faint|p2b: Sandshrew
            |turn|2
            """);
        Check(TurnParticipation.TeamTurns([game]).Count() == 3 &&
            TurnParticipation.PlayerTurns([game]).Count() == 6, "Empty side acquired phantom participation.");
        Check(TurnParticipation.TeamTurns([game]).All(turn => turn.ActiveCount > 0), "Empty side was included.");
        Reconcile(game);
    }

    private static void FieldConditions()
    {
        using var season = new TestSeason();
        BattleReplay game = Game(season, """
            |turn|1
            |-sidestart|p1: TestCoachAlpha|move: Tailwind
            |-fieldstart|move: Trick Room
            |turn|2
            |-sideend|p1: TestCoachAlpha|move: Tailwind
            |-fieldend|move: Trick Room
            |turn|3
            """);
        var players = TurnParticipation.PlayerTurns([game]).ToArray();
        var tailwind = players.Where(turn => turn.State.FieldEffects.Any(effect =>
            effect.Name == "Tailwind" && effect.Side == turn.Side)).ToArray();
        Check(tailwind.Length == 2 && tailwind.All(turn => turn.Turn.Number == 2),
            "Mid-turn side-condition changes altered turn participation context.");
        var room = players.Where(turn => turn.State.FieldEffects.Any(effect => effect.Name == "Trick Room")).ToArray();
        Check(room.Length == 4 && room.All(turn => turn.Turn.Number == 2), "Global turn context was lost.");
        Reconcile(game);
    }
}
