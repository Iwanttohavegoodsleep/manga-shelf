#!/usr/bin/env python3
"""Sends downloaded chapters from this computer to Manga Shelf.

    ./push.py                        the usual Suwayomi downloads folder
    ./push.py FOLDER                 another folder
    ./push.py FOLDER --manga Chobits only this one
    ./push.py FOLDER --dry-run       only show what would be sent

It looks for a folder per manga, with one CBZ file or one folder of pictures per chapter.
Chapters that are on the server already are skipped, so it can be run again at any time.
"""
import argparse
import json
import os
import re
import shutil
import sys
import tempfile
import urllib.error
import urllib.parse
import urllib.request
import zipfile
from pathlib import Path

PICTURES = {".jpg", ".jpeg", ".png", ".webp", ".gif", ".avif"}
COMICS = {".cbz", ".zip"}
USUAL_FOLDER = Path.home() / ".local/share/Tachidesk/downloads"


def plain(text):
    """Letters and digits only, because folder names lose signs such as ':'."""
    return "".join(c for c in text.lower() if c.isalnum())


def in_order(path):
    """Sorts chapter 2 before chapter 10."""
    return [int(part) if part.isdigit() else part for part in re.split(r"(\d+)", path.name.lower())]


class Shelf:
    def __init__(self, address):
        self.address = address.rstrip("/")

    def call(self, method, path, body=None, file=None):
        headers = {"X-Manga-Shelf": "1"}
        data = None
        if body is not None:
            data, headers["Content-Type"] = json.dumps(body).encode(), "application/json"
        elif file is not None:
            data, headers["Content-Length"] = file, str(os.fstat(file.fileno()).st_size)
            headers["Content-Type"] = "application/octet-stream"
        request = urllib.request.Request(f"{self.address}/api{path}", data, headers, method=method)
        try:
            with urllib.request.urlopen(request, timeout=300) as response:
                return json.loads(response.read() or "null")
        except urllib.error.HTTPError as error:
            try:
                message = json.loads(error.read())["error"]
            except (ValueError, KeyError, TypeError):
                message = f"error {error.code}"
            raise RuntimeError(message) from None
        except OSError as error:
            raise SystemExit(f"Can't reach {self.address}. Is Tailscale on? ({error})") from None

    def find(self, title, may_add):
        """The manga with this name on the shelf. If it isn't there, adds it from AniList."""
        name = plain(title)
        for manga in self.call("GET", "/shelf"):
            if name in map(plain, [manga["title"], *manga["altTitles"].split("\n")]):
                return manga
        for result in self.call("GET", "/search?q=" + urllib.parse.quote(title[:100])):
            if result["aniListId"] and plain(result["title"]) == name:
                return self.call("POST", "/shelf", {"aniListId": result["aniListId"]}) if may_add else result
        return None


def is_chapter(path):
    if path.is_file():
        return path.suffix.lower() in COMICS
    return path.is_dir() and any(file.suffix.lower() in PICTURES for file in path.iterdir())


def find_mangas(folder):
    """Every folder that has chapters directly inside, by name."""
    mangas = {}
    for current, folders, _ in os.walk(folder):
        path = Path(current)
        chapters = [child for child in path.iterdir() if not child.name.startswith(".") and is_chapter(child)]
        if chapters:
            mangas.setdefault(path.name, []).extend(chapters)
            folders.clear()
    return {name: sorted(chapters, key=in_order) for name, chapters in sorted(mangas.items())}


def open_comic(chapter):
    """The chapter as an open CBZ file."""
    if chapter.is_file():
        return chapter.open("rb")
    file = tempfile.TemporaryFile()
    with zipfile.ZipFile(file, "w") as archive:
        for page in sorted(chapter.iterdir(), key=in_order):
            if page.suffix.lower() in PICTURES:
                archive.write(page, page.name)
    file.seek(0)
    return file


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("folder", nargs="?", type=Path, default=USUAL_FOLDER)
    parser.add_argument("--manga", help="only the manga with this in its name")
    parser.add_argument("--dry-run", action="store_true", help="only show what would be sent")
    parser.add_argument("--to", default=os.environ.get("MANGA_SHELF", "http://localhost:8080"), help="the site's address")
    options = parser.parse_args()
    if not options.folder.is_dir():
        sys.exit(f"There's no folder at {options.folder}.")

    shelf = Shelf(options.to)
    sent = skipped = 0
    problems = []
    for title, chapters in find_mangas(options.folder).items():
        if options.manga and plain(options.manga) not in plain(title):
            continue
        try:
            manga = shelf.find(title, may_add=not options.dry_run)
        except RuntimeError as error:
            problems.append(f"{title}: {error}")
            continue
        if not manga:
            problems.append(f"{title}: not found. Add it on the site first, or rename the folder to its name there.")
            continue

        known = set()
        if "id" in manga:
            lines = shelf.call("GET", f"/shelf/{manga['id']}/chapters")["chapters"]
            known = {plain(line["name"]) for line in lines if line["isSaved"]}
        for number, chapter in enumerate(chapters, 1):
            name = chapter.stem if chapter.is_file() else chapter.name
            if plain(name) in known or plain(name[:80]) in known:
                skipped += 1
                continue
            print(f"\r{title}: {number} of {len(chapters)}  {name}"[: shutil.get_terminal_size().columns].ljust(60), end="", flush=True)
            if not options.dry_run:
                try:
                    with open_comic(chapter) as file:
                        shelf.call("POST", f"/shelf/{manga['id']}/files?name=" + urllib.parse.quote(name + ".cbz"), file=file)
                except RuntimeError as error:
                    problems.append(f"{title}, {name}: {error}")
                    if "disk" in str(error):
                        break
                    continue
            sent += 1
        print()

    print(f"{'Would send' if options.dry_run else 'Sent'} {sent}. Already there: {skipped}.")
    for problem in problems:
        print("  Problem:", problem)
    sys.exit(1 if problems else 0)


if __name__ == "__main__":
    main()
