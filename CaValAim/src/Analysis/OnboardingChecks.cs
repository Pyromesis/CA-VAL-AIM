using CaValAim.Core;
using CaValAim.UI;

namespace CaValAim.Analysis;

/// <summary>Offline contract checks for the first-run wizard catalog and its settings defaults.</summary>
public static class OnboardingChecks
{
    public static void Run(Action<string> report)
    {
        void Check(bool ok, string label) => report($"  {(ok ? "PASS" : "FAIL")} onboarding: {label}");

        string[] expected =
        {
            "valorant", "cs2", "apex", "overwatch2", "fortnite", "cod", "rainbow6", "other",
        };
        Check(OnboardingCatalog.Games.Count == expected.Length
            && OnboardingCatalog.Games.Select(game => game.Id).SequenceEqual(expected),
            "catalog contains exactly the eight supported game IDs in display order");
        Check(OnboardingCatalog.Games.Select(game => game.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() == expected.Length,
            "game IDs are unique without case-insensitive aliases");

        Check(OnboardingCatalog.NormalizeGame(null) == "valorant"
            && OnboardingCatalog.NormalizeGame("") == "valorant"
            && OnboardingCatalog.NormalizeGame("  ") == "valorant"
            && OnboardingCatalog.NormalizeGame(" CS2 ") == "cs2"
            && OnboardingCatalog.NormalizeGame("an-unlisted-game") == "other"
            && OnboardingCatalog.IsValidGame("rainbow6")
            && !OnboardingCatalog.IsValidGame(null)
            && !OnboardingCatalog.IsValidGame("an-unlisted-game"),
            "missing IDs fall back to VALORANT, known IDs normalize and custom IDs fall back to Other");

        Check(OnboardingCatalog.Games.All(game =>
                !string.IsNullOrWhiteSpace(game.EnglishName) && !string.IsNullOrWhiteSpace(game.SpanishName))
            && OnboardingCatalog.DisplayName("other", "en") == "Other FPS/custom"
            && OnboardingCatalog.DisplayName("other", "es") == "Otro FPS/personalizado"
            && OnboardingCatalog.DisplayName("valorant", "en") == "VALORANT"
            && OnboardingCatalog.DisplayName("valorant", "es") == "VALORANT",
            "every game has English and Spanish labels, including the explicit Other FPS/custom choice");

        var defaults = new AppSettings();
        Check(!defaults.OnboardingCompleted && defaults.UseValorantConfig && defaults.TrainingGame == "valorant",
            "new settings require onboarding and default to VALORANT with read-only VALORANT configuration");

        Check(OnboardingCatalog.RecommendsValorantConfig("valorant")
            && expected.Where(id => id != "valorant").All(id => !OnboardingCatalog.RecommendsValorantConfig(id))
            && !OnboardingCatalog.RecommendsValorantConfig("an-unlisted-game"),
            "VALORANT recommends import while every non-VALORANT intent recommends standard defaults");

        var nonValorantImport = new AppSettings { TrainingGame = "cs2", UseValorantConfig = true };
        var nonValorantStandard = new AppSettings { TrainingGame = "cs2", UseValorantConfig = false };
        Check(!OnboardingCatalog.RecommendsValorantConfig(nonValorantImport.TrainingGame)
            && nonValorantImport.UseValorantConfig && !nonValorantStandard.UseValorantConfig,
            "a non-VALORANT recommendation does not restrict the user's choice of either configuration source");
    }
}
