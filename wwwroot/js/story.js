/** The story screen: the manga's cover as a scene, a text box, and choices. */
import { $, api, calm, isTall, escapeHtml, focusQuietly } from "./dom.js";
import { settings, state, savePreferences } from "./state.js";
import { drawCover, makeCanvas, silverText, whenLoaded } from "./pixels.js";
import { play, playChapterDone } from "./sounds.js";
import {
  chapterLabel, chaptersOf, coverOf, faceHeight, loadChapters, nextChapter, openChapters, placeLabel,
} from "./manga.js";
import { openReader } from "./reader.js";

const LETTER_TIME = { Slow: 55, Normal: 26, Instant: 0 };

// The picture.

const scene = makeCanvas(1, 1); // The picture as it should end up, kept for the change effect.
const blocks = makeCanvas(1, 1);
let sceneChange = 0;

function paintScene(manga) {
  const art = $("art");
  scene.width = art.width;
  scene.height = art.height;
  drawCover(scene.getContext("2d"), coverOf(manga), art.width, art.height, { y: faceHeight(manga) });
}

/** Copies the scene to the screen, in blocks if size is above 1. */
function showScene(size) {
  const art = $("art");
  const context = art.getContext("2d");
  if (size < 2) {
    context.imageSmoothingEnabled = true;
    context.drawImage(scene, 0, 0);
    return;
  }
  const block = Math.round(size * art.width / $("weather").width);
  blocks.width = Math.ceil(art.width / block);
  blocks.height = Math.ceil(art.height / block);
  blocks.getContext("2d").drawImage(scene, 0, 0, blocks.width, blocks.height);
  context.imageSmoothingEnabled = false;
  context.drawImage(blocks, 0, 0, blocks.width * block, blocks.height * block);
}

/** Changes the picture through big blocks, the way old games did. */
function changeScene(manga) {
  const change = ++sceneChange;
  whenLoaded(coverOf(manga), () => {
    if (change !== sceneChange) return;
    if (calm || scene.width === 1) {
      paintScene(manga);
      showScene(1);
      return;
    }
    const started = performance.now();
    let isNew = false;
    const step = () => {
      if (change !== sceneChange) return;
      const progress = (performance.now() - started) / 640;
      if (progress >= 0.5 && !isNew) {
        paintScene(manga);
        isNew = true;
      }
      if (progress >= 1) {
        showScene(1);
        return;
      }
      showScene(Math.max(1, Math.round(6 * (1 - Math.abs(progress * 2 - 1))) * 6));
      setTimeout(step, 45);
    };
    step();
  });
}

document.addEventListener("art-resized", () => {
  sceneChange++;
  const manga = state.current;
  if (manga && state.screen === "story") {
    whenLoaded(coverOf(manga), () => {
      paintScene(manga);
      showScene(1);
    });
  }
});

// The text box.

let typing = 0;
let boxes = [];
let box = 0;

function type(text) {
  clearInterval(typing);
  const time = LETTER_TIME[settings.textSpeed];
  if (calm || !time) {
    finishTyping(text);
    return;
  }
  $("more").hidden = true;
  $("line").textContent = "";
  let length = 0;
  typing = setInterval(() => {
    $("line").textContent = text.slice(0, ++length);
    if (length >= text.length) finishTyping(text);
  }, time);
}

function finishTyping(text = boxes[box]) {
  clearInterval(typing);
  typing = 0;
  $("line").textContent = text;
  $("more").hidden = false;
}

/** Says something, split over several boxes if it is long. */
export function say(text) {
  const limit = isTall() ? 112 : 122;
  boxes = [""];
  for (const word of text.split(/\s+/)) {
    if (`${boxes.at(-1)} ${word}`.length > limit) boxes.push("");
    boxes[boxes.length - 1] = `${boxes.at(-1)} ${word}`.trim();
  }
  box = 0;
  type(boxes[0]);
}

/** A click on the text box: finish the line, then go to the next one. */
export function continueText() {
  if (typing) {
    finishTyping();
    return;
  }
  play("page");
  if (++box < boxes.length) type(boxes[box]);
  else say("What will you do?");
}

/** A click on the picture hides everything in front of it, or brings it back. */
export function toggleText(isHidden = $("talk").style.visibility !== "hidden") {
  for (const id of ["choices", "talk", "shade"]) $(id).style.visibility = isHidden ? "hidden" : "";
}

// Choices.

function readChoice(manga) {
  const list = chaptersOf(manga);
  if (!list) return "Looking for chapters...";
  if (list.error) return "Try to connect again";
  const next = nextChapter(manga);
  if (next) {
    // Use the longest wording that still fits on the bar.
    const page = next.key === manga.placeKey && manga.placePage > 1 ? manga.placePage : 0;
    const name = chapterLabel(next);
    const short = page ? `, p. ${page}` : "";
    const wordings = [
      `Read ${name}${page ? `, page ${page}` : ""}`,
      `Read ${name}${short}`,
      `Read ${name.replace(" (preview)", "")}${short}`,
      next.number >= 0 ? `Read chapter ${next.number}${short}` : "Read the next chapter",
    ];
    return wordings.find((text) => text.length <= (isTall() ? 28 : 33)) ?? wordings.at(-1);
  }
  if (!openChapters(manga).length) return "No chapters found";
  return "Read again from the start";
}

export function drawChoices() {
  const manga = state.current;
  if (!manga) return;
  const list = chaptersOf(manga);
  const isWaiting = !list || (!list.error && !openChapters(manga).length);
  $("choices").innerHTML = `
    <button id="read" ${isWaiting ? 'aria-disabled="true"' : ""}>${escapeHtml(readChoice(manga))}</button>
    <button id="choose-chapter">Choose chapter or source</button>
    <button id="tell-story">Remember the story so far</button>
    <button data-screen="library">Choose another manga</button>`;
  drawTitleBar();
}

export function drawTitleBar() {
  const manga = state.current;
  $("now").textContent = manga ? `- [ ${manga.title} ]  ${placeLabel(manga)}` : "";
}

export const tellStory = () => say(state.current.description || "No story summary for this one.");

// Opening a manga.

export function showManga(manga) {
  state.current = manga;
  savePreferences();
  toggleText(false);
  $("name").textContent = manga.title;
  changeScene(manga);
  say(manga.chaptersRead || manga.placeKey ? "Welcome back. What will you do?" : "A new story. What will you do?");
  connect(manga);
}

/** Looks for the chapters and updates the choices when they arrive. */
export async function connect(manga) {
  drawChoices();
  const promise = loadChapters(manga);
  drawChoices();
  const list = await promise;
  if (manga !== state.current) return;
  const hadFocus = document.activeElement?.id === "read";
  drawChoices();
  if (hadFocus) focusQuietly($("read"));
}

/** The first choice: read on, or explain why that isn't possible. */
export function read() {
  const manga = state.current;
  const list = chaptersOf(manga);
  if (!list) {
    say("I'm still looking for the chapters. One moment.");
  } else if (list.error) {
    say(list.error);
    connect(manga);
  } else if (openChapters(manga).length) {
    openReader(manga, nextChapter(manga) ?? openChapters(manga)[0]);
  } else if (list.blocked.length) {
    say(`${list.blocked[0]} lists this manga, but its pages don't open. Try another one for now.`);
  } else {
    say("None of your sources has this manga in English.");
  }
}

let doneTimer;
/** A short card that says a chapter is done, like the middle of a TV episode. */
export function showChapterDone(name) {
  const card = $("chapter-done");
  card.innerHTML = `${silverText(name, 32, isTall() ? 220 : 440)}<span class="outlined">Saved</span>`;
  card.hidden = true;
  void card.offsetWidth; // Starts the animation again.
  card.hidden = false;
  clearTimeout(doneTimer);
  doneTimer = setTimeout(() => (card.hidden = true), 1800);
  playChapterDone();
}

/** Loads the shelf from the server. */
export async function loadShelf() {
  state.shelf = await api("/shelf");
  state.current = state.shelf.find((manga) => manga.id === (state.current?.id ?? state.lastMangaId)) ?? state.shelf[0];
  drawTitleBar();
}
