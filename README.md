# Manga Shelf

A responsive manga collection application built with **C#, ASP.NET Core Razor Pages, and SQLite**. Import titles from the **AniList GraphQL API**, then search your saved collection by title, creator, or genre.

## Features

- Import manga metadata from AniList.
- Search saved records locally by title, creator, or genre.
- Update existing entries on repeated imports instead of creating duplicates.
- Keep local search available when the external API is unavailable.
- Use asynchronous SQLite operations with parameterized SQL, transactions, and upserts.

## Screenshots

![Manga Shelf search and import interface](docs/screenshots/home.png)

![Saved manga collection](docs/screenshots/collection.png)

## How it works

The Razor Pages interface uses an AniList API client for external imports and a repository layer for local storage. Imported metadata is transformed into the application's manga model before it is persisted in SQLite.

| Component | Responsibility |
| :--- | :--- |
| `Program.cs` | Application setup and service registration |
| `Models/Manga.cs` | Manga data model |
| `Data/MangaRepository.cs` | SQLite access and persistence |
| `Services/AniListClient.cs` | AniList GraphQL API integration |
| `Pages/` | Razor Pages interface |
| `wwwroot/` | Styles and static assets |

## Run locally

Install the **.NET 10 SDK**, then run these commands from the repository root:

```sh
dotnet restore
dotnet run
```

Open the local address printed by .NET. The SQLite database is created automatically. Internet access is needed for AniList imports; saved records are searched locally.

## Technology

C# · ASP.NET Core · Razor Pages · SQLite · Microsoft.Data.Sqlite · JavaScript · HTML/CSS

Manga data is provided by the [AniList API](https://anilist.co).
