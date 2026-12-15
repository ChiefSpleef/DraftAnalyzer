using DraftAnalyzer.Core.Analytics;
using DraftAnalyzer.Core.Models;

internal static class NetRatingTests
{
    public static (string Name, Action Run)[] Cases =>
    [
        ("Net rating composes offense and defense with the same scope and twenty-turn qualification", SeasonComposition),
        ("Net rating subtracts full precision and preserves positive, zero, negative and undefined values", PrecisionAndSigns)
    ];

    private static void Check(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static void Near(double expected, double actual) =>
        Check(Math.Abs(expected - actual) < 1e-9, $"Expected {expected}, got {actual}.");

    private static void SeasonComposition()
    {
        using var season = new TestSeason();
        string Markers(int count) => string.Join('\n', Enumerable.Range(2, count - 1).Select(number => $"|turn|{number}"));
        League league = season.Import("|turn|1\n|move|p1a: Squirtle|Tackle|p2a: Pidgey\n|-damage|p2a: Pidgey|90/100\n" + Markers(20),
            secondGameEvents: "|turn|1\n" + Markers(19));
        var games = league.GetGames(1).Take(1).ToArray();
        var contributions = OffensiveAnalytics.Contributions(games).ToArray();
        var produced = OffensiveAnalytics.PlayerTurns(games, contributions);
        var allowed = DefensiveAnalytics.PlayerTurns(games, contributions);
        var offense = OffensiveAnalytics.Rating(produced);
        var defense = DefensiveAnalytics.Rating(allowed);
        var net = new CalculatedStat<Player>("Net rating", "points per on-field turn",
            player => offense.Calculate(player) - defense.Calculate(player));
        var counts = produced.GroupBy(turn => turn.Player).ToDictionary(group => group.Key, group => group.Count());
        var ranked = StatLeaderboard.Rank(league.Players.Values, net,
            new StatQualifier<Player>("At least 20 on-field turns", player => counts.GetValueOrDefault(player) >= 20));
        Check(ranked.Count == 4 && ranked.Take(2).All(row => row.Value == 1.5 && row.Rank == 1) &&
            ranked.Skip(2).All(row => row.Value == -1.5 && row.Rank == 3), "Net sign, ranking or exact qualification failed.");
        Check(net.Calculate(league.Players["Eevee"]) is null, "A bench identity acquired a net rating.");
        Check(produced.Select(turn => (turn.Game, turn.Turn.Number, turn.Player))
            .SequenceEqual(allowed.Select(turn => (turn.Game, turn.Turn.Number, turn.Player))), "Net denominator scopes differ.");

        var allGames = league.GetGames(1);
        var allOffense = OffensiveAnalytics.Rating(OffensiveAnalytics.PlayerTurns(allGames));
        var allDefense = DefensiveAnalytics.Rating(DefensiveAnalytics.PlayerTurns(allGames));
        Near(30.0 / 39, (allOffense.Calculate(league.Players["Squirtle"]) - allDefense.Calculate(league.Players["Squirtle"]))!.Value);
        Check(OffensiveAnalytics.PlayerTurns(allGames.Skip(1)).GroupBy(turn => turn.Player).All(group => group.Count() == 19),
            "An excluded game acquired the qualifying game's turn count.");
    }

    private static void PrecisionAndSigns()
    {
        using var season = new TestSeason();
        League league = season.Import("|turn|1");
        Player positive = league.Players["Squirtle"];
        Player zero = league.Players["Psyduck"];
        Player negative = league.Players["Pidgey"];
        Player undefined = league.Players["Eevee"];
        var offense = new CalculatedStat<Player>("Offense", "points", player =>
            player == positive ? 1.004 : player == negative ? .995 : 1);
        var defense = new CalculatedStat<Player>("Defense", "points", player =>
            player == undefined ? null : player == positive ? .995 : player == negative ? 1.004 : 1,
            HigherIsBetter: false);
        var net = new CalculatedStat<Player>("Net rating", "points per on-field turn",
            player => offense.Calculate(player) - defense.Calculate(player));
        var ranked = StatLeaderboard.Rank(new[] { negative, zero, undefined, positive }, net);
        Check(ranked.Count == 3 && ranked[0].Subject == positive && ranked[1].Subject == zero &&
            ranked[2].Subject == negative && ranked.Select(row => row.Rank).SequenceEqual(new[] { 1, 2, 3 }),
            "Net subtraction rounded its operands, reversed direction, or omitted zero/negative values.");
        Near(.009, net.Calculate(positive)!.Value);
        Near(-.009, net.Calculate(negative)!.Value);
        Check(net.Calculate(undefined) is null, "A missing component was replaced by zero.");
    }
}
