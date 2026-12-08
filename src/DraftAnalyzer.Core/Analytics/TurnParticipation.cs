using DraftAnalyzer.Core.Models;

namespace DraftAnalyzer.Core.Analytics;

public static class TurnParticipation
{
    public static StatQualifier<Player> MinimumPlayerTurns(IEnumerable<PlayerTurnParticipation> turns, int minimum)
    {
        ArgumentNullException.ThrowIfNull(turns);
        if (minimum < 0)
            throw new ArgumentOutOfRangeException(nameof(minimum));
        var counts = turns.GroupBy(turn => turn.Player)
            .ToDictionary(group => group.Key, group => group.Count());
        return new StatQualifier<Player>($"At least {minimum} active turns",
            player => counts.GetValueOrDefault(player) >= minimum);
    }

    public static IEnumerable<TeamTurnParticipation> TeamTurns(IEnumerable<BattleReplay> games)
    {
        ArgumentNullException.ThrowIfNull(games);
        return Enumerate();

        IEnumerable<TeamTurnParticipation> Enumerate()
        {
            foreach (BattleReplay game in games)
            foreach (TurnSnapshot turn in game.Turns)
            {
                BattleState state = turn.StartState;
                if (state.P1a is not null || state.P1b is not null)
                    yield return new TeamTurnParticipation(game, turn, game.Roster1.Team, "p1", state.P1a, state.P1b);
                if (state.P2a is not null || state.P2b is not null)
                    yield return new TeamTurnParticipation(game, turn, game.Roster2.Team, "p2", state.P2a, state.P2b);
            }
        }
    }

    public static IEnumerable<PlayerTurnParticipation> PlayerTurns(IEnumerable<BattleReplay> games)
    {
        // TeamTurns also validates the selected game collection before deferred enumeration.
        IEnumerable<TeamTurnParticipation> teams = TeamTurns(games);
        return Enumerate();

        IEnumerable<PlayerTurnParticipation> Enumerate()
        {
            foreach (TeamTurnParticipation teamTurn in teams)
            {
                if (teamTurn.SlotA is { } a)
                    yield return new PlayerTurnParticipation(teamTurn, teamTurn.Side + "a", a, teamTurn.SlotB);
                if (teamTurn.SlotB is { } b)
                    yield return new PlayerTurnParticipation(teamTurn, teamTurn.Side + "b", b, teamTurn.SlotA);
            }
        }
    }
}
