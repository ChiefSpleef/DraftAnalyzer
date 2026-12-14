namespace DraftAnalyzer.Core.Analytics;

// A named function; the caller selects the subject type and the captured evidence.
public sealed record CalculatedStat<T>(
    string Name, string Unit, Func<T, double?> Calculate, bool HigherIsBetter = true, int DecimalPlaces = 2);
