using System.Reflection;
using DraftAnalyzer.Core.Importing;
using DraftAnalyzer.Core.Models;

string version = Assembly.GetExecutingAssembly()
    .GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;
Console.WriteLine($"DraftAnalyzer {version}");
if (args is ["--version"])
    return 0;

CliOptions options;
try
{
    options = CliOptions.Parse(args);
}
catch (ArgumentException error)
{
    Console.Error.WriteLine(error.Message);
    Console.Error.WriteLine(
        "Usage: DraftAnalyzer.Cli --season <directory> --league <file> [--transactions <directory>]");
    return 2;
}

try
{
    League league = SeasonImporter.Import(
        options.SeasonDirectory, options.LeagueFile, options.TransactionsDirectory);
    Console.WriteLine(league.Name);
    Console.WriteLine($"{league.Matches.Count} matches, {league.Games.Count} games");
    foreach (BattleReplay replay in league.Games.Values.Where(game => game.NeedsManualReview))
        foreach (ReplayReviewIssue issue in replay.ReviewIssues)
            Console.Error.WriteLine($"Manual review {replay.Game} [{issue.Code}]: {issue.Message}");
    foreach (BattleMatch match in league.Matches.Values.OrderBy(match => match.Week)
        .ThenBy(match => match.Key.Team1).ThenBy(match => match.Key.Team2))
        Console.WriteLine($"{match.Key}  {match.Wins[match.Key.Team1]}-{match.Wins[match.Key.Team2]}");
    return 0;
}
catch (Exception error) when (error is IOException or UnauthorizedAccessException or FormatException
    or ArgumentException or InvalidOperationException)
{
    Console.Error.WriteLine(error.Message);
    return 1;
}
