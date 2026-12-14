using System.ComponentModel.DataAnnotations.Schema;
using FrenchOpen.Core.Enums;

namespace FrenchOpen.Core.Models;

public class Category
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public CompetitionType Type { get; set; } = CompetitionType.Kumite;
    public Gender Gender { get; set; } = Gender.Male;
    public int MinAge { get; set; } = 18;
    public int MaxAge { get; set; } = 35;
    public double? MinWeight { get; set; }
    public double? MaxWeight { get; set; }

    // Multi-jours & Planification Tatami
    public int CompetitionDay { get; set; } = 1; // Jour 1, Jour 2, etc.
    public int OrderIndex { get; set; } = 0; // Ordre de passage de la catégorie (1, 2, 3...)
    public int? AssignedTatamiId { get; set; }
    public Tatami? AssignedTatami { get; set; }

    // Paramètres Kumite (dépendant de la catégorie d'âge)
    public int KumiteRegularDurationSeconds { get; set; } = 120; // 2 minutes standard Kyokushin (ou 1m30 pour jeunes, 3m pour élite)
    public int? KumiteSemiFinalDurationSeconds { get; set; } // Durée spécifique demi-finales (null = utilise KumiteRegularDurationSeconds)
    public int? KumiteFinalDurationSeconds { get; set; } // Durée spécifique finale / petite finale (null = utilise KumiteRegularDurationSeconds)
    public int KumiteExtensionDurationSeconds { get; set; } = 120; // 1ère prolongation
    public int KumiteExtension2DurationSeconds { get; set; } = 120; // 2ème prolongation
    public int KumiteExtension3DurationSeconds { get; set; } = 120; // 3ème prolongation
    public double WeightDifferenceThresholdKg { get; set; } = 3.0; // Écart de poids (kg) pour désigner le vainqueur entre la 2e et la 3e prolongation
    public int MaxExtensionsAllowed { get; set; } = 3; // Jusqu'à 3 prolongations possibles
    public bool HasBronzeMatch { get; set; } = false; // Petite finale pour la 3e place (les perdants des demi-finales se rencontrent)

    public int GetMatchDurationSeconds(int roundFromFinal) => roundFromFinal switch
    {
        0 => KumiteFinalDurationSeconds is > 0 ? KumiteFinalDurationSeconds.Value : KumiteRegularDurationSeconds,
        1 => KumiteSemiFinalDurationSeconds is > 0 ? KumiteSemiFinalDurationSeconds.Value : KumiteRegularDurationSeconds,
        _ => KumiteRegularDurationSeconds
    };

    public int GetExtensionDurationSeconds(int extensionNumber) => extensionNumber switch
    {
        1 => KumiteExtensionDurationSeconds,
        2 => KumiteExtension2DurationSeconds > 0 ? KumiteExtension2DurationSeconds : KumiteExtensionDurationSeconds,
        3 => KumiteExtension3DurationSeconds > 0
            ? KumiteExtension3DurationSeconds
            : (KumiteExtension2DurationSeconds > 0 ? KumiteExtension2DurationSeconds : KumiteExtensionDurationSeconds),
        _ => KumiteExtension3DurationSeconds > 0 ? KumiteExtension3DurationSeconds : KumiteExtensionDurationSeconds
    };

    // Paramètres Kata (katas imposés suivant les âges et les tours)
    public string KataRound1MandatoryKata { get; set; } = "Pinan Sono Ichi";
    public string KataRound2MandatoryKata { get; set; } = "Gekisai Dai";
    public int KataQualifiersCount { get; set; } = 4; // 4 ou 5 qualifiés pour le tour 2
    public int KataJudgesCount { get; set; } = 5; // Généralement 5 juges (élimination note haute + note basse)

    public List<Competitor> Competitors { get; set; } = new();
    public List<KumiteMatch> Matches { get; set; } = new();
    public List<KataPerformance> KataPerformances { get; set; } = new();

    [NotMapped]
    public bool NeedsDrawRegeneration { get; set; } = false;

    public string DisplayDetails => Type == CompetitionType.Kumite
        ? $"{Name} - {KumiteRegularDurationSeconds}s (Prolong: {KumiteExtensionDurationSeconds}s)"
        : $"{Name} - T1: {KataRound1MandatoryKata} | T2: {KataRound2MandatoryKata} (Top {KataQualifiersCount})";

    public double? EffectiveMaxWeight => MaxWeight.HasValue && MaxWeight.Value > 0
        ? MaxWeight.Value
        : null;

    public double? EffectiveMinWeight => MinWeight.HasValue && MinWeight.Value > 0
        ? MinWeight.Value
        : null;

    public string WeightLimitDisplay
    {
        get
        {
            if (Type == CompetitionType.Kata) return "Sans limite (Kata)";
            var min = EffectiveMinWeight;
            var max = EffectiveMaxWeight;
            if (min.HasValue && max.HasValue) return $"{min.Value:0.#} à {max.Value:0.#} kg";
            if (max.HasValue) return $"-{max.Value:0.#} kg";
            if (min.HasValue) return $"+{min.Value:0.#} kg";
            return "Open (Toutes catégories)";
        }
    }

    public string AgeLimitDisplay
    {
        get
        {
            if (MinAge > 0 && MaxAge < 99 && MinAge != MaxAge) return $"{MinAge} à {MaxAge} ans";
            if (MinAge > 0 && MaxAge >= 99) return $"+{MinAge} ans";
            if (MinAge <= 6 && MaxAge > 0 && MaxAge < 99) return $"-{MaxAge} ans";
            if (MinAge == MaxAge && MinAge > 0) return $"{MinAge} ans";
            return $"{MinAge} à {MaxAge} ans";
        }
    }

    public static double? ParseMaxWeightFromName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var lower = name.ToLowerInvariant();
        var matchMinus = System.Text.RegularExpressions.Regex.Match(lower, @"(?:-|\bmoins\s+de\s*|<\s*|\bu\s*)(\d+(?:[.,]\d+)?)\s*(?:kg)?");
        if (matchMinus.Success && double.TryParse(matchMinus.Groups[1].Value.Replace(',', '.'), System.Globalization.CultureInfo.InvariantCulture, out var maxVal))
        {
            return maxVal;
        }
        var matchRange = System.Text.RegularExpressions.Regex.Match(lower, @"\d+\s*[-/]\s*(\d+(?:[.,]\d+)?)\s*(?:kg)?");
        if (matchRange.Success && double.TryParse(matchRange.Groups[1].Value.Replace(',', '.'), System.Globalization.CultureInfo.InvariantCulture, out var rangeMax))
        {
            return rangeMax;
        }
        return null;
    }

    public static double? ParseMinWeightFromName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var lower = name.ToLowerInvariant();
        var matchPlus = System.Text.RegularExpressions.Regex.Match(lower, @"(?:\+|\bplus\s+de\s*|>\s*|\bo\s*)(\d+(?:[.,]\d+)?)\s*(?:kg)?");
        if (matchPlus.Success && double.TryParse(matchPlus.Groups[1].Value.Replace(',', '.'), System.Globalization.CultureInfo.InvariantCulture, out var minVal))
        {
            return minVal;
        }
        var matchRange = System.Text.RegularExpressions.Regex.Match(lower, @"(\d+(?:[.,]\d+)?)\s*[-/]\s*\d+\s*(?:kg)?");
        if (matchRange.Success && double.TryParse(matchRange.Groups[1].Value.Replace(',', '.'), System.Globalization.CultureInfo.InvariantCulture, out var rangeMin))
        {
            return rangeMin;
        }
        return null;
    }
}
