using DraftAnalyzer.Core.Models;

namespace DraftAnalyzer.Core.Parsing;

internal sealed class DamageTracker(GameRoster roster1, GameRoster roster2)
{
    private readonly List<MoveAction> moves = new();
    private readonly List<DamageEvent> damage = new();
    private MoveAction? currentMove;

    public IReadOnlyList<MoveAction> Moves => moves.AsReadOnly();
    public IReadOnlyList<DamageEvent> Damage => damage.AsReadOnly();

    public void EndMove() => currentMove = null;

    public void Apply(GameEvent gameEvent, int turn)
    {
        switch (gameEvent.Command)
        {
            case "move":
                EndMove();
                if (gameEvent.Arguments.Count < 2)
                    throw Error(gameEvent, "Missing move user or name.");
                string user = gameEvent.Arguments[0];
                if (Active(gameEvent.Before, user) is { } active)
                {
                    currentMove = new MoveAction(roster1.Game, turn, gameEvent,
                        active.Player, TeamFor(user), gameEvent.Arguments[1]);
                    moves.Add(currentMove);
                }
                break;
            case "-damage":
                TrackDamage(gameEvent, turn);
                break;
            case "-end" when gameEvent.Arguments.Count > 1 &&
                gameEvent.Arguments[1] is "move: Future Sight" or "move: Doom Desire":
                // Delayed attacks resolve independently of the most recent move.
                EndMove();
                break;
            case "switch":
            case "drag":
            case "replace":
            case "cant":
            case "upkeep":
            case "win":
            case "tie":
                EndMove();
                break;
        }
    }

    private void TrackDamage(GameEvent gameEvent, int turn)
    {
        string target = gameEvent.Arguments[0];
        if (Active(gameEvent.Before, target) is not { } before ||
            Active(gameEvent.After, target) is not { } after)
            return; // Benched HP is not part of the current battle-state model.

        double amount = before.Hp - after.Hp;
        if (amount < 0)
            throw Error(gameEvent, "A damage announcement increased the target's HP.");

        string? cause = gameEvent.Arguments.Skip(2)
            .FirstOrDefault(argument => argument.StartsWith("[from] ", StringComparison.Ordinal))
            ?["[from] ".Length..];
        // Only untagged damage belongs to the current attack. Tagged damage can be
        // recoil, an item, a status, or a delayed effect, even during that attack.
        MoveAction? move = gameEvent.Arguments.Count == 2 ? currentMove : null;
        damage.Add(new DamageEvent(roster1.Game, turn, gameEvent,
            before.Player, TeamFor(target), amount, move, cause));
    }

    private Team TeamFor(string pokemon) =>
        pokemon.StartsWith("p1", StringComparison.Ordinal) ? roster1.Team : roster2.Team;

    private static PlayerState? Active(BattleState state, string pokemon) =>
        pokemon.Split(':', 2)[0] switch
        {
            "p1a" => state.P1a,
            "p1b" => state.P1b,
            "p2a" => state.P2a,
            "p2b" => state.P2b,
            _ => null
        };

    private static FormatException Error(GameEvent gameEvent, string message) =>
        new($"Replay line {gameEvent.ReplayLine}. {message}");
}
