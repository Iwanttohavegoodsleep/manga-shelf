/** The settings screen. */
import { $ } from "./dom.js";
import { settings, state } from "./state.js";
import { SOUND_KITS } from "./sounds.js";
import { wallpaperCredits, wallpaperName } from "./wallpapers.js";

const buttons = (label, key, options) => `<span>${label}</span><div>${options
  .map(([value, text]) => `<button class="btn" data-setting="${key}" data-value="${value}"
    aria-pressed="${String(settings[key]) === value}">${text}</button>`)
  .join("")}</div>`;

const slider = (label, key) => `<label for="set-${key}">${label}</label><div><input id="set-${key}" data-slider="${key}"
  type="range" min="0" max="100" value="${settings[key]}" style="--filled:${settings[key]}%"></div>`;

const chooser = (label, id, value) =>
  `<span>${label}</span><div><button class="btn" id="${id}">${value}  ▼</button></div>`;

const ON_OFF = [["true", "On"], ["false", "Off"]];

export function drawConfig() {
  $("settings").innerHTML = [
    buttons("Music", "musicOn", ON_OFF),
    chooser("Song", "choose-song", settings.song || "First song"),
    slider("Music volume", "musicVolume"),
    buttons("Sounds", "soundKit", SOUND_KITS),
    slider("Sound volume", "soundVolume"),
    buttons("Text speed", "textSpeed", ["Slow", "Normal", "Instant"].map((name) => [name, name])),
    buttons("Weather", "weather", [["snow", "Snow"], ["rain", "Rain"], ["petals", "Petals"], ["none", "Clear"]]),
    chooser("Wallpaper", "choose-wallpaper", wallpaperName()),
    buttons("Behind pages", "readerBackground", [["animated", "Animated"], ["blank", "Blank"]]),
    buttons("Player colour", "skin", [["navy", "Navy"], ["black", "Black"], ["wine", "Wine"]]),
    buttons("Old TV look", "tvLook", [["all", "Everything"], ["pictures", "Pictures"], ["off", "Off"]]),
    state.isGuest ? '<span>Guest shelf</span><div><button class="btn" id="reset-shelf">START AGAIN</button></div>' : "",
  ].join("");
  $("photo-credits").innerHTML = wallpaperCredits();
}
