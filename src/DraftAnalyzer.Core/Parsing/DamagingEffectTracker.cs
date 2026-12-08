using DraftAnalyzer.Core.Models;

namespace DraftAnalyzer.Core.Parsing;

internal sealed class DamagingEffectTracker
{
    private readonly ReplayParticipants participants;
    private readonly List<DamagingEffect> effects = new();
    private readonly List<ReplayReviewIssue> issues = new();
    private readonly Dictionary<(string Name, string Side), List<DamagingEffect>> hazards = new();
    private readonly Dictionary<Player, DamagingEffect> statuses = new();
    private readonly DelayedMoveTracker delayed;
    private readonly PersistentMoveTracker persistentMoves;
    private DamagingEffect? weather;

    public DamagingEffectTracker(ReplayParticipants participants)
    {
        this.participants = participants;
        delayed = new DelayedMoveTracker(participants, effects, issues);
        persistentMoves = new PersistentMoveTracker(participants, effects, issues);
    }

    public IReadOnlyList<DamagingEffect> Effects => effects.AsReadOnly();
    public IReadOnlyList<ReplayReviewIssue> ReviewIssues => issues.AsReadOnly();
    public void EndAction() => delayed.EndAction();
    public string? DelayedCause(GameEvent gameEvent) => delayed.CauseFor(gameEvent);
    public void ReportIssue(ReplayReviewIssue issue) => issues.Add(issue);
    public void LinkExplicitDamage(DamageEvent damage) => persistentMoves.LinkExplicitDamage(damage);

    public void Apply(GameEvent gameEvent, int turn, MoveAction? currentMove)
    {
        participants.Observe(gameEvent);
        delayed.Apply(gameEvent, turn, currentMove);
        persistentMoves.Apply(gameEvent, turn, currentMove);
        var arguments = gameEvent.Arguments;
        switch (gameEvent.Command)
        {
            case "-sidestart":
                string hazard = ReplayParticipants.Name(arguments[1]);
                if (hazard is not ("Spikes" or "Stealth Rock" or "Steelsurge"))
                    break;
                string side = arguments[0][..2];
                if (!hazards.TryGetValue((hazard, side), out var layers))
                    hazards[(hazard, side)] = layers = new List<DamagingEffect>();
                if (layers.Count < (hazard == "Spikes" ? 3 : 1))
                    layers.Add(Create(hazard, DamagingEffectKind.Hazard, gameEvent, turn, currentMove, side));
                break;
            case "-sideend":
                var key = (ReplayParticipants.Name(arguments[1]), arguments[0][..2]);
                if (hazards.Remove(key, out var removed))
                    foreach (DamagingEffect effect in removed)
                        effect.End(turn, gameEvent, EffectEndReason.Removed);
                break;
            case "-swapsideconditions":
                var swapped = hazards.ToArray();
                hazards.Clear();
                foreach (var entry in swapped)
                    hazards[(entry.Key.Name, entry.Key.Side == "p1" ? "p2" : "p1")] = entry.Value;
                break;
            case "-weather" when !arguments.Contains("[upkeep]"):
                weather?.End(turn, gameEvent, arguments[0] == "none" ? EffectEndReason.Removed : EffectEndReason.Replaced);
                weather = arguments[0] == "none" ? null :
                    Create(arguments[0], DamagingEffectKind.Weather, gameEvent, turn, currentMove);
                break;
            case "-status" when arguments.Count > 1 && arguments[1] is "brn" or "psn" or "tox":
                if (participants.Find(gameEvent.After, arguments[0]) is { } target)
                {
                    EndStatus(target, turn, gameEvent, EffectEndReason.Replaced);
                    statuses[target] = Create(arguments[1], DamagingEffectKind.Status,
                        gameEvent, turn, currentMove, arguments[0][..2], target);
                }
                break;
            case "-curestatus":
            case "faint":
                if (participants.Find(gameEvent.Before, arguments[0]) is { } cured)
                    EndStatus(cured, turn, gameEvent, EffectEndReason.Removed);
                break;
            case "-cureteam":
                foreach (Player player in statuses.Keys.Where(player => statuses[player].AppliedSide == arguments[0][..2]).ToArray())
                    EndStatus(player, turn, gameEvent, EffectEndReason.Removed);
                break;
            case "switch":
            case "drag":
            case "replace":
                ObserveStatus(gameEvent, turn);
                break;
        }
    }

    public bool Attribute(DamageEvent damage)
    {
        if (delayed.Attribute(damage))
            return true;
        if (persistentMoves.Attribute(damage))
            return true;
        string side = damage.Event.Arguments[0][..2];
        string? cause = damage.Cause is { } label ? ReplayParticipants.Name(label) : null;
        if (cause is not null && hazards.TryGetValue((cause, side), out var layers))
        {
            DamageCreditAllocator.Assign(damage, layers);
            return true;
        }
        if ((cause is "brn" or "psn" or "tox") && statuses.TryGetValue(damage.Target, out var status) &&
            (cause == status.Name || (cause is "psn" or "tox") && (status.Name is "psn" or "tox")))
        {
            DamageCreditAllocator.Assign(damage, new[] { status });
            return true;
        }
        if (weather is not null && cause == weather.Name)
        {
            DamageCreditAllocator.Assign(damage, new[] { weather });
            return true;
        }
        return false;
    }

    public void Complete(int turn, GameEvent result)
    {
        delayed.Complete(turn);
        foreach (DamagingEffect effect in effects)
            effect.End(turn, result, EffectEndReason.BattleEnded);
    }

    private DamagingEffect Create(string name, DamagingEffectKind kind, GameEvent gameEvent,
        int turn, MoveAction? currentMove, string? side = null, Player? target = null)
    {
        string? from = gameEvent.Arguments.FirstOrDefault(argument => argument.StartsWith("[from] ", StringComparison.Ordinal));
        string? owner = gameEvent.Arguments.FirstOrDefault(argument => argument.StartsWith("[of] ", StringComparison.Ordinal))?[5..];
        bool fromMove = currentMove is not null && (from is null || from.StartsWith("[from] move: ", StringComparison.Ordinal));
        Player? source = owner is not null ? participants.Find(gameEvent.Before, owner) :
            from?.StartsWith("[from] item: ", StringComparison.Ordinal) == true ? target :
            fromMove ? currentMove!.User : null;
        Team? sourceTeam = owner is not null ? participants.TeamFor(owner) :
            source is null ? null : source == target ? participants.TeamFor(gameEvent.Arguments[0]) : currentMove?.Team;
        MoveAction? move = fromMove && source == currentMove!.User ? currentMove : null;
        var effect = new DamagingEffect(participants.Game, name, kind, turn, gameEvent,
            source, sourceTeam, move, side, target: target);
        effects.Add(effect);
        return effect;
    }

    private void ObserveStatus(GameEvent gameEvent, int turn)
    {
        string pokemon = gameEvent.Arguments[0];
        if (participants.Find(gameEvent.After, pokemon) is not { } player)
            return;
        string? status = gameEvent.Arguments[2].Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Skip(1).FirstOrDefault(value => value is "brn" or "psn" or "tox");
        if (statuses.TryGetValue(player, out var existing) &&
            (existing.Name == status || existing.Name == "tox" && status == "psn"))
            return;
        EndStatus(player, turn, gameEvent, EffectEndReason.Removed);
        if (status is not null)
        {
            var effect = new DamagingEffect(participants.Game, status, DamagingEffectKind.Status,
                turn, gameEvent, null, null, null, pokemon[..2], target: player);
            effects.Add(effect);
            statuses[player] = effect;
        }
    }

    private void EndStatus(Player player, int turn, GameEvent gameEvent, EffectEndReason reason)
    {
        if (statuses.Remove(player, out var effect))
            effect.End(turn, gameEvent, reason);
    }
}
