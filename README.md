<div align="center">

# Manga Shelf

マンガシェルフ

**A manga tracker and reader that looks like a visual novel from 2002.**

[![CI](https://github.com/Iwanttohavegoodsleep/manga-shelf/actions/workflows/ci.yml/badge.svg)](https://github.com/Iwanttohavegoodsleep/manga-shelf/actions/workflows/ci.yml)
![.NET 10](https://img.shields.io/badge/.NET-10-2b4fb8)
![SQLite](https://img.shields.io/badge/database-SQLite-2b4fb8)
![JavaScript without a build step](https://img.shields.io/badge/JavaScript-no_build_step-2b4fb8)

[Screenshots](#screenshots) · [Run it](#run-it) · [Put it on a server](#put-it-on-a-server) · [How it works](#how-it-works)

<img src="docs/screenshots/title.png" alt="The title screen: a blue media player with glass blocks, in front of snowy trees" width="850">

</div>

Manga Shelf remembers what you read, how far you got and what you thought of it. Connect a [Suwayomi](https://github.com/Suwayomi/Suwayomi-Server) server, or add your own CBZ files, and you can read the chapters in it too. It is written in C# with ASP.NET Core and SQLite, and the page is plain JavaScript.

## Screenshots

**Your shelf is a memory card.** Each manga has a slot with its cover and a bar for how far you are.

<img src="docs/screenshots/library.png" alt="The library with Chobits, Nana, Grand Blue Dreaming, Kobato and four more, in front of a sunflower field" width="850">

**Each manga opens like a scene in a visual novel**, with its cover as the background and your next chapter as the first choice.

<img src="docs/screenshots/story.png" alt="The story screen for Chobits, offering to read chapter 13" width="850">

**Read the way you like:** two pages like a book, one page, or the whole chapter as one long strip you scroll through.

<img src="docs/screenshots/reader.png" alt="Two pages of Nana side by side in the reader" width="850">

**The player comes in navy, wine and black.**

| Wine, with snow | Black, with petals |
| :---: | :---: |
| <img src="docs/screenshots/wine.png" alt="The wine-coloured player showing Nana"> | <img src="docs/screenshots/black.png" alt="The black player showing Grand Blue Dreaming"> |

**On a phone it fills the screen.**

<p align="center">
  <img src="docs/screenshots/phone-title.png" alt="The title screen on a phone" width="250">
  <img src="docs/screenshots/phone-library.png" alt="The library on a phone" width="250">
  <img src="docs/screenshots/phone-story.png" alt="Kobato on a phone" width="250">
</p>

## What it does

- **Tracks your reading:** status, chapters read, your score and a note. Filter by status and genre, and sort four ways.
- **Finds manga** on AniList and in every reading source at once.
- **Reads chapters** in three layouts, with zoom that stays when you turn the page, autoplay, and your place saved as you read.
- **Saves chapters:** one as CBZ, several as a ZIP, or kept on the server.
- **Plays music** while you read, with a playlist and a moving equaliser.
- **Shares with friends** through a link that switches itself off. Each friend gets a private shelf.

<details>
<summary>Everything you can change in Config</summary>
<br>

37 wallpapers, three player colours, three sound sets, text speed, snow, rain or petals, moving glass blocks or a plain background behind the pages, and an old TV look with scan lines.

<img src="docs/screenshots/config.png" alt="The settings screen, in front of a road lined with hydrangeas" width="850">

</details>

## Run it

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```sh
git clone https://github.com/Iwanttohavegoodsleep/manga-shelf
cd manga-shelf
dotnet run
```

Then open <http://localhost:5188>. The shelf works on its own, and an empty one offers sample manga to try.

**To read in the app**, connect a Suwayomi server with these settings, for example as environment variables. Which sources it has is up to you.

| Setting | Value |
| :--- | :--- |
| `Suwayomi__Url` | Its address, like `http://localhost:4567` |
| `Suwayomi__User` | Its user name, if it has one |
| `Suwayomi__Password` | Its password, if it has one |

**To hear music**, put songs in `data/music` with a `songs.json` beside them. No songs are included.

```json
[{ "name": "My song", "file": "my-song.ogg", "by": "Composer", "length": "2:10" }]
```

## Put it on a server

> [!WARNING]
> There is no login. Anyone who can open your site can change your shelf, so keep it on a private network.

The files in [`deploy/`](deploy) run Manga Shelf with Docker Compose, next to a Suwayomi that is already running in Docker.

```sh
cd deploy
cp example.env .env    # then fill it in
docker compose up -d --build
```

**Let friends in for a few hours.** They get a separate copy that can't reach your shelf.

```sh
./share.sh on 3          # your own Tailscale Funnel address, for 3 hours
./share.sh on 3 random   # a random Cloudflare address instead
./share.sh off
```

The first one needs `PUBLIC_HOST` in `.env`, and a Tailscale login for the `public` container.

**Send chapters from another computer.** `push.py` expects a folder per manga, skips what is already there, and works with Suwayomi's downloads folder.

```sh
tools/push.py FOLDER --to http://your-server:8080
```

## How it works

| Part | Job |
| :--- | :--- |
| `Api/` | The addresses the page calls |
| `Data/` | Every SQL query, database upgrades and guest shelves |
| `Reading/` | Sources, pages, chapter files and the save queue |
| `Services/` | AniList |
| `wwwroot/js/` | One module per screen; `pixels.js` does the old-PC drawing |

Some choices worth explaining:

- **Drawn at 600 × 440.** The player is laid out in old-PC dots and enlarged so that one dot covers a whole number of real ones. Its body, icons, lettering and pointer are drawn in code with ordered dithering.
- **A source has to prove itself.** Some sites list chapters but don't deliver the pictures, so a source is only picked if a page really opens. Locked chapters are left out, and you can switch between sources yourself.
- **Personal data is safe from updates.** Refreshing a manga replaces its AniList details and never touches your progress, score or notes.
- **The browser only talks to this app.** The manga server's password stays on the server. Changes need a header that other websites can't send, and a content security policy blocks inline scripts.
- **Files are not trusted.** Uploads must be real comics, names are cleaned, page sizes are counted while unpacking, and saving stops before the disk is full.

### Tests

```sh
dotnet test tests/MangaShelf.Tests
```

They run the whole site against a stand-in for AniList and for the manga server, so they need no network.

## Credits

- Manga details and covers come from [AniList](https://anilist.co). The covers belong to their publishers.
- The pages in the reader screenshot are from *Nana* by Ai Yazawa, published in English by VIZ Media.
- The fonts are PixelMplus, DotGothic16 and Cinzel ([licences](wwwroot/fonts/LICENSES.txt)).
- The wallpaper photographers and their licences are in [`walls.json`](wwwroot/walls/walls.json), and in the app under Config.
