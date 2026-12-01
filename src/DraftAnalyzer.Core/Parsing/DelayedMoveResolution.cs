using DraftAnalyzer.Core.Models;

namespace DraftAnalyzer.Core.Parsing;

internal sealed class DelayedMoveResolution(string name, int turn, GameEvent gameEvent, string targetSlot)
{
    public string Name { get; } = name;
    public int Turn { get; } = turn;
    public GameEvent Event { get; } = gameEvent;
    public string TargetSlot { get; } = targetSlot;
    public List<DamageEvent> Damage { get; } = new();
}
