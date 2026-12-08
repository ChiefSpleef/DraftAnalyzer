namespace DraftAnalyzer.Core.Analytics;

public static class StatLeaderboard
{
    public static IReadOnlyList<StatLeaderboardEntry<T>> Rank<T>(IEnumerable<T> subjects,
        CalculatedStat<T> stat, params StatQualifier<T>[] qualifiers)
    {
        ArgumentNullException.ThrowIfNull(subjects);
        ArgumentNullException.ThrowIfNull(stat);
        ArgumentNullException.ThrowIfNull(qualifiers);

        // Qualify first, then calculate once. Undefined and non-finite rates are unranked.
        var values = subjects.Where(subject => qualifiers.All(qualifier => qualifier.Test(subject)))
            .Select(subject => (Subject: subject, Value: stat.Calculate(subject)))
            .Where(entry => entry.Value is double value && double.IsFinite(value))
            .Select(entry => (entry.Subject, Value: entry.Value.GetValueOrDefault()));
        var scores = values.Select(entry => (entry.Subject, entry.Value, Score: Math.Round(entry.Value, 2)));
        var ordered = stat.HigherIsBetter
            ? scores.OrderByDescending(entry => entry.Score)
            : scores.OrderBy(entry => entry.Score);

        var result = new List<StatLeaderboardEntry<T>>();
        double? previousScore = null;
        int rank = 0;
        foreach (var entry in ordered)
        {
            if (previousScore != entry.Score)
                rank = result.Count + 1;
            result.Add(new StatLeaderboardEntry<T>(rank, entry.Subject, entry.Value));
            previousScore = entry.Score;
        }
        return result.AsReadOnly();
    }
}
