using DraftAnalyzer.Core.Models;

namespace DraftAnalyzer.Core.Parsing;

internal sealed class ReplayParticipants(GameRoster roster1, GameRoster roster2)
{
    private readonly Dictionary<(string Side, string Nickname), HashSet<Player>> seen = new();

    public GameKey Game => roster1.Game;
    public Team TeamFor(string pokemon) =>
        pokemon.StartsWith("p1", StringComparison.Ordinal) ? roster1.Team : roster2.Team;

    public Team? FindTeam(string pokemon) => Position(pokemon) switch
    {
        "p1" or "p1a" or "p1b" => roster1.Team,
        "p2" or "p2a" or "p2b" => roster2.Team,
        _ => null
    };

    public void Observe(GameEvent gameEvent)
    {
        foreach (string slot in new[] { "p1a", "p1b", "p2a", "p2b" })
        {
            if (Active(gameEvent.After, slot) is { } active)
            {
                var key = (slot[..2], active.Nickname);
                if (!seen.TryGetValue(key, out var players))
                    seen[key] = players = new HashSet<Player>();
                players.Add(active.Player);
            }
        }
    }

    public Player? Find(BattleState state, string pokemon)
    {
        int separator = pokemon.IndexOf(':');
        if (separator < 2 || FindTeam(pokemon) is null)
            return null;
        string nickname = pokemon[(separator + 1)..].Trim();
        if (Active(state, pokemon) is { } active && active.Nickname == nickname)
            return active.Player;
        return seen.TryGetValue((pokemon[..2], nickname), out var players) && players.Count == 1
            ? players.Single() : null;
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
