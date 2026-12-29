/** Zooming into a page with the wheel, by pinching or with keys, and dragging it around. */
import { $ } from "./dom.js";
import { hideHint, isPageTurning, turnPage } from "./reader.js";
import { isStrip, nextStripZoom, resetStripZoom, stripZoomBy } from "./strip.js";

const MAX = 5;
const SWIPE = 40;
const zoom = { scale: 1, x: 0, y: 0 };
const drawn = { x: 0, y: 0 };

const stage = $("reader-stage");
const book = $("book");

export const isZoomed = () => zoom.scale > 1;
export const resetZoom = () => (isStrip() ? resetStripZoom() : zoomTo(1));
export const toggleZoom = () => (isStrip() ? nextStripZoom() : zoomInMiddle(isZoomed() ? 1 : 2));
export const zoomBy = (factor) => (isStrip() ? stripZoomBy(factor) : zoomInMiddle(zoom.scale * factor));

/** Keeps the zoom on a new page and moves to where its reading starts: the top right. */
export function showZoomStart() {
  zoom.x = -Infinity;
  zoom.y = Infinity;
  draw();
}

/** Where the paper starts and ends in the book. A cover or a last page fills only one half. */
function paper() {
  const pages = [...book.querySelectorAll(".page:not(.none)")].filter((page) => page.offsetWidth);
  const start = Math.min(...pages.map((page) => page.offsetLeft));
  return { start, width: Math.max(...pages.map((page) => page.offsetLeft + page.offsetWidth)) - start };
}

function zoomInMiddle(scale) {
  const area = stage.getBoundingClientRect();
  zoomTo(scale, area.left + area.width / 2, area.top + area.height / 2);
}

/** Zooms while the point under the cursor stays put. Zooming out always leads back to the whole page. */
function zoomTo(scale, x, y) {
  scale = Math.min(MAX, Math.max(1, scale));
  if (scale < 1.03) scale = 1;
  const old = zoom.scale;
  if (scale === old && scale > 1) return;
  if (scale > old) {
    const area = book.getBoundingClientRect();
    zoom.x += (x - area.left) * (1 - scale / old);
    zoom.y += (y - area.top) * (1 - scale / old);
  } else if (old > 1) {
    const rest = (scale - 1) / (old - 1);
    zoom.x *= rest;
    zoom.y *= rest;
  }
  zoom.scale = scale;
  draw();
}

/** Centres the paper while it fits in the window. Once it is larger, its edges stay outside the window. */
function limit(home, size, room, move) {
  const space = room - size;
  return space >= 0 ? space / 2 - home : Math.min(Math.max(home + move, space), 0) - home;
}

function draw() {
  if (isZoomed()) {
    const area = book.getBoundingClientRect();
    const room = stage.getBoundingClientRect();
    const { start, width } = paper();
    zoom.x = limit(area.left - drawn.x - room.left + start * zoom.scale, width * zoom.scale, room.width, zoom.x);
    zoom.y = limit(area.top - drawn.y - room.top, book.offsetHeight * zoom.scale, room.height, zoom.y);
  } else {
    zoom.x = zoom.y = 0;
  }
  drawn.x = zoom.x;
  drawn.y = zoom.y;
  book.style.transform = isZoomed() ? `translate(${zoom.x}px, ${zoom.y}px) scale(${zoom.scale})` : "";
  stage.classList.toggle("zoomed", isZoomed());
  $("reader-zoom").textContent = isZoomed() ? `ZOOM ${Math.round(zoom.scale * 100)}%` : "ZOOM";
  $("reader-zoom").setAttribute("aria-pressed", isZoomed());
}

stage.addEventListener("wheel", (event) => {
  event.preventDefault();
  if (isPageTurning() || !$("chapter-end").hidden) return;
  hideHint();
  const unit = [1, 33, 400][event.deltaMode]; // Browsers count in dots, lines or pages.
  const distance = Math.max(-240, Math.min(240, event.deltaY * unit * (event.ctrlKey ? 5 : 1)));
  zoomTo(zoom.scale * Math.exp(-distance * 0.0018), event.clientX, event.clientY);
}, { passive: false });

// Fingers and the mouse button.

const pointers = new Map();
let start;
let moved = 0;
let pinch = 0;

const distanceBetween = ([a, b]) => Math.hypot(a.clientX - b.clientX, a.clientY - b.clientY);

stage.addEventListener("dragstart", (event) => event.preventDefault());
// Without this, phones keep gliding after a drag and swallow the next tap.
stage.addEventListener("touchmove", (event) => event.cancelable && event.preventDefault(), { passive: false });

stage.addEventListener("pointerdown", (event) => {
  if (event.button) return;
  if (!pointers.size) moved = 0;
  pointers.set(event.pointerId, event);
  start = { x: event.clientX, y: event.clientY, isZoom: isZoomed() };
  if (pointers.size === 2) {
    pinch = distanceBetween([...pointers.values()]);
    moved = Infinity;
    start.isZoom = true;
  }
});

addEventListener("pointermove", (event) => {
  const last = pointers.get(event.pointerId);
  if (!last) return;
  if (event.pointerType === "mouse" && !event.buttons) {
    // The button was released outside the window.
    pointers.delete(event.pointerId);
    stage.classList.remove("drag");
    return;
  }
  pointers.set(event.pointerId, event);
  moved = Math.max(moved, Math.hypot(event.clientX - start.x, event.clientY - start.y));
  if (isPageTurning()) return;
  if (pointers.size === 2) {
    const [a, b] = [...pointers.values()];
    const distance = distanceBetween([a, b]);
    zoomTo(zoom.scale * distance / pinch, (a.clientX + b.clientX) / 2, (a.clientY + b.clientY) / 2);
    pinch = distance;
  } else if (isZoomed() && moved > 5) {
    stage.classList.add("drag");
    zoom.x += event.clientX - last.clientX;
    zoom.y += event.clientY - last.clientY;
    draw();
  }
});

function release(event) {
  if (!pointers.delete(event.pointerId)) return;
  stage.classList.remove("drag");
  const isSwipe = event.type === "pointerup" && event.pointerType !== "mouse" && !pointers.size && !start.isZoom
    && Math.abs(event.clientX - start.x) > SWIPE;
  if (isSwipe) turnPage(event.clientX > start.x ? 1 : -1);
}
addEventListener("pointerup", release);
addEventListener("pointercancel", release);

// Manga reads from right to left, so the left half goes on.
book.addEventListener("click", (event) => {
  if (moved > 8 || isZoomed()) return;
  const area = stage.getBoundingClientRect();
  turnPage(event.clientX < area.left + area.width / 2 ? 1 : -1);
});
stage.addEventListener("dblclick", () => isZoomed() && resetZoom());
