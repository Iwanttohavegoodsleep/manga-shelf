/** Starts the app and connects buttons, keys and screens. */
import { $, api, calm, focusQuietly, isTall, tell } from "./dom.js";
import { settings, state, savePreferences } from "./state.js";
import { forgetSilverText } from "./pixels.js";
import { applyVolume, audioContext, play, playHover, playPowerOn, startAudio } from "./sounds.js";
import {
  chooseSong, closePlaylist, nextMode, seekTo, setMusicVolume, setSongs, startMusic, stepSong, stopMusic,
  toggleMusic, togglePlaylist, updateMusic,
} from "./music.js";
import { chooseWallpaper, closeWallpapers, loadWallpapers, openWallpapers } from "./wallpapers.js";
import { changeReaderBackground, drawBody, drawReaderBackground, fitPlayer, startMoving, startWeather } from "./player.js";
import { chaptersOf, nextChapter, openChapters } from "./manga.js";
import {
  continueText, drawChoices, drawTitleBar, loadShelf, read, say, showManga, tellStory, toggleText,
} from "./story.js";
import {
  drawLibrary, isSelected, mangaInSlot, resetGenre, select, selectedManga, setFilter, slots, turnLibraryPage,
} from "./library.js";
import { openResult, search } from "./search.js";
import { deleteFiles, openSaves, removeJob, saveChapters } from "./saves.js";
import { drawConfig } from "./config.js";
import {
  closeRecord, openRecord, refreshDetails, removeManga, saveRecord, setScore, setStatus, stepChapters,
} from "./record.js";
import {
  addFiles, closeChapterList, goToChapter, openChapterList, pickChapter, pickSource, saveOne, saveSeveral, showList,
  showSaveSeveral, turnAround,
} from "./chapters.js";
import {
  cancelLoading, closeReader, finishAndClose, focusPages, goToPage, isPageTurning, isReading, leaveReader, nextLayout,
  readAgain, readingChapter, readNext, refit, savePlace, savePlaceNow, toggleAuto, turnPage,
} from "./reader.js";
import { isStrip, scrollStrip } from "./strip.js";
import { resetZoom, toggleZoom, zoomBy } from "./zoom.js";

// Screens.

function showScreen(name) {
  if (name === "story" && !state.current) name = "library"; // Nothing to show on an empty shelf.
  const wasStory = state.screen === "story";
  state.screen = name;
  document.querySelectorAll("[data-pane]").forEach((pane) => (pane.hidden = pane.dataset.pane !== name));
  document.querySelectorAll("#menu button").forEach((button) =>
    button.setAttribute("aria-current", button.dataset.screen === name));
  if (name === "story" && !wasStory) showManga(state.current);
  if (name === "library") drawLibrary();
  if (name === "saves") openSaves();
  if (name === "config") drawConfig();
  if (name === "search" && !isTall()) focusQuietly($("search-text"));
}

function showStory(manga) {
  state.current = manga;
  if (state.screen === "story") showManga(manga);
  else showScreen("story");
}

function skipManga() {
  const { shelf } = state;
  showStory(shelf[(shelf.indexOf(state.current) + 1) % shelf.length]);
}

/** Redraws whatever shows something about a manga that changed. */
function redrawShelf() {
  resetGenre();
  drawTitleBar();
  if (state.screen === "library") drawLibrary();
  if (state.screen === "story") drawChoices();
}

document.addEventListener("shelf-changed", redrawShelf);
document.addEventListener("manga-removed", () => {
  redrawShelf();
  if (state.screen === "story") showScreen("library");
});
document.addEventListener("preferences-changed", () => {
  savePreferences();
  if (state.screen === "config" && !isReading()) drawConfig();
});

function applySettings() {
  drawBody();
  document.body.classList.toggle("tv-lines", settings.tvLook === "pictures");
  document.body.classList.toggle("tv-all", settings.tvLook === "all");
  $("volume").value = settings.volume;
  $("volume").style.setProperty("--filled", `${settings.volume}%`);
  applyVolume();
  startWeather();
}

function changeSetting({ setting, value }) {
  settings[setting] = { true: true, false: false }[value] ?? value;
  savePreferences();
  applySettings();
  if (setting === "musicOn") updateMusic();
  if (setting === "soundKit") play("ok");
  drawConfig();
  focusQuietly($("settings").querySelector(`[data-setting="${setting}"][data-value="${value}"]`));
}

function toggleMusicEverywhere() {
  toggleMusic();
  if (state.screen === "config" && !isReading()) drawConfig();
}

async function changeWholeShelf(button, path) {
  button.disabled = true;
  try {
    await api(path, { method: "POST" });
    state.current = undefined;
    await loadShelf();
    showScreen("library");
  } catch (error) {
    tell(error.message);
  } finally {
    button.disabled = false;
  }
}

async function downloadNextChapter() {
  const manga = state.current;
  const chapter = nextChapter(manga) ?? openChapters(manga)[0];
  if (!chapter) {
    say(chaptersOf(manga) ? "There is no chapter to download." : "I'm still looking for the chapters. One moment.");
  } else if (await saveChapters(manga, [chapter])) {
    say("Downloading this chapter. You can keep reading.");
  }
}

async function downloadOpenChapter() {
  if (await saveChapters(state.current, [readingChapter()])) {
    tell("Downloading this chapter. You can keep reading.");
  }
}

// Power.

function powerOn() {
  const start = $("start");
  if (start.classList.contains("on")) {
    enter();
    return;
  }
  if (!audioContext()) {
    startAudio();
    startMusic();
  }
  applyVolume();
  start.classList.add("on");
  audioContext().resume();
  if (calm) {
    play("start");
    enter();
    return;
  }
  // Give the sound a moment to wake up.
  setTimeout(playPowerOn, 60);
  setTimeout(() => start.classList.contains("on") && play("start"), 960);
  setTimeout(enter, 4300);
}

function enter() {
  const start = $("start");
  if (!start.classList.contains("on") || start.classList.contains("off")) return;
  start.classList.add("off");
  start.tabIndex = -1;
  $("player").hidden = false;
  fitPlayer();
  showScreen("title");
  updateMusic();
  setTimeout(() => {
    start.hidden = true;
    focusQuietly(document.querySelector("#title nav button"));
  }, calm ? 0 : 750);
}

function powerOff() {
  if (document.fullscreenElement) document.exitFullscreen();
  stopMusic();
  const start = $("start");
  $("player").hidden = true;
  start.classList.remove("on", "off");
  start.hidden = false;
  start.tabIndex = 0;
  focusQuietly(start);
}

function showPlayer(isVisible) {
  $("player").hidden = !isVisible;
  $("restore").hidden = isVisible;
  focusQuietly($(isVisible ? "minimise" : "restore"));
}

function toggleFullScreen() {
  if (document.fullscreenElement) document.exitFullscreen();
  else document.documentElement.requestFullscreen?.().catch(() => {});
}

function closeMessage() {
  $("message").hidden = true;
  if (isReading()) focusPages();
}

// Buttons, by ID and by data attribute.

const buttons = {
  start: powerOn,
  "power-off": powerOff,
  minimise: () => showPlayer(false),
  restore: () => showPlayer(true),
  maximise: toggleFullScreen,

  read,
  "choose-chapter": () => openChapterList(state.current),
  "tell-story": tellStory,
  "quick-download": downloadNextChapter,
  "quick-skip": skipManga,
  "quick-log": tellStory,
  "quick-note": () => openRecord(state.current),
  "edit-selected": () => openRecord(selectedManga()),
  "add-sample": (button) => changeWholeShelf(button, "/shelf/sample"),
  "reset-shelf": (button) => changeWholeShelf(button, "/shelf/reset"),

  "song-prev": () => stepSong(-1),
  "song-next": () => stepSong(1),
  "music-toggle": toggleMusicEverywhere,
  "reader-music": toggleMusicEverywhere,
  "playlist-toggle": toggleMusicEverywhere,
  mode: nextMode,
  "playlist-mode": nextMode,
  song: togglePlaylist,
  "open-playlist": togglePlaylist,
  "choose-song": togglePlaylist,
  "reader-songs": togglePlaylist,
  "playlist-close": closePlaylist,

  "choose-wallpaper": openWallpapers,
  "wallpapers-close": closeWallpapers,

  "chapter-order": turnAround,
  "chapters-close": closeChapterList,
  "save-several": showSaveSeveral,
  "save-back": showList,
  "save-to-pc": () => saveSeveral(false),
  "save-on-server": () => saveSeveral(true),
  "add-files": () => $("file-picker").click(),

  "record-close": closeRecord,
  "record-refresh": refreshDetails,
  "record-remove": removeManga,

  "reader-chapters": () => openChapterList(state.current),
  "reader-auto": toggleAuto,
  "reader-pages": nextLayout,
  "reader-background": changeReaderBackground,
  "reader-zoom": toggleZoom,
  "reader-save": savePlace,
  "reader-download": downloadOpenChapter,
  "reader-close": () => closeReader(),
  "read-next": readNext,
  "finish-close": finishAndClose,
  "read-again": readAgain,

  "loading-cancel": cancelLoading,
  "message-ok": closeMessage,
};

const dataButtons = {
  screen: showScreen,
  filter: setFilter,
  page: (step) => turnLibraryPage(Number(step)),
  slot: (index) => openSlot(Number(index)),
  slotChapters: (index) => openChapterList(mangaInSlot(index)),
  result: async (_, button) => {
    const manga = await openResult(button);
    if (manga && state.screen === "search") showStory(manga);
  },
  removeJob,
  deleteFiles: (_, button) => deleteFiles(button),
  setting: (_, button) => changeSetting(button.dataset),
  song: (name) => {
    chooseSong(name);
    focusQuietly($("song-list").querySelector("[aria-checked=true]"));
  },
  wallpaper: chooseWallpaper,
  chapter: (index) => pickChapter(Number(index), showStory),
  saveChapter: (_, button) => saveOne(button),
  status: setStatus,
  score: (value) => setScore(Number(value)),
  chapterStep: (step) => stepChapters(Number(step)),
  turn: (direction) => turnPage(Number(direction)),
};

/** On phones the first tap only selects, because there is no mouse to hover with. */
function openSlot(index) {
  if (isTall() && !isSelected(index)) select(index);
  else showStory(mangaInSlot(index));
}

const BACK_BUTTONS = new Set([
  "reader-close", "message-ok", "playlist-close", "chapters-close", "wallpapers-close", "loading-cancel",
  "record-close", "save-back",
]);
const READER_TOOLS = new Set([
  "reader-music", "reader-auto", "reader-pages", "reader-zoom", "reader-save", "reader-download",
  "reader-background",
]);
const PAGE_ACTIONS = ["turn", "page", "filter", "chapterStep"];

document.addEventListener("click", (event) => {
  const button = event.target.closest("button");

  // A click beside the playlist closes it.
  const keepsPlaylist = "#songs, #song, #open-playlist, #reader-songs, #choose-song, .key, #mode, input";
  if (!$("songs").hidden && !event.target.closest(keepsPlaylist)) {
    closePlaylist();
    if (!button) return;
  }

  if (!button) {
    if (event.target.closest("#talk")) {
      continueText();
    } else if (event.target.closest("#story")) {
      play("page");
      toggleText();
    }
    return;
  }

  if (button.getAttribute("aria-disabled") === "true") {
    play("error");
    read();
    return;
  }

  const { id, dataset } = button;
  const isPageAction = id === "quick-skip" || PAGE_ACTIONS.some((name) => name in dataset);
  if (id !== "start") play(BACK_BUTTONS.has(id) ? "back" : isPageAction ? "page" : "ok");
  for (const [name, value] of Object.entries(dataset)) {
    if (Object.hasOwn(dataButtons, name)) dataButtons[name](value, button);
  }
  if (Object.hasOwn(buttons, id)) buttons[id](button);
  // After a click, the space bar should move through the pages instead of pressing the same button again.
  if (event.detail && READER_TOOLS.has(id)) focusPages();
});

document.addEventListener("pointerover", (event) => {
  const button = event.target.closest("button");
  if (event.pointerType !== "mouse" || !button || button.id === "start" || button.contains(event.relatedTarget)) return;
  playHover();
  if (button.dataset.slot) select(Number(button.dataset.slot));
});

document.addEventListener("focusin", (event) => {
  const { slot } = event.target.dataset ?? {};
  if (slot && !isTall() && !isSelected(Number(slot))) select(Number(slot));
});

// Forms and sliders.

const onSubmit = (id, action) => $(id).addEventListener("submit", (event) => {
  event.preventDefault();
  action();
});
onSubmit("search-form", () => {
  const text = $("search-text").value.trim();
  if (text) search(text);
});
onSubmit("chapter-search", () => goToChapter({ andFocus: true }));
onSubmit("record", saveRecord);
$("source").addEventListener("change", (event) => pickSource(Number(event.target.value)));
$("chapter-number").addEventListener("input", () => goToChapter());

$("file-picker").addEventListener("change", async (event) => {
  await addFiles([...event.target.files]);
  event.target.value = "";
});

$("seek").addEventListener("input", (event) => {
  event.target.style.setProperty("--filled", `${event.target.value / 10}%`);
  seekTo(event.target.value / 1000);
});

document.addEventListener("input", ({ target }) => {
  const key = target.id === "volume" ? "volume" : target.dataset.slider;
  if (!key) return;
  settings[key] = Number(target.value);
  target.style.setProperty("--filled", `${target.value}%`);
  applyVolume();
  setMusicVolume();
  savePreferences();
});

$("page-slider").addEventListener("change", (event) => goToPage(Number(event.target.value)));

// Keyboard. The window on top gets the keys.

const ARROWS = { ArrowRight: 1, ArrowLeft: -1, ArrowDown: 1, ArrowUp: -1 };

function stepFocus(items, step) {
  const next = items[items.indexOf(document.activeElement) + step];
  if (!next) return;
  focusQuietly(next);
  if (next.closest(".list")) next.scrollIntoView({ block: "nearest" });
  playHover();
}

const listButtons = (id, selector = "button:enabled") => [...$(id).querySelectorAll(selector)];

/** Windows that keep the focus inside, from top to bottom, with how to close them. */
const windows = [
  { id: "message", close: closeMessage },
  { id: "wallpapers", close: closeWallpapers, list: "wallpaper-list", columns: 3 },
  { id: "songs", close: closePlaylist, list: "song-list" },
  { id: "record", close: closeRecord },
  { id: "chapters", close: closeChapterList, list: "chapter-list", items: "[data-chapter]:enabled" },
];

function handleWindowKey(event, { id, close, list, columns = 1, items }) {
  if (event.key === "Escape") {
    play("back");
    close();
  } else if (event.key === "Tab") {
    const stops = listButtons(id, "button:enabled, input, select, textarea").filter((element) => element.offsetParent);
    const edge = event.shiftKey ? stops[0] : stops.at(-1);
    if (document.activeElement === edge || !$(id).contains(document.activeElement)) {
      event.preventDefault();
      focusQuietly(event.shiftKey ? stops.at(-1) : stops[0]);
    }
  } else if (list && $(list).contains(event.target) && event.key in ARROWS) {
    const isAcross = event.key === "ArrowLeft" || event.key === "ArrowRight";
    if (isAcross && columns === 1) return;
    event.preventDefault();
    stepFocus(listButtons(list, items), ARROWS[event.key] * (isAcross ? 1 : columns));
  }
}

const READER_KEYS = {
  ArrowLeft: () => turnPage(1),
  PageDown: () => turnPage(1),
  ArrowRight: () => turnPage(-1),
  ArrowDown: () => isStrip() && scrollStrip(1, 0.2),
  ArrowUp: () => isStrip() && scrollStrip(-1, 0.2),
  PageUp: () => turnPage(-1),
  z: toggleZoom,
  "+": () => zoomBy(1.25),
  "=": () => zoomBy(1.25),
  "-": () => zoomBy(1 / 1.25),
  0: resetZoom,
  Escape: () => {
    play("back");
    leaveReader();
  },
};

function handleReaderKey(event) {
  if (event.target.id === "page-slider" && event.key in ARROWS) return;
  if (event.key === " " && event.target.tagName !== "BUTTON") {
    event.preventDefault();
    turnPage(1);
  } else if (Object.hasOwn(READER_KEYS, event.key)) {
    event.preventDefault();
    READER_KEYS[event.key]();
  }
}

function handlePlayerKey(event) {
  if (event.key === "Escape") {
    play("back");
    showScreen({ title: "title", story: "library" }[state.screen] ?? "story");
  } else if (event.key === "Tab") {
    setTimeout(playHover);
  } else if (event.key in ARROWS && !["INPUT", "SELECT"].includes(event.target.tagName)) {
    event.preventDefault();
    const isVertical = event.key === "ArrowUp" || event.key === "ArrowDown";
    if (event.target.dataset.slot) {
      stepFocus(slots(), ARROWS[event.key] * (isVertical ? (isTall() ? 3 : 4) : 1));
      return;
    }
    const items = [...document.querySelectorAll(`[data-pane=${state.screen}] button, #menu button`)]
      .filter((button) => button.offsetParent && !button.disabled);
    if (items.includes(document.activeElement)) stepFocus(items, ARROWS[event.key]);
    else focusQuietly(items[0]);
    document.activeElement.closest(".body")?.contains(document.activeElement)
      && document.activeElement.scrollIntoView({ block: "nearest" });
  }
}

document.addEventListener("keydown", (event) => {
  if (!$("start").hidden || !$("restore").hidden) return;
  if (!$("loading").hidden) {
    if (event.key === "Escape") cancelLoading();
    else if (event.key !== "Enter" && event.key !== " ") event.preventDefault();
    return;
  }
  const open = windows.find(({ id }) => !$(id).hidden);
  if (open) {
    handleWindowKey(event, open);
    return;
  }
  const isTyping = event.target.matches("input:not([type=range]), textarea");
  if (event.ctrlKey || event.metaKey || event.altKey) return;
  if (event.key.toLowerCase() === "m" && !isTyping) {
    toggleMusicEverywhere();
    play("ok");
  } else if (isReading()) {
    handleReaderKey(event);
  } else {
    handlePlayerKey(event);
  }
});

// Size and leaving.

addEventListener("resize", () => {
  fitPlayer();
  if (state.screen === "library" && !$("player").hidden) drawLibrary();
  if (isReading() && !isPageTurning()) {
    drawReaderBackground();
    refit();
  }
});
addEventListener("pagehide", savePlaceNow);

// Start.

async function begin() {
  fitPlayer();
  applySettings();
  startMoving();

  // Lettering and icons need the pixel fonts, so everything is fitted again when they are here.
  const fonts = ["900 20px Cinzel", "16px DotGothic16", "12px Pixel12", "700 12px Pixel12", "10px Pixel10", "700 10px Pixel10"];
  Promise.all(fonts.map((font) => document.fonts.load(font, "Aあ"))).then(() => {
    forgetSilverText();
    fitPlayer();
  });
  loadWallpapers();

  try {
    const [app] = await Promise.all([api("/app"), loadShelf()]);
    state.isGuest = app.isGuest;
    state.canRead = app.canRead;
    setSongs(app.songs);
    $("quick-download").hidden = $("reader-download").hidden = app.isGuest;
    $("edition").textContent = app.isGuest ? "Guest shelf: only you see your changes" : "Version 3";
    updateMusic();
    if (state.screen !== "title") showScreen(state.screen);
  } catch (error) {
    tell(error.message);
  }
}

begin();
