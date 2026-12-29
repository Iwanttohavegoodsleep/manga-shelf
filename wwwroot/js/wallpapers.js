/** The photo behind the player. Real photos, drawn with fewer colours to suit an old PC. */
import { $, focusQuietly, isTall, escapeHtml } from "./dom.js";
import { settings, state, savePreferences, isFirstVisit } from "./state.js";
import { readableContext, dither, drawCover, whenLoaded } from "./pixels.js";

const RANDOM = "random";
const FIRST_VISIT = "snowtrees";
/** "Random" picks from these, never the same one twice in a row. */
const FAVOURITES = ["hydrangea", "sunflowers", "snowblue", "rain", "hydfence", "snowtrees"];

/** How far down each photo to look when it doesn't fit, in percent. The middle if it isn't listed. */
const HEIGHTS = { summer: 62, fields: 70, tower: 62, fireworks: 80, sunflowers: 70 };

const photos = new Map();
let list = [];

const choices = FAVOURITES.filter((id) => id !== settings.lastRandomWallpaper);
settings.lastRandomWallpaper = isFirstVisit ? FIRST_VISIT : choices[Math.floor(Math.random() * choices.length)];
savePreferences();

const currentId = () => (settings.wallpaper === RANDOM ? settings.lastRandomWallpaper : settings.wallpaper);

export async function loadWallpapers() {
  list = await (await fetch("/walls/walls.json")).json();
  if (settings.wallpaper !== RANDOM && !list.some((photo) => photo.id === settings.wallpaper)) {
    settings.wallpaper = RANDOM;
    drawWallpaper();
  }
}

export const wallpaperName = () => list.find((photo) => photo.id === settings.wallpaper)?.name ?? "Random";

export const wallpaperCredits = () => list
  .map((photo) => `<a href="${photo.page}" target="_blank" rel="noopener noreferrer">${escapeHtml(photo.name)}</a>
    by ${escapeHtml(photo.by)} (${escapeHtml(photo.license)})`)
  .join(", ");

export function drawWallpaper() {
  const id = currentId();
  if (!photos.has(id)) photos.set(id, Object.assign(new Image(), { src: `/walls/${id}.jpg` }));
  const photo = photos.get(id);
  whenLoaded(photo, () => {
    if (id !== currentId()) return; // Another one was picked while this was loading.
    const canvas = $("wallpaper");
    canvas.width = Math.ceil(innerWidth / state.scale);
    canvas.height = Math.ceil(innerHeight / state.scale);
    canvas.style.width = `${canvas.width * state.scale}px`;
    canvas.style.height = `${canvas.height * state.scale}px`;

    // The tower would hide behind the player, so it is moved to the side.
    const isTower = id === "tower";
    const context = readableContext(canvas);
    drawCover(context, photo, canvas.width, canvas.height, {
      x: isTower ? (isTall() ? 20 : 67) : 50,
      y: HEIGHTS[id] ?? 50,
      zoom: isTower ? 1.3 : 1,
      filter: "saturate(1.15) contrast(1.05)",
    });
    dither(context, canvas.width, canvas.height, 28);
  });
}

export function chooseWallpaper(id) {
  settings.wallpaper = id;
  savePreferences();
  drawWallpaper();
  for (const button of $("wallpaper-list").querySelectorAll("button")) {
    button.setAttribute("aria-pressed", button.dataset.wallpaper === id);
  }
}

export function openWallpapers() {
  const groups = Map.groupBy(list, (photo) => photo.group);
  const button = (id, content) =>
    `<button data-wallpaper="${id}" aria-pressed="${settings.wallpaper === id}">${content}</button>`;
  $("wallpaper-list").innerHTML =
    `<li class="wide">${button(RANDOM, "Random: a new one each visit")}</li>`
    + [...groups].map(([name, group]) => `<li class="group">${escapeHtml(name)}</li>`
      + group.map((photo) =>
        `<li>${button(photo.id, `<img src="/walls/t-${photo.id}.jpg" alt="">${escapeHtml(photo.name)}`)}</li>`).join(""),
    ).join("");
  $("wallpapers").hidden = false;
  focusQuietly($("wallpaper-list").querySelector("[aria-pressed=true]"));
}

export function closeWallpapers() {
  $("wallpapers").hidden = true;
  document.dispatchEvent(new Event("preferences-changed"));
  focusQuietly($("choose-wallpaper"));
}
