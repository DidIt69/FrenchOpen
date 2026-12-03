using FrenchOpen.Core.Models;

namespace FrenchOpen.Core.Services;

public interface IDrawPdfExportService
{
    byte[] GenerateCategoryDrawPdf(
        Tournament tournament,
        Category category,
        List<KumiteMatch> matches,
        List<KataPerformance> kataPerformances,
        List<Tatami> tatamis);

    byte[] GenerateAllDrawsPdf(
        Tournament tournament,
        List<Category> categories,
        List<KumiteMatch> allMatches,
        List<KataPerformance> allKataPerformances,
        List<Tatami> tatamis);
}
