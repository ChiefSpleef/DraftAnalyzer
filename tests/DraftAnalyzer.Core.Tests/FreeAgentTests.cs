using DraftAnalyzer.Core.Analytics;
using DraftAnalyzer.Core.Metadata;
using DraftAnalyzer.Core.Models;

internal static class FreeAgentTests
{
    public static (string Name, Action Run)[] Cases =>
    [
        ("Free-agent queries retain dropped identities and distinguish weekly ownership", WeeklyOwnership),
        ("Re-signing a free agent reuses its identity and preserves previous snapshots", ReSigning),
        ("Signing with another team preserves original game attribution and calculated stats", HistoricalStats),
        ("Weekly free-agent snapshots cover weeks without games and remain read-only", WeeklySnapshots),
        ("Failed transactions leave the free-agent pool and player registry unchanged", FailedTransactions),
        ("Free agency tracks known unrostered identities with explicit positive weeks", KnownPool)
    ];

    private static void Check(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static void Replaces(League league, int week, string team, string dropped, string signed) =>
        league.ApplyTransactions(new WeeklyTransactions
        {
            Week = week,
            Transactions =
            [
                new RosterTransaction { Player = dropped, FromTeam = team, ToTeam = null },
                new RosterTransaction { Player = signed, FromTeam = null, ToTeam = team }
            ]
        });

    private static League Import(TestSeason season) => season.Import("""
        |turn|1
        |move|p1a: Squirtle|Water Gun|p2a: Pidgey
        |-damage|p2a: Pidgey|70/100
        """);

    private static void Reconcile(League league, int week)
    {
        var rostered = league.Teams.Values.SelectMany(team => team.GetRoster(week)).ToArray();
        var free = league.GetFreeAgents(week);
        Check(rostered.Length + free.Count == league.Players.Count && !rostered.Intersect(free).Any(),
            "Known identities do not partition into rostered players and free agents.");
        Check(free.All(player => player.IsFreeAgent(week)) && rostered.All(player => !player.IsFreeAgent(week)),
            "Player and league queries disagree about status.");
    }

    private static void WeeklyOwnership()
    {
        using var season = new TestSeason();
        League league = Import(season);
        Player squirtle = league.Players["Squirtle"];
        Replaces(league, 2, "ALPHA", "Squirtle", "Growlithe");
        Check(ReferenceEquals(league.Players["Squirtle"], squirtle), "A drop replaced the player identity.");
        Check(!squirtle.IsFreeAgent(1) && squirtle.IsFreeAgent(2) && squirtle.GetTeam(1)!.Code == "ALPHA",
            "A drop changed historical ownership or failed to mark free agency.");
        Check(league.GetFreeAgents(2).SequenceEqual(new[] { squirtle }), "Dropped player is absent from the pool.");
        Check(league.GetFreeAgents(1).Single().Species == "Growlithe",
            "A known later signing was incorrectly rostered before its signing week.");
        Check(league.Teams.Count == 2 && league.Teams.Values.All(team => team.GetRoster(2).Count == 8),
            "Free agency created a team or altered roster-size rules.");
        Reconcile(league, 1);
        Reconcile(league, 2);
    }

    private static void ReSigning()
    {
        using var season = new TestSeason();
        League league = Import(season);
        Player squirtle = league.Players["Squirtle"];
        var oldRoster = league.Teams["ALPHA"].GetRoster(1);
        Replaces(league, 2, "ALPHA", "Squirtle", "Growlithe");
        var oldPool = league.GetFreeAgents(2);
        Replaces(league, 3, "ALPHA", "Growlithe", "Squirtle");
        Check(!squirtle.IsFreeAgent(3) && squirtle.GetTeam(3)!.Code == "ALPHA",
            "Re-signing did not restore membership.");
        Check(ReferenceEquals(league.Teams["ALPHA"].GetRoster(3).Single(player => player.Species == "Squirtle"), squirtle),
            "Re-signing created a second identity.");
        Check(oldPool.SequenceEqual(new[] { squirtle }) && oldRoster.Contains(squirtle),
            "Re-signing mutated a previous snapshot.");
        Check(league.GetFreeAgents(3).Single().Species == "Growlithe" && league.Players.Count == 17,
            "Re-signing duplicated a player or left its free-agent membership active.");
        Reconcile(league, 2);
        Reconcile(league, 3);
    }

    private static void HistoricalStats()
    {
        using var season = new TestSeason();
        League league = Import(season);
        Player squirtle = league.Players["Squirtle"];
        var games = league.GetGames(1);
        var originalGame = games[0];
        var originalCredit = originalGame.Damage.Single().Credits.Single();
        Replaces(league, 2, "ALPHA", "Squirtle", "Growlithe");
        Replaces(league, 3, "BETA", "Pidgey", "Squirtle");
        Check(squirtle.GetTeam(1)!.Code == "ALPHA" && squirtle.GetTeam(2) is null &&
            squirtle.GetTeam(3)!.Code == "BETA", "The roster history lost the free-agent interval.");
        Check(originalGame.Roster1.Players.Contains(squirtle) &&
            ReferenceEquals(originalGame.Damage.Single().Credits.Single(), originalCredit) &&
            originalCredit.Source == squirtle && originalCredit.SourceTeam!.Code == "ALPHA",
            "Later membership rewrote an old roster or damage credit.");
        Check(TurnParticipation.PlayerTurns(games).Where(turn => turn.Player == squirtle)
            .All(turn => turn.Team.Code == "ALPHA"), "Participation changed to the player's later team.");
        var stat = DamageAnalytics.DamagePerTurn(DamageAnalytics.OpponentDamage(games), TurnParticipation.PlayerTurns(games));
        Check(stat.Calculate(squirtle) == 30 && squirtle.GetGames(1, 3).Count == 2,
            "The free-agent interval lost original games or calculated stats.");
        Reconcile(league, 3);
    }

    private static void WeeklySnapshots()
    {
        using var season = new TestSeason();
        League league = Import(season);
        Replaces(league, 2, "ALPHA", "Squirtle", "Growlithe");
        LeagueWeek oldWeek = league.GetWeek(2);
        var oldPool = oldWeek.FreeAgents;
        Replaces(league, 3, "ALPHA", "Growlithe", "Squirtle");
        var weeks = league.GetWeeks(1, 4);
        Check(oldWeek.FreeAgents.Single().Species == "Squirtle" && oldWeek.Games.Count == 0 &&
            !oldWeek.Rosters["ALPHA"].Contains(oldWeek.FreeAgents.Single()), "Weekly snapshot lost its free-agent boundary.");
        Check(((ICollection<Player>)oldPool).IsReadOnly, "The pool allows callers to mutate the captured list.");
        Check(weeks[2].FreeAgents.Single().Species == "Squirtle" &&
            weeks[3].FreeAgents.Single().Species == "Growlithe" &&
            weeks[4].FreeAgents.Single().Species == "Growlithe", "Weeks without games or transactions lost membership.");
        Check(league.Weeks[2].FreeAgents.SequenceEqual(weeks[2].FreeAgents), "Week index disagrees with direct queries.");
    }

    private static void FailedTransactions()
    {
        using var season = new TestSeason();
        League league = Import(season);
        Player squirtle = league.Players["Squirtle"];
        bool rejected = false;
        try
        {
            league.ApplyTransactions(new WeeklyTransactions
            {
                Week = 2,
                Transactions =
                [
                    new RosterTransaction { Player = "Growlithe", FromTeam = null, ToTeam = "BETA" },
                    new RosterTransaction { Player = "Squirtle", FromTeam = "ALPHA", ToTeam = null }
                ]
            });
        }
        catch (FormatException) { rejected = true; }
        Check(rejected && !league.Players.ContainsKey("Growlithe") && league.GetFreeAgents(2).Count == 0 &&
            !squirtle.IsFreeAgent(2), "A failed roster validation partially updated free agency.");
        Reconcile(league, 2);
    }

    private static void KnownPool()
    {
        using var season = new TestSeason();
        League league = Import(season);
        Check(league.GetFreeAgents(1).Count == 0 && league.Players.Count == 16,
            "The pool invented untracked species.");
        foreach (int week in new[] { 0, -1 })
        {
            bool rejected = false;
            try { league.GetFreeAgents(week); }
            catch (ArgumentOutOfRangeException) { rejected = true; }
            Check(rejected, "A non-positive week was accepted.");
            rejected = false;
            try { league.Players["Squirtle"].IsFreeAgent(week); }
            catch (ArgumentOutOfRangeException) { rejected = true; }
            Check(rejected, "Player status accepted a non-positive week.");
        }
    }
}
