using DraftAnalyzer.Core.Models;

namespace DraftAnalyzer.Core.Parsing;

internal sealed class StatusEffectTracker(ReplayParticipants participants, ToxicSpikesTracker toxicSpikes,
    List<DamagingEffect> effects, List<ReplayReviewIssue> issues)
{
    private readonly Dictionary<Player, DamagingEffect> major = new();
    private readonly Dictionary<Player, DamagingEffect> confusion = new();
    private readonly HashSet<Player> entering = new();
    private GameEvent? abilityActivation;

    public void EndContext()
    {
        entering.Clear();
        abilityActivation = null;
    }

    public void Apply(GameEvent gameEvent, int turn, MoveAction? currentMove)
    {
        GameEvent? precedingAbility = abilityActivation;
        abilityActivation = null;
        var arguments = gameEvent.Arguments;
        if (gameEvent.Command == "-activate" && arguments.Count > 1 && arguments[1].StartsWith("ability: ", StringComparison.Ordinal))
            abilityActivation = gameEvent;
        switch (gameEvent.Command)
        {
            case "switch":
            case "drag":
                if (ReplayParticipants.Active(gameEvent.Before, arguments[0]) is { } outgoing)
                {
                    End(confusion, outgoing.Player, turn, gameEvent, EffectEndReason.Removed);
                    entering.Remove(outgoing.Player);
                }
                ObserveStatus(gameEvent, turn);
                if (participants.Find(gameEvent.After, arguments[0]) is { } incoming)
                    entering.Add(incoming);
                break;
            case "replace":
                ObserveStatus(gameEvent, turn);
                break;
            case "-status" when arguments.Count > 1:
                if (participants.Find(gameEvent.After, arguments[0]) is { } target)
                {
                    End(major, target, turn, gameEvent, EffectEndReason.Replaced);
                    if (arguments[1] is "brn" or "psn" or "tox")
                        major[target] = Create(arguments[1], target, gameEvent, turn, currentMove, precedingAbility);
                    entering.Remove(target);
                }
                break;
            case "-start" when arguments.Count > 1 && ReplayParticipants.Name(arguments[1]) == "confusion":
                if (participants.Find(gameEvent.After, arguments[0]) is { } confused)
                {
                    End(confusion, confused, turn, gameEvent, EffectEndReason.Replaced);
                    confusion[confused] = Create("confusion", confused, gameEvent, turn, currentMove, precedingAbility);
                }
                break;
            case "-end" when arguments.Count > 1 && ReplayParticipants.Name(arguments[1]) == "confusion":
                if (participants.Find(gameEvent.Before, arguments[0]) is { } recovered)
                    End(confusion, recovered, turn, gameEvent, EffectEndReason.Removed);
                break;
            case "-curestatus":
                if (participants.Find(gameEvent.Before, arguments[0]) is { } cured)
                    End(major, cured, turn, gameEvent, EffectEndReason.Removed);
                break;
            case "faint":
                if (participants.Find(gameEvent.Before, arguments[0]) is { } fainted)
                {
                    End(major, fainted, turn, gameEvent, EffectEndReason.Removed);
                    End(confusion, fainted, turn, gameEvent, EffectEndReason.Removed);
                    entering.Remove(fainted);
                }
                break;
            case "-cureteam":
                foreach (Player player in major.Keys.Where(player => major[player].AppliedSide == arguments[0][..2]).ToArray())
                    End(major, player, turn, gameEvent, EffectEndReason.Removed);
                break;
        }
    }

    public bool Attribute(DamageEvent damage)
    {
        string? name = damage.Cause;
        if (name is not ("brn" or "psn" or "tox" or "confusion"))
            return false;
        DamagingEffect? effect = Find(damage);
        if (effect is not null)
            DamageCreditAllocator.Assign(damage, new[] { effect });
        else
            Flag("UnmatchedStatusDamage", $"{name} damage has no matching status application.", damage.Event);
        return true;
    }

    public void LinkExplicitDamage(DamageEvent damage)
    {
        DamagingEffect? effect = Find(damage);
        if (effect is not null && damage.Source is not null && damage.Source == effect.Source)
        {
            damage.Credits = Array.AsReadOnly(damage.Credits.Select(credit =>
                credit with { Move = effect.Move, Effect = effect, Contributor = effect.Contributors[0] }).ToArray());
            effect.AddDamage(damage);
            foreach (DamagingEffect origin in effect.Contributors[0].OriginEffects)
                origin.AddDamage(damage);
        }
    }

    private DamagingEffect? Find(DamageEvent damage)
    {
        if (damage.Cause == "confusion")
            return confusion.GetValueOrDefault(damage.Target);
        if (major.TryGetValue(damage.Target, out var status) &&
            (status.Name == damage.Cause || (status.Name is "psn" or "tox") && (damage.Cause is "psn" or "tox")))
            return status;
        return null;
    }

    private DamagingEffect Create(string name, Player target, GameEvent gameEvent, int turn,
        MoveAction? currentMove, GameEvent? precedingAbility)
    {
        IReadOnlyList<EffectContributor> contributors = Resolve(name, target, gameEvent, currentMove, precedingAbility);
        if (contributors.Any(contributor => contributor.Source is null || contributor.SourceTeam is null))
            Flag("UnresolvedStatusSource", $"Cannot fully resolve the source of {name} on {target.Species}.", gameEvent);
        MoveAction? move = contributors.Count == 1 ? contributors[0].Move : null;
        var effect = new DamagingEffect(participants.Game, name, DamagingEffectKind.Status,
            turn, gameEvent, null, null, move, gameEvent.Arguments[0][..2], target: target, contributors: contributors);
        effects.Add(effect);
        return effect;
    }

    private IReadOnlyList<EffectContributor> Resolve(string name, Player target, GameEvent gameEvent,
        MoveAction? currentMove, GameEvent? precedingAbility)
    {
        var arguments = gameEvent.Arguments;
        string? ownerTag = arguments.FirstOrDefault(argument => argument == "[of]" || argument.StartsWith("[of] ", StringComparison.Ordinal));
        string? from = arguments.FirstOrDefault(argument => argument.StartsWith("[from] ", StringComparison.Ordinal))?[7..];
        if (ownerTag is not null)
        {
            string owner = ownerTag[4..].Trim();
            Player? source = participants.Find(gameEvent.Before, owner);
            MoveAction? move = currentMove is not null && currentMove.User == source && (from is null || from == "move: " + currentMove.Name)
                ? currentMove : null;
            return One(source, participants.FindTeam(owner), move, move?.Event ?? gameEvent);
        }
        if ((name == "confusion" && arguments.Contains("[fatigue]")) || from?.StartsWith("item: ", StringComparison.Ordinal) == true)
            return One(target, participants.FindTeam(arguments[0]), null, gameEvent);

        if ((name is "psn" or "tox") &&
            (from == "move: Toxic Spikes" || from is null && currentMove is null && entering.Contains(target)))
        {
            IReadOnlyList<EffectContributor> setters = toxicSpikes.FreezeContributors(arguments[0][..2]);
            if (setters.Count > 0)
                return setters;
        }
        if (from?.StartsWith("ability: ", StringComparison.Ordinal) == true)
        {
            if (precedingAbility is not null && precedingAbility.Arguments[1] == from)
            {
                string owner = precedingAbility.Arguments.FirstOrDefault(argument =>
                    argument == "[of]" || argument.StartsWith("[of] ", StringComparison.Ordinal))?[4..].Trim()
                    ?? precedingAbility.Arguments[0];
                return One(participants.Find(precedingAbility.Before, owner), participants.FindTeam(owner), null, precedingAbility);
            }
            return One(null, null, null, gameEvent);
        }
        if (currentMove is not null && (from is null || from == "move: " + currentMove.Name))
            return One(currentMove.User, currentMove.Team, currentMove, currentMove.Event);
        return One(null, null, null, gameEvent);
    }

    private void ObserveStatus(GameEvent gameEvent, int turn)
    {
        string pokemon = gameEvent.Arguments[0];
        if (participants.Find(gameEvent.After, pokemon) is not { } player)
            return;
        string? status = gameEvent.Arguments[2].Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Skip(1).FirstOrDefault(value => value is "brn" or "psn" or "tox");
        if (major.TryGetValue(player, out var existing) &&
            (existing.Name == status || (existing.Name is "psn" or "tox") && (status is "psn" or "tox")))
            return;
        End(major, player, turn, gameEvent, EffectEndReason.Removed);
        if (status is not null)
        {
            var effect = new DamagingEffect(participants.Game, status, DamagingEffectKind.Status,
                turn, gameEvent, null, null, null, pokemon[..2], target: player);
            effects.Add(effect);
            major[player] = effect;
            Flag("UnobservedStatusApplication", $"{status} was first observed on entry; its application source is unknown.", gameEvent);
        }
    }

    private static IReadOnlyList<EffectContributor> One(Player? source, Team? team, MoveAction? move, GameEvent gameEvent) =>
        Array.AsReadOnly(new[] { new EffectContributor(source, team, move, gameEvent) });

    private static void End(Dictionary<Player, DamagingEffect> active, Player player,
        int turn, GameEvent gameEvent, EffectEndReason reason)
    {
        if (active.Remove(player, out var effect))
            effect.End(turn, gameEvent, reason);
    }

    private void Flag(string code, string message, GameEvent gameEvent) => issues.Add(new ReplayReviewIssue(code,
        $"{message} Replay line {gameEvent.ReplayLine}.", Array.AsReadOnly(new[] { gameEvent })));
}
