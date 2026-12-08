namespace DraftAnalyzer.Core.Models;

// This is an application history, separate from immutable battle-state snapshots.
public sealed class DamagingEffect
{
    private readonly List<DamageEvent> damageEvents = new();

    internal DamagingEffect(GameKey game, string name, DamagingEffectKind kind,
        int startTurn, GameEvent startEvent, Player? source, Team? sourceTeam,
        MoveAction? move, string? appliedSide = null, string? targetSlot = null,
        Player? target = null, IReadOnlyList<EffectContributor>? contributors = null)
    {
        Game = game;
        Name = name;
        Kind = kind;
        StartTurn = startTurn;
        StartEvent = startEvent;
        Contributors = Array.AsReadOnly((contributors ?? new[]
        {
            new EffectContributor(source, sourceTeam, move, move?.Event ?? startEvent)
        }).ToArray());
        if (Contributors.Count == 0)
            throw new ArgumentException("An application requires at least one contributor, including an unknown source.", nameof(contributors));
        Move = move;
        AppliedSide = appliedSide;
        TargetSlot = targetSlot;
        Target = target;
    }

    public GameKey Game { get; }
    public string Name { get; }
    public DamagingEffectKind Kind { get; }
    public IReadOnlyList<EffectContributor> Contributors { get; }
    public Player? Source => Contributors.All(contributor => contributor.Source == Contributors[0].Source)
        ? Contributors[0].Source : null;
    public Team? SourceTeam => Contributors.All(contributor => contributor.SourceTeam == Contributors[0].SourceTeam)
        ? Contributors[0].SourceTeam : null;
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
    public double CreditedDamage => damageEvents.SelectMany(damage => damage.Credits).Sum(credit =>
        ReferenceEquals(credit.Effect, this) ? credit.Amount :
        credit.Contributor is { } contributor && contributor.OriginEffects.Contains(this)
            ? credit.Amount / contributor.OriginEffects.Count : 0);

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
