# Manga Shelf

A small C# website that imports manga from AniList and saves them in SQLite.

You can search saved manga by title, creator, or genre. Importing the same manga again updates it instead of creating a duplicate.

## Screenshots

![Manga Shelf search and import interface](docs/screenshots/home.png)

![Saved manga collection](docs/screenshots/collection.png)

## Project structure

```text
Program.cs                  Application setup
Models/Manga.cs             Manga data model
Data/MangaRepository.cs     SQLite access
Services/AniListClient.cs   AniList API client
Pages/                      Razor Pages interface
wwwroot/                    CSS and static files
```

## Run it

```sh
dotnet restore
dotnet run
```

Open the local address printed by .NET. The SQLite database is created automatically.

Manga data is provided by the [AniList API](https://anilist.co).
