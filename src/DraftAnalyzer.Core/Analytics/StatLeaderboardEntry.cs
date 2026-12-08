namespace DraftAnalyzer.Core.Analytics;

public sealed record StatLeaderboardEntry<T>(int Rank, T Subject, double Value);
