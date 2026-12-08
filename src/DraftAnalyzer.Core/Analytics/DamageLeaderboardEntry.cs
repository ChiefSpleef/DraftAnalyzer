using DraftAnalyzer.Core.Models;

namespace DraftAnalyzer.Core.Analytics;

public sealed record DamageLeaderboardEntry(
    int Rank, Player Player, IReadOnlyList<Team> Teams, double Damage);
