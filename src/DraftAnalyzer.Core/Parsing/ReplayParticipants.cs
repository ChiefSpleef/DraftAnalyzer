using DraftAnalyzer.Core.Models;

namespace DraftAnalyzer.Core.Parsing;

internal sealed class ReplayParticipants(GameRoster roster1, GameRoster roster2)
{
    private readonly Dictionary<(string Side, string Nickname), Player> seen = new();

    public GameKey Game => roster1.Game;
    public Team TeamFor(string pokemon) =>
        pokemon.StartsWith("p1", StringComparison.Ordinal) ? roster1.Team : roster2.Team;

    public void Observe(GameEvent gameEvent)
    {
        foreach (string slot in new[] { "p1a", "p1b", "p2a", "p2b" })
        {
            if (Active(gameEvent.After, slot) is { } active)
                seen[(slot[..2], active.Nickname)] = active.Player;
        }
    }

    public Player? Find(BattleState state, string pokemon)
    {
        if (Active(state, pokemon) is { } active)
            return active.Player;
        int separator = pokemon.IndexOf(':');
        return separator >= 2 ? seen.GetValueOrDefault((pokemon[..2], pokemon[(separator + 1)..].Trim())) : null;
    }

    public static string Position(string pokemon) => pokemon.Split(':', 2)[0];

    public static PlayerState? Active(BattleState state, string pokemon) => Position(pokemon) switch
    {
        "p1a" => state.P1a,
        "p1b" => state.P1b,
        "p2a" => state.P2a,
        "p2b" => state.P2b,
        _ => null
    };

    public static string Name(string label) => label.StartsWith("move: ", StringComparison.Ordinal)
        ? label["move: ".Length..] : label;
}
