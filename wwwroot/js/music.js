/** The music player at the bottom: one song at a time, faded in and out. */
import { $, focusQuietly, isTall, escapeHtml } from "./dom.js";
import { settings, state, savePreferences } from "./state.js";
import { audioContext, audioOutput } from "./sounds.js";

const MODES = { all: "PLAY ALL", one: "REPEAT 1", mix: "SHUFFLE" };

let songs = [];
let element;
let fader;
let playing = "";
let openedFrom;

const currentSong = () => songs.find((song) => song.name === settings.song) ?? songs[0];
const targetVolume = () => settings.musicVolume / 100;

export function setSongs(list) {
  songs = list;
  drawDeck();
}

export function startMusic() {
  const audio = audioContext();
  element = new Audio();
  element.addEventListener("ended", () => settings.musicOn && stepSong(1));
  fader = audio.createGain();
  fader.gain.value = 0;
  audio.createMediaElementSource(element).connect(fader).connect(audioOutput());
  document.addEventListener("visibilitychange", () => {
    if (!settings.musicOn || !playing) return;
    if (document.hidden) element.pause();
    else resume();
  });
}

export function stopMusic() {
  if (!element) return;
  fader.gain.cancelScheduledValues(0);
  fader.gain.value = 0;
  element.pause();
  playing = "";
}

const resume = () => element.play().catch(() => {}); // The browser may still want a click first.

function fadeTo(volume, seconds) {
  const now = audioContext().currentTime;
  fader.gain.cancelScheduledValues(now);
  fader.gain.setValueAtTime(fader.gain.value, now);
  fader.gain.linearRampToValueAtTime(volume, now + seconds);
}

/** Plays the chosen song. It simply goes on if that song is playing already. */
export function updateMusic({ fast = false } = {}) {
  drawDeck();
  const song = currentSong();
  if (!element || !song) return;

  element.loop = settings.playMode === "one";
  if (!settings.musicOn) {
    fadeTo(0, 0.25);
    setTimeout(() => !settings.musicOn && element.pause(), 280);
    return;
  }

  if (playing === song.name) {
    if (element.paused) resume();
    fadeTo(targetVolume(), 0.4);
    return;
  }

  const wait = !element.src || element.paused ? 0 : fast ? 130 : 700;
  playing = song.name;
  fadeTo(0, wait / 1000);
  setTimeout(() => {
    if (playing !== song.name) return; // Changed again in the meantime.
    element.src = `/api/music/${song.file}`;
    if (!settings.musicOn) return;
    resume();
    fadeTo(targetVolume(), fast ? 0.25 : 1.6);
  }, wait);
}

export function setMusicVolume() {
  if (element && settings.musicOn) {
    fader.gain.setTargetAtTime(targetVolume(), audioContext().currentTime, 0.05);
  }
}

export function chooseSong(name) {
  settings.song = name;
  settings.musicOn = true;
  changed({ fast: true });
}

export function stepSong(direction) {
  if (!songs.length) return;
  const index = songs.indexOf(currentSong());
  let next = (index + direction + songs.length) % songs.length;
  if (settings.playMode === "mix" && songs.length > 1) {
    do next = Math.floor(Math.random() * songs.length); while (next === index);
  }
  chooseSong(songs[next].name);
}

export function nextMode() {
  const modes = Object.keys(MODES);
  settings.playMode = modes[(modes.indexOf(settings.playMode) + 1) % modes.length];
  changed();
}

export function toggleMusic() {
  settings.musicOn = !settings.musicOn;
  changed();
}

function changed(options) {
  savePreferences();
  updateMusic(options);
  if (!$("songs").hidden) drawPlaylist();
}

export function seekTo(fraction) {
  if (element?.duration) element.currentTime = fraction * element.duration;
}

function drawDeck() {
  const song = currentSong();
  $("song-name").textContent = song ? `${numberOf(song)}. ${song.name}` : "No songs yet";
  $("song-about").textContent = song
    ? `${settings.musicOn ? "Playing" : "Paused"}  ${song.length}  ${song.by}`
    : "Put some in the music folder";
  $("mode").textContent = $("playlist-mode").textContent = MODES[settings.playMode];
  $("deck").classList.toggle("off", !settings.musicOn);
  for (const id of ["music-toggle", "reader-music"]) {
    $(id).setAttribute("aria-pressed", settings.musicOn);
    $(id).title = settings.musicOn ? "Pause music" : "Play music";
    $(id).setAttribute("aria-label", $(id).title);
  }
}

const numberOf = (song) => String(songs.indexOf(song) + 1).padStart(2, "0");

/** Moves the clock and the position bar along. */
export function drawSongTime() {
  const seconds = element?.currentTime ?? 0;
  const text = `${Math.floor(seconds / 60)}:${String(Math.floor(seconds % 60)).padStart(2, "0")}`;
  if ($("time").textContent !== text) $("time").textContent = text;
  const seek = $("seek");
  if (!seek.matches(":active")) {
    seek.value = element?.duration ? (seconds / element.duration) * 1000 : 0;
    seek.style.setProperty("--filled", `${seek.value / 10}%`);
  }
}

// The playlist window.

export function togglePlaylist(button) {
  if (!$("songs").hidden) {
    closePlaylist();
    return;
  }

  // It sits on the player's edge, like an old music program, unless there is no room.
  openedFrom = button;
  const window = $("songs");
  const isDocked = $("reader").hidden && !isTall();
  window.classList.toggle("dock", isDocked);
  const deck = $("deck").getBoundingClientRect();
  window.style.left = isDocked ? `${deck.left / state.scale + 1}px` : "";
  window.style.bottom = isDocked ? `${(innerHeight - deck.top) / state.scale + 3}px` : "";
  window.hidden = false;
  drawPlaylist();
  const chosen = $("song-list").querySelector("[aria-checked=true]");
  focusQuietly(chosen);
  centreInList($("song-list"), chosen);
}

export function closePlaylist() {
  $("songs").hidden = true;
  focusQuietly(openedFrom?.isConnected ? openedFrom : $("reader").hidden ? $("song") : $("reader-stage"));
  document.dispatchEvent(new Event("preferences-changed"));
}

function drawPlaylist() {
  const now = currentSong();
  const line = (name, label, length) => `<li><button role="radio" data-song="${escapeHtml(name)}"
    aria-checked="${name === now?.name}"${name === now?.name ? ' class="on"' : ""}>
    <b>${name === now?.name ? "►" : ""}</b><span>${escapeHtml(label)}</span><small>${escapeHtml(length)}</small></button></li>`;
  $("song-list").innerHTML = songs.map((song) => line(song.name, `${numberOf(song)}. ${song.name}`, song.length)).join("");
  $("playlist-toggle").textContent = settings.musicOn ? "PAUSE" : "PLAY";
  $("playlist-volume").value = settings.musicVolume;
  $("playlist-volume").style.setProperty("--filled", `${settings.musicVolume}%`);
}

/** Scrolls a list so that one of its buttons is in the middle. */
export function centreInList(list, button) {
  const item = button?.closest("li");
  if (item) list.scrollTop = item.offsetTop - list.offsetTop - (list.clientHeight - item.offsetHeight) / 2;
}
