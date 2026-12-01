namespace DraftAnalyzer.Core.Models;

// This is an application history, separate from immutable battle-state snapshots.
public sealed class DamagingEffect
{
    private readonly List<DamageEvent> damageEvents = new();

    internal DamagingEffect(GameKey game, string name, DamagingEffectKind kind,
        int startTurn, GameEvent startEvent, Player? source, Team? sourceTeam,
        MoveAction? move, string? appliedSide = null, string? targetSlot = null,
        Player? target = null)
    {
        Game = game;
        Name = name;
        Kind = kind;
        StartTurn = startTurn;
        StartEvent = startEvent;
        Source = source;
        SourceTeam = sourceTeam;
        Move = move;
        AppliedSide = appliedSide;
        TargetSlot = targetSlot;
        Target = target;
    }

    public GameKey Game { get; }
    public string Name { get; }
    public DamagingEffectKind Kind { get; }
    public Player? Source { get; }
    public Team? SourceTeam { get; }
    public MoveAction? Move { get; }
    public int StartTurn { get; }
    public GameEvent StartEvent { get; }
    public string? AppliedSide { get; }
    public string? TargetSlot { get; }
    public Player? Target { get; }
    public int? EndTurn { get; private set; }
    public GameEvent? EndEvent { get; private set; }
    public EffectEndReason? EndReason { get; private set; }
    public IReadOnlyList<DamageEvent> DamageEvents => damageEvents.AsReadOnly();
    public double CreditedDamage => damageEvents.SelectMany(damage => damage.Credits)
        .Where(credit => ReferenceEquals(credit.Effect, this)).Sum(credit => credit.Amount);

    internal void End(int turn, GameEvent gameEvent, EffectEndReason reason)
    {
        if (EndEvent is not null)
            return;
        EndTurn = turn;
        EndEvent = gameEvent;
        EndReason = reason;
    }

    internal void AddDamage(DamageEvent damage) => damageEvents.Add(damage);
}
