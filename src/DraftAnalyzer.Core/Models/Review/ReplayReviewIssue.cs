namespace DraftAnalyzer.Core.Models;

public sealed record ReplayReviewIssue(
    string Code, string Message, IReadOnlyList<GameEvent> Events);
