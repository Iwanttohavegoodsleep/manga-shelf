/** The window for your own details: status, chapters read, score and note. */
import { $, api, tell } from "./dom.js";
import { state } from "./state.js";
import { forgetChapters, updateManga } from "./manga.js";

const STATUSES = ["Reading", "Planned", "Completed", "Paused", "Dropped"];

let manga;
let status;
let score;
let openedFrom;

export function openRecord(item) {
  manga = item;
  status = manga.readingStatus;
  score = manga.myScore;
  openedFrom = document.activeElement;
  $("record-title").textContent = manga.title;
  $("record-chapters").value = manga.chaptersRead;
  $("record-total").textContent = manga.chapters ? `of ${manga.chapters}` : "";
  $("record-notes").value = manga.notes;
  $("record-refresh").hidden = !manga.aniListId;
  $("record-remove").textContent = "REMOVE FROM SHELF";
  delete $("record-remove").dataset.sure;
  drawButtons();
  $("record").hidden = false;
  $("record-statuses").querySelector("[aria-pressed=true]").focus();
}

function drawButtons() {
  $("record-statuses").innerHTML = STATUSES
    .map((name) => `<button type="button" class="btn" data-status="${name}" aria-pressed="${name === status}">${name}</button>`)
    .join("");
  $("record-scores").innerHTML = Array.from({ length: 10 }, (_, i) => i + 1)
    .map((value) => `<button type="button" class="btn" data-score="${value}" aria-pressed="${value === score}">${value}</button>`)
    .join("");
}

export function setStatus(name) {
  status = name;
  if (name === "Completed" && manga.chapters) $("record-chapters").value = manga.chapters;
  drawButtons();
  $("record-statuses").querySelector("[aria-pressed=true]").focus();
}

/** Pressing the same score again takes it away. */
export function setScore(value) {
  score = value === score ? null : value;
  drawButtons();
  $("record-scores").querySelector(`[data-score="${value}"]`).focus();
}

export function stepChapters(step) {
  const field = $("record-chapters");
  field.value = Math.max(0, Math.min(manga.chapters ?? Infinity, (Number(field.value) || 0) + step));
  if (step > 0 && status === "Planned") {
    status = "Reading";
    drawButtons();
  }
}

export function closeRecord() {
  $("record").hidden = true;
  if (openedFrom?.isConnected) openedFrom.focus({ preventScroll: true });
}

/** Tells the other screens that a manga changed. */
const announce = () => document.dispatchEvent(new Event("shelf-changed"));

export async function saveRecord() {
  try {
    const chaptersRead = Math.floor(Number($("record-chapters").value)) || 0;
    updateManga(await api(`/shelf/${manga.id}`, {
      method: "PUT",
      body: { status, chaptersRead, myScore: score, notes: $("record-notes").value },
    }));
    closeRecord();
    announce();
  } catch (error) {
    tell(error.message);
  }
}

export async function refreshDetails(button) {
  button.disabled = true;
  try {
    const latest = updateManga(await api(`/shelf/${manga.id}/refresh`, { method: "POST" }));
    $("record-title").textContent = latest.title;
    $("record-total").textContent = latest.chapters ? `of ${latest.chapters}` : "";
    announce();
    tell("The details are up to date.");
  } catch (error) {
    tell(error.message);
  } finally {
    button.disabled = false;
  }
}

/** Asks once more on the button itself before removing. */
export async function removeManga(button) {
  if (button.dataset.sure === undefined) {
    button.dataset.sure = "";
    button.textContent = "REALLY REMOVE IT?";
    return;
  }
  try {
    await api(`/shelf/${manga.id}`, { method: "DELETE" });
    state.shelf = state.shelf.filter((item) => item !== manga);
    forgetChapters(manga);
    if (state.current === manga) state.current = state.shelf[0];
    closeRecord();
    document.dispatchEvent(new Event("manga-removed"));
  } catch (error) {
    tell(error.message);
  }
}
