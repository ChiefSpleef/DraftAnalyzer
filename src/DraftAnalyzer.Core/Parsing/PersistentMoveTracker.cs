using DraftAnalyzer.Core.Models;

namespace DraftAnalyzer.Core.Parsing;

internal sealed class PersistentMoveTracker(ReplayParticipants participants,
    List<DamagingEffect> effects, List<ReplayReviewIssue> issues)
{
    private readonly Dictionary<Player, DamagingEffect> bindings = new();
    private readonly Dictionary<Player, DamagingEffect> curses = new();

    private static bool IsBinding(string name) => name is "Fire Spin" or "Magma Storm";

    public void Apply(GameEvent gameEvent, int turn, MoveAction? currentMove)
    {
        var arguments = gameEvent.Arguments;
        if (gameEvent.Command is "switch" or "drag" or "faint")
        {
            // Switch arguments name the incoming Pokémon; the outgoing identity
            // comes from the before snapshot. Position swaps do not remove effects.
            if (ReplayParticipants.Active(gameEvent.Before, arguments[0]) is { } leaving)
                RemoveForLeaving(leaving.Player, turn, gameEvent);
            return;
        }
        if (arguments.Count < 2)
            return;

        string name = ReplayParticipants.Name(arguments[1]);
        if (gameEvent.Command == "-end")
        {
            if (participants.Find(gameEvent.Before, arguments[0]) is not { } target)
                return;
            if (name == "Curse")
                End(curses, target, turn, gameEvent, EffectEndReason.Removed);
            else if (bindings.TryGetValue(target, out var binding) &&
                (name == binding.Name || name == "partiallytrapped"))
                End(bindings, target, turn, gameEvent, EffectEndReason.Removed);
            return;
        }

        bool bindingApplied = IsBinding(name) && gameEvent.Command is "-activate" or "-start";
        bool curseApplied = name == "Curse" && gameEvent.Command == "-start";
        if (!bindingApplied && !curseApplied)
            return;
        if (participants.Find(gameEvent.After, arguments[0]) is not { } affected)
        {
            Flag("UnresolvedPersistentMoveTarget", $"Cannot resolve the target of {name}.", gameEvent);
            return;
        }

        string? ownerTag = arguments.FirstOrDefault(argument =>
            argument == "[of]" || argument.StartsWith("[of] ", StringComparison.Ordinal));
        string? owner = ownerTag?["[of]".Length..].Trim();
        MoveAction? move = currentMove?.Name == name ? currentMove : null;
        Player? source = owner is not null ? participants.Find(gameEvent.Before, owner) : move?.User;
        Team? sourceTeam = owner is not null ? participants.FindTeam(owner) : move?.Team;
        if (source != move?.User)
            move = null;

        var active = bindingApplied ? bindings : curses;
        End(active, affected, turn, gameEvent, EffectEndReason.Replaced);
        var effect = new DamagingEffect(participants.Game, name, DamagingEffectKind.PersistentMove,
            turn, gameEvent, source, sourceTeam, move, arguments[0][..2], target: affected);
        effects.Add(effect);
        active[affected] = effect;
        if (source is null || sourceTeam is null)
            Flag("UnresolvedPersistentMoveSource", $"Cannot uniquely resolve the source of {name}.", gameEvent);
    }

    public bool Attribute(DamageEvent damage)
    {
        string? name = damage.Cause is { } label ? ReplayParticipants.Name(label) : null;
        if (name is null || !IsBinding(name) && name != "Curse")
            return false;
        var active = name == "Curse" ? curses : bindings;
        if (active.TryGetValue(damage.Target, out var effect) && effect.Name == name)
            DamageCreditAllocator.Assign(damage, new[] { effect });
        else
            Flag("UnmatchedPersistentMoveDamage",
                $"{name} damage has no matching active application for {damage.Target.Species}.", damage.Event);
        return true;
    }

    public void LinkExplicitDamage(DamageEvent damage)
    {
        string? name = damage.Cause is { } label ? ReplayParticipants.Name(label) : null;
        if (name is null || !IsBinding(name) && name != "Curse")
            return;
        var active = name == "Curse" ? curses : bindings;
        if (active.TryGetValue(damage.Target, out var effect) && effect.Name == name &&
            damage.Source is not null && damage.Source == effect.Source)
        {
            damage.Credits = Array.AsReadOnly(damage.Credits.Select(credit =>
                credit with { Move = effect.Move, Effect = effect }).ToArray());
            effect.AddDamage(damage);
        }
    }

    private void RemoveForLeaving(Player player, int turn, GameEvent gameEvent)
    {
        End(bindings, player, turn, gameEvent, EffectEndReason.Removed);
        End(curses, player, turn, gameEvent, EffectEndReason.Removed);
        foreach (Player target in bindings.Where(entry => entry.Value.Source == player)
            .Select(entry => entry.Key).ToArray())
            End(bindings, target, turn, gameEvent, EffectEndReason.Removed);
    }

    private static void End(Dictionary<Player, DamagingEffect> active, Player target,
        int turn, GameEvent gameEvent, EffectEndReason reason)
    {
        if (active.Remove(target, out var effect))
            effect.End(turn, gameEvent, reason);
    }

    private void Flag(string code, string message, GameEvent gameEvent) =>
        issues.Add(new ReplayReviewIssue(code, $"{message} Replay line {gameEvent.ReplayLine}.",
            Array.AsReadOnly(new[] { gameEvent })));
}
