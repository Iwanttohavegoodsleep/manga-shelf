/** The scroll layout: a whole chapter as one long strip of paper. */
import { $, calm } from "./dom.js";
import { settings, savePreferences } from "./state.js";
import { fillPage } from "./pages.js";

const PAGE_SHAPE = 1.45; // Until the first page shows how tall this chapter's pages really are.
const [NARROWEST, WIDEST] = [0.4, 3];
const READING_LINE = 0.35; // The page crossing this height of the window is the one being read.
const PAGE_TIME = 14; // Seconds that one page takes while scrolling by itself.

const strip = $("strip");
const paper = $("strip-pages");

let sheets = [];
let page = 1;
let shape = PAGE_SHAPE;
let urlOf;
let onPage;
let watcher;

export const isStrip = () => settings.layout === "strip";

/** Shows a chapter. `whenPage` is called with the page number whenever another page is being read. */
export function openStrip({ count, start, url, whenPage }) {
  closeStrip();
  strip.hidden = false;
  urlOf = url;
  onPage = whenPage;
  shape = PAGE_SHAPE;
  sheets = Array.from({ length: count }, (_, index) => {
    const sheet = document.createElement("div");
    sheet.className = "sheet";
    sheet.dataset.number = index + 1;
    return sheet;
  });
  paper.replaceChildren(...sheets);
  sizeStrip();
  scrollToPage(start);

  // Only pages near the window are kept, so a long chapter doesn't fill a phone's memory.
  watcher = new IntersectionObserver((entries) => {
    for (const { target, isIntersecting } of entries) {
      if (isIntersecting) fill(target);
      else target.replaceChildren();
    }
  }, { root: strip, rootMargin: "200% 0px" });
  sheets.forEach((sheet) => watcher.observe(sheet));
}

export function closeStrip() {
  setDrift(false);
  watcher?.disconnect();
  sheets = [];
  paper.replaceChildren();
  strip.hidden = true;
}

function fill(sheet) {
  if (sheet.childElementCount) return;
  const number = Number(sheet.dataset.number);
  const image = fillPage(sheet, urlOf(number), number);
  image.addEventListener("load", () => {
    const real = image.naturalHeight / image.naturalWidth;
    if (!real || !image.isConnected) return;
    keepPlace(() => {
      sheet.style.setProperty("--shape", real);
      sheet.dataset.known = "";
      // The other pages of a chapter nearly always have the same shape.
      if (shape === PAGE_SHAPE && real > 1) {
        shape = real;
        paper.style.setProperty("--shape", shape);
      }
    });
  });
}

// Staying in place while something above changes its size.

/** The page at the top of the window, and how much of it has gone by. */
function topPlace() {
  const y = strip.scrollTop;
  const sheet = sheets.findLast((each) => each.offsetTop <= y) ?? sheets[0];
  return { sheet, part: (y - sheet.offsetTop) / sheet.offsetHeight };
}

function keepPlace(change) {
  const { sheet, part } = topPlace();
  change();
  const y = sheet.offsetTop + part * sheet.offsetHeight;
  if (Math.abs(y - strip.scrollTop) >= 1) strip.scrollTop = y;
}

const baseWidth = () => Math.min(strip.clientWidth, strip.clientHeight * 0.9);

function sizeStrip() {
  paper.style.setProperty("--shape", shape);
  paper.style.width = `${Math.round(baseWidth() * settings.stripZoom)}px`;
}

/** After the window changed size. */
export function resizeStrip() {
  if (sheets.length) keepPlace(sizeStrip);
}

// Moving.

export function scrollToPage(number) {
  page = number;
  strip.scrollTop = sheets[number - 1].offsetTop;
}

/** Moves most of a window down (1) or up (-1), so the last lines stay in sight. */
export const scrollStrip = (direction, part = 0.85) =>
  strip.scrollBy({ top: direction * strip.clientHeight * part, behavior: calm ? "auto" : "smooth" });

let isWaiting = false;
strip.addEventListener("scroll", () => {
  if (isWaiting) return;
  isWaiting = true;
  requestAnimationFrame(() => {
    isWaiting = false;
    if (!sheets.length) return;
    const line = strip.scrollTop + strip.clientHeight * READING_LINE;
    const isAtBottom = strip.scrollTop + strip.clientHeight >= paper.offsetTop + paper.offsetHeight - 2;
    // A place saved at the top of a page has to open as that page, so its top edge counts too.
    const found = isAtBottom ? sheets.at(-1) : sheets.findLast((sheet) => sheet.offsetTop <= line) ?? sheets[0];
    const number = Number(found.dataset.number);
    if (number !== page) onPage(page = number);
  });
}, { passive: true });

// Scrolling by itself.

let drift = 0;

export function setDrift(isOn) {
  cancelAnimationFrame(drift);
  drift = 0;
  if (!isOn) return;
  let last = performance.now();
  let y = strip.scrollTop;
  const step = (now) => {
    drift = requestAnimationFrame(step);
    const seconds = Math.min(0.1, (now - last) / 1000);
    last = now;
    if (Math.abs(strip.scrollTop - y) > 2) y = strip.scrollTop; // The reader scrolled too.
    y += seconds * paper.offsetWidth * shape / PAGE_TIME;
    strip.scrollTop = y;
  };
  drift = requestAnimationFrame(step);
}

// The width of the paper.

/** Changes the width while the point at x, y (from the window's corner) stays put. */
function zoomStrip(zoom, x = strip.clientWidth / 2, y = strip.clientHeight / 2) {
  const widest = Math.min(WIDEST, Math.max(1, 1600 / baseWidth()));
  zoom = Math.min(widest, Math.max(NARROWEST, zoom));
  if (Math.abs(zoom - 1) < 0.02) zoom = 1;
  const before = paper.getBoundingClientRect();
  const corner = strip.getBoundingClientRect();
  const across = (corner.left + x - before.left) / before.width;
  const down = (corner.top + y - before.top) / before.height;
  settings.stripZoom = zoom;
  sizeStrip();
  const after = paper.getBoundingClientRect();
  strip.scrollLeft += after.left + across * after.width - corner.left - x;
  strip.scrollTop += after.top + down * after.height - corner.top - y;
  savePreferences();
  showStripZoom();
}

export const stripZoomBy = (factor) => zoomStrip(settings.stripZoom * factor);
export const resetStripZoom = () => zoomStrip(1);
/** The ZOOM button: a bit wider, wider still, and back. */
export const nextStripZoom = () => zoomStrip([1, 1.25, 1.5, 2].find((zoom) => zoom > settings.stripZoom + 0.02) ?? 1);

export function showStripZoom() {
  const { stripZoom } = settings;
  $("reader-zoom").textContent = stripZoom === 1 ? "ZOOM" : `ZOOM ${Math.round(stripZoom * 100)}%`;
  $("reader-zoom").setAttribute("aria-pressed", stripZoom !== 1);
}

strip.addEventListener("wheel", (event) => {
  if (!event.ctrlKey) return; // The plain wheel scrolls.
  event.preventDefault();
  const corner = strip.getBoundingClientRect();
  const distance = Math.max(-60, Math.min(60, event.deltaY * [1, 33, 400][event.deltaMode]));
  zoomStrip(settings.stripZoom * Math.exp(-distance * 0.006), event.clientX - corner.left, event.clientY - corner.top);
}, { passive: false });

// Pinching. One finger is left to the browser, which scrolls more smoothly than any script.

let pinch = 0;
const spread = ([a, b]) => Math.hypot(a.clientX - b.clientX, a.clientY - b.clientY);

strip.addEventListener("touchstart", ({ touches }) => (pinch = touches.length === 2 ? spread(touches) : 0), { passive: true });
strip.addEventListener("touchmove", (event) => {
  if (event.touches.length !== 2 || !pinch) return;
  if (event.cancelable) event.preventDefault();
  const [a, b] = event.touches;
  const corner = strip.getBoundingClientRect();
  const distance = spread(event.touches);
  zoomStrip(settings.stripZoom * distance / pinch,
    (a.clientX + b.clientX) / 2 - corner.left, (a.clientY + b.clientY) / 2 - corner.top);
  pinch = distance;
}, { passive: false });
strip.addEventListener("touchend", () => (pinch = 0), { passive: true });
