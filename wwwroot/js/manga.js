/** Facts about the manga on the shelf, and where their chapters come from. */
import { api } from "./dom.js";
import { state } from "./state.js";

/** How far down to look for the character's face on each cover, in percent, by AniList ID. */
const FACES = {
  30107: 33, 118586: 52, 30642: 58, 98263: 28, 86082: 12, 105778: 8, 30001: 0, 30013: 62, 132029: 0, 30002: 42,
  30656: 58, 30025: 50, 53390: 36, 30745: 85, 85135: 58, 31224: 14, 30104: 48, 108556: 34, 65243: 12, 30051: 6,
  34632: 100, 30021: 46, 30028: 80, 30026: 36,
};

export const faceHeight = (manga) => FACES[manga.aniListId] ?? 25;

const covers = new Map();
/** A cover, loaded once and reused by every screen. */
export function coverOf(manga) {
  if (!covers.has(manga.id)) {
    covers.set(manga.id, Object.assign(new Image(), { src: `/api/shelf/${manga.id}/cover` }));
  }
  return covers.get(manga.id);
}

export const placeLabel = (manga) => {
  if (manga.readingStatus === "Completed") return "Completed";
  if (!manga.chaptersRead) return manga.placeKey ? "Just started" : "Not started";
  return `Chapter ${manga.chaptersRead}${manga.chapters ? ` of ${manga.chapters}` : ""}`;
};

export const percentRead = (manga) => {
  if (manga.readingStatus === "Completed") return 100;
  if (manga.chapters) return Math.min(100, (manga.chaptersRead / manga.chapters) * 100);
  return manga.chaptersRead ? 50 : 0;
};

/** Puts a manga the server just changed back into the shelf, keeping the same object everywhere. */
export function updateManga(changed) {
  const known = state.shelf.find((manga) => manga.id === changed.id);
  if (known) return Object.assign(known, changed);
  state.shelf.unshift(changed);
  return changed;
}

export async function setSource(manga, sourceId) {
  updateManga(await api(`/shelf/${manga.id}/source`, { method: "PUT", body: { sourceId } }));
  forgetChapters(manga);
}

// Chapters.

const chapterLists = new Map();

/** The chapter list if it has arrived. After a failure it holds an error and no chapters. */
export const chaptersOf = (manga) => chapterLists.get(manga.id)?.list;

/** Asks for the chapters once. Failures are not kept, so the next call tries again. */
export function loadChapters(manga) {
  const known = chapterLists.get(manga.id);
  if (known && !known.list?.error) return known.promise;

  const entry = {};
  entry.promise = api(`/shelf/${manga.id}/chapters`)
    .catch((error) => ({ source: "", chapters: [], blocked: [], error: error.message }))
    .then((list) => {
      entry.list = list;
      return list;
    });
  chapterLists.set(manga.id, entry);
  return entry.promise;
}

export const forgetChapters = (manga) => chapterLists.delete(manga.id);

export const openChapters = (manga) => chaptersOf(manga)?.chapters ?? [];

/** The chapter to read next: the one with the saved place, or the first unread one. */
export function nextChapter(manga) {
  const open = openChapters(manga);
  return open.find((chapter) => chapter.key === manga.placeKey)
    ?? open.find((chapter) => chapter.number > manga.chaptersRead);
}

export function chapterAfter(manga, chapter) {
  const open = openChapters(manga);
  const index = open.findIndex((other) => other.key === chapter.key);
  // The source may have been changed while reading, so go by number then.
  return index < 0 ? open.find((other) => other.number > chapter.number) : open[index + 1];
}

export const chapterLabel = (chapter) =>
  (chapter.name.length > 34 && chapter.number >= 0 ? `Chapter ${chapter.number}` : chapter.name);

export const countLabel = (count) => (count === 1 ? "1 chapter" : `${count} chapters`);
