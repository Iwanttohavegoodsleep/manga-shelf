/** The chapter window: choose a chapter, change the source, save several, or add your own files. */
import { $, api, escapeHtml, focusQuietly, tell } from "./dom.js";
import { state } from "./state.js";
import { centreInList } from "./music.js";
import { chaptersOf, countLabel, forgetChapters, loadChapters, nextChapter, openChapters, setSource } from "./manga.js";
import { focusPages, isReading, openReader, readingChapter } from "./reader.js";
import { connect } from "./story.js";
import { saveChapters } from "./saves.js";

const MANY_CHAPTERS = 12;

let manga;
let newestFirst = false;
let openedFrom;

export async function openChapterList(item) {
  manga = item;
  openedFrom = document.activeElement;
  $("chapters").hidden = false;
  $("chapter-number").value = "";
  $("chapter-tools").hidden = state.isGuest;
  showList();
  $("chapters-close").focus();
  await reload();
  drawSources();
}

async function reload() {
  const wanted = manga;
  $("chapter-about").textContent = manga.title;
  $("chapter-list").innerHTML = '<li class="empty">Looking for chapters...</li>';
  await loadChapters(wanted);
  if (manga === wanted && !$("chapters").hidden) drawChapters({ andFocus: true });
}

export function closeChapterList() {
  $("chapters").hidden = true;
  const isUseful = openedFrom?.isConnected && openedFrom !== document.body;
  if (!isUseful && isReading()) focusPages();
  else focusQuietly(isUseful ? openedFrom : $("choose-chapter"));
}

export function turnAround() {
  newestFirst = !newestFirst;
  drawChapters();
}

export function drawChapters({ andFocus = false } = {}) {
  const list = chaptersOf(manga);
  const chapters = list?.chapters ?? [];
  $("chapter-order").textContent = newestFirst ? "NEWEST FIRST" : "OLDEST FIRST";
  $("chapter-search").hidden = chapters.length < MANY_CHAPTERS;
  $("save-several").hidden = !openChapters(manga).length;
  if (!chapters.length) {
    const reason = list?.error ?? "No English chapters open for this one right now.";
    $("chapter-list").innerHTML = `<li class="empty">${escapeHtml(reason)}</li>`;
    return;
  }

  $("chapter-about").textContent = [manga.title, list.source, countLabel(chapters.length)].filter(Boolean).join("  /  ");
  const now = isReading() && manga === state.current ? readingChapter() : nextChapter(manga);
  const lines = chapters.map((chapter, index) => drawChapter(chapter, index, now, list.isPreview));
  if (newestFirst) lines.reverse();
  $("chapter-list").innerHTML = lines.join("");

  const start = $("chapter-list").querySelector("[aria-current]") ?? $("chapter-list").querySelector("button:enabled");
  centreInList($("chapter-list"), start);
  if (andFocus) focusQuietly(start);
}

function drawChapter(chapter, index, now, isPreview) {
  const isNow = chapter.key === now?.key;
  const isRead = chapter.number > 0 && chapter.number <= manga.chaptersRead;
  const mark = isNow ? "►" : isRead ? "✓" : "";
  const isHalfway = chapter.key === manga.placeKey && manga.placePage > 1;
  const note = isNow ? (isReading() ? "You are here" : isHalfway ? `Page ${manga.placePage}` : "Up next")
    : chapter.isSaved ? "On the server"
    : isRead ? "Read"
    : isPreview ? "Preview" : "";
  const save = state.isGuest ? "" : `<button class="btn" data-save-chapter="${index}"
    aria-label="Download ${escapeHtml(chapter.name)} to this device">DOWNLOAD</button>`;
  return `<li><button data-chapter="${index}"${isNow ? ' aria-current="true"' : ""}>
    <b>${mark}</b><span>${escapeHtml(chapter.name)}</span><small>${note}</small></button>${save}</li>`;
}

/** Finds the chapter with the closest number and scrolls to it. */
export function goToChapter({ andFocus = false } = {}) {
  const wanted = parseFloat($("chapter-number").value);
  if (!(wanted >= 0)) return;
  const { chapters } = chaptersOf(manga);
  const distance = (chapter) => Math.abs(chapter.number - wanted);
  const closest = chapters.reduce((best, chapter) => (distance(chapter) < distance(best) ? chapter : best));
  const button = $("chapter-list").querySelector(`[data-chapter="${chapters.indexOf(closest)}"]`);
  centreInList($("chapter-list"), button);
  if (andFocus) focusQuietly(button);
}

export function pickChapter(index, showStory) {
  const chapter = chaptersOf(manga).chapters[index];
  $("chapters").hidden = true;
  if (isReading() && chapter.key === readingChapter().key) {
    focusPages();
    return;
  }
  if (manga !== state.current || state.screen !== "story") showStory(manga);
  openReader(manga, chapter);
}

export async function saveOne(button) {
  button.disabled = true;
  button.textContent = "WAIT...";
  if (!await saveChapters(manga, [chaptersOf(manga).chapters[button.dataset.saveChapter]])) {
    button.disabled = false;
    button.textContent = "DOWNLOAD";
  }
}

// The window shows the list, or the page for saving several.

function showPage(name) {
  for (const id of ["chapter-pick", "chapter-save"]) $(id).hidden = id !== name;
  $("chapter-order").hidden = name !== "chapter-pick";
}

export function showList() {
  showPage("chapter-pick");
}

/** Fills the source chooser: the current one at once, the others when each of them has been tried. */
async function drawSources() {
  const wanted = manga;
  const chooser = $("source");
  const now = chaptersOf(manga);
  chooser.innerHTML = `<option>${escapeHtml(now?.source || "Your files")}</option><option disabled>Trying the others...</option>`;
  const sources = await api(`/shelf/${manga.id}/sources`).catch(() => []);
  if (manga !== wanted) return;
  const names = sources.map((source) => source.source);
  chooser.innerHTML = sources.map((source) => {
    const isOnlyOne = names.indexOf(source.source) === names.lastIndexOf(source.source);
    const name = isOnlyOne ? source.source : `${source.source}: ${source.title}`;
    const note = !source.opens ? "won't open right now"
      : source.isPreview ? `${source.chapters} previews` : countLabel(source.chapters);
    return `<option value="${source.id}"${source.isCurrent ? " selected" : ""}${source.opens ? "" : " disabled"}>
      ${escapeHtml(name)} - ${note}</option>`;
  }).join("") || "<option disabled selected>No source has it in English</option>";
}

export async function pickSource(id) {
  try {
    await setSource(manga, id);
    if (manga === state.current && !isReading()) connect(manga);
    await reload();
    $("source").focus();
  } catch (error) {
    tell(error.message);
  }
}

export function showSaveSeveral() {
  const numbers = openChapters(manga).map((chapter) => chapter.number).filter((number) => number >= 0);
  const first = nextChapter(manga)?.number ?? numbers[0] ?? 1;
  $("save-from").value = first;
  $("save-to").value = numbers.filter((number) => number >= first).slice(0, 10).at(-1) ?? first;
  showPage("chapter-save");
  $("save-from").focus();
}

export async function saveSeveral(toServer) {
  const from = parseFloat($("save-from").value);
  const to = parseFloat($("save-to").value);
  const chosen = openChapters(manga).filter((chapter) => chapter.number >= from && chapter.number <= to);
  if (!chosen.length) {
    tell("There are no chapters between those numbers.");
    return;
  }
  if (await saveChapters(manga, chosen, { toServer })) {
    showList();
    tell(`Saving ${chosen.length} ${chosen.length === 1 ? "chapter" : "chapters"} ${toServer ? "on the server" : "to this PC"}. You can keep reading. Saves shows how far it is.`);
  }
}

/** Sends the reader's own CBZ files to the server, one after the other. */
export async function addFiles(files) {
  const target = manga;
  const problems = [];
  let done = 0;
  for (const file of files) {
    $("chapter-about").textContent = `Adding ${file.name} (${++done} of ${files.length})...`;
    try {
      await api(`/shelf/${target.id}/files?name=${encodeURIComponent(file.name)}`, { method: "POST", raw: file });
    } catch (error) {
      problems.push(`${file.name}: ${error.message}`);
    }
  }
  forgetChapters(target);
  if (target === state.current && !isReading()) connect(target);
  if (manga === target) await reload();
  if (problems.length) tell(problems.join(" "));
}
