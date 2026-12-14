using DraftAnalyzer.Core.Models;

namespace DraftAnalyzer.Core.Analytics;

public static class LeaderboardLabels
{
    // Pass the selected range's final week, even when no qualifying games occurred that week.
    public static string Affiliation(Player player, int asOfWeek)
    {
        ArgumentNullException.ThrowIfNull(player);
        return player.GetTeam(asOfWeek)?.Code ?? "FA";
    }
}
