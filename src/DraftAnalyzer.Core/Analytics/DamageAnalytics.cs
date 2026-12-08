using DraftAnalyzer.Core.Models;

namespace DraftAnalyzer.Core.Analytics;

public static class DamageAnalytics
{
    // Contributions preserve attribution and rounding, including shared delayed moves.
    // Unknown sources and damage to the source's own team are excluded.
    public static IEnumerable<DamageContext> OpponentDamage(IEnumerable<BattleReplay> games,
        DamageScope scope = DamageScope.All, ConditionTiming timing = ConditionTiming.Dealt)
    {
        ArgumentNullException.ThrowIfNull(games);
        if (!Enum.IsDefined(scope))
            throw new ArgumentOutOfRangeException(nameof(scope));
        if (!Enum.IsDefined(timing))
            throw new ArgumentOutOfRangeException(nameof(timing));
        return Enumerate();

        IEnumerable<DamageContext> Enumerate()
        {
            foreach (BattleReplay game in games)
            foreach (DamageEvent damage in game.Damage)
            foreach (DamageCredit credit in damage.Credits)
            {
                if (credit.Source is null || credit.SourceTeam is null || credit.SourceTeam == damage.TargetTeam)
                    continue;
                var context = new DamageContext(game, damage, credit, timing);
                if (scope == DamageScope.All || context.IsDirect)
                    yield return context;
            }
        }
    }

    public static IReadOnlyList<DamageLeaderboardEntry> RankPlayers(IEnumerable<DamageContext> contributions)
    {
        ArgumentNullException.ThrowIfNull(contributions);
        var totals = contributions
            .Where(context => context.Source is not null && context.SourceTeam is not null &&
                context.SourceTeam != context.Damage.TargetTeam)
            .GroupBy(context => context.Source!)
            .Select(group => new
            {
                Player = group.Key,
                Teams = Array.AsReadOnly(group.Select(context => context.SourceTeam!).Distinct()
                    .OrderBy(team => team.Code, StringComparer.OrdinalIgnoreCase).ToArray()),
                Amount = group.Sum(context => context.Amount)
            })
            .Select(total => new { total.Player, total.Teams, total.Amount, Score = Math.Round(total.Amount, 2) })
            .OrderByDescending(total => total.Score)
            .ThenBy(total => total.Player.Species, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var result = new List<DamageLeaderboardEntry>();
        int rank = 0;
        double? lastScore = null;
        for (int index = 0; index < totals.Length; index++)
        {
            var total = totals[index];
            if (lastScore != total.Score)
                rank = index + 1;
            result.Add(new DamageLeaderboardEntry(rank, total.Player, total.Teams, total.Amount));
            lastScore = total.Score;
        }
        return result.AsReadOnly();
    }
}
