using DraftAnalyzer.Core.Models;

namespace DraftAnalyzer.Core.Analytics;

public static class KnockoutAnalytics
{
    public static IEnumerable<KnockoutContext> OpponentKnockouts(IEnumerable<BattleReplay> games,
        DamageScope scope = DamageScope.All, ConditionTiming timing = ConditionTiming.Dealt) =>
        Contributions(games, scope, timing).Where(context => context.Source is not null &&
            context.SourceTeam is not null && context.SourceTeam != context.Faint.TargetTeam);

    public static IEnumerable<KnockoutContext> FriendlyKnockouts(IEnumerable<BattleReplay> games,
        DamageScope scope = DamageScope.All, ConditionTiming timing = ConditionTiming.Dealt) =>
        Contributions(games, scope, timing).Where(context => context.Source is not null &&
            context.Source != context.Faint.Target && context.SourceTeam == context.Faint.TargetTeam);

    public static CalculatedStat<Player> TotalKnockouts(IEnumerable<KnockoutContext> contributions)
    {
        ArgumentNullException.ThrowIfNull(contributions);
        var totals = contributions.Where(context => context.Source is not null)
            .GroupBy(context => context.Source!)
            .ToDictionary(group => group.Key, group => group.Sum(context => context.Amount));
        return new CalculatedStat<Player>("Knockouts", "KO credits", player => totals.GetValueOrDefault(player));
    }

    public static CalculatedStat<Player> Deaths(IEnumerable<BattleReplay> games)
    {
        ArgumentNullException.ThrowIfNull(games);
        var totals = games.SelectMany(game => game.Faints).Where(faint => faint.Target is not null)
            .GroupBy(faint => faint.Target!).ToDictionary(group => group.Key, group => group.Count());
        return new CalculatedStat<Player>("Deaths", "faints", player => totals.GetValueOrDefault(player), HigherIsBetter: false);
    }

    private static IEnumerable<KnockoutContext> Contributions(IEnumerable<BattleReplay> games,
        DamageScope scope, ConditionTiming timing)
    {
        ArgumentNullException.ThrowIfNull(games);
        if (!Enum.IsDefined(scope))
            throw new ArgumentOutOfRangeException(nameof(scope));
        if (!Enum.IsDefined(timing))
            throw new ArgumentOutOfRangeException(nameof(timing));
        return Enumerate();

        IEnumerable<KnockoutContext> Enumerate()
        {
            foreach (BattleReplay game in games)
            foreach (FaintEvent faint in game.Faints)
            foreach (KnockoutCredit credit in faint.Credits)
            {
                var context = new KnockoutContext(game, faint, credit, timing);
                if (scope == DamageScope.All || context.IsDirect)
                    yield return context;
            }
        }
    }
}
