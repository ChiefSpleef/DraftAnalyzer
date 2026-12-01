using DraftAnalyzer.Core.Models;

namespace DraftAnalyzer.Core.Parsing;

internal static class DamageCreditAllocator
{
    public static void Assign(DamageEvent damage, IReadOnlyList<DamagingEffect> effects)
    {
        double share = effects.Count == 1 ? damage.Amount :
            (double)Math.Round((decimal)damage.Amount / effects.Count, 2, MidpointRounding.AwayFromZero);
        damage.Credits = Array.AsReadOnly(effects.Select(effect =>
            new DamageCredit(share, effect.Move, effect)).ToArray());
        foreach (DamagingEffect effect in effects)
            effect.AddDamage(damage);
    }
}
