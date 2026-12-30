namespace FrenchOpen.Web.Services;

public class UserPreferencesService
{
    public int? SelectedTatamiId { get; set; }
    public bool HasBracketsFilter { get; set; }
    public int? BracketsSelectedDay { get; set; }
    public int? BracketsSelectedCategoryId { get; set; }
}
