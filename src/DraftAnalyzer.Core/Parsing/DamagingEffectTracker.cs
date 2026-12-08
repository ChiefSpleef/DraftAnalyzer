using DraftAnalyzer.Core.Models;

namespace DraftAnalyzer.Core.Parsing;

internal sealed class DamagingEffectTracker
{
    private readonly ReplayParticipants participants;
    private readonly List<DamagingEffect> effects = new();
    private readonly List<ReplayReviewIssue> issues = new();
    private readonly Dictionary<(string Name, string Side), List<DamagingEffect>> hazards = new();
    private readonly ToxicSpikesTracker toxicSpikes;
    private readonly StatusEffectTracker statuses;
    private readonly DelayedMoveTracker delayed;
    private readonly PersistentMoveTracker persistentMoves;
    private DamagingEffect? weather;

    public DamagingEffectTracker(ReplayParticipants participants)
    {
        this.participants = participants;
        delayed = new DelayedMoveTracker(participants, effects, issues);
        persistentMoves = new PersistentMoveTracker(participants, effects, issues);
        toxicSpikes = new ToxicSpikesTracker(participants, effects, issues);
        statuses = new StatusEffectTracker(participants, toxicSpikes, effects, issues);
    }

    public IReadOnlyList<DamagingEffect> Effects => effects.AsReadOnly();
    public IReadOnlyList<ReplayReviewIssue> ReviewIssues => issues.AsReadOnly();
    public void EndAction() => delayed.EndAction();
    public string? DelayedCause(GameEvent gameEvent) => delayed.CauseFor(gameEvent);
    public void ReportIssue(ReplayReviewIssue issue) => issues.Add(issue);
    public void LinkExplicitDamage(DamageEvent damage)
    {
        persistentMoves.LinkExplicitDamage(damage);
        statuses.LinkExplicitDamage(damage);
    }

    public void EndStatusContext()
    {
        toxicSpikes.EndContext();
        statuses.EndContext();
    }

    public void Apply(GameEvent gameEvent, int turn, MoveAction? currentMove)
    {
        participants.Observe(gameEvent);
        delayed.Apply(gameEvent, turn, currentMove);
        persistentMoves.Apply(gameEvent, turn, currentMove);
        toxicSpikes.Apply(gameEvent, turn, currentMove);
        statuses.Apply(gameEvent, turn, currentMove);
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
        }
    }

    public bool Attribute(DamageEvent damage)
    {
        if (delayed.Attribute(damage))
            return true;
        if (persistentMoves.Attribute(damage))
            return true;
        if (statuses.Attribute(damage))
            return true;
        string side = damage.Event.Arguments[0][..2];
        string? cause = damage.Cause is { } label ? ReplayParticipants.Name(label) : null;
        if (cause is not null && hazards.TryGetValue((cause, side), out var layers))
        {
            DamageCreditAllocator.Assign(damage, layers);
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

}
