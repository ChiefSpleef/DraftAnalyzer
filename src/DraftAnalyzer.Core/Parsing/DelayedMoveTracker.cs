using DraftAnalyzer.Core.Models;

namespace DraftAnalyzer.Core.Parsing;

internal sealed class DelayedMoveTracker(ReplayParticipants participants,
    List<DamagingEffect> effects, List<ReplayReviewIssue> issues)
{
    private readonly List<DelayedMoveResolution> resolutions = new();
    private DelayedMoveResolution? currentResolution;

    public static bool IsDelayed(string name) => name is "Future Sight" or "Doom Desire";
    public void EndAction() => currentResolution = null;

    public void Apply(GameEvent gameEvent, int turn, MoveAction? currentMove)
    {
        if (gameEvent.Arguments.Count < 2)
            return;
        string name = ReplayParticipants.Name(gameEvent.Arguments[1]);
        if (!IsDelayed(name))
            return;
        if (gameEvent.Command == "-start")
        {
            string user = gameEvent.Arguments[0];
            MoveAction? move = currentMove?.Name == name ? currentMove : null;
            string? targetSlot = move?.Event.Arguments.Count > 2
                ? ReplayParticipants.Position(move.Event.Arguments[2]) : null;
            if (targetSlot is not ("p1a" or "p1b" or "p2a" or "p2b"))
                targetSlot = null;
            effects.Add(new DamagingEffect(participants.Game, name, DamagingEffectKind.DelayedMove,
                turn, gameEvent, participants.Find(gameEvent.Before, user), participants.TeamFor(user),
                move, targetSlot?[..2], targetSlot));
        }
        else if (gameEvent.Command == "-end")
        {
            currentResolution = new DelayedMoveResolution(name, turn, gameEvent,
                ReplayParticipants.Position(gameEvent.Arguments[0]));
            resolutions.Add(currentResolution);
        }
    }

    public string? CauseFor(GameEvent gameEvent) => currentResolution is { } resolution &&
        gameEvent.Arguments.Count == 2 &&
        ReplayParticipants.Position(gameEvent.Arguments[0]) == resolution.TargetSlot ? resolution.Name : null;

    public bool Attribute(DamageEvent damage)
    {
        if (CauseFor(damage.Event) is null)
            return false;
        currentResolution!.Damage.Add(damage);
        currentResolution = null;
        return true;
    }

    public void Complete(int finalTurn)
    {
        var applications = effects.Where(effect => effect.Kind == DamagingEffectKind.DelayedMove).ToArray();
        var groups = applications.Where(effect => effect.StartTurn + 2 <= finalTurn)
            .Select(effect => (effect.Name, Turn: effect.StartTurn + 2))
            .Concat(resolutions.Select(resolution => (resolution.Name, resolution.Turn)))
            .Distinct().ToArray();
        foreach (var group in groups)
        {
            DamagingEffect[] users = applications.Where(effect =>
                effect.Name == group.Name && effect.StartTurn + 2 == group.Turn).ToArray();
            DelayedMoveResolution[] hits = resolutions.Where(resolution =>
                resolution.Name == group.Name && resolution.Turn == group.Turn).ToArray();
            Resolve(group.Name, group.Turn, users, hits);
        }
    }

    private void Resolve(string name, int turn, DamagingEffect[] users, DelayedMoveResolution[] hits)
    {
        if (hits.Length == 0 && users.Length == 1)
            return; // A target can be absent, or the battle can end before resolution.

        foreach (DamagingEffect effect in users)
        {
            if (hits.Length > 0)
                effect.End(turn, hits[^1].Event, EffectEndReason.Resolved);
        }
        if (users.Length == 0 || users.Length != hits.Length)
        {
            Flag(users.Length == 0 ? "UnmatchedDelayedMove" : "DelayedMoveCountMismatch",
                $"{name} resolving in turn {turn}: {users.Length} confirmed uses but {hits.Length} resolutions.", users, hits);
            return;
        }
        if (users.Length == 1)
        {
            Assign(hits[0], users);
            return;
        }

        bool allyTargeted = users.Any(effect => effect.AppliedSide == SourceSide(effect));
        if (allyTargeted)
        {
            // Explicit ally targets need a unique slot mapping; the opposing-side
            // assumption would contradict the recorded target selection.
            if (users.All(effect => effect.TargetSlot is not null) &&
                users.Select(effect => effect.TargetSlot).Distinct().Count() == users.Length &&
                hits.Select(hit => hit.TargetSlot).Distinct().Count() == hits.Length &&
                hits.All(hit => users.Any(effect => effect.TargetSlot == hit.TargetSlot)))
            {
                foreach (DelayedMoveResolution hit in hits)
                    Assign(hit, users.Where(effect => effect.TargetSlot == hit.TargetSlot).ToArray());
            }
            else
                Flag("AmbiguousDelayedMoveTarget", $"{name} in turn {turn} includes an ally target without a unique mapping.", users, hits);
            return;
        }

        string[] sides = users.Select(SourceSide).Distinct().ToArray();
        bool countsMatch = new[] { "p1", "p2" }.All(side =>
            hits.Count(hit => hit.TargetSlot.StartsWith(side, StringComparison.Ordinal)) ==
            users.Count(effect => SourceSide(effect) != side));
        if (!countsMatch)
        {
            Flag("DelayedMoveCountMismatch", $"{name} in turn {turn}: resolutions on each side do not match opposing users.", users, hits);
            return;
        }
        foreach (DelayedMoveResolution hit in hits)
        {
            DamagingEffect[] contributors = sides.Length == 1 ? users :
                users.Where(effect => SourceSide(effect) != hit.TargetSlot[..2]).ToArray();
            Assign(hit, contributors);
        }
    }

    private static string SourceSide(DamagingEffect effect) => effect.StartEvent.Arguments[0][..2];

    private static void Assign(DelayedMoveResolution hit, DamagingEffect[] users)
    {
        foreach (DamageEvent damage in hit.Damage)
            DamageCreditAllocator.Assign(damage, users);
    }

    private void Flag(string code, string message, DamagingEffect[] users, DelayedMoveResolution[] hits) =>
        issues.Add(new ReplayReviewIssue(code, message, Array.AsReadOnly(users.Select(effect => effect.StartEvent)
            .Concat(hits.Select(hit => hit.Event)).OrderBy(gameEvent => gameEvent.ReplayLine).ToArray())));
}
