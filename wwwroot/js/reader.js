/** The reader: right to left, two pages on wide screens and one on phones. */
import { $, api, calm, escapeHtml, focusQuietly, tell } from "./dom.js";
import { settings, state, savePreferences } from "./state.js";
import { silverText } from "./pixels.js";
import { play, playPageTurn } from "./sounds.js";
import { drawReaderBackground } from "./player.js";
import { chapterAfter, chapterLabel, chaptersOf, updateManga } from "./manga.js";
import { drawChoices, say, showChapterDone } from "./story.js";
import { isZoomed, resetZoom } from "./zoom.js";

const PAGE_SHAPE = 1.45; // Height of a manga page compared with its width.
const FIRST_PAGE_TIME = 25_000;
const AUTO_TIME = { one: 8000, two: 14_000 };

let manga;
let chapter;
let pageCount = 1;
let page = 1;
let isDouble = true;
let isTurning = false;
let autoTimer = 0;

export const isReading = () => !$("reader").hidden;
export const readingChapter = () => chapter;
export const isPageTurning = () => isTurning;
const isAtEnd = () => !$("chapter-end").hidden;

const pageUrl = (key, number) => `/api/chapters/${key}/pages/${number}`;

/** The pages on show. The first page stands alone, like a cover. */
const shownPages = () => {
  if (!isDouble) return [page];
  if (page === 1) return [1];
  const even = page & ~1;
  return [even, even + 1].filter((number) => number <= pageCount);
};

// Opening a chapter, with a "Now loading" window that can be cancelled.

let attempt = 0;
let slowTimer;

function showLoading(name) {
  $("loading-name").textContent = `${manga.title}  -  ${name}`;
  $("loading-note").textContent = "Turning to the first page.";
  $("loading").hidden = false;
  focusQuietly($("loading-cancel"));
  clearTimeout(slowTimer);
  slowTimer = setTimeout(() => ($("loading-note").textContent = "Still going. This source is a bit slow today."), 7000);
}

function hideLoading() {
  clearTimeout(slowTimer);
  $("loading").hidden = true;
}

export function cancelLoading() {
  attempt++;
  hideLoading();
  if (isReading()) {
    if (shownPages().at(-1) >= pageCount) showEnd();
    else focusQuietly($("reader-stage"));
  } else {
    $("player").inert = false;
    say("Stopped. What will you do?");
    focusQuietly($("read"));
  }
}

const fetchPage = (key, number) => new Promise((resolve) => {
  const image = new Image();
  image.onload = image.onerror = resolve;
  image.src = pageUrl(key, number);
});

export async function openReader(nextManga, nextChapter) {
  const mine = ++attempt;
  if (isReading()) savePlaceNow();
  manga = nextManga;
  $("player").inert = true;
  showLoading(chapterLabel(nextChapter));
  try {
    const { count } = await api(`/chapters/${nextChapter.key}/pages`);
    if (mine !== attempt) return;
    if (!count) throw Error("This chapter has no pages.");
    const start = nextChapter.key === manga.placeKey ? Math.min(manga.placePage, count) : 1;
    const first = [start, start + 1].filter((number) => number <= count && (number === start || start > 1));
    await Promise.race([
      Promise.all(first.map((number) => fetchPage(nextChapter.key, number))),
      new Promise((resolve) => setTimeout(resolve, FIRST_PAGE_TIME)),
    ]);
    if (mine !== attempt) return;
    chapter = nextChapter;
    pageCount = count;
    page = start;
  } catch (error) {
    if (mine !== attempt) return;
    hideLoading();
    play("error");
    if (isReading()) {
      tell("This chapter didn't open. Try again, or pick another one.");
    } else {
      $("player").inert = false;
      say(error.message);
    }
    return;
  }

  hideLoading();
  $("reader").hidden = false;
  $("chapter-end").hidden = true;
  $("reader-title").textContent = manga.title;
  $("reader-chapter").textContent = chapterLabel(chapter);
  const { source } = chaptersOf(manga) ?? {};
  $("reader-source").textContent = chapter.isSaved ? "From your server" : source ? `Source: ${source}` : "";
  drawReaderBackground();
  layOut();
  focusQuietly($("reader-stage"));
  if (!settings.knowsReader) showHint();
}

function showHint() {
  settings.knowsReader = true;
  savePreferences();
  $("zoom-hint").textContent = matchMedia("(pointer: coarse)").matches
    ? "Pinch to zoom in."
    : "Scroll to zoom in, then drag to move.";
  $("reader-hint").hidden = false;
  setTimeout(hideHint, 4500);
}

export const hideHint = () => ($("reader-hint").hidden = true);

/** Fetches the start of the next chapter while the last pages are being read. */
let warmed;
async function warmNextChapter() {
  if (warmed === chapter.key || pageCount - page > 5) return;
  warmed = chapter.key;
  const next = chapterAfter(manga, chapter);
  if (!next) return;
  try {
    const { count } = await api(`/chapters/${next.key}/pages`);
    for (let number = 1; number <= Math.min(3, count); number++) await fetchPage(next.key, number);
  } catch {
    warmed = undefined;
  }
}

// Remembering the place.

let placeTimer;

function savePlaceSoon() {
  manga.placeKey = chapter.key;
  manga.placePage = page;
  if (manga.readingStatus === "Planned") manga.readingStatus = "Reading";
  clearTimeout(placeTimer);
  placeTimer = setTimeout(savePlaceNow, 1200);
}

export function savePlaceNow() {
  if (!placeTimer) return;
  clearTimeout(placeTimer);
  placeTimer = 0;
  // keepalive lets it finish even if the tab is being closed.
  api(`/shelf/${manga.id}/place`, {
    method: "PUT",
    body: { key: manga.placeKey, page: manga.placePage },
    keepalive: true,
  }).catch(() => {}); // The next page turn tries again.
}

async function finishChapter() {
  const next = chapterAfter(manga, chapter);
  clearTimeout(placeTimer);
  placeTimer = 0;
  try {
    updateManga(await api(`/shelf/${manga.id}/finish`, {
      method: "POST",
      body: { number: chapter.number, nextKey: next?.key },
    }));
    return true;
  } catch (error) {
    tell(`Your progress wasn't saved. ${error.message}`);
    return false;
  }
}

export function closeReader(message = "Your place is saved. What will you do?") {
  savePlaceNow();
  setAuto(false);
  $("reader").hidden = true;
  $("player").inert = false;
  drawChoices();
  say(message);
  focusQuietly($("read"));
}

// Drawing the pages.

function fillPage(element, number) {
  const exists = number >= 1 && number <= pageCount;
  element.classList.toggle("none", !exists);
  element.innerHTML = exists
    ? `<span class="wait">Loading page ${number}</span><img src="${pageUrl(chapter.key, number)}" alt="Page ${number}">`
    : "";
  if (!exists) return;
  const [wait, image] = element.children;
  let tries = 0;
  image.addEventListener("error", () => {
    if (++tries > 1) {
      wait.textContent = "This page didn't load.";
      image.remove();
      return;
    }
    setTimeout(() => (image.src = `${pageUrl(chapter.key, number)}?again`), 900);
  });
}

/** Sizes the book to the window and shows the current pages. */
export function layOut() {
  isDouble = !settings.onePage && innerWidth > 760 && innerWidth > innerHeight * 1.05;
  if (isDouble && page > 1) page &= ~1;
  const stage = $("reader-stage");
  const width = stage.clientWidth - (innerWidth > 760 ? 150 : 12);
  const pageWidth = Math.min((stage.clientHeight - 20) / PAGE_SHAPE, width / (isDouble ? 2 : 1));
  const book = $("book");
  book.style.setProperty("--page-width", `${pageWidth}px`);
  book.classList.toggle("one", !isDouble);
  centreBook(pageWidth);
  if (isDouble) {
    fillPage($("page-left"), page === 1 ? 1 : page + 1);
    fillPage($("page-right"), page === 1 ? 0 : page);
  } else {
    fillPage($("page-left"), page);
    fillPage($("page-right"), 0);
  }

  resetZoom();
  const shown = shownPages();
  $("page-status").textContent = `Page ${shown.join("-")} of ${pageCount}`;
  $("page-slider").max = pageCount;
  $("page-slider").value = page;
  $("reader-pages").textContent = settings.onePage ? "2 PAGES" : "1 PAGE";
  for (let number = shown.at(-1) + 1; number <= Math.min(pageCount, shown.at(-1) + 3); number++) {
    fetchPage(chapter.key, number);
  }
  savePlaceSoon();
  warmNextChapter();
}

/** A single page at the start or end sits in the middle. */
function centreBook(pageWidth) {
  const shift = !isDouble ? 0 : page === 1 ? pageWidth / 2 : page === pageCount ? -pageWidth / 2 : 0;
  $("book").style.translate = `${shift}px`;
}

export function goToPage(number) {
  if (isTurning) return;
  page = number;
  $("chapter-end").hidden = true;
  playPageTurn();
  layOut();
}

/** Turns forwards (1) or back (-1). */
export async function turnPage(direction) {
  if (isTurning) return;
  hideHint();
  resetZoom();
  if (isAtEnd()) {
    if (direction < 0) $("chapter-end").hidden = true;
    return;
  }
  const shown = shownPages();
  if (direction > 0 && shown.at(-1) >= pageCount) {
    showEnd();
    return;
  }
  if (direction < 0 && shown[0] <= 1) return;

  const next = direction > 0 ? shown.at(-1) + 1 : isDouble ? Math.max(1, shown[0] - 2) : page - 1;
  playPageTurn();
  if (calm) {
    page = next;
    layOut();
    return;
  }
  isTurning = true;
  try {
    await (isDouble ? flipLeaf(direction, next) : slidePage(direction, next));
  } finally {
    isTurning = false;
  }
}

async function slidePage(direction, next) {
  const [out, back] = direction > 0 ? ["28%", "-28%"] : ["-28%", "28%"];
  const element = $("page-left");
  await element.animate(
    [{ translate: "0", opacity: 1 }, { translate: out, opacity: 0 }], { duration: 130, easing: "ease-in" }).finished;
  page = next;
  layOut();
  await element.animate(
    [{ translate: back, opacity: 0 }, { translate: "0", opacity: 1 }], { duration: 190, easing: "ease-out" }).finished;
}

/** Turns a sheet with the old page on its front and the new one on its back. */
async function flipLeaf(direction, next) {
  const old = page;
  const isForward = direction > 0;
  const leaf = document.createElement("div");
  leaf.className = `leaf ${isForward ? "forward" : "backward"}`;
  leaf.innerHTML = '<div class="face"></div><div class="face back"></div>';
  const [front, back] = leaf.children;
  page = next;
  if (isForward) {
    fillPage(front, old === 1 ? 1 : old + 1);
    fillPage(back, next);
    fillPage($("page-left"), next + 1);
  } else {
    fillPage(front, old);
    fillPage(back, next === 1 ? 1 : next + 1);
    fillPage($("page-right"), next === 1 ? 0 : next);
  }
  $("book").append(leaf);
  centreBook($("page-left").offsetWidth);
  try {
    await leaf.animate(
      [{ transform: "rotateY(0)" }, { transform: `rotateY(${isForward ? 180 : -180}deg)` }],
      { duration: 500, easing: "cubic-bezier(.45,.05,.35,1)", fill: "forwards" }).finished;
  } finally {
    layOut();
    leaf.remove();
  }
}

// The end of a chapter.

function showEnd() {
  setAuto(false);
  const next = chapterAfter(manga, chapter);
  $("chapter-end").innerHTML = `${silverText("Chapter complete", 20)}
    ${next ? `<button class="btn" id="read-next">Next: ${escapeHtml(chapterLabel(next))}</button>` : ""}
    <button class="btn" id="finish-close">Save and close</button>
    <button class="btn" id="read-again">Read it again</button>`;
  $("chapter-end").hidden = false;
  play("start");
  focusQuietly($("chapter-end").querySelector("button"));
}

export async function readNext() {
  const next = chapterAfter(manga, chapter);
  $("chapter-end").hidden = true;
  await finishChapter();
  openReader(manga, next);
}

export async function finishAndClose() {
  const name = chapterLabel(chapter);
  if (!await finishChapter()) return;
  closeReader();
  showChapterDone(name);
}

export function readAgain() {
  page = 1;
  $("chapter-end").hidden = true;
  layOut();
}

/** Escape closes the end window first, then the reader. */
export function leaveReader() {
  if (isAtEnd()) $("chapter-end").hidden = true;
  else closeReader();
}

export function togglePages() {
  settings.onePage = !settings.onePage;
  savePreferences();
  layOut();
}

export const toggleAuto = () => setAuto(!autoTimer);

function setAuto(isOn) {
  clearInterval(autoTimer);
  autoTimer = isOn
    ? setInterval(() => !document.hidden && !isAtEnd() && !isZoomed() && turnPage(1), AUTO_TIME[isDouble ? "two" : "one"])
    : 0;
  $("reader-auto").setAttribute("aria-pressed", isOn);
}
