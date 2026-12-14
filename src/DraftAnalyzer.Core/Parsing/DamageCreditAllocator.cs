using DraftAnalyzer.Core.Models;

namespace DraftAnalyzer.Core.Parsing;

internal static class DamageCreditAllocator
{
    public static void Assign(DamageEvent damage, IReadOnlyList<DamagingEffect> effects)
    {
        var contributions = effects.SelectMany(effect => effect.Contributors.Select(contributor =>
            (Effect: effect, Contributor: contributor))).ToArray();
        double share = contributions.Length == 1 ? damage.Amount :
            (double)Math.Round((decimal)damage.Amount / contributions.Length, 2, MidpointRounding.AwayFromZero);
        damage.Credits = Array.AsReadOnly(contributions.Select(contribution => new DamageCredit(share,
            contribution.Contributor.Move ?? contribution.Effect.Move, contribution.Effect,
            Contributor: contribution.Contributor) { Fraction = 1.0 / contributions.Length }).ToArray());
        foreach (DamagingEffect effect in contributions.Select(contribution => contribution.Effect)
            .Concat(contributions.SelectMany(contribution => contribution.Contributor.OriginEffects)).Distinct())
            effect.AddDamage(damage);
    }
}
