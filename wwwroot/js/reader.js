/** The reader: one page, two pages like a book, or one long strip to scroll through. */
import { $, api, calm, escapeHtml, focusQuietly, tell } from "./dom.js";
import { settings, state, savePreferences } from "./state.js";
import { silverText } from "./pixels.js";
import { play, playPageTurn } from "./sounds.js";
import { drawReaderBackground } from "./player.js";
import { chapterAfter, chapterLabel, chaptersOf, updateManga } from "./manga.js";
import { drawChoices, say, showChapterDone } from "./story.js";
import { fillPage } from "./pages.js";
import { closeStrip, isStrip, openStrip, resizeStrip, scrollStrip, scrollToPage, setDrift, showStripZoom } from "./strip.js";
import { isZoomed, showZoomStart } from "./zoom.js";

const PAGE_SHAPE = 1.45; // Height of a manga page compared with its width.
const FIRST_PAGE_TIME = 25_000;
const AUTO_TIME = { one: 8000, two: 14_000 };
const LAYOUT_NAMES = { one: "1 PAGE", two: "2 PAGES", strip: "SCROLL" };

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
/** Whether the end window covers the pages. In the strip it is just the last thing on the paper. */
const isAtEnd = () => !isStrip() && !$("chapter-end").hidden;
/** Two pages need a wide window. */
const canBeDouble = () => innerWidth > 760 && innerWidth > innerHeight * 1.05;
export const focusPages = () => focusQuietly($(isStrip() ? "strip" : "reader-stage"));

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
    else focusPages();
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
  focusPages();
  if (!settings.knowsReader) showHint();
}

function showHint() {
  settings.knowsReader = true;
  savePreferences();
  const isTouch = matchMedia("(pointer: coarse)").matches;
  $("reader-hint").textContent = isStrip()
    ? `Scroll down to read on. ${isTouch ? "Pinch" : "Hold Ctrl and scroll"} to change the size.`
    : `Manga reads from right to left. Press the left side for the next page. ${isTouch
      ? "Pinch to zoom in." : "Scroll to zoom in, then drag to move."} The page button has a layout for scrolling.`;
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

/** The SAVE button: keeps the place right now and says so. */
export async function savePlace() {
  clearTimeout(placeTimer);
  placeTimer = 0;
  const done = `Place saved: ${chapterLabel(chapter)}, page ${page}.`;
  showNote("Saving your place..."); // Pages that are still loading can hold it up for a moment.
  try {
    await api(`/shelf/${manga.id}/place`, { method: "PUT", body: { key: chapter.key, page } });
    showNote(done);
  } catch (error) {
    $("reader-note").hidden = true;
    tell(`Your place wasn't saved. ${error.message}`);
  }
}

let noteTimer;

function showNote(text) {
  hideHint();
  $("reader-note").textContent = text;
  $("reader-note").hidden = false;
  clearTimeout(noteTimer);
  noteTimer = setTimeout(() => ($("reader-note").hidden = true), 2200);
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
  closeStrip();
  $("reader").hidden = true;
  $("player").inert = false;
  drawChoices();
  say(message);
  focusQuietly($("read"));
}

// Drawing the pages.

function showPage(element, number) {
  const exists = number >= 1 && number <= pageCount;
  element.classList.toggle("none", !exists);
  if (exists) fillPage(element, pageUrl(chapter.key, number), number);
  else element.replaceChildren();
}

/** Shows the current pages in the chosen layout, sized to the window. */
export function layOut() {
  const isScrolling = isStrip();
  $("reader").classList.toggle("scrolling", isScrolling);
  $("reader-stage").hidden = isScrolling;
  $("reader-pages").textContent = LAYOUT_NAMES[isScrolling ? "strip" : canBeDouble() ? settings.layout : "one"];
  // In the strip the end comes after the last page. Otherwise it is a window on top.
  (isScrolling ? $("strip") : $("reader")).append($("chapter-end"));
  if (isScrolling) {
    isDouble = false;
    openStrip({
      count: pageCount,
      start: page,
      url: (number) => pageUrl(chapter.key, number),
      whenPage: (number) => {
        page = number;
        hideHint();
        pageChanged();
      },
    });
    drawEnd();
    showStripZoom();
  } else {
    closeStrip();
    layOutBook();
  }
  pageChanged();
}

function layOutBook() {
  isDouble = settings.layout === "two" && canBeDouble();
  if (isDouble && page > 1) page &= ~1;
  const stage = $("reader-stage");
  const width = stage.clientWidth - (innerWidth > 760 ? 150 : 12);
  const pageWidth = Math.min((stage.clientHeight - 20) / PAGE_SHAPE, width / (isDouble ? 2 : 1));
  const book = $("book");
  book.style.setProperty("--page-width", `${pageWidth}px`);
  book.classList.toggle("one", !isDouble);
  centreBook(pageWidth);
  if (isDouble) {
    showPage($("page-left"), page === 1 ? 1 : page + 1);
    showPage($("page-right"), page === 1 ? 0 : page);
  } else {
    showPage($("page-left"), page);
    showPage($("page-right"), 0);
  }
  showZoomStart();
  const last = shownPages().at(-1);
  for (let number = last + 1; number <= Math.min(pageCount, last + 3); number++) fetchPage(chapter.key, number);
}

/** Everything that follows the page being read. */
function pageChanged() {
  $("page-status").textContent = `Page ${shownPages().join("-")} of ${pageCount}`;
  $("page-slider").max = pageCount;
  $("page-slider").value = page;
  savePlaceSoon();
  warmNextChapter();
}

/** After the window changed size. */
export function refit() {
  if (isStrip()) resizeStrip();
  else layOut();
}

/** A single page at the start or end sits in the middle. */
function centreBook(pageWidth) {
  const shift = !isDouble ? 0 : page === 1 ? pageWidth / 2 : page === pageCount ? -pageWidth / 2 : 0;
  $("book").style.translate = `${shift}px`;
}

export function goToPage(number) {
  if (isTurning) return;
  if (isStrip()) {
    scrollToPage(number);
    page = number;
    pageChanged();
    return;
  }
  page = number;
  $("chapter-end").hidden = true;
  playPageTurn();
  layOut();
}

/** Turns forwards (1) or back (-1). */
export async function turnPage(direction) {
  if (isTurning) return;
  hideHint();
  if (isStrip()) {
    scrollStrip(direction);
    return;
  }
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
  if (calm || isZoomed()) {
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
    showPage(front, old === 1 ? 1 : old + 1);
    showPage(back, next);
    showPage($("page-left"), next + 1);
  } else {
    showPage(front, old);
    showPage(back, next === 1 ? 1 : next + 1);
    showPage($("page-right"), next === 1 ? 0 : next);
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
  drawEnd();
  play("start");
  focusQuietly($("chapter-end").querySelector("button"));
}

function drawEnd() {
  const next = chapterAfter(manga, chapter);
  $("chapter-end").innerHTML = `${silverText("Chapter complete", 20, 226)}
    ${next ? `<button class="btn" id="read-next">Next: ${escapeHtml(chapterLabel(next))}</button>` : ""}
    <button class="btn" id="finish-close">Save and close</button>
    <button class="btn" id="read-again">Read it again</button>`;
  $("chapter-end").hidden = false;
}

export async function readNext() {
  const next = chapterAfter(manga, chapter);
  if (!isStrip()) $("chapter-end").hidden = true;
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

/** Goes through the layouts. Two pages are left out where they don't fit. */
export function nextLayout() {
  if (isTurning) return;
  const choices = canBeDouble() ? ["one", "two", "strip"] : ["one", "strip"];
  setAuto(false);
  settings.layout = choices[(choices.indexOf(settings.layout) + 1) % choices.length];
  savePreferences();
  $("chapter-end").hidden = true;
  layOut();
}

let isAuto = false;
export const toggleAuto = () => setAuto(!isAuto);

function setAuto(isOn) {
  isAuto = isOn;
  clearInterval(autoTimer);
  setDrift(isOn && isStrip());
  autoTimer = isOn && !isStrip()
    ? setInterval(() => !document.hidden && !isAtEnd() && !isZoomed() && turnPage(1), AUTO_TIME[isDouble ? "two" : "one"])
    : 0;
  $("reader-auto").setAttribute("aria-pressed", isOn);
}
