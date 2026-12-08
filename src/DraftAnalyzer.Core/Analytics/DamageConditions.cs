namespace DraftAnalyzer.Core.Analytics;

public static class DamageConditions
{
    public static Func<DamageContext, bool> SourceSideHas(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return context => context.SourceSide is { } side && Has(context, name, side);
    }

    public static Func<DamageContext, bool> TargetSideHas(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return context => context.TargetSide is { } side && Has(context, name, side);
    }

    // Weather, terrain, rooms and other conditions recorded without a side.
    public static Func<DamageContext, bool> FieldHas(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return context => Has(context, name, null);
    }

    private static bool Has(DamageContext context, string name, string? side) =>
        context.State.FieldEffects.Any(effect => effect.Side == side &&
            effect.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
}
