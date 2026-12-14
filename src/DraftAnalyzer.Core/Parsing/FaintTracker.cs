using DraftAnalyzer.Core.Models;

namespace DraftAnalyzer.Core.Parsing;

internal static class FaintTracker
{
    private static readonly HashSet<string> Sacrifices = new(StringComparer.OrdinalIgnoreCase)
    {
        "Final Gambit", "Explosion", "Self-Destruct", "Misty Explosion", "Memento", "Healing Wish", "Lunar Dance"
    };

    // Run after damage attribution completes: delayed credits are resolved at battle end.
    public static (IReadOnlyList<FaintEvent> Faints, IReadOnlyList<ReplayReviewIssue> Issues) Track(BattleReplay replay)
    {
        var faints = new List<FaintEvent>();
        var issues = new List<ReplayReviewIssue>();
        var hits = replay.Damage.ToDictionary(damage => damage.Event);
        var moves = replay.Moves.ToDictionary(move => move.Event);
        var pending = new Dictionary<Player, DamageEvent>();
        foreach (var group in new[] { (Turn: 0, Events: replay.SetupEvents) }
            .Concat(replay.Turns.Select(turn => (Turn: turn.Number, Events: turn.Events))))
        {
            pending.Clear();
            MoveAction? action = null;
            foreach (GameEvent gameEvent in group.Events)
            {
                var arguments = gameEvent.Arguments;
                if (hits.TryGetValue(gameEvent, out DamageEvent? hit))
                {
                    var after = ReplayParticipants.Active(gameEvent.After, arguments[0]);
                    var before = ReplayParticipants.Active(gameEvent.Before, arguments[0]);
                    if (after?.Hp == 0 && before?.Hp > 0)
                        pending[hit.Target] = hit;
                    else if (after?.Hp > 0)
                        pending.Remove(hit.Target);
                }
                switch (gameEvent.Command)
                {
                    case "move":
                        action = moves.GetValueOrDefault(gameEvent);
                        break;
                    case "-heal":
                    case "-sethp":
                        Clear(arguments[0], gameEvent);
                        if (gameEvent.Command == "-sethp" && arguments.Count > 3 && !arguments[2].StartsWith('['))
                            Clear(arguments[2], gameEvent);
                        break;
                    case "switch":
                    case "drag":
                    case "replace":
                        Clear(arguments[0], gameEvent);
                        action = null;
                        break;
                    case "cant":
                    case "upkeep":
                    case "-fail":
                        action = null;
                        break;
                    case "faint":
                        var active = ReplayParticipants.Active(gameEvent.Before, arguments[0]);
                        string nickname = arguments[0].Split(':', 2).ElementAtOrDefault(1)?.Trim() ?? "";
                        Player? target = active is not null && active.Nickname == nickname ? active.Player : null;
                        Team team = arguments[0].StartsWith("p1", StringComparison.Ordinal)
                            ? replay.Roster1.Team : replay.Roster2.Team;
                        DamageEvent? lethal = target is not null && active?.Hp == 0
                            ? pending.GetValueOrDefault(target) : null;
                        MoveAction? sacrifice = action is not null && action.User == target &&
                            lethal is null && Sacrifices.Contains(action.Name)
                            ? action : null;
                        var faint = new FaintEvent(replay.Game, group.Turn, gameEvent, target, team, lethal, sacrifice)
                        {
                            Credits = Array.AsReadOnly((lethal?.Credits ?? Array.Empty<DamageCredit>())
                                .Select(credit => new KnockoutCredit(credit.Fraction, credit)).ToArray())
                        };
                        faints.Add(faint);
                        if (target is null)
                            Flag("UnresolvedFaintTarget", "Cannot resolve the active Pokemon in the faint announcement.", faint);
                        else if (faint.UnattributedAmount > 0)
                            Flag("UnattributedKnockout", lethal is null
                                ? "Faint has no confirmed lethal HP-loss event or self-sacrifice."
                                : "Lethal damage has unresolved source credit.", faint);
                        if (target is not null)
                            pending.Remove(target);
                        if (action?.User == target)
                            action = null;
                        break;
                }
            }
        }
        return (faints.AsReadOnly(), issues.AsReadOnly());

        void Clear(string slot, GameEvent gameEvent)
        {
            if (ReplayParticipants.Active(gameEvent.Before, slot) is { } before)
                pending.Remove(before.Player);
            if (ReplayParticipants.Active(gameEvent.After, slot) is { } after)
                pending.Remove(after.Player);
        }

        void Flag(string code, string message, FaintEvent faint)
        {
            var evidence = faint.Damage is null ? new[] { faint.Event } : new[] { faint.Damage.Event, faint.Event };
            issues.Add(new ReplayReviewIssue(code, $"{message} Replay line {faint.Event.ReplayLine}.", Array.AsReadOnly(evidence)));
        }
    }
}
