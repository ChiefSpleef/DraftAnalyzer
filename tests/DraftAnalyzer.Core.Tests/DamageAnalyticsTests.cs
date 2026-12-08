using DraftAnalyzer.Core.Analytics;
using DraftAnalyzer.Core.Models;

internal static class DamageAnalyticsTests
{
    public static (string Name, Action Run)[] Cases =>
    [
        ("Tailwind queries use event timing rather than the turn's starting state", MidTurnAndSides),
        ("Delayed attacks distinguish impact from application after the user leaves", DelayedTiming),
        ("Direct scope separates attack impact from trapping, confusion and hazards", DirectAndIndirect),
        ("Shared hazard credits retain each layer's application context", SharedApplications),
        ("Shared delayed credits retain each user's application context", SharedDelayedApplications),
        ("Toxic Spikes poison uses its own application rather than parent placement", PoisonApplication),
        ("Source and target conditions follow replay sides and Court Change", SideChanges),
        ("Weather and room conditions compose with side conditions", CombinedConditions),
        ("Leaderboards preserve opponent credit, ties and original records", Rankings)
    ];

    private static void Check(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static void Near(double expected, double actual) =>
        Check(Math.Abs(expected - actual) < 1e-9, $"Expected {expected}, got {actual}.");

    private static BattleReplay Game(TestSeason season, string events) => season.Import(events).GetGames(1)[0];

    private static DamageContext[] Tailwind(BattleReplay game, DamageScope scope = DamageScope.All,
        ConditionTiming timing = ConditionTiming.Dealt) => DamageAnalytics.OpponentDamage([game], scope, timing)
            .Where(DamageConditions.SourceSideHas("Tailwind")).ToArray();

    private static void MidTurnAndSides()
    {
        using var season = new TestSeason();
        BattleReplay game = Game(season, """
            |turn|1
            |move|p1a: Squirtle|Tackle|p2a: Pidgey
            |-damage|p2a: Pidgey|90/100
            |move|p1b: Psyduck|Tailwind|p1b: Psyduck
            |-sidestart|p1: TestCoachAlpha|move: Tailwind
            |move|p1a: Squirtle|Tackle|p2a: Pidgey
            |-damage|p2a: Pidgey|70/100
            |move|p2a: Pidgey|Gust|p1a: Squirtle
            |-damage|p1a: Squirtle|70/100
            |-sideend|p1: TestCoachAlpha|move: Tailwind
            |move|p1a: Squirtle|Tackle|p2a: Pidgey
            |-damage|p2a: Pidgey|30/100
            """);
        foreach (DamageScope scope in Enum.GetValues<DamageScope>())
        foreach (ConditionTiming timing in Enum.GetValues<ConditionTiming>())
            Near(20, Tailwind(game, scope, timing).Sum(context => context.Amount));
        Near(30, DamageAnalytics.OpponentDamage([game])
            .Where(DamageConditions.TargetSideHas("tailwind")).Sum(context => context.Amount));
        Check(game.Turns[0].StartState.FieldEffects.Count == 0, "Turn snapshot changed.");
    }

    private static void DelayedTiming()
    {
        using var season = new TestSeason();
        foreach (string name in new[] { "Future Sight", "Doom Desire" })
        {
            BattleReplay game = Game(season, $$"""
                |turn|1
                |move|p1a: Squirtle|{{name}}|p2a: Pidgey
                |-start|p1a: Squirtle|move: {{name}}
                |turn|3
                |-sidestart|p1: TestCoachAlpha|move: Tailwind
                |-end|p2a: Pidgey|move: {{name}}
                |-damage|p2a: Pidgey|70/100
                |turn|4
                |move|p1a: Squirtle|{{name}}|p2b: Sandshrew
                |-start|p1a: Squirtle|move: {{name}}
                |turn|5
                |-sideend|p1: TestCoachAlpha|move: Tailwind
                |switch|p1a: Eevee|Eevee|100/100
                |turn|6
                |-end|p2b: Sandshrew|move: {{name}}
                |-damage|p2b: Sandshrew|60/100
                """);
            Check(!game.NeedsManualReview, "Valid delayed attacks were flagged.");
            foreach (DamageScope scope in Enum.GetValues<DamageScope>())
            {
                Near(30, Tailwind(game, scope, ConditionTiming.Dealt).Sum(context => context.Amount));
                var applied = Tailwind(game, scope, ConditionTiming.Applied);
                Near(40, applied.Sum(context => context.Amount));
                Check(applied.Single().Source!.Species == "Squirtle" && applied.Single().IsDirect,
                    "Delayed attack lost its original user or direct classification.");
                Check(ReferenceEquals(applied.Single().ConditionEvent, game.DamagingEffects[1].StartEvent),
                    "Application query did not use the confirmed delayed application.");
            }
        }
    }

    private static void DirectAndIndirect()
    {
        using var season = new TestSeason();
        BattleReplay game = Game(season, """
            |turn|1
            |-sidestart|p1: TestCoachAlpha|move: Tailwind
            |move|p1a: Squirtle|Fire Spin|p2a: Pidgey
            |-damage|p2a: Pidgey|80/100
            |-activate|p2a: Pidgey|move: Fire Spin|[of] p1a: Squirtle
            |move|p1b: Psyduck|Hurricane|p2b: Sandshrew
            |-damage|p2b: Sandshrew|90/100
            |-start|p2b: Sandshrew|confusion
            |move|p1a: Squirtle|Spikes|p2a: Pidgey
            |-sidestart|p2: TestCoachBeta|Spikes
            |-damage|p2a: Pidgey|75/100|[from] move: Fire Spin|[partiallytrapped]
            |turn|2
            |-sideend|p1: TestCoachAlpha|move: Tailwind
            |-damage|p2a: Pidgey|65/100|[from] move: Fire Spin|[partiallytrapped]
            |-activate|p2b: Sandshrew|confusion
            |-damage|p2b: Sandshrew|75/100|[from] confusion
            |switch|p2a: Magnemite|Magnemite|100/100
            |-damage|p2a: Magnemite|88/100|[from] Spikes
            """);
        Check(!game.NeedsManualReview, "Valid applications were flagged.");
        Near(35, Tailwind(game).Sum(context => context.Amount));
        Near(72, Tailwind(game, timing: ConditionTiming.Applied).Sum(context => context.Amount));
        Near(30, Tailwind(game, DamageScope.Direct).Sum(context => context.Amount));
        Near(30, Tailwind(game, DamageScope.Direct, ConditionTiming.Applied).Sum(context => context.Amount));
        Check(DamageAnalytics.OpponentDamage([game]).Where(context => !context.IsDirect)
            .All(context => context.Credit.Move is not null), "Fixture did not exercise move-originating indirect damage.");
    }

    private static void SharedApplications()
    {
        using var season = new TestSeason();
        BattleReplay game = Game(season, """
            |turn|1
            |move|p1a: Squirtle|Spikes|p2a: Pidgey
            |-sidestart|p2: TestCoachBeta|Spikes
            |-sidestart|p1: TestCoachAlpha|move: Tailwind
            |move|p1b: Psyduck|Spikes|p2a: Pidgey
            |-sidestart|p2: TestCoachBeta|Spikes
            |turn|2
            |-sideend|p1: TestCoachAlpha|move: Tailwind
            |switch|p2a: Magnemite|Magnemite|100/100
            |-damage|p2a: Magnemite|90/100|[from] Spikes
            """);
        var applied = Tailwind(game, timing: ConditionTiming.Applied);
        Near(5, applied.Sum(context => context.Amount));
        Check(applied.Single().Source!.Species == "Psyduck", "Non-qualifying setter acquired credit.");
        Near(0, Tailwind(game).Sum(context => context.Amount));
        Near(0, Tailwind(game, DamageScope.Direct, ConditionTiming.Applied).Sum(context => context.Amount));
        Near(10, game.Damage.Single().Credits.Sum(credit => credit.Amount));
    }

    private static void PoisonApplication()
    {
        using var season = new TestSeason();
        BattleReplay game = Game(season, """
            |turn|1
            |move|p1a: Squirtle|Toxic Spikes|p2a: Pidgey
            |-sidestart|p2: TestCoachBeta|move: Toxic Spikes
            |-sidestart|p1: TestCoachAlpha|move: Tailwind
            |switch|p2a: Magnemite|Magnemite|100/100
            |-status|p2a: Magnemite|psn
            |-sideend|p1: TestCoachAlpha|move: Tailwind
            |-damage|p2a: Magnemite|94/100|[from] psn
            """);
        var context = Tailwind(game, timing: ConditionTiming.Applied).Single();
        Near(6, context.Amount);
        Check(context.ConditionEvent.Command == "-status" && context.Credit.Contributor!.OriginEffects.Count == 1,
            "Poison application was replaced by the parent hazard's context.");
        Near(0, Tailwind(game).Sum(item => item.Amount));
        Near(0, Tailwind(game, DamageScope.Direct, ConditionTiming.Applied).Sum(item => item.Amount));
    }

    private static void SharedDelayedApplications()
    {
        using var season = new TestSeason();
        BattleReplay game = Game(season, """
            |turn|1
            |move|p1a: Squirtle|Future Sight|p2a: Pidgey
            |-start|p1a: Squirtle|move: Future Sight
            |-sidestart|p1: TestCoachAlpha|move: Tailwind
            |move|p1b: Psyduck|Future Sight|p2b: Sandshrew
            |-start|p1b: Psyduck|move: Future Sight
            |turn|3
            |-sideend|p1: TestCoachAlpha|move: Tailwind
            |-end|p2a: Pidgey|move: Future Sight
            |-damage|p2a: Pidgey|90/100
            |-end|p2b: Sandshrew|move: Future Sight
            |-damage|p2b: Sandshrew|80/100
            """);
        Check(!game.NeedsManualReview, "Valid shared delayed attacks were flagged.");
        var applied = Tailwind(game, DamageScope.Direct, ConditionTiming.Applied);
        Near(15, applied.Sum(context => context.Amount));
        Check(applied.Length == 2 && applied.All(context => context.Source!.Species == "Psyduck"),
            "Excluded delayed user's damage was reassigned or retained.");
        Near(30, DamageAnalytics.OpponentDamage([game], DamageScope.Direct).Sum(context => context.Amount));
        Near(0, Tailwind(game, DamageScope.Direct).Sum(context => context.Amount));
    }

    private static void SideChanges()
    {
        using var season = new TestSeason();
        BattleReplay reversed = season.Import("""
            |turn|1
            |-sidestart|p1: TestCoachBeta|move: Tailwind
            |move|p1a: Pidgey|Gust|p2a: Squirtle
            |-damage|p2a: Squirtle|80/100
            """, reverseSides: true).GetGames(1)[0];
        var context = Tailwind(reversed).Single();
        Check(reversed.Game.Team1 == "ALPHA" && context.SourceTeam!.Code == "BETA" && context.SourceSide == "p1",
            "Source side was inferred from sorted GameKey teams.");
        Near(20, context.Amount);

        BattleReplay swapped = Game(season, """
            |turn|1
            |-sidestart|p1: TestCoachAlpha|move: Tailwind
            |-swapsideconditions
            |move|p2a: Pidgey|Gust|p1a: Squirtle
            |-damage|p1a: Squirtle|80/100
            |move|p1a: Squirtle|Tackle|p2a: Pidgey
            |-damage|p2a: Pidgey|90/100
            """);
        Near(20, Tailwind(swapped).Sum(item => item.Amount));
        Near(10, DamageAnalytics.OpponentDamage([swapped])
            .Where(DamageConditions.TargetSideHas("Tailwind")).Sum(item => item.Amount));
    }

    private static void CombinedConditions()
    {
        using var season = new TestSeason();
        BattleReplay game = Game(season, """
            |turn|1
            |-sidestart|p1: TestCoachAlpha|move: Tailwind
            |-weather|RainDance|[of] p1b: Psyduck
            |-fieldstart|move: Trick Room
            |move|p1a: Squirtle|Water Gun|p2a: Pidgey
            |-damage|p2a: Pidgey|80/100
            |-weather|SunnyDay|[of] p1b: Psyduck
            |move|p1a: Squirtle|Water Gun|p2a: Pidgey
            |-damage|p2a: Pidgey|70/100
            |-fieldend|move: Trick Room
            |move|p1a: Squirtle|Water Gun|p2a: Pidgey
            |-damage|p2a: Pidgey|60/100
            """);
        Near(20, DamageAnalytics.OpponentDamage([game])
            .Where(DamageConditions.SourceSideHas("TAILWIND"))
            .Where(DamageConditions.FieldHas("raindance"))
            .Where(DamageConditions.FieldHas("Trick Room")).Sum(context => context.Amount));
        Near(10, Tailwind(game).Where(DamageConditions.FieldHas("SunnyDay"))
            .Where(DamageConditions.FieldHas("Trick Room")).Sum(context => context.Amount));
    }

    private static void Rankings()
    {
        using var season = new TestSeason();
        BattleReplay game = Game(season, """
            |turn|1
            |-sidestart|p1: TestCoachAlpha|move: Tailwind
            |move|p1a: Squirtle|Surf|p2a: Pidgey
            |-damage|p1b: Psyduck|90/100
            |-damage|p2a: Pidgey|80/100
            |-damage|p2b: Sandshrew|70/100
            |-damage|p1a: Squirtle|95/100|[from] item: Life Orb
            |move|p2a: Pidgey|Gust|p1a: Squirtle
            |-damage|p1a: Squirtle|45/100
            |move|p2b: Sandshrew|Tackle|p1b: Psyduck
            |-damage|p1b: Psyduck|50/100
            |-damage|p2b: Sandshrew|65/100|[from] unknown
            """);
        var hit = game.Damage[1];
        var before = hit.Event.Before;
        var credit = hit.Credits.Single();
        var ranked = DamageAnalytics.RankPlayers(DamageAnalytics.OpponentDamage([game]));
        Check(ranked.Count == 3 && ranked[0].Rank == 1 && ranked[1].Rank == 1 && ranked[2].Rank == 3,
            "Ties did not receive competition ranks.");
        Check(ranked[0].Player.Species == "Pidgey" && ranked[1].Player.Species == "Squirtle",
            "Ties were not ordered consistently.");
        Near(140, ranked.Sum(row => row.Damage));
        Near(50, DamageAnalytics.RankPlayers(Tailwind(game)).Single().Damage);
        Check(ReferenceEquals(hit.Event.Before, before) && ReferenceEquals(hit.Credits.Single(), credit),
            "Analytics changed original snapshots or credits.");

        BattleReplay reactions = Game(season, """
            |turn|1
            |-sidestart|p1: TestCoachAlpha|move: Tailwind
            |-damage|p2a: Pidgey|90/100|[from] item: Rocky Helmet|[of] p1a: Squirtle
            |-damage|p2a: Pidgey|85/100|[of] p1a: Squirtle
            """);
        Near(15, Tailwind(reactions).Sum(item => item.Amount));
        Near(15, Tailwind(reactions, timing: ConditionTiming.Applied).Sum(item => item.Amount));
        Near(0, Tailwind(reactions, DamageScope.Direct).Sum(item => item.Amount));
    }
}
