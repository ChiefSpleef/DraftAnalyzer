using DraftAnalyzer.Core.Models;

internal static class ExplicitDamageOwnerTests
{
    public static (string Name, Action Run)[] Cases =>
    [
        ("Defender causes and unknown causes credit the explicit owner", DefenderCauses),
        ("Owner tags work in either order and without a cause", OwnerTagFormats),
        ("Explicit ownership takes precedence over inferred effects", OwnerPrecedence),
        ("Fainted and switched owners retain their identity", DepartedOwners),
        ("Unknown and ambiguous owners require review without guesses", UnresolvedOwners),
        ("Self-inflicted damage stays outside opponent damage credit", SelfInflictedDamage)
    ];

    private static void Check(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static void Near(double expected, double actual) =>
        Check(Math.Abs(expected - actual) < 1e-9, $"Expected {expected}, got {actual}.");

    private static BattleReplay Game(TestSeason season, string events) => season.Import(events).GetGames(1)[0];

    private static void DefenderCauses()
    {
        using var season = new TestSeason();
        foreach (string cause in new[]
        {
            "item: Rocky Helmet", "Spiky Shield", "ability: Aftermath", "item: Jaboca Berry",
            "ability: Unrecognized Defender Effect"
        })
        {
            BattleReplay game = Game(season, $"""
                |turn|1
                |move|p1a: Squirtle|Tackle|p2a: Pidgey
                |-damage|p2a: Pidgey|90/100
                |-damage|p1a: Squirtle|83/100|[from] {cause}|[of] p2a: Pidgey
                """);
            DamageEvent hit = game.Damage[1];
            DamageCredit credit = hit.Credits.Single();
            Check(!game.NeedsManualReview && hit.Source!.Species == "Pidgey", "Explicit owner was lost.");
            Check(hit.Target.Species == "Squirtle" && credit.SourceTeam == game.Roster2.Team,
                "Source and damaged target were reversed.");
            Check(credit.Move is null && credit.Effect is null && hit.Move is null,
                "Reaction damage inherited the attack.");
            Check(ReferenceEquals(credit.Source, credit.ExplicitSource), "Explicit source was not preserved.");
            Check(hit.Cause == cause && hit.Event.Arguments.Contains("[of] p2a: Pidgey"), "Cause or evidence was changed.");
            Near(17, credit.Amount);
            Near(0, hit.UnattributedAmount);
            Near(100, hit.Event.Before.P1a!.Hp);
            Near(83, hit.Event.After.P1a!.Hp);
            Check(game.Turns[0].Events.Any(gameEvent => ReferenceEquals(hit.Event, gameEvent)), "Original event was copied.");
        }
    }

    private static void OwnerTagFormats()
    {
        using var season = new TestSeason();
        BattleReplay game = Game(season, """
            |turn|1
            |switch|p2a: Sir: Pidgey|Pidgey|100/100
            |-damage|p1a: Squirtle|90/100|[of] p2a: Sir: Pidgey|[from] item: Mystery Item
            |-damage|p1b: Psyduck|80/100|[of] p2a: Sir: Pidgey
            """);
        Check(!game.NeedsManualReview && game.Damage.All(hit => hit.Source!.Species == "Pidgey"),
            "Owner lookup depended on tag order, a recognized cause, or a simple nickname.");
        Check(game.Damage[0].Cause == "item: Mystery Item" && game.Damage[1].Cause is null, "Cause text was invented.");
        Near(30, game.Damage.SelectMany(hit => hit.Credits).Sum(credit => credit.Amount));
    }

    private static void OwnerPrecedence()
    {
        using var season = new TestSeason();
        BattleReplay game = Game(season, """
            |turn|1
            |move|p1a: Squirtle|Will-O-Wisp|p2a: Pidgey
            |-status|p2a: Pidgey|brn
            |-damage|p2a: Pidgey|94/100|[from] brn|[of] p1b: Psyduck
            |-damage|p2a: Pidgey|88/100|[from] brn
            """);
        Check(game.Damage[0].Source!.Species == "Psyduck" && game.Damage[0].Credits.Single().Effect is null,
            "An inferred source overrode explicit ownership.");
        Check(game.Damage[1].Source!.Species == "Squirtle", "Explicit ownership leaked into later damage.");
        Check(game.DamagingEffects.Single().DamageEvents.Count == 1, "Explicit credit was counted twice.");
    }

    private static void DepartedOwners()
    {
        using var season = new TestSeason();
        foreach (string departure in new[]
        {
            "|move|p2a: Pidgey|Memento|p1a: Squirtle\n|faint|p2a: Pidgey",
            "|switch|p2a: Magnemite|Magnemite|100/100",
            "|swap|p2a: Pidgey|1"
        })
        {
            foreach (string owner in new[] { "p2a: Pidgey", "p2: Pidgey" })
            {
                BattleReplay game = Game(season, $"""
                    |turn|1
                    {departure}
                    |-damage|p1a: Squirtle|75/100|[from] ability: Unknown Reaction|[of] {owner}
                    """);
                Check(!game.NeedsManualReview && game.Damage.Single().Source!.Species == "Pidgey",
                    "A departed owner was replaced by the current slot occupant.");
            }
        }
    }

    private static void UnresolvedOwners()
    {
        using var season = new TestSeason();
        foreach (string owner in new[] { "p2a: NeverSeen", "p9a: Pidgey", "" })
        {
            BattleReplay game = Game(season, $"""
                |turn|1
                |move|p1a: Squirtle|Sandstorm|p2a: Pidgey
                |-weather|Sandstorm
                |-damage|p2a: Pidgey|90/100|[from] Sandstorm|[of] {owner}
                """);
            Check(game.NeedsManualReview && game.ReviewIssues.Single().Code == "UnresolvedDamageOwner",
                "An unresolved owner was not flagged.");
            Check(game.Damage.Single().Source is null && !game.Damage[0].IsSelfInflicted,
                "An unresolved owner fell back to an inferred source.");
            Near(10, game.Damage[0].UnattributedAmount);
            Check(ReferenceEquals(game.ReviewIssues[0].Events.Single(), game.Damage[0].Event), "Review evidence was lost.");
        }
        BattleReplay ambiguous = Game(season, """
            |turn|1
            |switch|p2a: Alias|Pidgey|100/100
            |switch|p2a: Alias|Magnemite|100/100
            |switch|p2a: Dratini|Dratini|100/100
            |-damage|p1a: Squirtle|90/100|[from] item: Mystery Item|[of] p2: Alias
            """);
        Check(ambiguous.NeedsManualReview && ambiguous.Damage.Single().Source is null,
            "An ambiguous benched nickname was guessed.");
    }

    private static void SelfInflictedDamage()
    {
        using var season = new TestSeason();
        foreach (string cause in new[] { "item: Life Orb", "Recoil", "ability: Dry Skin", "highjumpkick" })
        {
            BattleReplay game = Game(season, $"""
                |turn|1
                |-damage|p1a: Squirtle|90/100|[from] {cause}
                """);
            Check(game.Damage.Single().IsSelfInflicted && game.Damage[0].Credits.Count == 0,
                "Known self damage gained offensive credit.");
        }
        BattleReplay explicitOwners = Game(season, """
            |turn|1
            |-damage|p1a: Squirtle|90/100|[from] ability: Dry Skin|[of] p1a: Squirtle
            |-damage|p1b: Psyduck|90/100|[from] Unknown Self Effect|[of] p1b: Psyduck
            |-damage|p1a: Squirtle|80/100|[from] Unknown Ally Effect|[of] p1b: Psyduck
            |-damage|p1a: Squirtle|70/100|[from] Recoil|[of] p2a: Pidgey
            """);
        Check(explicitOwners.Damage[0].IsSelfInflicted && explicitOwners.Damage[1].IsSelfInflicted,
            "Explicit self ownership was not identified.");
        Check(!explicitOwners.Damage[2].IsSelfInflicted && explicitOwners.Damage[2].IsFriendlyFire,
            "Ally damage was classified as self damage.");
        Check(!explicitOwners.Damage[3].IsSelfInflicted && explicitOwners.Damage[3].Source!.Species == "Pidgey",
            "A recognized cause overrode explicit ownership.");
        double offensive = (from hit in explicitOwners.Damage
                            from credit in hit.Credits
                            where credit.SourceTeam != hit.TargetTeam
                            select credit.Amount).Sum();
        Near(10, offensive);
    }
}
