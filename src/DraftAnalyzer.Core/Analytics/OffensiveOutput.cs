namespace DraftAnalyzer.Core.Analytics;

// Query-local components retain their units and causal shares before scoring.
public sealed record OffensiveOutput(
    double Damage = 0, double Knockouts = 0, double Hits = 0, double Breaks = 0,
    double SubstituteHits = 0, double SubstituteBreaks = 0)
{
    public static OffensiveOutput Zero { get; } = new();
    public double Points => Damage + 60 * Knockouts + 5 * Hits + 15 * Breaks +
        5 * SubstituteHits + 20 * SubstituteBreaks;

    public static OffensiveOutput operator +(OffensiveOutput left, OffensiveOutput right) => new(
        left.Damage + right.Damage, left.Knockouts + right.Knockouts,
        left.Hits + right.Hits, left.Breaks + right.Breaks,
        left.SubstituteHits + right.SubstituteHits, left.SubstituteBreaks + right.SubstituteBreaks);
}
