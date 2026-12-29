namespace FrenchOpen.Core.Models;

public class Tournament
{
    public int Id { get; set; }
    public string Name { get; set; } = "Open de France de Karaté Kyokushinkai";
    public DateTime Date { get; set; } = DateTime.Today;
    public int DaysCount { get; set; } = 2; // Nombre de jours de la compétition (ex: Samedi et Dimanche)
    public int? ActiveDay { get; set; } = null; // Jour actif défini par l'admin (null = tous les jours)
    public string Location { get; set; } = "Lyon, France";
    public int TatamisCount { get; set; } = 3;
    public int ScoreDisplayDelaySeconds { get; set; } = 5;
    public bool ShowDraws { get; set; } = true;
    public bool ShowResults { get; set; } = true;

    public List<Tatami> Tatamis { get; set; } = new();
    public List<Category> Categories { get; set; } = new();
}
