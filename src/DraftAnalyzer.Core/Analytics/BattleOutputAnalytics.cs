using DraftAnalyzer.Core.Models;

namespace DraftAnalyzer.Core.Analytics;

internal static class BattleOutputAnalytics
{
    // HP damage and KOs use all existing opponent credits. Hit/break bonuses use direct attacks only.
    public static IEnumerable<OutputContribution> Contributions(IEnumerable<BattleReplay> games)
    {
        ArgumentNullException.ThrowIfNull(games);
        return Enumerate();

        IEnumerable<OutputContribution> Enumerate()
        {
            foreach (BattleReplay game in games)
            {
                foreach (DamageContext context in DamageAnalytics.OpponentDamage([game]))
                {
                    DamageEvent damage = context.Damage;
                    bool fullHp = OnField(damage.Event.Before, game, damage.TargetTeam)
                        .Any(active => active.Player == damage.Target && active.Hp == 100);
                    double hitShare = context.IsDirect ? context.Credit.Fraction : 0;
                    yield return new OutputContribution(game, damage.Turn, damage.Event,
                        context.Source!, context.SourceTeam!, damage.Target, damage.TargetTeam, new BattleOutput(Damage: context.Amount,
                            Hits: hitShare, Breaks: fullHp && damage.Amount > 0 ? hitShare : 0));
                }

                foreach (KnockoutContext context in KnockoutAnalytics.OpponentKnockouts([game]))
                {
                    // Faint announcements can follow switches or reactive faints. Use the lethal hit's lineup.
                    DamageEvent damage = context.Faint.Damage!;
                    yield return new OutputContribution(game, damage.Turn, damage.Event,
                        context.Source!, context.SourceTeam!, damage.Target, damage.TargetTeam, new BattleOutput(Knockouts: context.Amount));
                }

                foreach (SubstituteHit hit in game.SubstituteHits.Where(hit => hit.SourceTeam != hit.TargetTeam))
                    yield return new OutputContribution(game, hit.Turn, hit.Event, hit.Source, hit.SourceTeam,
                        hit.Target, hit.TargetTeam, new BattleOutput(SubstituteHits: 1, SubstituteBreaks: hit.BreaksSubstitute ? 1 : 0));
            }
        }
    }

    // Contributions may be filtered before the join; zero-output presence still supplies the denominator.
    public static IReadOnlyList<PlayerOutputTurn> PlayerTurns(IEnumerable<BattleReplay> games,
        IEnumerable<OutputContribution> contributions, Func<OutputContribution, Team> scoringTeam)
    {
        ArgumentNullException.ThrowIfNull(games);
        ArgumentNullException.ThrowIfNull(contributions);
        ArgumentNullException.ThrowIfNull(scoringTeam);
        var byTurn = contributions.ToLookup(contribution => (contribution.Game, contribution.Turn));
        var result = new List<PlayerOutputTurn>();
        foreach (BattleReplay game in games)
        foreach (TurnSnapshot turn in game.Turns)
        {
            var output = new Dictionary<(Team Team, Player Player), BattleOutput>();
            Observe(turn.StartState);
            foreach (GameEvent gameEvent in turn.Events)
            {
                Observe(gameEvent.Before);
                Observe(gameEvent.After);
            }

            foreach (OutputContribution contribution in byTurn[(game.Game, turn.Number)])
            {
                Team team = scoringTeam(contribution);
                foreach (PlayerState active in OnField(contribution.Event.Before, game, team))
                {
                    var key = (team, active.Player);
                    if (output.ContainsKey(key))
                        output[key] += contribution.Output;
                }
            }

            result.AddRange(output.Select(entry =>
                new PlayerOutputTurn(game, turn, entry.Key.Team, entry.Key.Player, entry.Value)));

            void Observe(BattleState state)
            {
                foreach (Team team in new[] { game.Roster1.Team, game.Roster2.Team })
                foreach (PlayerState active in OnField(state, game, team))
                    output.TryAdd((team, active.Player), BattleOutput.Zero);
            }
        }
        return result.AsReadOnly();
    }

    public static CalculatedStat<Player> Rating(IEnumerable<PlayerOutputTurn> turns, string name, bool higherIsBetter)
    {
        ArgumentNullException.ThrowIfNull(turns);
        var totals = turns.GroupBy(turn => turn.Player)
            .ToDictionary(group => group.Key, group => group.Sum(turn => turn.Points) / group.Count());
        return new CalculatedStat<Player>(name, "combined output points per on-field turn",
            player => totals.TryGetValue(player, out double value) ? value : null, higherIsBetter);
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
