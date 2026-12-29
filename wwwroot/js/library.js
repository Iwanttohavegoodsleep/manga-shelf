/** The library: the shelf as a memory card, one slot for each manga. */
import { $, bar, escapeHtml, focusQuietly, isTall } from "./dom.js";
import { state } from "./state.js";
import { coverOf, percentRead } from "./manga.js";

const FILTERS = ["All", "Reading", "Planned", "Completed", "Paused", "Dropped"];
const byTitle = (a, b) => a.title.localeCompare(b.title);
const SORTS = {
  Newest: () => 0, // The server already sends them in this order.
  Title: byTitle,
  Score: (a, b) => (b.score ?? 0) - (a.score ?? 0) || byTitle(a, b),
  "My score": (a, b) => (b.myScore ?? 0) - (a.myScore ?? 0) || byTitle(a, b),
};
const ALL_GENRES = "All genres";

let filter = "All";
let sort = "Newest";
let genre = ALL_GENRES;
let page = 0;
let selected = 0;

const pageSize = () => (isTall() ? 6 : 8);
const genresOf = (manga) => manga.genres.split(",").map((name) => name.trim()).filter(Boolean);
export const slots = () => [...$("slots").querySelectorAll(".slot")];

const matching = () => state.shelf
  .filter((manga) => filter === "All" || manga.readingStatus === filter)
  .filter((manga) => genre === ALL_GENRES || genresOf(manga).includes(genre))
  .sort(SORTS[sort]);

const onPage = () => matching().slice(page * pageSize(), (page + 1) * pageSize());
export const mangaInSlot = (index) => onPage()[index];
export const selectedManga = () => mangaInSlot(selected);

export function drawLibrary() {
  const pageCount = Math.max(1, Math.ceil(matching().length / pageSize()));
  page = (page + pageCount) % pageCount;
  const items = onPage();
  selected = Math.min(selected, Math.max(0, items.length - 1));

  // "Dropped" only takes up room when there is something in it.
  const filters = FILTERS.filter((name) =>
    name !== "Dropped" || name === filter || state.shelf.some((manga) => manga.readingStatus === name));
  $("filters").innerHTML = filters
    .map((name) => `<button class="btn" data-filter="${name}" aria-pressed="${name === filter}">${name}</button>`)
    .join("");

  $("slots").innerHTML = items.map(drawSlot).join("") || drawEmpty();
  for (const image of $("slots").querySelectorAll("img")) {
    image.addEventListener("error", () => image.closest(".slot").classList.add("no-cover"), { once: true });
  }

  $("pages").innerHTML = pageCount > 1
    ? `<button class="btn" data-page="-1" aria-label="Previous page">◀</button>Page ${page + 1} / ${pageCount}
       <button class="btn" data-page="1" aria-label="Next page">▶</button>`
    : "";
  const genres = [...new Set(state.shelf.flatMap(genresOf))].sort();
  drawSelect("sort", Object.keys(SORTS), sort);
  drawSelect("genre", [ALL_GENRES, ...genres], genre);
  select(selected);
}

function drawSelect(id, options, current) {
  $(id).hidden = state.shelf.length < 2;
  $(id).innerHTML = options
    .map((name) => `<option${name === current ? " selected" : ""}>${escapeHtml(name)}</option>`)
    .join("");
}

function drawSlot(manga, index) {
  const isNew = !manga.chaptersRead && !manga.placeKey && manga.readingStatus !== "Completed";
  return `<div class="cell">
    <button class="slot" role="option" data-slot="${index}" aria-label="${escapeHtml(manga.title)}">
      <span class="tv"><img src="${coverOf(manga).src}" alt="" draggable="false"><b>${escapeHtml(manga.title)}</b></span>
      ${isNew ? "<em>NEW</em>" : ""}${bar(percentRead(manga))}
    </button>
    <button class="btn" data-slot-chapters="${index}">CHAPTERS</button></div>`;
}

const drawEmpty = () => `<div class="empty outlined">${state.shelf.length
  ? "<p>Nothing here yet.</p>"
  : `<p>Your shelf is empty.</p><button class="btn" data-screen="search">FIND A MANGA</button>
     <button class="btn" id="add-sample">START WITH SOME WELL-KNOWN ONES</button>`}</div>`;

/** Highlights a slot and shows its details on the side. */
export function select(index) {
  selected = index;
  const manga = selectedManga();
  slots().forEach((slot, i) => slot.setAttribute("aria-selected", i === index));
  $("details").hidden = !manga;
  if (!manga) return;
  $("details").innerHTML = `
    <h3>${escapeHtml(manga.title)}</h3><p class="by">${escapeHtml([...new Set(manga.authors.split(", "))].join(", "))}</p>
    <dl><dt>Status</dt><dd>${manga.readingStatus}</dd>
      <dt>Place</dt><dd>${manga.chaptersRead || "-"}${manga.chapters ? ` / ${manga.chapters}` : ""}</dd>
      <dt>Score</dt><dd>${manga.myScore ? `★ ${manga.myScore}` : "-"}</dd></dl>
    ${bar(percentRead(manga))}
    <p class="about" tabindex="0">${escapeHtml(manga.notes || manga.description)}</p>
    <button class="btn" id="edit-selected">EDIT</button>`;
}

export const isSelected = (index) => selected === index;

export function setFilter(name) {
  filter = name;
  page = selected = 0;
  drawLibrary();
  focusQuietly($("filters").querySelector("[aria-pressed=true]"));
}

export function turnLibraryPage(step) {
  page += step;
  selected = 0;
  drawLibrary();
  focusQuietly($("pages").querySelector(`[data-page="${step}"]`));
}

$("sort").addEventListener("change", (event) => {
  sort = event.target.value;
  page = selected = 0;
  drawLibrary();
});

$("genre").addEventListener("change", (event) => {
  genre = event.target.value;
  page = selected = 0;
  drawLibrary();
});

/** Forgets a genre that has just disappeared from the shelf. */
export function resetGenre() {
  if (!state.shelf.some((manga) => genresOf(manga).includes(genre))) genre = ALL_GENRES;
}
