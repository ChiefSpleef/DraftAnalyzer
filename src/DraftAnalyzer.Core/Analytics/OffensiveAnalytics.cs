using DraftAnalyzer.Core.Models;

namespace DraftAnalyzer.Core.Analytics;

public static class OffensiveAnalytics
{
    // HP damage and KOs use all existing opponent credits. Hit/break bonuses use direct attacks only.
    public static IEnumerable<OffensiveContribution> Contributions(IEnumerable<BattleReplay> games)
    {
        ArgumentNullException.ThrowIfNull(games);
        return Enumerate();

        IEnumerable<OffensiveContribution> Enumerate()
        {
            foreach (BattleReplay game in games)
            {
                foreach (DamageContext context in DamageAnalytics.OpponentDamage([game]))
                {
                    DamageEvent damage = context.Damage;
                    bool fullHp = OnField(damage.Event.Before, game, damage.TargetTeam)
                        .Any(active => active.Player == damage.Target && active.Hp == 100);
                    double hitShare = context.IsDirect ? context.Credit.Fraction : 0;
                    yield return new OffensiveContribution(game, damage.Turn, damage.Event,
                        context.Source!, context.SourceTeam!, new OffensiveOutput(Damage: context.Amount,
                            Hits: hitShare, Breaks: fullHp && damage.Amount > 0 ? hitShare : 0));
                }

                foreach (KnockoutContext context in KnockoutAnalytics.OpponentKnockouts([game]))
                {
                    // Faint announcements can follow switches or reactive faints. Use the lethal hit's lineup.
                    DamageEvent damage = context.Faint.Damage!;
                    yield return new OffensiveContribution(game, damage.Turn, damage.Event,
                        context.Source!, context.SourceTeam!, new OffensiveOutput(Knockouts: context.Amount));
                }

                foreach (SubstituteHit hit in game.SubstituteHits.Where(hit => hit.SourceTeam != hit.TargetTeam))
                    yield return new OffensiveContribution(game, hit.Turn, hit.Event, hit.Source, hit.SourceTeam,
                        new OffensiveOutput(SubstituteHits: 1, SubstituteBreaks: hit.BreaksSubstitute ? 1 : 0));
            }
        }
    }

    public static IReadOnlyList<PlayerOffensiveTurn> PlayerTurns(IEnumerable<BattleReplay> games)
    {
        ArgumentNullException.ThrowIfNull(games);
        BattleReplay[] selected = games.ToArray();
        return PlayerTurns(selected, Contributions(selected));
    }

    // Contributions may be filtered before the join; zero-output presence still supplies the denominator.
    public static IReadOnlyList<PlayerOffensiveTurn> PlayerTurns(IEnumerable<BattleReplay> games,
        IEnumerable<OffensiveContribution> contributions)
    {
        ArgumentNullException.ThrowIfNull(games);
        ArgumentNullException.ThrowIfNull(contributions);
        var byTurn = contributions.ToLookup(contribution => (contribution.Game, contribution.Turn));
        var result = new List<PlayerOffensiveTurn>();
        foreach (BattleReplay game in games)
        foreach (TurnSnapshot turn in game.Turns)
        {
            var output = new Dictionary<(Team Team, Player Player), OffensiveOutput>();
            Observe(turn.StartState);
            foreach (GameEvent gameEvent in turn.Events)
            {
                Observe(gameEvent.Before);
                Observe(gameEvent.After);
            }

            foreach (OffensiveContribution contribution in byTurn[(game.Game, turn.Number)])
            foreach (PlayerState active in OnField(contribution.Event.Before, game, contribution.SourceTeam))
            {
                var key = (contribution.SourceTeam, active.Player);
                if (output.ContainsKey(key))
                    output[key] += contribution.Output;
            }

            result.AddRange(output.Select(entry =>
                new PlayerOffensiveTurn(game, turn, entry.Key.Team, entry.Key.Player, entry.Value)));

            void Observe(BattleState state)
            {
                foreach (Team team in new[] { game.Roster1.Team, game.Roster2.Team })
                foreach (PlayerState active in OnField(state, game, team))
                    output.TryAdd((team, active.Player), OffensiveOutput.Zero);
            }
        }
        return result.AsReadOnly();
    }

    public static CalculatedStat<Player> Rating(IEnumerable<PlayerOffensiveTurn> turns)
    {
        ArgumentNullException.ThrowIfNull(turns);
        var totals = turns.GroupBy(turn => turn.Player)
            .ToDictionary(group => group.Key, group => group.Sum(turn => turn.Points) / group.Count());
        return new CalculatedStat<Player>("Offensive rating", "combined output points per on-field turn",
            player => totals.TryGetValue(player, out double value) ? value : null);
    }

    private static IEnumerable<PlayerState> OnField(BattleState state, BattleReplay game, Team team)
    {
        PlayerState? a;
        PlayerState? b;
        if (team == game.Roster1.Team)
            (a, b) = (state.P1a, state.P1b);
        else if (team == game.Roster2.Team)
            (a, b) = (state.P2a, state.P2b);
        else
            yield break;
        if (a is not null)
            yield return a;
        if (b is not null && b.Player != a?.Player)
            yield return b;
    }
}
