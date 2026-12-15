using DraftAnalyzer.Core.Models;

namespace DraftAnalyzer.Core.Parsing;

internal sealed class DamageTracker
{
    private readonly ReplayParticipants participants;
    private readonly DamagingEffectTracker effects;
    private readonly List<MoveAction> moves = new();
    private readonly List<DamageEvent> damage = new();
    private readonly List<SubstituteHit> substituteHits = new();
    private MoveAction? currentMove;

    public DamageTracker(GameRoster roster1, GameRoster roster2)
    {
        participants = new ReplayParticipants(roster1, roster2);
        effects = new DamagingEffectTracker(participants);
    }

    public IReadOnlyList<MoveAction> Moves => moves.AsReadOnly();
    public IReadOnlyList<DamageEvent> Damage => damage.AsReadOnly();
    public IReadOnlyList<SubstituteHit> SubstituteHits => substituteHits.AsReadOnly();
    public IReadOnlyList<DamagingEffect> Effects => effects.Effects;
    public IReadOnlyList<ReplayReviewIssue> ReviewIssues => effects.ReviewIssues;

    public void EndMove(bool preserveSwitchIns = false)
    {
        currentMove = null;
        effects.EndAction();
        if (!preserveSwitchIns)
            effects.EndStatusContext();
    }

    public void Apply(GameEvent gameEvent, int turn)
    {
        effects.Apply(gameEvent, turn, currentMove);
        switch (gameEvent.Command)
        {
            case "move":
                EndMove();
                if (gameEvent.Arguments.Count < 2)
                    throw Error(gameEvent, "Missing move user or name.");
                string user = gameEvent.Arguments[0];
                if (ReplayParticipants.Active(gameEvent.Before, user) is { } active)
                {
                    currentMove = new MoveAction(participants.Game, turn, gameEvent,
                        active.Player, participants.TeamFor(user), gameEvent.Arguments[1]);
                    moves.Add(currentMove);
                }
                break;
            case "-damage":
                TrackDamage(gameEvent, turn);
                break;
            case "-activate" when gameEvent.Arguments.Count > 2 &&
                ReplayParticipants.Name(gameEvent.Arguments[1]) == "Substitute" &&
                gameEvent.Arguments.Skip(2).Contains("[damage]"):
                TrackSubstituteHit(gameEvent, turn, breaksSubstitute: false);
                break;
            case "-end" when gameEvent.Arguments.Count > 1 &&
                ReplayParticipants.Name(gameEvent.Arguments[1]) == "Substitute" &&
                !gameEvent.Arguments.Contains("[silent]"):
                TrackSubstituteHit(gameEvent, turn, breaksSubstitute: true);
                break;
            case "-end" when gameEvent.Arguments.Count > 1 &&
                DelayedMoveTracker.IsDelayed(ReplayParticipants.Name(gameEvent.Arguments[1])):
                currentMove = null;
                break;
            case "switch":
            case "drag":
            case "replace":
                EndMove(preserveSwitchIns: true);
                break;
            case "cant":
            case "upkeep":
                EndMove();
                break;
            case "win":
            case "tie":
                EndMove();
                effects.Complete(turn, gameEvent);
                break;
        }
    }

    private void TrackSubstituteHit(GameEvent gameEvent, int turn, bool breaksSubstitute)
    {
        if (currentMove is not null &&
            ReplayParticipants.Active(gameEvent.Before, gameEvent.Arguments[0]) is { } target)
            substituteHits.Add(new SubstituteHit(participants.Game, turn, gameEvent, currentMove,
                target.Player, participants.TeamFor(gameEvent.Arguments[0]), breaksSubstitute));
    }

    private void TrackDamage(GameEvent gameEvent, int turn)
    {
        string target = gameEvent.Arguments[0];
        if (ReplayParticipants.Active(gameEvent.Before, target) is not { } before ||
            ReplayParticipants.Active(gameEvent.After, target) is not { } after)
            return; // Benched HP is not part of the current battle-state model.

        double amount = before.Hp - after.Hp;
        if (amount < 0)
            throw Error(gameEvent, "A damage announcement increased the target's HP.");

        string? cause = gameEvent.Arguments.Skip(2)
            .FirstOrDefault(argument => argument.StartsWith("[from] ", StringComparison.Ordinal))
            ?["[from] ".Length..] ?? effects.DelayedCause(gameEvent);
        MoveAction? move = gameEvent.Arguments.Count == 2 && cause is null ? currentMove : null;
        var hit = new DamageEvent(participants.Game, turn, gameEvent,
            before.Player, participants.TeamFor(target), amount, move, cause);
        string? ownerTag = gameEvent.Arguments.FirstOrDefault(argument =>
            argument == "[of]" || argument.StartsWith("[of] ", StringComparison.Ordinal));
        if (ownerTag is not null)
        {
            string owner = ownerTag["[of]".Length..].Trim();
            Player? source = participants.Find(gameEvent.Before, owner);
            Team? sourceTeam = participants.FindTeam(owner);
            hit.Credits = Array.AsReadOnly(new[]
            {
                new DamageCredit(amount, ExplicitSource: source, ExplicitSourceTeam: sourceTeam)
            });
            effects.LinkExplicitDamage(hit);
            effects.EndAction();
            if (source is null || sourceTeam is null)
                effects.ReportIssue(new ReplayReviewIssue("UnresolvedDamageOwner",
                    $"Cannot uniquely resolve damage owner '{owner}' at replay line {gameEvent.ReplayLine}.",
                    Array.AsReadOnly(new[] { gameEvent })));
        }
        else if (!effects.Attribute(hit) && move is not null)
            hit.Credits = Array.AsReadOnly(new[] { new DamageCredit(amount, move) });
        damage.Add(hit);
    }

    private static FormatException Error(GameEvent gameEvent, string message) =>
        new($"Replay line {gameEvent.ReplayLine}. {message}");
}
