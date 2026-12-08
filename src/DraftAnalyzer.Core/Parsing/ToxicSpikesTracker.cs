using DraftAnalyzer.Core.Models;

namespace DraftAnalyzer.Core.Parsing;

internal sealed class ToxicSpikesTracker(ReplayParticipants participants,
    List<DamagingEffect> effects, List<ReplayReviewIssue> issues)
{
    private readonly Dictionary<string, List<DamagingEffect>> active = new();
    private GameEvent? abilityActivation;

    public void EndContext() => abilityActivation = null;

    public void Apply(GameEvent gameEvent, int turn, MoveAction? currentMove)
    {
        GameEvent? precedingActivation = abilityActivation;
        abilityActivation = null;
        var arguments = gameEvent.Arguments;
        if (gameEvent.Command == "-activate" && arguments.Count > 1 && arguments[1] == "ability: Toxic Debris")
        {
            abilityActivation = gameEvent;
            return;
        }
        if (gameEvent.Command == "-swapsideconditions")
        {
            var previous = active.ToArray();
            active.Clear();
            foreach (var entry in previous)
                active[entry.Key == "p1" ? "p2" : "p1"] = entry.Value;
            return;
        }
        if (arguments.Count < 2 || ReplayParticipants.Name(arguments[1]) != "Toxic Spikes")
            return;
        string side = arguments[0][..2];
        if (gameEvent.Command == "-sideend")
        {
            if (active.Remove(side, out var removed))
                foreach (DamagingEffect removedLayer in removed)
                    removedLayer.End(turn, gameEvent, EffectEndReason.Removed);
            return;
        }
        if (gameEvent.Command != "-sidestart")
            return;
        if (!active.TryGetValue(side, out var layers))
            active[side] = layers = new List<DamagingEffect>();
        if (layers.Count == 2)
            return;

        string? ownerTag = arguments.FirstOrDefault(argument =>
            argument == "[of]" || argument.StartsWith("[of] ", StringComparison.Ordinal));
        string? owner = ownerTag?["[of]".Length..].Trim();
        Player? source;
        Team? sourceTeam;
        MoveAction? move = null;
        GameEvent sourceEvent = gameEvent;
        if (owner is not null)
        {
            source = participants.Find(gameEvent.Before, owner);
            sourceTeam = participants.FindTeam(owner);
            if (currentMove?.Name == "Toxic Spikes" && currentMove.User == source)
                move = currentMove;
        }
        else if (precedingActivation is not null)
        {
            string user = precedingActivation.Arguments.FirstOrDefault(argument =>
                argument == "[of]" || argument.StartsWith("[of] ", StringComparison.Ordinal))?[4..].Trim()
                ?? precedingActivation.Arguments[0];
            source = participants.Find(precedingActivation.Before, user);
            sourceTeam = participants.FindTeam(user);
            sourceEvent = precedingActivation;
        }
        else if (currentMove?.Name == "Toxic Spikes")
        {
            source = currentMove.User;
            sourceTeam = currentMove.Team;
            move = currentMove;
            sourceEvent = currentMove.Event;
        }
        else
        {
            source = null;
            sourceTeam = null;
        }
        var effect = new DamagingEffect(participants.Game, "Toxic Spikes", DamagingEffectKind.Hazard,
            turn, gameEvent, source, sourceTeam, move, side, contributors: Array.AsReadOnly(new[]
            {
                new EffectContributor(source, sourceTeam, move, sourceEvent)
            }));
        effects.Add(effect);
        layers.Add(effect);
        if (source is null || sourceTeam is null)
            issues.Add(new ReplayReviewIssue("UnresolvedToxicSpikesSource",
                $"Cannot uniquely resolve the Toxic Spikes setter at replay line {gameEvent.ReplayLine}.",
                Array.AsReadOnly(new[] { gameEvent })));
    }

    public IReadOnlyList<EffectContributor> FreezeContributors(string side)
    {
        if (!active.TryGetValue(side, out var layers))
            return Array.Empty<EffectContributor>();
        // Equal shares are per distinct setter, rather than per layer. Unknown
        // layers remain separate contributors instead of donating their shares.
        return Array.AsReadOnly(layers.GroupBy(layer => (object?)layer.Source ?? layer).Select(group =>
        {
            DamagingEffect[] origins = group.ToArray();
            MoveAction?[] moves = origins.Select(effect => effect.Move).Distinct().ToArray();
            return new EffectContributor(origins[0].Source, origins[0].SourceTeam,
                moves.Length == 1 ? moves[0] : null,
                origins.Length == 1 ? origins[0].Contributors[0].SourceEvent : null)
            {
                OriginEffects = Array.AsReadOnly(origins)
            };
        }).ToArray());
    }
}
