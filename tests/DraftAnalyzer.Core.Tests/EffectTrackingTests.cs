using DraftAnalyzer.Core.Models;

internal static class EffectTrackingTests
{
    public static (string Name, Action Run)[] Cases =>
    [
        ("Delayed effects survive user and target switches", SingleDelayedMove),
        ("Same-side delayed users share each hit equally", SharedDelayedMoves),
        ("Opposing delayed users receive opposing-side damage", OpposingDelayedMoves),
        ("Opposing delayed groups split only between opposing users", OpposingSharedGroups),
        ("Delayed count and side mismatches require manual review", AmbiguousDelayedMoves),
        ("Explicit delayed ally targets retain friendly-fire credit", DelayedAllyTargets),
        ("Delayed applications are grouped by use turn and move", DelayedGroups),
        ("Immune delayed resolutions and unfinished effects", DelayedWithoutDamage),
        ("Failed delayed uses do not create effect applications", FailedDelayedMove),
        ("Spikes split by layer with two-decimal shares", SpikesSharing),
        ("Hazard removal and replacement preserve application history", HazardHistory),
        ("Court Change preserves hazard ownership", HazardSideSwap),
        ("Weather replacement and expiry preserve separate sources", WeatherHistory),
        ("Status damage survives switches and ends on cure", StatusHistory)
    ];

    private static void Check(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static void Near(double expected, double actual) =>
        Check(Math.Abs(expected - actual) < 1e-9, $"Expected {expected}, got {actual}.");

    private static BattleReplay Game(TestSeason season, string events) => season.Import(events).GetGames(1)[0];

    private static void SingleDelayedMove()
    {
        using var season = new TestSeason();
        foreach (string name in new[] { "Future Sight", "Doom Desire" })
        {
            string startLabel = name == "Doom Desire" ? name : "move: " + name;
            BattleReplay game = Game(season, $"""
                |turn|1
                |move|p1a: Squirtle|{name}|p2a: Pidgey
                |-start|p1a: Squirtle|{startLabel}
                |turn|2
                |switch|p1a: Eevee|Eevee|100/100
                |switch|p2a: Magnemite|Magnemite|100/100
                |turn|3
                |-end|p2a: Magnemite|move: {name}
                |-supereffective|p2a: Magnemite
                |-damage|p2a: Magnemite|50/100
                """);
            DamagingEffect effect = game.DamagingEffects.Single();
            DamageEvent hit = game.Damage.Single();
            Check(!game.NeedsManualReview && hit.Source!.Species == "Squirtle", "Original user was lost.");
            Check(hit.Target.Species == "Magnemite" && effect.TargetSlot == "p2a", "Target slot was lost.");
            Check(effect.StartTurn == 1 && effect.EndTurn == 3 && effect.EndReason == EffectEndReason.Resolved,
                "Incorrect delayed lifetime.");
            Check(ReferenceEquals(hit.Credits.Single().Effect, effect) &&
                ReferenceEquals(effect.DamageEvents.Single(), hit), "Effect/damage links differ.");
            Check(ReferenceEquals(effect.Move, game.Moves.Single()), "Original move was lost.");
            Near(50, effect.CreditedDamage);
            Near(100, effect.StartEvent.Before.P1a!.Hp);
            Check(effect.StartEvent.Before.P1a.Player.Species == "Squirtle", "Old snapshot changed.");
        }
    }

    private static void SharedDelayedMoves()
    {
        using var season = new TestSeason();
        BattleReplay game = Game(season, """
            |turn|1
            |move|p1a: Squirtle|Future Sight|p2a: Pidgey
            |-start|p1a: Squirtle|move: Future Sight
            |move|p1b: Psyduck|Future Sight|p2b: Sandshrew
            |-start|p1b: Psyduck|move: Future Sight
            |turn|3
            |-end|p2a: Pidgey|move: Future Sight
            |-damage|p2a: Pidgey|95/100
            |-end|p2b: Sandshrew|move: Future Sight
            |-damage|p2b: Sandshrew|90/100
            """);
        Check(!game.NeedsManualReview && game.Damage.All(hit => hit.Credits.Count == 2), "Shared hits not attributed.");
        Near(2.5, game.Damage[0].Credits[0].Amount);
        Near(2.5, game.Damage[0].Credits[1].Amount);
        Near(5, game.Damage[1].Credits[0].Amount);
        Check(game.Damage.All(hit => hit.Source is null), "Shared damage claimed a single source.");
        foreach (DamagingEffect effect in game.DamagingEffects)
        {
            Near(7.5, effect.CreditedDamage);
            Check(effect.DamageEvents.Count == 2, "A shared source lost a damage event.");
        }
    }

    private static void OpposingDelayedMoves()
    {
        using var season = new TestSeason();
        BattleReplay game = Game(season, """
            |turn|1
            |move|p1a: Squirtle|Future Sight|p2a: Pidgey
            |-start|p1a: Squirtle|move: Future Sight
            |move|p2a: Pidgey|Future Sight|p1b: Psyduck
            |-start|p2a: Pidgey|move: Future Sight
            |turn|3
            |-end|p2a: Pidgey|move: Future Sight
            |-damage|p2a: Pidgey|80/100
            |-end|p1b: Psyduck|move: Future Sight
            |-damage|p1b: Psyduck|70/100
            """);
        Check(!game.NeedsManualReview, "Valid opposing hits were flagged.");
        Check(game.Damage[0].Source!.Species == "Squirtle" && game.Damage[1].Source!.Species == "Pidgey",
            "Hits were assigned to their own side.");
        Check(game.Damage.All(hit => hit.Credits.Count == 1 && !hit.IsFriendlyFire), "Opposing hits were split.");
    }

    private static void AmbiguousDelayedMoves()
    {
        using var season = new TestSeason();
        foreach (string extra in new[] { "", "|-end|p2b: Sandshrew|move: Future Sight\n|-damage|p2b: Sandshrew|90/100" })
        {
            BattleReplay game = Game(season, $"""
                |turn|1
                |move|p1a: Squirtle|Future Sight|p2a: Pidgey
                |-start|p1a: Squirtle|move: Future Sight
                |move|p2a: Pidgey|Future Sight|p1b: Psyduck
                |-start|p2a: Pidgey|move: Future Sight
                |turn|3
                |-end|p2a: Pidgey|move: Future Sight
                |-damage|p2a: Pidgey|80/100
                {extra}
                """);
            Check(game.NeedsManualReview && game.ReviewIssues.Single().Code == "DelayedMoveCountMismatch",
                "Mismatch did not produce a review issue.");
            Check(game.ReviewIssues[0].Events.Count >= 3, "Review evidence was lost.");
            Check(game.Damage.All(hit => hit.Credits.Count == 0 && hit.Source is null), "Ambiguous damage received credit.");
        }
    }

    private static void OpposingSharedGroups()
    {
        using var season = new TestSeason();
        BattleReplay game = Game(season, """
            |turn|1
            |move|p1a: Squirtle|Future Sight|p2a: Pidgey
            |-start|p1a: Squirtle|move: Future Sight
            |move|p1b: Psyduck|Future Sight|p2b: Sandshrew
            |-start|p1b: Psyduck|move: Future Sight
            |move|p2a: Pidgey|Future Sight|p1b: Psyduck
            |-start|p2a: Pidgey|move: Future Sight
            |turn|3
            |-end|p2a: Pidgey|move: Future Sight
            |-damage|p2a: Pidgey|80/100
            |-end|p1b: Psyduck|move: Future Sight
            |-damage|p1b: Psyduck|70/100
            |-end|p2b: Sandshrew|move: Future Sight
            |-damage|p2b: Sandshrew|60/100
            """);
        Check(!game.NeedsManualReview, "Matching opposing group counts were flagged.");
        Check(game.Damage[0].Credits.Count == 2 && game.Damage[1].Credits.Count == 1 &&
            game.Damage[2].Credits.Count == 2, "Opposing source pools were mixed.");
        Near(30, game.DamagingEffects[0].CreditedDamage);
        Near(30, game.DamagingEffects[1].CreditedDamage);
        Near(30, game.DamagingEffects[2].CreditedDamage);
    }

    private static void DelayedAllyTargets()
    {
        using var season = new TestSeason();
        BattleReplay game = Game(season, """
            |turn|1
            |move|p1a: Squirtle|Future Sight|p1b: Psyduck
            |-start|p1a: Squirtle|move: Future Sight
            |move|p1b: Psyduck|Future Sight|p2a: Pidgey
            |-start|p1b: Psyduck|move: Future Sight
            |turn|3
            |-end|p1b: Psyduck|move: Future Sight
            |-damage|p1b: Psyduck|90/100
            |-end|p2a: Pidgey|move: Future Sight
            |-damage|p2a: Pidgey|80/100
            """);
        Check(!game.NeedsManualReview && game.Damage[0].IsFriendlyFire, "Explicit ally damage was lost.");
        Check(game.Damage[0].Source!.Species == "Squirtle" && game.Damage[1].Source!.Species == "Psyduck",
            "Explicit ally target was pooled with opposing targets.");
    }

    private static void DelayedGroups()
    {
        using var season = new TestSeason();
        BattleReplay game = Game(season, """
            |turn|1
            |move|p1a: Squirtle|Future Sight|p2a: Pidgey
            |-start|p1a: Squirtle|move: Future Sight
            |move|p1b: Psyduck|Doom Desire|p2b: Sandshrew
            |-start|p1b: Psyduck|Doom Desire
            |turn|2
            |move|p1a: Squirtle|Future Sight|p2b: Sandshrew
            |-start|p1a: Squirtle|move: Future Sight
            |turn|3
            |-end|p2a: Pidgey|move: Future Sight
            |-damage|p2a: Pidgey|90/100
            |-end|p2b: Sandshrew|move: Doom Desire
            |-damage|p2b: Sandshrew|80/100
            |turn|4
            |-end|p2b: Sandshrew|move: Future Sight
            |-damage|p2b: Sandshrew|50/100
            """);
        Check(!game.NeedsManualReview && game.DamagingEffects.Count == 3, "Use turns or move names were mixed.");
        Check(game.Damage.All(hit => hit.Credits.Count == 1), "Separate groups were pooled.");
        Near(10, game.DamagingEffects[0].CreditedDamage);
        Near(20, game.DamagingEffects[1].CreditedDamage);
        Near(30, game.DamagingEffects[2].CreditedDamage);
    }

    private static void DelayedWithoutDamage()
    {
        using var season = new TestSeason();
        BattleReplay game = Game(season, """
            |turn|1
            |move|p1a: Squirtle|Future Sight|p2a: Pidgey
            |-start|p1a: Squirtle|move: Future Sight
            |move|p2a: Pidgey|Future Sight|p1b: Psyduck
            |-start|p2a: Pidgey|move: Future Sight
            |turn|3
            |-end|p2a: Pidgey|move: Future Sight
            |-immune|p2a: Pidgey
            |-end|p1b: Psyduck|move: Future Sight
            |-damage|p1b: Psyduck|80/100
            """);
        Check(!game.NeedsManualReview && game.DamagingEffects[0].DamageEvents.Count == 0,
            "An immune resolution caused a count mismatch.");
        BattleReplay unfinished = Game(season, """
            |turn|1
            |move|p1a: Squirtle|Future Sight|p2a: Pidgey
            |-start|p1a: Squirtle|move: Future Sight
            |turn|2
            """);
        Check(!unfinished.NeedsManualReview && unfinished.DamagingEffects.Single().EndReason == EffectEndReason.BattleEnded,
            "A battle ending before resolution was flagged.");
    }

    private static string Spikes(int count) => string.Join('\n', Enumerable.Range(0, count).Select(index =>
        $"|move|p1{(index % 2 == 0 ? "a: Squirtle" : "b: Psyduck")}|Spikes|p2a: Pidgey\n|-sidestart|p2: TestCoachBeta|Spikes"));

    private static void FailedDelayedMove()
    {
        using var season = new TestSeason();
        BattleReplay game = Game(season, """
            |turn|1
            |move|p1a: Squirtle|Future Sight|p2a: Pidgey
            |-start|p1a: Squirtle|move: Future Sight
            |move|p1b: Psyduck|Future Sight|p2a: Pidgey
            |-fail|p2a: Pidgey
            |turn|3
            |-end|p2a: Pidgey|move: Future Sight
            |-damage|p2a: Pidgey|80/100
            """);
        Check(!game.NeedsManualReview && game.DamagingEffects.Count == 1 &&
            game.Damage.Single().Source!.Species == "Squirtle", "A failed use was counted as a setter.");
    }

    private static void SpikesSharing()
    {
        using var season = new TestSeason();
        foreach (int layers in new[] { 1, 2, 3 })
        {
            BattleReplay game = Game(season, $"""
                |turn|1
                {Spikes(layers)}
                |turn|2
                |switch|p2a: Pidgey|Pidgey|100/100
                |-damage|p2a: Pidgey|90/100|[from] Spikes
                """);
            DamageEvent hit = game.Damage.Single();
            Check(hit.Credits.Count == layers && game.DamagingEffects.Count == layers, "Layer contributions were lost.");
            foreach (DamageCredit credit in hit.Credits)
                Near(layers == 3 ? 3.33 : 10.0 / layers, credit.Amount);
            Near(layers == 3 ? 0.01 : 0, hit.RoundingDifference);
            Near(10, hit.Amount);
            Check(game.DamagingEffects.All(effect => ReferenceEquals(effect.DamageEvents.Single(), hit)),
                "Shared hazard event was copied or omitted.");
        }
        BattleReplay fractional = Game(season, $"""
            |turn|1
            {Spikes(2)}
            |turn|2
            |-damage|p2a: Pidgey|189/200|[from] Spikes
            """);
        Check(fractional.Damage.Single().Credits.All(credit => Math.Abs(credit.Amount - 2.75) < 1e-9),
            "Fractional loss was rounded before splitting.");
    }

    private static void HazardHistory()
    {
        using var season = new TestSeason();
        BattleReplay game = Game(season, $"""
            |turn|1
            {Spikes(3)}
            |move|p1b: Psyduck|Spikes|p2a: Pidgey
            |-fail|p2a: Pidgey
            |turn|2
            |-damage|p2a: Pidgey|90/100|[from] Spikes
            |-sideend|p2: TestCoachBeta|Spikes
            |turn|3
            {Spikes(1)}
            |-damage|p2a: Pidgey|80/100|[from] Spikes
            """);
        Check(game.DamagingEffects.Count == 4 && game.Damage[1].Credits.Count == 1, "Removed layers kept receiving credit.");
        Check(game.DamagingEffects.Take(3).All(effect => effect.EndReason == EffectEndReason.Removed && effect.DamageEvents.Count == 1),
            "Removed layer histories changed.");
        Check(game.Turns[0].Events.First(gameEvent => gameEvent.Command == "-sidestart").After.FieldEffects.Single().Layers == 1,
            "An earlier field snapshot changed.");
        Near(10, game.DamagingEffects[^1].CreditedDamage);
    }

    private static void HazardSideSwap()
    {
        using var season = new TestSeason();
        BattleReplay game = Game(season, """
            |turn|1
            |move|p1a: Squirtle|Stealth Rock|p2a: Pidgey
            |-sidestart|p2: TestCoachBeta|move: Stealth Rock
            |-swapsideconditions
            |-damage|p1b: Psyduck|87/100|[from] Stealth Rock
            """);
        Check(game.Damage.Single().Source!.Species == "Squirtle" && game.Damage[0].IsFriendlyFire,
            "Court Change lost the original setter.");
        Check(game.DamagingEffects.Single().AppliedSide == "p2", "Original application side was overwritten.");
    }

    private static void WeatherHistory()
    {
        using var season = new TestSeason();
        BattleReplay game = Game(season, """
            |turn|1
            |move|p1a: Squirtle|Sandstorm|p2a: Pidgey
            |-weather|Sandstorm
            |-damage|p2a: Pidgey|94/100|[from] Sandstorm
            |turn|2
            |-weather|Sandstorm|[from] ability: Sand Stream|[of] p1b: Psyduck
            |-weather|Sandstorm|[upkeep]
            |-damage|p2a: Pidgey|88/100|[from] Sandstorm
            |-weather|none
            """);
        Check(game.DamagingEffects.Count == 2 && game.Damage[0].Source!.Species == "Squirtle" &&
            game.Damage[1].Source!.Species == "Psyduck", "Weather sources were overwritten.");
        Check(game.DamagingEffects[0].EndReason == EffectEndReason.Replaced &&
            game.DamagingEffects[1].EndReason == EffectEndReason.Removed, "Weather did not end correctly.");
    }

    private static void StatusHistory()
    {
        using var season = new TestSeason();
        BattleReplay game = Game(season, """
            |turn|1
            |move|p1a: Squirtle|Will-O-Wisp|p2a: Pidgey
            |-status|p2a: Pidgey|brn
            |-damage|p2a: Pidgey|94/100|[from] brn
            |turn|2
            |switch|p2a: Magnemite|Magnemite|100/100
            |switch|p2b: Pidgey|Pidgey|94/100 brn
            |-damage|p2b: Pidgey|88/100|[from] brn
            |-curestatus|p2b: Pidgey|brn
            |move|p1b: Psyduck|Will-O-Wisp|p2b: Pidgey
            |-status|p2b: Pidgey|brn
            |-damage|p2b: Pidgey|82/100|[from] brn
            """);
        Check(game.DamagingEffects.Count == 2 && game.DamagingEffects[0].DamageEvents.Count == 2,
            "Status history was lost on switch.");
        Check(game.Damage[0].Source!.Species == "Squirtle" && game.Damage[1].Source!.Species == "Squirtle" &&
            game.Damage[2].Source!.Species == "Psyduck", "Cure/reapplication overwrote a source.");
        Check(game.DamagingEffects[0].EndReason == EffectEndReason.Removed, "Cured status remained active.");
    }
}
