using DraftAnalyzer.Core.Analytics;
using DraftAnalyzer.Core.Metadata;
using DraftAnalyzer.Core.Models;

internal static class LeaderboardLabelTests
{
    public static (string Name, Action Run)[] Cases =>
    [
        ("Leaderboard affiliation uses the selected end week rather than the last game or latest transaction", RangeCutoff),
        ("Damage and calculated-stat leaderboards share FA and re-signing display rules", SharedLabels),
        ("Leaderboard labels preserve historical team damage and participation", HistoricalCredit)
    ];

    private static void Check(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static League Import(TestSeason season)
    {
        League league = season.Import("""
            |turn|1
            |move|p1a: Squirtle|Water Gun|p2a: Pidgey
            |-damage|p2a: Pidgey|70/100
            """);
        Replace(league, 2, "ALPHA", "Squirtle", "Growlithe");
        Replace(league, 3, "BETA", "Pidgey", "Squirtle");
        return league;
    }

    private static void Replace(League league, int week, string team, string dropped, string signed) =>
        league.ApplyTransactions(new WeeklyTransactions
        {
            Week = week,
            Transactions =
            [
                new RosterTransaction { Player = dropped, FromTeam = team, ToTeam = null },
                new RosterTransaction { Player = signed, FromTeam = null, ToTeam = team }
            ]
        });

    private static void RangeCutoff()
    {
        using var season = new TestSeason();
        League league = Import(season);
        Player squirtle = league.Players["Squirtle"];
        Check(league.GetGames(2, 3).Count == 0, "Fixture unexpectedly has later games.");
        Check(LeaderboardLabels.Affiliation(squirtle, 1) == "ALPHA" &&
            LeaderboardLabels.Affiliation(squirtle, 2) == "FA" &&
            LeaderboardLabels.Affiliation(squirtle, 3) == "BETA",
            "A range-end label used the last appearance or membership beyond the requested week.");
        Replace(league, 4, "BETA", "Squirtle", "Vulpix");
        Check(LeaderboardLabels.Affiliation(squirtle, 3) == "BETA" &&
            LeaderboardLabels.Affiliation(squirtle, 4) == "FA",
            "A subsequent drop changed a previous range's label.");
    }

    private static void SharedLabels()
    {
        using var season = new TestSeason();
        League league = Import(season);
        Player squirtle = league.Players["Squirtle"];
        var games = league.GetGames(1, 3);
        var damage = DamageAnalytics.OpponentDamage(games).ToArray();
        var turns = TurnParticipation.PlayerTurns(games).ToArray();
        var total = DamageAnalytics.RankPlayers(damage).Single();
        var rate = StatLeaderboard.Rank(new[] { squirtle }, DamageAnalytics.DamagePerTurn(damage, turns)).Single();
        foreach (int endWeek in new[] { 1, 2, 3 })
            Check(LeaderboardLabels.Affiliation(total.Player, endWeek) ==
                LeaderboardLabels.Affiliation(rate.Subject, endWeek), "Leaderboard types disagree about affiliation.");
        Check(total.Damage == 60 && rate.Value == 30 && total.Rank == 1 && rate.Rank == 1,
            "Display labeling changed scores or ranks.");
        Check(total.Teams.Single().Code == "ALPHA" && LeaderboardLabels.Affiliation(total.Player, 3) == "BETA",
            "Display affiliation replaced the contributing-team history.");
    }

    private static void HistoricalCredit()
    {
        using var season = new TestSeason();
        League league = Import(season);
        var games = league.GetGames(1, 3);
        var damage = DamageAnalytics.OpponentDamage(games).ToArray();
        var turns = TurnParticipation.PlayerTurns(games).ToArray();
        foreach (var credit in damage)
            _ = LeaderboardLabels.Affiliation(credit.Source!, 3);
        Check(damage.All(credit => credit.SourceTeam!.Code == "ALPHA") && damage.Sum(credit => credit.Amount) == 60,
            "Current affiliation reassigned historical damage to the new team.");
        Check(turns.Where(turn => turn.Player.Species == "Squirtle").All(turn => turn.Team.Code == "ALPHA"),
            "Display labeling changed historical participation.");
    }
}
