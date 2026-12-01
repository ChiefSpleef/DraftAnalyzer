namespace DraftAnalyzer.Core.Models;

public sealed record MoveAction(
    GameKey Game,
    int Turn,
    GameEvent Event,
    Player User,
    Team Team,
    string Name);
