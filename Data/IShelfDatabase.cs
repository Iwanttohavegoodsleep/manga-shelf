namespace MangaShelf.Data;

/// <summary>Decides which SQLite file holds the current visitor's shelf.</summary>
public interface IShelfDatabase
{
    string GetPathForReading();

    /// <summary>May create the visitor's own copy first, so call it only when saving.</summary>
    string GetPathForWriting();
}

/// <summary>Normal use: one shelf in one file.</summary>
public class SingleShelfDatabase(string path) : IShelfDatabase
{
    public string GetPathForReading() => path;
    public string GetPathForWriting() => path;
}
