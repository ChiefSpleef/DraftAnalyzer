using DraftAnalyzer.Core.Importing;
using DraftAnalyzer.Core.Models;

internal sealed class TestSeason : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(),
        "DraftAnalyzer-DamageTests-" + Guid.NewGuid().ToString("N"));
    private readonly string matchDirectory;

    public TestSeason()
    {
        matchDirectory = Path.Combine(directory, "w1", "match");
        Directory.CreateDirectory(matchDirectory);
        File.WriteAllText(Path.Combine(directory, "league.json"), """
            {
              "name": "Damage Test League",
              "teams": [
                {
                  "code": "ALPHA", "name": "Test Alpha",
                  "coach": { "name": "TestCoachAlpha" },
                  "roster": ["Squirtle", "Psyduck", "Eevee", "Bulbasaur",
                             "Charmander", "Pikachu", "Jigglypuff", "Zubat"]
                },
                {
                  "code": "BETA", "name": "Test Beta",
                  "coach": { "name": "TestCoachBeta" },
                  "roster": ["Pidgey", "Sandshrew", "Magnemite", "Abra",
                             "Machop", "Geodude", "Slowpoke", "Dratini"]
                }
              ]
            }
            """);
    }

    public League Import(string events)
    {
        for (int number = 1; number <= 2; number++)
        {
            File.WriteAllText(Path.Combine(matchDirectory, $"game-{number}.txt"), $$"""
                |gametype|doubles
                |player|p1|TestCoachAlpha
                |player|p2|TestCoachBeta
                |uhtml|bestof|<strong>Game {{number}}</strong>
                |start
                |switch|p1a: Squirtle|Squirtle|100/100
                |switch|p1b: Psyduck|Psyduck|100/100
                |switch|p2a: Pidgey|Pidgey|100/100
                |switch|p2b: Sandshrew|Sandshrew|100/100
                {{events}}
                |win|TestCoachAlpha
                """);
        }
        return SeasonImporter.Import(directory, Path.Combine(directory, "league.json"));
    }

    public void Dispose()
    {
        // Delete only the files and empty directories created by this fixture.
        foreach (string file in new[] { "game-1.txt", "game-2.txt" })
            File.Delete(Path.Combine(matchDirectory, file));
        File.Delete(Path.Combine(directory, "league.json"));
        Directory.Delete(matchDirectory);
        Directory.Delete(Path.Combine(directory, "w1"));
        Directory.Delete(directory);
    }
}
