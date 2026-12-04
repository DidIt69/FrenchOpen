using System.Collections.Concurrent;
using FrenchOpen.Core.Enums;
using FrenchOpen.Core.Models;
using FrenchOpen.Core.Services;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace FrenchOpen.Infrastructure.Services;

public class DrawPdfExportService : IDrawPdfExportService
{
    private static readonly ConcurrentDictionary<string, byte[]?> _flagCache = new(StringComparer.OrdinalIgnoreCase);

    static DrawPdfExportService()
    {
        QuestPDF.Settings.License = LicenseType.Community;
    }

    private static byte[]? GetFlagImageBytes(string? countryCode)
    {
        if (string.IsNullOrWhiteSpace(countryCode)) return null;
        string code = countryCode.Trim().ToLowerInvariant();
        return _flagCache.GetOrAdd(code, c =>
        {
            string[] candidatePaths =
            {
                Path.Combine(AppContext.BaseDirectory, "wwwroot", "flags", $"{c}.png"),
                Path.Combine(Directory.GetCurrentDirectory(), "wwwroot", "flags", $"{c}.png")
            };

            foreach (var path in candidatePaths)
            {
                if (File.Exists(path))
                {
                    return File.ReadAllBytes(path);
                }
            }
            return null;
        });
    }

    public byte[] GenerateCategoryDrawPdf(
        Tournament tournament,
        Category category,
        List<KumiteMatch> matches,
        List<KataPerformance> kataPerformances,
        List<Tatami> tatamis)
    {
        return GenerateAllDrawsPdf(
            tournament,
            new List<Category> { category },
            matches,
            kataPerformances,
            tatamis);
    }

    public byte[] GenerateAllDrawsPdf(
        Tournament tournament,
        List<Category> categories,
        List<KumiteMatch> allMatches,
        List<KataPerformance> allKataPerformances,
        List<Tatami> tatamis)
    {
        var orderedCategories = categories
            .Where(c => c.Competitors.Count > 0)
            .OrderBy(c => c.CompetitionDay)
            .ThenBy(c => c.OrderIndex)
            .ThenBy(c => c.Name)
            .ToList();

        var tatamiNames = tatamis.ToDictionary(t => t.Id, t => t.Name);

        var document = Document.Create(container =>
        {
            if (orderedCategories.Count == 0)
            {
                container.Page(page =>
                {
                    page.Size(PageSizes.A4.Landscape());
                    page.Margin(24);
                    page.Content().AlignCenter().AlignMiddle().Text("Aucune catégorie disponible.").FontSize(14);
                });
                return;
            }

            foreach (var category in orderedCategories)
            {
                var catMatches = allMatches
                    .Where(m => m.CategoryId == category.Id)
                    .OrderBy(m => m.BracketRound)
                    .ThenBy(m => m.IsBronzeMatch)
                    .ThenBy(m => m.Id)
                    .ToList();

                var catKatas = allKataPerformances
                    .Where(p => p.CategoryId == category.Id)
                    .OrderBy(p => p.Round)
                    .ThenBy(p => p.PerformanceOrder)
                    .ThenBy(p => p.Id)
                    .ToList();

                string tatamiLabel = category.AssignedTatamiId.HasValue && tatamiNames.TryGetValue(category.AssignedTatamiId.Value, out var tName)
                    ? tName
                    : "Non assigné";

                var pages = BuildCategoryPages(category, catMatches);

                foreach (var (subtitle, pageMatches, pageBronze) in pages)
                {
                    container.Page(page =>
                    {
                        page.Size(PageSizes.A4.Landscape());
                        page.Margin(18);
                        page.DefaultTextStyle(x => x.FontSize(9).FontFamily("Lato"));

                        page.Header().Element(header =>
                        {
                            header.BorderBottom(1.5f).BorderColor(Colors.Grey.Darken2).PaddingBottom(6).Row(row =>
                            {
                                row.RelativeItem().Column(col =>
                                {
                                    col.Item().Text(string.IsNullOrWhiteSpace(tournament.Name) ? "Open de France Kyokushinkai" : tournament.Name)
                                        .FontSize(11).Bold().FontColor(Colors.Grey.Darken2);
                                    col.Item().Text(string.IsNullOrEmpty(subtitle) ? category.Name : $"{category.Name}  -  {subtitle}")
                                        .FontSize(16).Bold().FontColor(Colors.Black);
                                });

                                row.ConstantItem(320).AlignRight().Column(col =>
                                {
                                    col.Item().AlignRight().Text(
                                        $"{(category.Type == CompetitionType.Kumite ? "KUMITE" : "KATA")}  |  Jour {category.CompetitionDay}  |  {tatamiLabel}")
                                        .FontSize(10).Bold().FontColor(category.Type == CompetitionType.Kumite ? Colors.Red.Darken2 : Colors.Blue.Darken2);
                                    col.Item().AlignRight().Text(
                                        $"Ordre #{category.OrderIndex}  |  {category.Competitors.Count} inscrit(s)")
                                        .FontSize(8.5f).FontColor(Colors.Grey.Darken1);
                                });
                            });
                        });

                        page.Content().PaddingTop(10).Element(content =>
                        {
                            if (category.Type == CompetitionType.Kumite)
                            {
                                RenderKumiteBracket(content, pageMatches, pageBronze, catMatches);
                            }
                            else
                            {
                                RenderKataSchedule(content, category, catKatas);
                            }
                        });

                        page.Footer().AlignCenter().Text(x =>
                        {
                            x.Span("Généré le ").FontSize(8).FontColor(Colors.Grey.Darken1);
                            x.Span(DateTime.Now.ToString("dd/MM/yyyy HH:mm")).FontSize(8).FontColor(Colors.Grey.Darken1);
                            x.Span("   |   Page ").FontSize(8).FontColor(Colors.Grey.Darken1);
                            x.CurrentPageNumber().FontSize(8).Bold();
                            x.Span(" / ").FontSize(8).FontColor(Colors.Grey.Darken1);
                            x.TotalPages().FontSize(8).Bold();
                        });
                    });
                }
            }
        });

        return document.GeneratePdf();
    }

    private static List<(string Subtitle, List<KumiteMatch> Matches, KumiteMatch? BronzeMatch)> BuildCategoryPages(
        Category category,
        List<KumiteMatch> catMatches)
    {
        if (category.Type != CompetitionType.Kumite || catMatches.Count == 0)
        {
            return new() { ("", catMatches, null) };
        }

        var mainMatches = catMatches.Where(m => !m.IsBronzeMatch).ToList();
        var bronzeMatch = catMatches.FirstOrDefault(m => m.IsBronzeMatch);

        var rounds = mainMatches
            .GroupBy(m => m.BracketRound)
            .OrderBy(g => g.Key)
            .Select(g => g.OrderBy(m => m.Id).ToList())
            .ToList();

        if (rounds.Count == 0 || rounds[0].Count <= 8)
        {
            return new() { ("", mainMatches, bronzeMatch) };
        }

        // Grand tableau (16e ou 32e de finale) : découper en tranches de 8 matchs max au 1er tour
        int firstRoundCount = rounds[0].Count;
        int chunkCount = Math.Max(2, firstRoundCount / 8);
        var pages = new List<(string, List<KumiteMatch>, KumiteMatch?)>();

        // Nombre de tours affichés dans chaque tranche (jusqu'à ce qu'il ne reste qu'1 match dans la tranche)
        int roundsPerChunk = 0;
        int tempCount = 8;
        while (tempCount >= 1 && roundsPerChunk < rounds.Count)
        {
            roundsPerChunk++;
            tempCount /= 2;
        }

        for (int c = 0; c < chunkCount; c++)
        {
            var chunkMatches = new List<KumiteMatch>();
            for (int rIdx = 0; rIdx < roundsPerChunk; rIdx++)
            {
                int perChunk = rounds[rIdx].Count / chunkCount;
                chunkMatches.AddRange(rounds[rIdx].Skip(c * perChunk).Take(perChunk));
            }
            pages.Add(($"Tableau {c + 1}/{chunkCount}", chunkMatches, null));
        }

        // Page Phase Finale avec les tours restants (à partir du dernier tour des tranches pour garder le lien visuel)
        int finalStartIdx = Math.Max(0, roundsPerChunk - 1);
        var finalMatches = new List<KumiteMatch>();
        for (int rIdx = finalStartIdx; rIdx < rounds.Count; rIdx++)
        {
            finalMatches.AddRange(rounds[rIdx]);
        }
        pages.Add(("Phase Finale", finalMatches, bronzeMatch));

        return pages;
    }

    private static void RenderKumiteBracket(
        IContainer container,
        List<KumiteMatch> mainMatches,
        KumiteMatch? bronzeMatch,
        List<KumiteMatch> allCategoryMatches)
    {
        if (mainMatches.Count == 0)
        {
            container.AlignCenter().AlignMiddle().Text("Aucun tirage Kumite généré pour cette catégorie.").FontSize(12).Italic().FontColor(Colors.Grey.Darken1);
            return;
        }

        var rounds = mainMatches
            .GroupBy(m => m.BracketRound)
            .OrderBy(g => g.Key)
            .ToList();

        bool compact = rounds.Count >= 4 || mainMatches.Count > 12;
        float fontSize = compact ? 7.5f : 8.5f;
        float bracketBodyHeight = 420f;
        const float fixedRoundColWidth = 195f;

        container.Row(row =>
        {
            row.Spacing(8);

            foreach (var roundGroup in rounds)
            {
                var roundMatches = roundGroup.OrderBy(m => m.Id).ToList();
                string roundTitle = roundMatches.FirstOrDefault()?.RoundName ?? $"Tour {roundGroup.Key}";
                float slotHeight = bracketBodyHeight / Math.Max(1, roundMatches.Count);
                bool isFinalWithBronze = roundGroup.Key == rounds.Max(r => r.Key) && bronzeMatch != null;

                IContainer colContainer = rounds.Count <= 4
                    ? row.ConstantItem(fixedRoundColWidth)
                    : row.RelativeItem();

                colContainer.Column(col =>
                {
                    col.Spacing(4);

                    col.Item()
                        .Background(Colors.BlueGrey.Darken4)
                        .CornerRadius(4)
                        .PaddingVertical(5)
                        .PaddingHorizontal(8)
                        .AlignCenter()
                        .Text(roundTitle.ToUpperInvariant())
                        .FontSize(8.5f)
                        .Bold()
                        .FontColor(Colors.White);

                    if (isFinalWithBronze && bronzeMatch != null)
                    {
                        col.Item().Height(bracketBodyHeight).Layers(layers =>
                        {
                            // Grande Finale centrée au milieu des deux demi-finales
                            layers.PrimaryLayer().AlignMiddle().Column(finalCol =>
                            {
                                foreach (var m in roundMatches)
                                {
                                    finalCol.Item().Element(box => RenderMatchCard(box, m, fontSize, allCategoryMatches));
                                }
                            });

                            // Petite Finale placée juste en dessous dans la même hauteur
                            layers.Layer().PaddingTop((bracketBodyHeight / 2f) + 46f).Column(bronzeCol =>
                            {
                                bronzeCol.Spacing(4);
                                bronzeCol.Item()
                                    .Background(Colors.Amber.Darken3)
                                    .CornerRadius(4)
                                    .PaddingVertical(4)
                                    .PaddingHorizontal(8)
                                    .AlignCenter()
                                    .Text("PETITE FINALE (3e PLACE)")
                                    .FontSize(8)
                                    .Bold()
                                    .FontColor(Colors.White);

                                bronzeCol.Item().Element(box => RenderMatchCard(box, bronzeMatch, fontSize, allCategoryMatches));
                            });
                        });
                    }
                    else
                    {
                        col.Item().Height(bracketBodyHeight).Column(slotsCol =>
                        {
                            foreach (var m in roundMatches)
                            {
                                slotsCol.Item().Height(slotHeight).AlignMiddle().Element(box => RenderMatchCard(box, m, fontSize, allCategoryMatches));
                            }
                        });
                    }
                });
            }
        });
    }

    private static void RenderMatchCard(IContainer container, KumiteMatch m, float fontSize, List<KumiteMatch> allCategoryMatches)
    {
        bool isBye = m.IsFirstRoundBye;
        float rowHeight = fontSize < 8f ? 20f : 23f;
        string matchHeader = isBye
            ? string.Empty
            : (m.MatchNumber > 0 ? $"#{m.MatchNumber}" : "Match");

        string akaText = FormatCompetitorSlot(m, CornerColor.Aka, m.AkaCompetitor, m.AkaDisplayName, allCategoryMatches);
        string shiroText = FormatCompetitorSlot(m, CornerColor.Shiro, m.ShiroCompetitor, m.ShiroDisplayName, allCategoryMatches);

        container.Column(outer =>
        {
            // Ordre du match sorti juste au-dessus du cadre du match
            outer.Item().PaddingBottom(1.5f).PaddingHorizontal(2).Row(r =>
            {
                r.RelativeItem().Text(matchHeader)
                    .FontSize(fontSize - 0.5f)
                    .Bold()
                    .FontColor(isBye ? Colors.Grey.Medium : Colors.BlueGrey.Darken2);

                if (m.Status == MatchStatus.Finished && !isBye)
                {
                    r.AutoItem().Text("Termine")
                        .FontSize(fontSize - 1f)
                        .Bold()
                        .FontColor(Colors.Green.Darken2);
                }
            });

            // Carte moderne du match avec coins arrondis et indicateurs latéraux
            outer.Item()
                .Border(0.75f)
                .BorderColor(isBye ? Colors.Grey.Lighten2 : Colors.BlueGrey.Lighten2)
                .Background(isBye ? Colors.Grey.Lighten4 : Colors.White)
                .CornerRadius(4)
                .Column(col =>
                {
                    bool akaWon = m.WinnerCompetitorId.HasValue && m.WinnerCompetitorId == m.AkaCompetitorId;
                    bool shiroWon = m.WinnerCompetitorId.HasValue && m.WinnerCompetitorId == m.ShiroCompetitorId;

                    // Combattant 1 (Aka)
                    var akaFlag = GetFlagImageBytes(m.AkaCompetitor?.CountryCode);
                    col.Item()
                        .Height(rowHeight)
                        .Background(akaWon ? Colors.Red.Lighten5 : Colors.Transparent)
                        .BorderBottom(0.5f)
                        .BorderColor(Colors.Grey.Lighten3)
                        .Row(r =>
                        {
                            r.ConstantItem(3).Background(isBye ? Colors.Grey.Lighten1 : Colors.Red.Medium);
                            if (akaFlag != null)
                            {
                                r.AutoItem().AlignMiddle().PaddingLeft(4).Width(13).Height(9)
                                    .Border(0.3f).BorderColor(Colors.Grey.Lighten2)
                                    .Image(akaFlag).FitUnproportionally();
                            }
                            r.RelativeItem().AlignMiddle().PaddingHorizontal(4).Column(c =>
                            {
                                var t = c.Item().Text(akaText)
                                    .FontSize(fontSize)
                                    .FontColor(akaWon ? Colors.Red.Darken3 : (m.AkaCompetitor == null ? Colors.Grey.Medium : Colors.Grey.Darken4));
                                if (akaWon || (m.AkaCompetitor != null && !isBye)) t.Bold();

                                if (m.AkaCompetitor != null && !string.IsNullOrWhiteSpace(m.AkaCompetitor.Club))
                                {
                                    c.Item().Text(m.AkaCompetitor.Club)
                                        .FontSize(Math.Max(5.5f, fontSize - 1.5f))
                                        .Italic()
                                        .FontColor(Colors.Grey.Darken1);
                                }
                            });
                            if (akaWon)
                            {
                                r.AutoItem().AlignMiddle().PaddingRight(4).Width(9).Height(9).Svg(TrophySvg);
                            }
                        });

                    // Combattant 2 (Shiro)
                    var shiroFlag = GetFlagImageBytes(m.ShiroCompetitor?.CountryCode);
                    col.Item()
                        .Height(rowHeight)
                        .Background(shiroWon ? Colors.Blue.Lighten5 : Colors.Transparent)
                        .Row(r =>
                        {
                            r.ConstantItem(3).Background(isBye ? Colors.Grey.Lighten2 : Colors.BlueGrey.Lighten2);
                            if (shiroFlag != null)
                            {
                                r.AutoItem().AlignMiddle().PaddingLeft(4).Width(13).Height(9)
                                    .Border(0.3f).BorderColor(Colors.Grey.Lighten2)
                                    .Image(shiroFlag).FitUnproportionally();
                            }
                            r.RelativeItem().AlignMiddle().PaddingHorizontal(4).Column(c =>
                            {
                                var t = c.Item().Text(shiroText)
                                    .FontSize(fontSize)
                                    .FontColor(shiroWon ? Colors.Blue.Darken3 : (m.ShiroCompetitor == null ? Colors.Grey.Medium : Colors.Grey.Darken4));
                                if (shiroWon) t.Bold();

                                if (m.ShiroCompetitor != null && !string.IsNullOrWhiteSpace(m.ShiroCompetitor.Club))
                                {
                                    c.Item().Text(m.ShiroCompetitor.Club)
                                        .FontSize(Math.Max(5.5f, fontSize - 1.5f))
                                        .Italic()
                                        .FontColor(Colors.Grey.Darken1);
                                }
                            });
                            if (shiroWon)
                            {
                                r.AutoItem().AlignMiddle().PaddingRight(4).Width(9).Height(9).Svg(TrophySvg);
                            }
                        });
                });
        });
    }

    private const string TrophySvg = """
        <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 24 24">
            <path fill="#D97706" d="M19 4h-2V3a1 1 0 0 0-1-1H8a1 1 0 0 0-1 1v1H5a1 1 0 0 0-1 1v3a4 4 0 0 0 3.25 3.92A5.01 5.01 0 0 0 11 14.9V18H8v2h8v-2h-3v-3.1a5.01 5.01 0 0 0 3.75-2.98A4 4 0 0 0 20 8V5a1 1 0 0 0-1-1zM6 8V6h1v3.83A2.006 2.006 0 0 1 6 8zm12 0a2.006 2.006 0 0 1-1 1.83V6h1v2z"/>
        </svg>
        """;

    private static string FormatCompetitorSlot(
        KumiteMatch match,
        CornerColor corner,
        Competitor? comp,
        string fallbackDisplay,
        List<KumiteMatch> allCategoryMatches)
    {
        if (comp != null)
        {
            string bib = comp.BibNumber.HasValue ? $"({comp.BibNumber.Value}) " : "";
            return $"{bib}{comp.FullName}";
        }

        if (match.IsFirstRoundBye)
        {
            return string.Empty;
        }

        // Chercher le combat précédent qui alimente ce coin
        KumiteMatch? prevMatch = match.IsBronzeMatch
            ? allCategoryMatches.FirstOrDefault(x =>
                (x.BronzeMatchId == match.Id || x.BronzeMatch == match) && x.BronzeMatchCorner == corner)
            : allCategoryMatches.FirstOrDefault(x =>
                (x.NextMatchId == match.Id || x.NextMatch == match) && x.NextMatchCorner == corner);

        if (prevMatch != null && prevMatch.MatchNumber > 0)
        {
            return $"(Vainqueur du combat #{prevMatch.MatchNumber})";
        }

        return string.Empty;
    }

    private static void RenderKataSchedule(IContainer container, Category category, List<KataPerformance> catKatas)
    {
        if (catKatas.Count == 0)
        {
            container.AlignCenter().AlignMiddle().Text("Aucun passage Kata généré pour cette catégorie.").FontSize(12).Italic().FontColor(Colors.Grey.Darken1);
            return;
        }

        var tour1 = catKatas.Where(p => p.Round == KataRound.Turn1).OrderBy(p => p.PerformanceOrder).ToList();
        var tour2 = catKatas.Where(p => p.Round == KataRound.Turn2).OrderBy(p => p.PerformanceOrder).ToList();

        container.Column(col =>
        {
            col.Spacing(12);

            if (tour1.Count > 0)
            {
                col.Item().Element(e => RenderKataRoundTable(e, $"TOUR 1 - Kata impose : {category.KataRound1MandatoryKata}", tour1, showRank: true));
            }

            if (tour2.Count > 0)
            {
                col.Item().Element(e => RenderKataRoundTable(e, $"TOUR 2 (FINALE - Top {category.KataQualifiersCount}) - Kata impose : {category.KataRound2MandatoryKata}", tour2, showRank: true));
            }
        });
    }

    private static void RenderKataRoundTable(IContainer container, string title, List<KataPerformance> performances, bool showRank)
    {
        container.Column(col =>
        {
            col.Spacing(4);
            col.Item()
                .Background(Colors.Blue.Darken3)
                .PaddingVertical(4)
                .PaddingHorizontal(8)
                .Text(title)
                .FontSize(10)
                .Bold()
                .FontColor(Colors.White);

            col.Item().Table(table =>
            {
                table.ColumnsDefinition(cols =>
                {
                    cols.ConstantColumn(38);   // Ordre
                    cols.ConstantColumn(48);   // Dossard
                    cols.RelativeColumn(2.0f); // Compétiteur
                    cols.RelativeColumn(1.5f); // Club
                    cols.ConstantColumn(48);   // Pays (taille fixe pour drapeaux)
                    cols.ConstantColumn(115);  // Notes Juges
                    cols.ConstantColumn(45);   // Score
                    if (showRank)
                    {
                        cols.ConstantColumn(45); // Place
                    }
                    cols.ConstantColumn(58);   // Statut
                });

                table.Header(header =>
                {
                    static IContainer HeaderCell(IContainer c) => c.Background(Colors.Grey.Lighten3).BorderBottom(1).BorderColor(Colors.Grey.Darken1).Padding(4);
                    header.Cell().Element(HeaderCell).Text("#").Bold();
                    header.Cell().Element(HeaderCell).Text("Dossard").Bold();
                    header.Cell().Element(HeaderCell).Text("Compétiteur").Bold();
                    header.Cell().Element(HeaderCell).Text("Club").Bold();
                    header.Cell().Element(HeaderCell).AlignCenter().Text("Pays").Bold();
                    header.Cell().Element(HeaderCell).AlignCenter().Text("Notes Juges").Bold();
                    header.Cell().Element(HeaderCell).AlignRight().Text("Score").Bold();
                    if (showRank)
                    {
                        header.Cell().Element(HeaderCell).AlignCenter().Text("Place").Bold();
                    }
                    header.Cell().Element(HeaderCell).AlignCenter().Text("Statut").Bold();
                });

                foreach (var p in performances)
                {
                    static IContainer BodyCell(IContainer c) => c.BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(4);
                    table.Cell().Element(BodyCell).Text($"#{p.PerformanceOrder}").Bold();
                    table.Cell().Element(BodyCell).Text(p.Competitor?.BibNumber.HasValue == true ? $"({p.Competitor.BibNumber.Value})" : "-");
                    table.Cell().Element(BodyCell).Text(p.Competitor?.FullName ?? p.CompetitorDisplayName).Bold();
                    table.Cell().Element(BodyCell).Text(p.Competitor?.Club ?? "-");
                    var flagBytes = GetFlagImageBytes(p.Competitor?.CountryCode);
                    if (flagBytes != null)
                    {
                        table.Cell().Element(BodyCell).AlignCenter().AlignMiddle().Element(flagBox =>
                        {
                            flagBox.Width(21).Height(14)
                                .Border(0.3f).BorderColor(Colors.Grey.Lighten2)
                                .Image(flagBytes).FitUnproportionally();
                        });
                    }
                    else
                    {
                        table.Cell().Element(BodyCell).AlignCenter().AlignMiddle().Text(p.Competitor?.Country ?? "-");
                    }

                    string judgeScoresText = p.JudgeScores.Any(s => s > 0)
                        ? string.Join(" | ", p.JudgeScores.Select(s => s > 0 ? s.ToString("0") : "-"))
                        : "-";
                    table.Cell().Element(BodyCell).AlignCenter().Text(judgeScoresText).FontSize(8).FontColor(Colors.Grey.Darken2);

                    table.Cell().Element(BodyCell).AlignRight().Text(p.FinalScore > 0 ? p.FinalScore.ToString("0") : "-").Bold();

                    if (showRank)
                    {
                        string rankText = p.RankInRound.HasValue
                            ? $"{p.RankInRound.Value}{(p.RankInRound.Value == 1 ? "er" : "e")}"
                            : "-";
                        string rankColor = p.RankInRound switch
                        {
                            1 => "#D97706", // Or
                            2 => "#64748B", // Argent
                            3 => "#B45309", // Bronze
                            _ => Colors.Black
                        };
                        table.Cell().Element(BodyCell).AlignCenter().Text(rankText)
                            .Bold()
                            .FontColor(rankColor);
                    }

                    table.Cell().Element(BodyCell).AlignCenter().Text(p.Status == MatchStatus.Finished ? "Terminé" : "En attente");
                }
            });
        });
    }
}
