using DraftAnalyzer.Core.Models;

internal static class StatusAttributionTests
{
    public static (string Name, Action Run)[] Cases =>
    [
        ("Move secondary confusion retains the original applier", MoveSecondary),
        ("Ability statuses use explicit owners or confirmed activation", AbilitySources),
        ("Ability activation owner tags take precedence over its displayed actor", ActivationOwnership),
        ("Toxic Debris credits the defender rather than the attacking move", ToxicDebris),
        ("Toxic Spikes setters are frozen for each poison application", SharedPoison),
        ("Repeated Toxic Spikes layers by one setter retain full precision", OneSetter),
        ("A move or explicit ability overrides unrelated active Toxic Spikes", StatusPrecedence),
        ("Confusion ends on removal or switching and survives slot swaps", ConfusionLifetime),
        ("Multiple switch-ins and Court Change preserve Toxic Spikes provenance", EntryContext),
        ("Fatigue and item confusion are self-caused without opponent credit", SelfConfusion),
        ("Unknown setters and unobserved applications retain unknown shares", MissingEvidence)
    ];

    private static void Check(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static void Near(double expected, double actual) =>
        Check(Math.Abs(expected - actual) < 1e-9, $"Expected {expected}, got {actual}.");

    private static BattleReplay Game(TestSeason season, string events) => season.Import(events).GetGames(1)[0];
    private static DamagingEffect Status(BattleReplay game) => game.DamagingEffects.Single(effect => effect.Kind == DamagingEffectKind.Status);

    private const string TwoSetters = """
        |move|p1a: Squirtle|Toxic Spikes|p2a: Pidgey
        |-sidestart|p2: TestCoachBeta|move: Toxic Spikes
        |move|p1b: Psyduck|Toxic Spikes|p2a: Pidgey
        |-sidestart|p2: TestCoachBeta|move: Toxic Spikes
        """;

    private static void MoveSecondary()
    {
        using var season = new TestSeason();
        BattleReplay game = Game(season, """
            |turn|1
            |move|p1a: Squirtle|Hurricane|p2a: Pidgey
            |-damage|p2a: Pidgey|80/100
            |-start|p2a: Pidgey|confusion
            |move|p1a: Squirtle|Memento|p2a: Pidgey
            |faint|p1a: Squirtle
            |turn|2
            |move|p1b: Psyduck|Splash|p1b: Psyduck
            |-activate|p2a: Pidgey|confusion
            |-damage|p2a: Pidgey|70/100|[from] confusion
            """);
        DamagingEffect effect = Status(game);
        Check(!game.NeedsManualReview && game.Damage[1].Source!.Species == "Squirtle", "Confusion inherited a later move.");
        Check(effect.Name == "confusion" && effect.EndReason == EffectEndReason.BattleEnded, "The source faint removed confusion.");
        Check(ReferenceEquals(effect.Move, game.Moves[0]) && ReferenceEquals(effect.DamageEvents.Single(), game.Damage[1]),
            "Status application provenance was lost.");
        Near(10, effect.CreditedDamage);
    }

    private static void AbilitySources()
    {
        using var season = new TestSeason();
        foreach (bool explicitOwner in new[] { true, false })
        {
            string activation = explicitOwner ? "" : "|-activate|p2a: Pidgey|ability: Poison Point";
            string owner = explicitOwner ? "|[of] p2a: Pidgey" : "";
            BattleReplay game = Game(season, $"""
                |turn|1
                |move|p1a: Squirtle|Tackle|p2a: Pidgey
                |-damage|p2a: Pidgey|90/100
                {activation}
                |-status|p1a: Squirtle|psn|[from] ability: Poison Point{owner}
                |-start|p1b: Psyduck|confusion|[from] ability: Unfamiliar Confuser|[of] p2b: Sandshrew
                |-damage|p1a: Squirtle|94/100|[from] psn
                |-damage|p1b: Psyduck|90/100|[from] confusion
                """);
            Check(!game.NeedsManualReview && game.Damage[1].Source!.Species == "Pidgey" &&
                game.Damage[2].Source!.Species == "Sandshrew", "Ability ownership was replaced by the attacking user.");
            Check(game.Damage.Skip(1).All(hit => hit.Credits.Single().Move is null), "Ability status gained an unrelated move origin.");
        }
    }

    private static void ToxicDebris()
    {
        using var season = new TestSeason();
        BattleReplay game = Game(season, """
            |turn|1
            |move|p1a: Squirtle|Tackle|p2a: Pidgey
            |-damage|p2a: Pidgey|0 fnt
            |-activate|p2a: Pidgey|ability: Toxic Debris
            |-sidestart|p1: TestCoachAlpha|move: Toxic Spikes
            |faint|p2a: Pidgey
            |turn|2
            |switch|p1a: Eevee|Eevee|100/100
            |-status|p1a: Eevee|psn
            |-damage|p1a: Eevee|94/100|[from] psn
            """);
        DamageEvent hit = game.Damage[1];
        DamagingEffect poison = Status(game);
        DamagingEffect hazard = game.DamagingEffects.Single(effect => effect.Kind == DamagingEffectKind.Hazard);
        Check(!game.NeedsManualReview && hit.Source!.Species == "Pidgey", "Toxic Debris credited the contact attacker.");
        Check(hit.Credits.Single().Effect == poison && poison.Contributors.Single().OriginEffects.Single() == hazard,
            "Poison was not represented as a child status application.");
        Check(hazard.Contributors.Single().SourceEvent!.Command == "-activate" && hazard.Move is null, "Ability activation evidence was lost.");
        Check(ReferenceEquals(hazard.DamageEvents.Single(), hit), "Parent hazard lost its caused damage.");
        Near(6, poison.CreditedDamage);
        Near(6, hazard.CreditedDamage);
    }

    private static void ActivationOwnership()
    {
        using var season = new TestSeason();
        BattleReplay game = Game(season, """
            |turn|1
            |-activate|p2a: Pidgey|ability: Toxic Debris|[of] p2b: Sandshrew
            |-sidestart|p1: TestCoachAlpha|move: Toxic Spikes
            |-activate|p2a: Pidgey|ability: Poison Point|[of] p2b: Sandshrew
            |-status|p1b: Psyduck|psn|[from] ability: Poison Point
            |turn|2
            |switch|p1a: Eevee|Eevee|100/100
            |-status|p1a: Eevee|psn
            |-damage|p1a: Eevee|94/100 psn|[from] psn
            |-damage|p1b: Psyduck|94/100 psn|[from] psn
            """);
        Check(!game.NeedsManualReview && game.Damage.All(hit => hit.Source!.Species == "Sandshrew"),
            "An activation's displayed actor overrode its explicit owner.");
    }

    private static void SharedPoison()
    {
        using var season = new TestSeason();
        BattleReplay game = Game(season, $"""
            |turn|1
            {TwoSetters}
            |turn|2
            |switch|p2a: Pidgey|Pidgey|100/100
            |-status|p2a: Pidgey|tox
            |-damage|p2a: Pidgey|94/100 tox|[from] psn
            |-sideend|p2: TestCoachBeta|move: Toxic Spikes
            |turn|3
            |switch|p1a: Eevee|Eevee|100/100
            |move|p1a: Eevee|Toxic Spikes|p2a: Pidgey
            |-sidestart|p2: TestCoachBeta|move: Toxic Spikes
            |-damage|p2a: Pidgey|84/100 tox|[from] psn
            """);
        DamagingEffect poison = Status(game);
        Check(!game.NeedsManualReview && poison.Contributors.Count == 2 && poison.Source is null,
            "Two setters were not retained in one status application.");
        Check(game.Damage.All(hit => hit.Credits.Count == 2 && hit.Credits.All(credit => credit.Source!.Species != "Eevee")),
            "Later hazards stole an existing poison application.");
        Near(3, game.Damage[0].Credits[0].Amount);
        Near(5, game.Damage[1].Credits[0].Amount);
        foreach (DamagingEffect oldLayer in game.DamagingEffects.Where(effect => effect.Kind == DamagingEffectKind.Hazard).Take(2))
        {
            Check(oldLayer.EndReason == EffectEndReason.Removed && oldLayer.DamageEvents.Count == 2, "Removed hazard history lost later poison ticks.");
            Near(8, oldLayer.CreditedDamage);
        }
        Near(16, poison.CreditedDamage);
        Near(0, game.DamagingEffects[^1].CreditedDamage);
    }

    private static void OneSetter()
    {
        using var season = new TestSeason();
        BattleReplay game = Game(season, """
            |turn|1
            |move|p1a: Squirtle|Toxic Spikes|p2a: Pidgey
            |-sidestart|p2: TestCoachBeta|move: Toxic Spikes
            |move|p1a: Squirtle|Toxic Spikes|p2a: Pidgey
            |-sidestart|p2: TestCoachBeta|move: Toxic Spikes
            |turn|2
            |switch|p2a: Pidgey|Pidgey|100/100
            |-status|p2a: Pidgey|tox
            |-damage|p2a: Pidgey|189/200 tox|[from] psn
            |-damage|p2a: Pidgey|179/200 tox|[from] psn|[of] p1a: Squirtle
            """);
        DamagingEffect poison = Status(game);
        Check(!game.NeedsManualReview && poison.Contributors.Count == 1 && poison.Contributors[0].OriginEffects.Count == 2,
            "Repeated layers by one setter were counted as different setters.");
        Check(game.Damage.All(hit => hit.Credits.Count == 1), "One setter gained duplicate credits.");
        Near(5.5, game.Damage[0].Credits[0].Amount);
        Near(10.5, poison.CreditedDamage);
        foreach (DamagingEffect layer in game.DamagingEffects.Where(effect => effect.Kind == DamagingEffectKind.Hazard))
        {
            Near(5.25, layer.CreditedDamage);
            Check(layer.DamageEvents.Count == 2, "Explicit poison ownership lost its hazard lineage.");
        }
    }

    private static void StatusPrecedence()
    {
        using var season = new TestSeason();
        BattleReplay game = Game(season, """
            |turn|1
            |move|p1a: Squirtle|Toxic Spikes|p2a: Pidgey
            |-sidestart|p2: TestCoachBeta|move: Toxic Spikes
            |move|p1b: Psyduck|Sludge Bomb|p2a: Pidgey
            |-damage|p2a: Pidgey|90/100
            |-status|p2a: Pidgey|psn
            |-damage|p2a: Pidgey|84/100 psn|[from] psn
            |turn|2
            |switch|p2b: Dratini|Dratini|100/100
            |-status|p2b: Dratini|psn|[from] ability: Toxic Chain|[of] p1b: Psyduck
            |-damage|p2b: Dratini|94/100 psn|[from] psn
            """);
        Check(!game.NeedsManualReview && game.Damage.Skip(1).All(hit => hit.Source!.Species == "Psyduck"),
            "An active hazard overrode a move or explicit ability source.");
        Check(game.DamagingEffects.Where(effect => effect.Kind == DamagingEffectKind.Status)
            .All(effect => effect.Contributors.Single().OriginEffects.Count == 0), "Unrelated hazards were attached as parents.");
    }

    private static void ConfusionLifetime()
    {
        using var season = new TestSeason();
        BattleReplay game = Game(season, """
            |turn|1
            |move|p1a: Squirtle|Hurricane|p2a: Pidgey
            |-start|p2a: Pidgey|confusion
            |swap|p2a: Pidgey|1
            |-damage|p2b: Pidgey|90/100|[from] confusion
            |-end|p2b: Pidgey|confusion
            |move|p1b: Psyduck|Hurricane|p2b: Pidgey
            |-start|p2b: Pidgey|confusion
            |-damage|p2b: Pidgey|80/100|[from] confusion
            |switch|p2b: Dratini|Dratini|100/100
            |switch|p2b: Pidgey|Pidgey|80/100
            |turn|2
            |-damage|p2b: Pidgey|70/100|[from] confusion
            """);
        Check(game.Damage[0].Source!.Species == "Squirtle" && game.Damage[1].Source!.Species == "Psyduck",
            "Confusion lost slot-independent identity or reapplication ownership.");
        Check(game.Damage[2].Source is null && game.ReviewIssues.Single().Code == "UnmatchedStatusDamage",
            "Switched-out confusion was resurrected.");
        Check(game.DamagingEffects.All(effect => effect.EndReason == EffectEndReason.Removed), "Confusion did not end on cure/switch.");
    }

    private static void EntryContext()
    {
        using var season = new TestSeason();
        BattleReplay game = Game(season, """
            |turn|1
            |move|p1a: Squirtle|Toxic Spikes|p2a: Pidgey
            |-sidestart|p2: TestCoachBeta|move: Toxic Spikes
            |-swapsideconditions
            |turn|2
            |switch|p1a: Eevee|Eevee|100/100
            |switch|p1b: Pikachu|Pikachu|100/100
            |-activate|p1a: Eevee|move: Sticky Web
            |-unboost|p1a: Eevee|spe|1
            |-status|p1a: Eevee|psn
            |-status|p1b: Pikachu|psn
            |-sideend|p1: TestCoachAlpha|move: Toxic Spikes|[of] p1b: Pikachu
            |-damage|p1a: Eevee|94/100 psn|[from] psn
            |-damage|p1b: Pikachu|94/100 psn|[from] psn
            """);
        Check(!game.NeedsManualReview && game.Damage.All(hit => hit.Source!.Species == "Squirtle" && hit.IsFriendlyFire),
            "Multiple switch-ins or side transfers lost setter ownership.");
        DamagingEffect hazard = game.DamagingEffects.Single(effect => effect.Kind == DamagingEffectKind.Hazard);
        Check(hazard.AppliedSide == "p2" && hazard.EndReason == EffectEndReason.Removed && hazard.DamageEvents.Count == 2,
            "Hazard removal or side transfer rewrote provenance.");
    }

    private static void SelfConfusion()
    {
        using var season = new TestSeason();
        BattleReplay game = Game(season, """
            |turn|1
            |move|p2a: Pidgey|Hurricane|p1a: Squirtle
            |-start|p1a: Squirtle|confusion|[fatigue]
            |-start|p1b: Psyduck|confusion|[from] item: Figy Berry
            |-damage|p1a: Squirtle|90/100|[from] confusion
            |-damage|p1b: Psyduck|90/100|[from] confusion
            """);
        Check(!game.NeedsManualReview && game.Damage.All(hit => hit.IsSelfInflicted), "Self confusion credited an unrelated opponent.");
        Near(0, (from hit in game.Damage from credit in hit.Credits
                 where credit.SourceTeam != hit.TargetTeam select credit.Amount).Sum());
        BattleReplay unknownAbility = Game(season, """
            |turn|1
            |move|p1a: Squirtle|Tackle|p2a: Pidgey
            |-status|p1a: Squirtle|psn|[from] ability: Poison Point
            |-damage|p1a: Squirtle|94/100 psn|[from] psn
            """);
        Check(unknownAbility.NeedsManualReview && unknownAbility.Damage.Single().Source is null,
            "An ownerless ability guessed the contact attacker.");
    }

    private static void MissingEvidence()
    {
        using var season = new TestSeason();
        BattleReplay partial = Game(season, """
            |turn|1
            |-sidestart|p2: TestCoachBeta|move: Toxic Spikes
            |move|p1a: Squirtle|Toxic Spikes|p2a: Pidgey
            |-sidestart|p2: TestCoachBeta|move: Toxic Spikes
            |turn|2
            |switch|p2a: Pidgey|Pidgey|100/100
            |-status|p2a: Pidgey|tox
            |-damage|p2a: Pidgey|90/100 tox|[from] psn
            """);
        Check(partial.NeedsManualReview && partial.Damage.Single().Credits.Count == 2, "Unknown setter share was discarded.");
        Near(5, partial.Damage[0].UnattributedAmount);
        Near(5, partial.Damage[0].Credits.Where(credit => credit.Source is not null).Sum(credit => credit.Amount));
        BattleReplay unobserved = Game(season, """
            |turn|1
            |switch|p2a: Pidgey|Pidgey|90/100 psn
            |-damage|p2a: Pidgey|84/100 psn|[from] psn
            """);
        Check(unobserved.NeedsManualReview && unobserved.ReviewIssues.Single().Code == "UnobservedStatusApplication" &&
            unobserved.Damage.Single().Source is null, "A pre-existing status was assigned a fabricated origin.");
    }
}
