using DraftAnalyzer.Core.Models;

namespace DraftAnalyzer.Core.Analytics;

// One existing credit, evaluated at impact or at its immediate causal application.
public sealed record DamageContext(
    BattleReplay Replay, DamageEvent Damage, DamageCredit Credit, ConditionTiming Timing)
{
    private static readonly HashSet<string> DefensiveCauses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Rocky Helmet", "Rough Skin", "Iron Barbs", "Spiky Shield", "Aftermath", "Jaboca Berry", "Rowap Berry"
    };

    public Player? Source => Credit.Source;
    public Team? SourceTeam => Credit.SourceTeam;
    public double Amount => Credit.Amount;
    public bool IsDirect => Credit.Effect is { Kind: DamagingEffectKind.DelayedMove } ||
        Credit.Effect is null && Credit.Move is not null;
    public bool IsDefensive => Source is not null && Source != Damage.Target && !IsDirect &&
        Credit.Effect is null && DefensiveCauses.Contains((Damage.Cause ?? "").Split(": ", 2)[^1]);

    // Effect.StartEvent is the poison/trap/etc. application, not a parent hazard's placement.
    // A one-off reaction without an application is evaluated when it occurs.
    public GameEvent ApplicationEvent => Credit.Effect?.StartEvent ?? Credit.Move?.Event ??
        Credit.Contributor?.SourceEvent ?? Damage.Event;
    public GameEvent ConditionEvent => Timing switch
    {
        ConditionTiming.Dealt => Damage.Event,
        ConditionTiming.Applied => ApplicationEvent,
        _ => throw new ArgumentOutOfRangeException(nameof(Timing))
    };
    public BattleState State => ConditionEvent.Before;

    // Replay order can differ from the alphabetically ordered teams in GameKey.
    public string? SourceSide => SideFor(SourceTeam);
    public string? TargetSide => SideFor(Damage.TargetTeam);

    private string? SideFor(Team? team) => team is null ? null :
        team == Replay.Roster1.Team ? "p1" : team == Replay.Roster2.Team ? "p2" : null;
}
