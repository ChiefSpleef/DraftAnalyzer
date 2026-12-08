namespace DraftAnalyzer.Core.Analytics;

public sealed record StatQualifier<T>(string Description, Func<T, bool> Test);
