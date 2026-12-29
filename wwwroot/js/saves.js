/** Saving chapters to this PC or on the server, and what is stored there. */
import { $, api, bar, escapeHtml, tell } from "./dom.js";
import { state } from "./state.js";
import { play } from "./sounds.js";
import { forgetChapters } from "./manga.js";
import { connect } from "./story.js";

let status = { jobs: [], library: [], freeBytes: 0 };
let isWatching = false;
/** Jobs started in this tab for this PC. Their file is handed to the browser when it's ready. */
const mine = new Set();

const inProgress = (job) => job.state === "Waiting" || job.state === "Working";
const sizeLabel = (bytes) => (bytes >= 1e9 ? `${(bytes / 1e9).toFixed(1)} GB` : `${Math.max(1, Math.round(bytes / 1e6))} MB`);

/** Starts saving. Returns false, after telling why, if that isn't possible. */
export async function saveChapters(manga, chapters, { toServer = false } = {}) {
  if (state.isGuest) {
    tell("Saving is turned off for guests.");
    return false;
  }
  try {
    const { id } = await api("/saves", {
      method: "POST",
      body: { mangaId: manga.id, keys: chapters.map((chapter) => chapter.key), toServer },
    });
    if (!toServer) mine.add(id);
    watch();
    return true;
  } catch (error) {
    play("error");
    tell(error.message);
    return false;
  }
}

/** Follows the queue while something is in it. */
async function watch() {
  if (isWatching) return;
  isWatching = true;
  try {
    for (;;) {
      const wasSaving = status.jobs.filter((job) => job.toServer && inProgress(job)).map((job) => job.id);
      status = await api("/saves");
      drawSaves();
      for (const job of status.jobs) handOver(job);
      if (status.jobs.some((job) => wasSaving.includes(job.id) && !inProgress(job))) refreshChapters();
      if (!status.jobs.some(inProgress)) break;
      await new Promise((resolve) => setTimeout(resolve, 700));
    }
  } catch {
    // The next visit to this screen tries again.
  } finally {
    isWatching = false;
  }
}

function handOver(job) {
  if (!mine.has(job.id) || inProgress(job)) return;
  mine.delete(job.id);
  if (job.state !== "Done") {
    play("error");
    return;
  }
  const link = document.createElement("a");
  link.href = `/api/saves/${job.id}/file`;
  link.download = "";
  link.click();
  play("start");
}

/** Saved chapters are read from the server's own disk from now on. */
function refreshChapters() {
  state.shelf.forEach(forgetChapters);
  if (state.current && $("reader").hidden) connect(state.current);
}

function jobNote(job) {
  const place = job.toServer ? "on the server" : "to this PC";
  const chapter = job.chapterCount > 1
    ? `Chapter ${Math.min(job.chaptersDone + 1, job.chapterCount)} of ${job.chapterCount}, page `
    : "Page ";
  switch (job.state) {
    case "Waiting": return `Waiting to be saved ${place}`;
    case "Working": return job.pageCount ? `${chapter}${job.pagesDone} of ${job.pageCount}` : "Starting...";
    case "Failed": return job.error;
    default: return job.toServer ? "Saved on the server" : "Saved to your Downloads folder";
  }
}

function jobPercent(job) {
  if (job.state === "Done") return 100;
  return ((job.chaptersDone + (job.pageCount ? job.pagesDone / job.pageCount : 0)) / job.chapterCount) * 100;
}

export function openSaves() {
  drawSaves();
  if (!state.isGuest) watch();
}

function drawSaves() {
  if (state.screen !== "saves") return;
  if (state.isGuest) {
    $("saves").innerHTML = '<p class="empty outlined">Saving is turned off for guests.</p>';
    return;
  }
  const jobs = status.jobs.map((job) => `<div class="row"><span>${escapeHtml(job.name)}
    <small>${escapeHtml(jobNote(job))}</small></span>${bar(jobPercent(job))}
    <button class="btn" data-remove-job="${job.id}">${inProgress(job) ? "STOP" : "CLEAR"}</button></div>`);
  const library = status.library.map((item) => `<div class="row"><span>${escapeHtml(item.title)}
    <small>${item.chapters} ${item.chapters === 1 ? "chapter" : "chapters"}, ${sizeLabel(item.bytes)}</small></span>
    <button class="btn" data-delete-files="${item.mangaId}">DELETE</button></div>`);
  $("saves").innerHTML = `
    ${jobs.join("") || `<p class="empty outlined">Nothing is being saved. Press SAVE on the story screen or in the
      reader to put a chapter on your PC.</p>`}
    <h3 class="outlined">On the server <small>${sizeLabel(status.freeBytes)} left</small></h3>
    ${library.join("") || '<p class="empty outlined">No chapters here yet. They open even when a source is down.</p>'}`;
}

export async function removeJob(id) {
  mine.delete(id);
  await change(api(`/saves/${id}`, { method: "DELETE" }));
}

/** Asks once more on the button itself before deleting. */
export async function deleteFiles(button) {
  if (button.dataset.sure === undefined) {
    button.dataset.sure = "";
    button.textContent = "SURE?";
    return;
  }
  await change(api(`/shelf/${button.dataset.deleteFiles}/files`, { method: "DELETE" }));
  refreshChapters();
}

async function change(request) {
  try {
    await request;
    status = await api("/saves");
    drawSaves();
  } catch (error) {
    tell(error.message);
  }
}
