using DraftAnalyzer.Core.Analytics;
using DraftAnalyzer.Core.Metadata;
using DraftAnalyzer.Core.Models;
using AnalyticsTiming = DraftAnalyzer.Core.Analytics.ConditionTiming;

internal static class KnockoutTests
{
    public static (string Name, Action Run)[] Cases =>
    [
        ("Finishing damage receives one KO and preserves faint evidence", Finisher),
        ("Queued spread and Aftermath faints retain separate victims and sources", SpreadAndAftermath),
        ("Defensive KO causes and unfamiliar explicit owners retain credit", DefensiveCauses),
        ("Persistent, confusion, poison and weather KOs use their applications", IndirectEffects),
        ("Self-inflicted and allied faints remain separate from opponent KOs", SelfAndFriendly),
        ("Self-sacrifices without HP loss count deaths without giving away KO credit", Sacrifices),
        ("Shared Spikes KOs use full-precision fractions even when damage rounds to zero", SharedSpikes),
        ("Toxic Spikes KOs retain distinct setters and unknown shares", SharedPoison),
        ("Delayed shared KO credit resolves after battle-end attribution", SharedDelayed),
        ("Opposing delayed users receive only opposing KO credit", OpposingDelayed),
        ("Unexplained faints do not inherit stale or nonlethal damage", StaleDamage),
        ("Repeated faints after returning count again; unresolved duplicate victims are flagged", RepeatedFaints),
        ("KO condition filters distinguish impact and application timing", ConditionTiming),
        ("Zero HP and battle results alone do not create faints", NoInventedFaints),
        ("KO totals retain historical ownership after a drop", HistoricalOwnership)
    ];

    private static void Check(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static void Near(double expected, double actual) =>
        Check(Math.Abs(expected - actual) < 1e-9, $"Expected {expected}, got {actual}.");

    private static BattleReplay Game(TestSeason season, string events) => season.Import(events).GetGames(1)[0];
    private static double KOs(BattleReplay game, string species) => KnockoutAnalytics.OpponentKnockouts([game])
        .Where(context => context.Source!.Species == species).Sum(context => context.Amount);

    private static void Finisher()
    {
        using var season = new TestSeason();
        BattleReplay game = Game(season, """
            |turn|1
            |move|p1a: Squirtle|Tackle|p2a: Pidgey
            |-damage|p2a: Pidgey|10/100
            |move|p1b: Psyduck|Water Gun|p2a: Pidgey
            |-damage|p2a: Pidgey|0 fnt
            |faint|p2a: Pidgey
            """);
        Near(0, KOs(game, "Squirtle"));
        Near(1, KOs(game, "Psyduck"));
        Check(!game.NeedsManualReview && game.Faints.Count == 1 && game.Faints[0].Target!.Species == "Pidgey",
            "Confirmed faint was lost or flagged.");
        Check(ReferenceEquals(game.Faints[0].Damage, game.Damage[1]) &&
            ReferenceEquals(game.Faints[0].Event, game.Turns[0].Events.Single(gameEvent => gameEvent.Command == "faint")) &&
            ReferenceEquals(game.Faints[0].Credits[0].DamageCredit, game.Damage[1].Credits[0]), "Faint evidence was copied.");
        Near(1, KnockoutAnalytics.OpponentKnockouts([game], DamageScope.Direct).Sum(context => context.Amount));
    }

    private static void SpreadAndAftermath()
    {
        using var season = new TestSeason();
        BattleReplay game = Game(season, """
            |turn|1
            |move|p1a: Squirtle|Surf|p2a: Pidgey
            |-damage|p2a: Pidgey|0 fnt
            |-damage|p2b: Sandshrew|0 fnt
            |faint|p2a: Pidgey
            |-damage|p1a: Squirtle|0 fnt|[from] ability: Aftermath|[of] p2a: Pidgey
            |faint|p1a: Squirtle
            |faint|p2b: Sandshrew
            """);
        Check(!game.NeedsManualReview && game.Faints.Count == 3, "Queued faints lost a lethal cause.");
        Near(2, KOs(game, "Squirtle"));
        Near(1, KOs(game, "Pidgey"));
        var defensive = KnockoutAnalytics.OpponentKnockouts([game]).Single(context => context.IsDefensive);
        Check(defensive.Source!.Species == "Pidgey" && !defensive.IsDirect &&
            defensive.Faint.Event.Before.P2a is null, "A fainted defender lost its reactive KO.");
    }

    private static void DefensiveCauses()
    {
        using var season = new TestSeason();
        foreach (string cause in new[] { "item: Rocky Helmet", "ability: Rough Skin", "ability: Iron Barbs",
            "move: Spiky Shield", "ability: Aftermath", "item: Jaboca Berry", "item: Rowap Berry", "ability: Unknown Reaction" })
        {
            BattleReplay game = Game(season, $"""
                |turn|1
                |move|p1a: Squirtle|Tackle|p2a: Pidgey
                |-damage|p2a: Pidgey|90/100
                |-damage|p1a: Squirtle|0 fnt|[from] {cause}|[of] p2a: Pidgey
                |faint|p1a: Squirtle
                """);
            var ko = KnockoutAnalytics.OpponentKnockouts([game]).Single();
            Check(!game.NeedsManualReview && ko.Source!.Species == "Pidgey" && !ko.IsDirect,
                "Explicit defender attribution was replaced by the attacking move.");
            Check(ko.IsDefensive == !cause.Contains("Unknown"), "Defensive categorization changed unfamiliar-source credit.");
            Near(1, ko.Amount);
        }
    }

    private static void IndirectEffects()
    {
        using var season = new TestSeason();
        foreach (string setup in new[]
        {
            "|move|p1a: Squirtle|Fire Spin|p2a: Pidgey\n|-activate|p2a: Pidgey|move: Fire Spin|[of] p1a: Squirtle",
            "|move|p1a: Squirtle|Hurricane|p2a: Pidgey\n|-start|p2a: Pidgey|confusion",
            "|move|p1a: Squirtle|Toxic|p2a: Pidgey\n|-status|p2a: Pidgey|tox",
            "|move|p1a: Squirtle|Sandstorm|p2a: Pidgey\n|-weather|Sandstorm|[of] p1a: Squirtle"
        })
        {
            string cause = setup.Contains("Fire Spin") ? "move: Fire Spin" : setup.Contains("Hurricane") ? "confusion" :
                setup.Contains("Toxic") ? "psn" : "Sandstorm";
            BattleReplay game = Game(season, $"""
                |turn|1
                {setup}
                |turn|2
                |-damage|p2a: Pidgey|0 fnt|[from] {cause}
                |faint|p2a: Pidgey
                """);
            Check(!game.NeedsManualReview, "Confirmed indirect source was flagged.");
            Near(1, KOs(game, "Squirtle"));
            Near(0, KnockoutAnalytics.OpponentKnockouts([game], DamageScope.Direct).Sum(context => context.Amount));
        }
    }

    private static void SelfAndFriendly()
    {
        using var season = new TestSeason();
        foreach (string cause in new[] { "item: Life Orb", "Recoil", "highjumpkick", "ability: Dry Skin" })
        {
            BattleReplay game = Game(season, $"""
                |turn|1
                |-damage|p1a: Squirtle|0 fnt|[from] {cause}
                |faint|p1a: Squirtle
                |move|p2a: Pidgey|Surf|p2b: Sandshrew
                |-damage|p2b: Sandshrew|0 fnt
                |faint|p2b: Sandshrew
                """);
            Check(!game.NeedsManualReview && game.Faints[0].IsSelfInflicted && game.Faints[1].IsFriendlyFire,
                "Self and allied faints were not distinguished.");
            Near(0, KnockoutAnalytics.OpponentKnockouts([game]).Sum(context => context.Amount));
            Near(1, KnockoutAnalytics.FriendlyKnockouts([game]).Sum(context => context.Amount));
            Near(0, game.Faints.Sum(faint => faint.UnattributedAmount));
            Check(KnockoutAnalytics.Deaths([game]).Calculate(game.Faints[0].Target!) == 1,
                "Self-inflicted death was omitted.");
        }
    }

    private static void Sacrifices()
    {
        using var season = new TestSeason();
        foreach (string move in new[] { "Final Gambit", "Explosion", "Self-Destruct", "Misty Explosion", "Memento", "Healing Wish", "Lunar Dance" })
        {
            bool damaging = move is "Final Gambit" or "Explosion" or "Self-Destruct" or "Misty Explosion";
            string damage = damaging ? "|-damage|p2a: Pidgey|0 fnt" : "";
            string faint = damaging ? "|faint|p2a: Pidgey" : "";
            BattleReplay game = Game(season, $"""
                |turn|1
                |move|p1a: Squirtle|{move}|p2a: Pidgey
                {damage}
                |faint|p1a: Squirtle
                {faint}
                """);
            Check(!game.NeedsManualReview && game.Faints[0].IsSelfInflicted && game.Faints[0].SelfSacrifice!.Name == move,
                "Explicit self-sacrifice context was lost.");
            Near(damaging ? 1 : 0, KOs(game, "Squirtle"));
        }
        BattleReplay explicitReaction = Game(season, """
            |turn|1
            |move|p1a: Squirtle|Final Gambit|p2a: Pidgey
            |-damage|p2a: Pidgey|0 fnt
            |faint|p2a: Pidgey
            |-damage|p1a: Squirtle|0 fnt|[from] ability: Aftermath|[of] p2a: Pidgey
            |faint|p1a: Squirtle
            """);
        Check(!explicitReaction.Faints[1].IsSelfInflicted && explicitReaction.Faints[1].SelfSacrifice is null,
            "Self-sacrificing move context overrode explicit lethal damage ownership.");
        Near(1, KOs(explicitReaction, "Pidgey"));
    }

    private static void SharedSpikes()
    {
        using var season = new TestSeason();
        foreach (string hp in new[] { "100/100", "1/10000" })
        {
            BattleReplay game = Game(season, $"""
                |turn|1
                |move|p1a: Squirtle|Spikes|p2a: Pidgey
                |-sidestart|p2: TestCoachBeta|Spikes
                |move|p1b: Psyduck|Spikes|p2a: Pidgey
                |-sidestart|p2: TestCoachBeta|Spikes
                |move|p1a: Squirtle|Spikes|p2a: Pidgey
                |-sidestart|p2: TestCoachBeta|Spikes
                |turn|2
                |switch|p2a: Abra|Abra|{hp}
                |-damage|p2a: Abra|0 fnt|[from] Spikes
                |faint|p2a: Abra
                """);
            Check(!game.NeedsManualReview, "Shared hazard faint was flagged.");
            Near(2.0 / 3, KOs(game, "Squirtle"));
            Near(1.0 / 3, KOs(game, "Psyduck"));
            Near(1, game.Faints.Single().Credits.Sum(credit => credit.Amount));
            if (hp == "1/10000")
                Near(0, game.Damage.Single().Credits.Sum(credit => credit.Amount));
        }
    }

    private static void SharedPoison()
    {
        using var season = new TestSeason();
        foreach (string first in new[] { "Squirtle", "Psyduck", "Unknown" })
        {
            string firstMove = first == "Unknown" ? "" : $"|move|p1{(first == "Squirtle" ? "a" : "b")}: {first}|Toxic Spikes|p2a: Pidgey";
            BattleReplay game = Game(season, $"""
                |turn|1
                {firstMove}
                |-sidestart|p2: TestCoachBeta|Toxic Spikes
                |move|p1a: Squirtle|Toxic Spikes|p2a: Pidgey
                |-sidestart|p2: TestCoachBeta|Toxic Spikes
                |switch|p2a: Abra|Abra|100/100
                |-status|p2a: Abra|psn
                |turn|2
                |-damage|p2a: Abra|0 fnt|[from] psn
                |faint|p2a: Abra
                """);
            Near(first == "Squirtle" ? 1 : .5, KOs(game, "Squirtle"));
            Near(first == "Psyduck" ? .5 : 0, KOs(game, "Psyduck"));
            Near(first == "Unknown" ? .5 : 0, game.Faints.Single().UnattributedAmount);
            Check(game.NeedsManualReview == (first == "Unknown"), "Unknown poison KO shares were guessed or lost.");
        }
    }

    private static void SharedDelayed()
    {
        using var season = new TestSeason();
        BattleReplay game = Game(season, """
            |turn|1
            |move|p1a: Squirtle|Future Sight|p2a: Pidgey
            |-start|p1a: Squirtle|move: Future Sight
            |-sidestart|p1: TestCoachAlpha|move: Tailwind
            |move|p1b: Psyduck|Future Sight|p2b: Sandshrew
            |-start|p1b: Psyduck|move: Future Sight
            |turn|2
            |-sideend|p1: TestCoachAlpha|move: Tailwind
            |switch|p1a: Eevee|Eevee|100/100
            |turn|3
            |-end|p2a: Pidgey|move: Future Sight
            |-damage|p2a: Pidgey|0 fnt
            |faint|p2a: Pidgey
            |-end|p2b: Sandshrew|move: Future Sight
            |-damage|p2b: Sandshrew|0 fnt
            |faint|p2b: Sandshrew
            """);
        Check(!game.NeedsManualReview, "Delayed KO credit ran before delayed attribution completed.");
        Near(1, KOs(game, "Squirtle"));
        Near(1, KOs(game, "Psyduck"));
        var tailwind = DamageConditions.SourceSideHas("Tailwind");
        var applied = KnockoutAnalytics.OpponentKnockouts([game], DamageScope.Direct, AnalyticsTiming.Applied)
            .Where(ko => tailwind(ko.DamageContext)).ToArray();
        Near(1, applied.Sum(ko => ko.Amount));
        Check(applied.All(ko => ko.Source!.Species == "Psyduck"), "Shared applications lost independent condition contexts.");
        Near(0, KnockoutAnalytics.OpponentKnockouts([game]).Where(ko => tailwind(ko.DamageContext)).Sum(ko => ko.Amount));
    }

    private static void OpposingDelayed()
    {
        using var season = new TestSeason();
        BattleReplay game = Game(season, """
            |turn|1
            |move|p1a: Squirtle|Doom Desire|p2a: Pidgey
            |-start|p1a: Squirtle|move: Doom Desire
            |move|p2a: Pidgey|Doom Desire|p1a: Squirtle
            |-start|p2a: Pidgey|move: Doom Desire
            |turn|3
            |-end|p2a: Pidgey|move: Doom Desire
            |-damage|p2a: Pidgey|0 fnt
            |faint|p2a: Pidgey
            |-end|p1a: Squirtle|move: Doom Desire
            |-damage|p1a: Squirtle|0 fnt
            |faint|p1a: Squirtle
            """);
        Check(!game.NeedsManualReview, "Opposing delayed KOs were flagged.");
        Near(1, KOs(game, "Squirtle"));
        Near(1, KOs(game, "Pidgey"));
        Near(0, KnockoutAnalytics.FriendlyKnockouts([game]).Sum(ko => ko.Amount));
    }

    private static void StaleDamage()
    {
        using var season = new TestSeason();
        foreach (string interruption in new[] { "|-heal|p2a: Pidgey|50/100", "|-sethp|p2a: Pidgey|50/100", "|turn|2" })
        {
            BattleReplay game = Game(season, $"""
                |turn|1
                |move|p1a: Squirtle|Tackle|p2a: Pidgey
                |-damage|p2a: Pidgey|0 fnt
                {interruption}
                |faint|p2a: Pidgey
                """);
            Check(game.Faints.Single().Damage is null && game.ReviewIssues.Any(issue => issue.Code == "UnattributedKnockout"),
                "An interrupted lethal event was reused.");
            Near(0, KOs(game, "Squirtle"));
        }
        BattleReplay nonlethal = Game(season, """
            |turn|1
            |move|p1a: Squirtle|Tackle|p2a: Pidgey
            |-damage|p2a: Pidgey|80/100
            |faint|p2a: Pidgey
            """);
        Check(nonlethal.Faints.Single().Damage is null && nonlethal.NeedsManualReview, "Earlier nonlethal damage acquired a KO.");
        BattleReplay switched = Game(season, """
            |turn|1
            |move|p1a: Squirtle|Tackle|p2a: Pidgey
            |-damage|p2a: Pidgey|0 fnt
            |switch|p2a: Abra|Abra|100/100
            |faint|p2a: Abra
            """);
        Check(switched.Faints.Single().Damage is null && switched.Faints.Single().Target!.Species == "Abra",
            "A replacement inherited the previous occupant's lethal damage.");
        Near(0, KOs(switched, "Squirtle"));
        BattleReplay alreadyZero = Game(season, """
            |turn|1
            |-sethp|p2a: Pidgey|0 fnt
            |move|p1a: Squirtle|Tackle|p2a: Pidgey
            |-damage|p2a: Pidgey|0 fnt
            |faint|p2a: Pidgey
            """);
        Check(alreadyZero.Faints.Single().Damage is null && alreadyZero.NeedsManualReview,
            "Damage to a previously zero-HP state acquired a finishing KO.");
        BattleReplay failed = Game(season, """
            |turn|1
            |move|p1a: Squirtle|Memento|p2a: Pidgey
            |-fail|p1a: Squirtle
            |faint|p1a: Squirtle
            """);
        Check(!failed.Faints.Single().IsSelfInflicted && failed.NeedsManualReview, "A failed move established a sacrifice.");
    }

    private static void RepeatedFaints()
    {
        using var season = new TestSeason();
        BattleReplay game = Game(season, """
            |turn|1
            |move|p1a: Squirtle|Tackle|p2a: Pidgey
            |-damage|p2a: Pidgey|0 fnt
            |faint|p2a: Pidgey
            |-heal|p2: Pidgey|100/100|[from] move: Revival Blessing
            |switch|p2a: Pidgey|Pidgey|100/100
            |move|p1b: Psyduck|Water Gun|p2a: Pidgey
            |-damage|p2a: Pidgey|0 fnt
            |faint|p2a: Pidgey
            |faint|p2a: Pidgey
            """);
        Check(game.Faints.Count == 3 && game.Faints[2].Target is null &&
            game.ReviewIssues.Single().Code == "UnresolvedFaintTarget", "Unresolved duplicate victim was counted as another known death.");
        Near(1, KOs(game, "Squirtle"));
        Near(1, KOs(game, "Psyduck"));
        Check(KnockoutAnalytics.Deaths([game]).Calculate(game.Faints[0].Target!) == 2, "Repeated faints were merged.");
    }

    private static void ConditionTiming()
    {
        using var season = new TestSeason();
        BattleReplay game = Game(season, """
            |turn|1
            |move|p1a: Squirtle|Will-O-Wisp|p2a: Pidgey
            |-status|p2a: Pidgey|brn
            |-sidestart|p1: TestCoachAlpha|move: Tailwind
            |-damage|p2a: Pidgey|0 fnt|[from] brn
            |faint|p2a: Pidgey
            |move|p1b: Psyduck|Will-O-Wisp|p2b: Sandshrew
            |-status|p2b: Sandshrew|brn
            |-sideend|p1: TestCoachAlpha|move: Tailwind
            |turn|2
            |-damage|p2b: Sandshrew|0 fnt|[from] brn
            |faint|p2b: Sandshrew
            """);
        var tailwind = DamageConditions.SourceSideHas("Tailwind");
        var during = KnockoutAnalytics.OpponentKnockouts([game]).Where(ko => tailwind(ko.DamageContext)).Single();
        var applied = KnockoutAnalytics.OpponentKnockouts([game], timing: AnalyticsTiming.Applied)
            .Where(ko => tailwind(ko.DamageContext)).Single();
        Check(during.Source!.Species == "Squirtle" && applied.Source!.Species == "Psyduck", "KO condition timings were collapsed.");
        Near(0, KnockoutAnalytics.OpponentKnockouts([game], DamageScope.Direct).Sum(ko => ko.Amount));
    }

    private static void NoInventedFaints()
    {
        using var season = new TestSeason();
        BattleReplay game = Game(season, """
            |turn|1
            |move|p1a: Squirtle|Tackle|p2a: Pidgey
            |-damage|p2a: Pidgey|0 fnt
            """);
        Check(game.Faints.Count == 0 && !KnockoutAnalytics.OpponentKnockouts([game]).Any(),
            "Zero HP or a game result invented a faint.");
        BattleReplay setup = Game(season, """
            |move|p1a: Squirtle|Tackle|p2a: Pidgey
            |-damage|p2a: Pidgey|0 fnt
            |faint|p2a: Pidgey
            |turn|1
            """);
        Check(setup.Faints.Single().Turn == 0 && setup.SetupEvents.Contains(setup.Faints.Single().Event),
            "Setup faint lost its event or turn-zero context.");
        Near(1, KOs(setup, "Squirtle"));
    }

    private static void HistoricalOwnership()
    {
        using var season = new TestSeason();
        League league = season.Import("""
            |turn|1
            |move|p1a: Squirtle|Tackle|p2a: Pidgey
            |-damage|p2a: Pidgey|0 fnt
            |faint|p2a: Pidgey
            """);
        league.ApplyTransactions(new WeeklyTransactions
        {
            Week = 2,
            Transactions =
            [
                new RosterTransaction { Player = "Squirtle", FromTeam = "ALPHA", ToTeam = null },
                new RosterTransaction { Player = "Growlithe", FromTeam = null, ToTeam = "ALPHA" }
            ]
        });
        var kos = KnockoutAnalytics.OpponentKnockouts(league.GetGames(1, 2)).ToArray();
        var total = KnockoutAnalytics.TotalKnockouts(kos);
        var player = league.Players["Squirtle"];
        Check(kos.All(ko => ko.SourceTeam!.Code == "ALPHA") && LeaderboardLabels.Affiliation(player, 2) == "FA",
            "FA labeling rewrote historical KO ownership.");
        Check(total.Calculate(player) == 2 && KnockoutAnalytics.Deaths(league.GetGames(1)).Calculate(league.Players["Pidgey"]) == 2,
            "Functional KO or death totals lost games.");
    }
}
