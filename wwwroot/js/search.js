/** Searching AniList and every reading source at once. */
import { $, api, escapeHtml, tell } from "./dom.js";
import { state } from "./state.js";
import { updateManga } from "./manga.js";

let results = [];
let lastSearch = 0;

const showMessage = (text) => ($("results").innerHTML = `<p class="empty outlined">${escapeHtml(text)}</p>`);

export async function search(text) {
  const mine = ++lastSearch;
  showMessage("Searching your sources...");
  try {
    const found = await api(`/search?q=${encodeURIComponent(text)}`);
    if (mine !== lastSearch) return;
    results = found;
    drawResults();
  } catch (error) {
    if (mine === lastSearch) showMessage(error.message);
  }
}

function drawResults() {
  if (!results.length) {
    showMessage("Nothing found. Check the spelling, or try the Japanese title.");
    return;
  }
  $("results").innerHTML = results.map((result, index) => {
    const sources = [...new Set(result.sources.map((source) => source.source))];
    const about = [result.authors, result.year].filter(Boolean).join(", ");
    const where = sources.length ? sources.join(", ") : "Not in your sources, so you can only track it";
    const action = result.shelfId ? "OPEN" : sources.length ? "READ" : "ADD";
    return `<div class="row"><span>${escapeHtml(result.title)}
      <small>${about ? `${escapeHtml(about)}<br>` : ""}${escapeHtml(where)}</small></span>
      <button class="btn" data-result="${index}">${action}</button></div>`;
  }).join("");
}

/** Puts a result on the shelf if it isn't there yet, and returns the manga. */
export async function openResult(button) {
  const result = results[button.dataset.result];
  const known = state.shelf.find((manga) => manga.id === result.shelfId);
  if (known) return known;

  const label = button.textContent;
  button.disabled = true;
  button.textContent = "WAIT";
  try {
    const manga = updateManga(await api("/shelf", {
      method: "POST",
      body: { aniListId: result.aniListId, sourceIds: result.sources.map((source) => source.id) },
    }));
    result.shelfId = manga.id;
    button.textContent = "OPEN";
    return manga;
  } catch (error) {
    button.textContent = label;
    tell(error.message);
    return undefined;
  } finally {
    button.disabled = false;
  }
}
