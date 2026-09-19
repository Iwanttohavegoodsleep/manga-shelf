namespace MangaShelf.Models;

public class Manga
{
    public int Id { get; set; }
    public int AniListId { get; set; }
    public string Title { get; set; } = "";
    public string Authors { get; set; } = "";
    public string Genres { get; set; } = "";
    public double? Score { get; set; }
    public string CoverImageUrl { get; set; } = "";
    public string SourceUrl { get; set; } = "";
}
