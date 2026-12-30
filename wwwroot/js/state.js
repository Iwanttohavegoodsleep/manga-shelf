/** What the player is showing, shared by all screens. Preferences live in this browser only. */

const STORAGE_KEY = "manga-shelf";

let stored = {};
try {
  stored = JSON.parse(localStorage.getItem(STORAGE_KEY) ?? "{}");
} catch {
  // Storage is blocked or damaged, so start with the defaults.
}

export const isFirstVisit = !stored.settings;

export const settings = {
  skin: "navy",
  soundKit: "glass",
  weather: "snow",
  textSpeed: "Normal",
  tvLook: "all",
  wallpaper: "random",
  lastRandomWallpaper: "",
  song: "",
  playMode: "one",
  musicOn: true,
  musicVolume: 70,
  soundVolume: 80,
  volume: 70,
  /** How the reader shows pages: "one", "two" or "strip". */
  layout: "two",
  stripZoom: 1,
  /** Behind the pages: "animated" glass blocks, or "blank" without them. */
  readerBackground: "animated",
  knowsReader: false,
  ...stored.settings,
};

if (settings.tvLines === false) settings.tvLook = "off"; // It was only on or off up to version 3.1.
delete settings.tvLines;
if (settings.onePage) settings.layout = "one"; // It was only on or off up to version 3.2.
delete settings.onePage;
if (settings.song === "Auto") Object.assign(settings, { song: "", playMode: "one" }); // Up to version 3.0.

export const state = {
  /** Every manga on the shelf, newest first. */
  shelf: [],
  /** The manga on the story screen, or undefined when the shelf is empty. */
  current: undefined,
  lastMangaId: stored.lastMangaId,
  screen: "title",
  isGuest: false,
  canRead: false,
  /** How many real pixels one drawn pixel covers. */
  scale: 2,
};

export function savePreferences() {
  try {
    const lastMangaId = state.current?.id ?? state.lastMangaId;
    localStorage.setItem(STORAGE_KEY, JSON.stringify({ settings, lastMangaId }));
  } catch {
    // Preferences just won't be remembered.
  }
}
