using DraftAnalyzer.Core.Models;

internal static class PersistentMoveTests
{
    public static (string Name, Action Run)[] Cases =>
    [
        ("Binding move impact and residual damage stay separate", ImpactAndResidual),
        ("Curse survives its source leaving without crediting its HP cost", CurseHistory),
        ("Persistent move end markers stop residual credit", ExplicitRemoval),
        ("Persistent moves end when the affected Pokemon leaves", TargetLeaves),
        ("Bindings end when their source leaves", BindingSourceLeaves),
        ("Position swaps and identity updates preserve persistent effects", PositionChanges),
        ("Only confirmed applications replace a persistent move source", ConfirmedApplications),
        ("Overlapping persistent moves retain independent target and source histories", OverlappingEffects),
        ("Missing applications and unknown owners require review", MissingEvidence),
        ("Explicit damage owners retain priority over persistent applications", ExplicitOwnership)
    ];

    private static void Check(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static void Near(double expected, double actual) =>
        Check(Math.Abs(expected - actual) < 1e-9, $"Expected {expected}, got {actual}.");

    private static BattleReplay Game(TestSeason season, string events) => season.Import(events).GetGames(1)[0];

    private static string Application(string name) => name == "Curse"
        ? "|-start|p2a: Pidgey|Curse|[of] p1a: Squirtle"
        : $"|-activate|p2a: Pidgey|move: {name}|[of] p1a: Squirtle";

    private static void ImpactAndResidual()
    {
        using var season = new TestSeason();
        foreach (string name in new[] { "Fire Spin", "Magma Storm" })
        {
            BattleReplay game = Game(season, $"""
                |turn|1
                |move|p1a: Squirtle|{name}|p2a: Pidgey
                |-damage|p2a: Pidgey|80/100
                {Application(name)}
                |turn|2
                |move|p1b: Psyduck|Water Gun|p2a: Pidgey
                |-damage|p2a: Pidgey|70/100
                |
                |-damage|p2a: Pidgey|56/100|[from] move: {name}|[partiallytrapped]
                """);
            DamagingEffect effect = game.DamagingEffects.Single();
            DamageEvent residual = game.Damage[^1];
            Check(!game.NeedsManualReview && effect.Kind == DamagingEffectKind.PersistentMove,
                "Confirmed binding was not recorded.");
            Check(game.Damage[0].Credits.Single().Effect is null && residual.Move is null,
                "Impact and residual damage were combined.");
            Check(residual.Source!.Species == "Squirtle" && game.Damage[1].Source!.Species == "Psyduck",
                "Residual damage inherited the latest attack.");
            Check(ReferenceEquals(effect.Move, game.Moves[0]) && ReferenceEquals(effect.DamageEvents.Single(), residual),
                "Application, move, and damage links were lost.");
            Check(effect.Target!.Species == "Pidgey", "Affected Pokemon was not retained.");
            Near(14, effect.CreditedDamage);
            Near(44, game.Damage.Sum(hit => hit.Amount));
            Near(100, effect.StartEvent.Before.P1a!.Hp);
            Near(80, effect.StartEvent.Before.P2a!.Hp);
        }
    }

    private static void CurseHistory()
    {
        using var season = new TestSeason();
        foreach (string leaving in new[] { "|move|p1a: Squirtle|Memento|p2a: Pidgey\n|faint|p1a: Squirtle", "|switch|p1a: Eevee|Eevee|100/100" })
        {
            BattleReplay game = Game(season, $"""
                |turn|1
                |move|p1a: Squirtle|Curse|p2a: Pidgey
                {Application("Curse")}
                |-damage|p1a: Squirtle|50/100
                {leaving}
                |turn|2
                |-damage|p2a: Pidgey|75/100|[from] Curse
                """);
            DamagingEffect effect = game.DamagingEffects.Single();
            Check(!game.NeedsManualReview && game.Damage[1].Source!.Species == "Squirtle",
                "Curse lost its source after the source left.");
            Check(game.Damage[0].IsSelfInflicted && game.Damage[0].Credits.Single().Effect is null,
                "Curse's HP cost was credited as residual damage.");
            Check(effect.EndReason == EffectEndReason.BattleEnded && effect.DamageEvents.Count == 1,
                "Curse ended with its source.");
            Near(25, effect.CreditedDamage);
        }
    }

    private static void ExplicitRemoval()
    {
        using var season = new TestSeason();
        foreach (string endLabel in new[] { "Fire Spin", "move: Fire Spin", "partiallytrapped", "Curse" })
        {
            string name = endLabel == "Curse" ? "Curse" : "Fire Spin";
            BattleReplay game = Game(season, $"""
                |turn|1
                |move|p1a: Squirtle|{name}|p2a: Pidgey
                {Application(name)}
                |-damage|p2a: Pidgey|90/100|[from] {name}
                |-end|p2a: Pidgey|{endLabel}|[partiallytrapped]
                |turn|2
                |-damage|p2a: Pidgey|80/100|[from] {name}
                """);
            Check(game.DamagingEffects.Single().EndReason == EffectEndReason.Removed &&
                game.DamagingEffects[0].DamageEvents.Count == 1, "Removed history changed.");
            Check(game.Damage[1].Source is null && game.ReviewIssues.Single().Code == "UnmatchedPersistentMoveDamage",
                "An expired application received damage credit.");
        }
    }

    private static void TargetLeaves()
    {
        using var season = new TestSeason();
        foreach (string name in new[] { "Fire Spin", "Magma Storm", "Curse" })
        {
            foreach (string command in new[] { "switch", "drag", "faint" })
            {
                string departure = command == "faint" ? "|faint|p2a: Pidgey" :
                    $"|{command}|p2a: Magnemite|Magnemite|100/100";
                BattleReplay game = Game(season, $"""
                    |turn|1
                    |move|p1a: Squirtle|{name}|p2a: Pidgey
                    {Application(name)}
                    |-damage|p2a: Pidgey|90/100|[from] {name}
                    {departure}
                    |turn|2
                    |switch|p2a: Pidgey|Pidgey|90/100
                    |-damage|p2a: Pidgey|80/100|[from] {name}
                    """);
                DamagingEffect effect = game.DamagingEffects.Single();
                Check(effect.EndReason == EffectEndReason.Removed && effect.EndTurn == 1,
                    "The outgoing target was not removed using the before snapshot.");
                Check(game.Damage[1].Source is null && game.NeedsManualReview, "Old effects returned with a switched Pokemon.");
            }
        }
    }

    private static void BindingSourceLeaves()
    {
        using var season = new TestSeason();
        foreach (string name in new[] { "Fire Spin", "Magma Storm" })
        {
            foreach (string command in new[] { "switch", "drag", "faint" })
            {
                string departure = command == "faint" ? "|faint|p1a: Squirtle" :
                    $"|{command}|p1a: Eevee|Eevee|100/100";
                BattleReplay game = Game(season, $"""
                    |turn|1
                    |move|p1a: Squirtle|{name}|p2a: Pidgey
                    {Application(name)}
                    {departure}
                    |turn|2
                    |-damage|p2a: Pidgey|90/100|[from] {name}
                    """);
                Check(game.DamagingEffects.Single().EndReason == EffectEndReason.Removed &&
                    game.Damage.Single().Source is null, "A binding survived its source leaving.");
            }
        }
    }

    private static void PositionChanges()
    {
        using var season = new TestSeason();
        BattleReplay game = Game(season, $"""
            |turn|1
            |move|p1a: Squirtle|Fire Spin|p2a: Pidgey
            {Application("Fire Spin")}
            |swap|p1a: Squirtle|1
            |swap|p2a: Pidgey|1
            |replace|p2b: Pidgey|Pidgey|100/100
            |turn|2
            |-damage|p2b: Pidgey|90/100|[from] move: Fire Spin|[partiallytrapped]
            """);
        Check(!game.NeedsManualReview && game.Damage.Single().Source!.Species == "Squirtle",
            "Position changes lost the affected Pokemon or its source.");
        Check(game.DamagingEffects.Single().EndReason == EffectEndReason.BattleEnded,
            "A swap or identity update removed the effect.");
    }

    private static void ConfirmedApplications()
    {
        using var season = new TestSeason();
        BattleReplay game = Game(season, $"""
            |turn|1
            |move|p1a: Squirtle|Fire Spin|p2a: Pidgey
            {Application("Fire Spin")}
            |turn|2
            |move|p1b: Psyduck|Fire Spin|p2a: Pidgey
            |-damage|p2a: Pidgey|90/100
            |-damage|p2a: Pidgey|78/100|[from] move: Fire Spin|[partiallytrapped]
            |turn|3
            |move|p1b: Psyduck|Magma Storm|p2a: Pidgey
            |-activate|p2a: Pidgey|move: Magma Storm|[of] p1b: Psyduck
            |-damage|p2a: Pidgey|66/100|[from] move: Magma Storm|[partiallytrapped]
            |move|p1a: Squirtle|Fire Spin|p2a: Pidgey
            |-miss|p1a: Squirtle|p2a: Pidgey
            |move|p1a: Squirtle|Curse|p1a: Squirtle
            |-boost|p1a: Squirtle|atk|1
            |-damage|p2a: Pidgey|54/100|[from] move: Magma Storm|[partiallytrapped]
            """);
        Check(!game.NeedsManualReview && game.DamagingEffects.Count == 2, "Failed or unconfirmed uses created applications.");
        Check(game.Damage[1].Source!.Species == "Squirtle", "An unconfirmed repeat use stole ownership.");
        Check(game.DamagingEffects[0].EndReason == EffectEndReason.Replaced && game.DamagingEffects[0].DamageEvents.Count == 1,
            "A confirmed replacement did not preserve prior history.");
        Check(game.Damage.Skip(2).All(hit => hit.Source!.Species == "Psyduck"), "Replacement ownership was lost.");
        Near(24, game.DamagingEffects[1].CreditedDamage);
    }

    private static void MissingEvidence()
    {
        using var season = new TestSeason();
        BattleReplay missing = Game(season, """
            |turn|1
            |move|p1a: Squirtle|Fire Spin|p2a: Pidgey
            |-miss|p1a: Squirtle|p2a: Pidgey
            |-damage|p2a: Pidgey|90/100|[from] move: Fire Spin|[partiallytrapped]
            """);
        Check(missing.DamagingEffects.Count == 0 && missing.Damage.Single().Source is null && missing.NeedsManualReview,
            "Residual damage guessed its source from a failed move.");
        BattleReplay unknown = Game(season, """
            |turn|1
            |move|p1a: Squirtle|Fire Spin|p2a: Pidgey
            |-activate|p2a: Pidgey|move: Fire Spin|[of] p1a: NeverSeen
            |-damage|p2a: Pidgey|90/100|[from] move: Fire Spin|[partiallytrapped]
            """);
        Check(unknown.NeedsManualReview && unknown.ReviewIssues.Single().Code == "UnresolvedPersistentMoveSource",
            "An unknown application owner was not flagged.");
        Check(unknown.Damage.Single().Source is null && unknown.DamagingEffects.Single().Move is null,
            "An explicit unknown owner fell back to the current move.");
        Near(10, unknown.Damage[0].UnattributedAmount);
        BattleReplay inferred = Game(season, """
            |turn|1
            |move|p1a: Squirtle|Fire Spin|p2a: Pidgey
            |-activate|p2a: Pidgey|move: Fire Spin
            |-damage|p2a: Pidgey|90/100|[from] move: Fire Spin|[partiallytrapped]
            """);
        Check(!inferred.NeedsManualReview && inferred.Damage.Single().Source!.Species == "Squirtle",
            "An unambiguous current move could not supply the application source.");
    }

    private static void OverlappingEffects()
    {
        using var season = new TestSeason();
        BattleReplay game = Game(season, $"""
            |turn|1
            |move|p1a: Squirtle|Fire Spin|p2a: Pidgey
            {Application("Fire Spin")}
            |move|p1b: Psyduck|Fire Spin|p2b: Sandshrew
            |-activate|p2b: Sandshrew|move: Fire Spin|[of] p1b: Psyduck
            |move|p1b: Psyduck|Curse|p2a: Pidgey
            |-start|p2a: Pidgey|Curse|[of] p1b: Psyduck
            |turn|2
            |-damage|p2a: Pidgey|90/100|[from] move: Fire Spin|[partiallytrapped]
            |-damage|p2a: Pidgey|65/100|[from] Curse
            |-damage|p2b: Sandshrew|90/100|[from] move: Fire Spin|[partiallytrapped]
            |move|p1b: Psyduck|Memento|p2a: Pidgey
            |faint|p1b: Psyduck
            |turn|3
            |-damage|p2a: Pidgey|40/100|[from] Curse
            |-damage|p2a: Pidgey|30/100|[from] move: Fire Spin|[partiallytrapped]
            """);
        Check(!game.NeedsManualReview && game.DamagingEffects.Count == 3, "Overlapping applications were conflated.");
        Near(20, game.DamagingEffects[0].CreditedDamage);
        Near(10, game.DamagingEffects[1].CreditedDamage);
        Near(50, game.DamagingEffects[2].CreditedDamage);
        Check(game.DamagingEffects[1].EndReason == EffectEndReason.Removed &&
            game.DamagingEffects[2].EndReason == EffectEndReason.BattleEnded,
            "A source faint applied the same lifetime rule to binding and Curse.");
    }

    private static void ExplicitOwnership()
    {
        using var season = new TestSeason();
        BattleReplay game = Game(season, $"""
            |turn|1
            |move|p1a: Squirtle|Fire Spin|p2a: Pidgey
            {Application("Fire Spin")}
            |-damage|p2a: Pidgey|90/100|[from] move: Fire Spin|[of] p1b: Psyduck
            |-damage|p2a: Pidgey|80/100|[from] move: Fire Spin|[of] p1a: Squirtle
            """);
        Check(game.Damage[0].Source!.Species == "Psyduck" && game.Damage[0].Credits.Single().Effect is null,
            "An application overrode explicit damage ownership.");
        DamageCredit matching = game.Damage[1].Credits.Single();
        Check(matching.ExplicitSource!.Species == "Squirtle" && ReferenceEquals(matching.Effect, game.DamagingEffects.Single()),
            "A matching explicit owner lost its persistent application link.");
        Check(ReferenceEquals(game.DamagingEffects[0].DamageEvents.Single(), game.Damage[1]), "Explicit damage was copied or double counted.");
        Near(10, game.DamagingEffects[0].CreditedDamage);
    }
}
