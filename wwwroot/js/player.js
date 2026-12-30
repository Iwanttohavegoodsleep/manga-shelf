/** The player itself: its size, its painted body, and everything that moves. */
import { $, calm, isTall } from "./dom.js";
import { settings, state, savePreferences } from "./state.js";
import { dither, drawIcons, readableContext, silverText } from "./pixels.js";
import { drawGlass } from "./glass.js";
import { audioAnalyser } from "./sounds.js";
import { drawSongTime } from "./music.js";
import { drawWallpaper } from "./wallpapers.js";

const WIDTH = 600;
const HEIGHT = 440;
const PHONE_WIDTH = 256;
const FRAME_TIME = 42; // Moves in small steps, like an old game.
const BLACK = "#01030f";

const weatherCanvas = $("weather");
const weatherContext = weatherCanvas.getContext("2d");
const glassContext = readableContext($("glass"));
const startContext = readableContext($("start-glass"));
const barsContext = $("bars").getContext("2d");

/**
 * Lays the player out at old-PC size and enlarges it. One drawn dot covers a whole number of real
 * dots whenever there is room, so nothing looks smeared.
 */
export function fitPlayer() {
  const isPhone = innerWidth <= 760;
  const density = devicePixelRatio || 1;
  document.body.classList.toggle("tall", isPhone);
  const ideal = isPhone ? innerWidth / PHONE_WIDTH : Math.min(innerWidth / (WIDTH + 4), innerHeight / (HEIGHT + 2));
  const whole = Math.floor(ideal * density + 0.02);
  const scale = whole >= 1 && (isPhone || whole / density > ideal * 0.8) ? whole / density : ideal;
  state.scale = scale;
  document.documentElement.style.setProperty("--scale", scale);

  const player = $("player");
  let [screenWidth, screenHeight] = [475, 356];
  if (isPhone) {
    const [width, height] = [innerWidth / scale, innerHeight / scale];
    player.style.setProperty("--width", `${width}px`);
    player.style.setProperty("--height", `${height}px`);
    player.style.transform = `scale(${scale})`;
    screenWidth = Math.ceil(width) - 2;
    screenHeight = Math.ceil(height) - 70;
  } else {
    const centre = (room, size) => Math.round((room - size * scale) / 2 * density) / density;
    player.style.transform = `translate(${centre(innerWidth, WIDTH)}px, ${centre(innerHeight, HEIGHT)}px) scale(${scale})`;
  }

  // Manga art is drawn with all the dots the display has; everything else in old-PC dots.
  const sharpness = Math.max(1, Math.min(3, scale * density));
  resize(weatherCanvas, screenWidth, screenHeight);
  resize($("glass"), screenWidth, screenHeight);
  const artChanged = resize($("art"), Math.round(screenWidth * sharpness), Math.round(screenHeight * sharpness));
  resize($("start-glass"), Math.ceil(innerWidth / scale), Math.ceil(innerHeight / scale));
  if (artChanged) {
    startWeather();
    document.dispatchEvent(new Event("art-resized"));
  }

  document.querySelectorAll("[data-silver]").forEach((element) => {
    element.dataset.text ||= element.textContent;
    const size = Number(element.dataset.silver);
    element.innerHTML = silverText(element.dataset.text, isPhone && size > 30 ? 28 : size);
  });
  drawIcons(scale);
  drawWallpaper();
}

function resize(canvas, width, height) {
  if (canvas.width === width && canvas.height === height) return false;
  canvas.width = width;
  canvas.height = height;
  return true;
}

/** Paints the player's body in the chosen colour. */
export function drawBody() {
  document.body.dataset.skin = settings.skin;
  const context = readableContext($("body"));
  const styles = getComputedStyle(document.body);
  const colour = (name) => styles.getPropertyValue(`--${name}`).trim();
  const [light, middle, dark, rim] = ["light", "middle", "dark", "rim"].map(colour);

  const fill = (style, x, y, width, height) => {
    context.fillStyle = style;
    context.fillRect(x, y, width, height);
  };
  const bevel = (x, y, width, height, low, high) => {
    fill(high, x, y, width, 1);
    fill(high, x, y, 1, height);
    fill(low, x, y + height - 1, width, 1);
    fill(low, x + width - 1, y, 1, height);
  };
  const gradient = (from, to, stops, [x, y, width, height], isAcross = false) => {
    const paint = isAcross ? context.createLinearGradient(from, 0, to, 0) : context.createLinearGradient(0, from, 0, to);
    stops.forEach(([at, style]) => paint.addColorStop(at, style));
    fill(paint, x, y, width, height);
  };

  context.clearRect(0, 0, WIDTH, HEIGHT);
  gradient(0, HEIGHT, [[0, light], [0.09, middle], [0.5, dark], [0.86, middle], [1, light]], [0, 0, WIDTH, HEIGHT]);
  dither(context, WIDTH, HEIGHT, 18);
  bevel(0, 0, WIDTH, HEIGHT, BLACK, BLACK);
  bevel(1, 1, WIDTH - 2, HEIGHT - 2, dark, "#fff");
  bevel(2, 2, WIDTH - 4, HEIGHT - 4, middle, rim);

  // Title bar.
  gradient(4, 596, [[0, middle], [1, light]], [4, 4, 592, 16], true);
  bevel(4, 4, 592, 16, rim, BLACK);

  // Sunken menu and raised music strip.
  fill(dark, 7, 23, 104, 358);
  bevel(7, 23, 104, 358, rim, BLACK);
  bevel(6, 22, 106, 360, light, dark);
  gradient(386, 434, [[0, light], [0.25, middle], [1, dark]], [6, 386, 588, 48]);
  bevel(6, 386, 588, 48, BLACK, rim);
  bevel(5, 385, 590, 50, light, BLACK);

  // Cut the corners.
  for (const [x, y] of [[0, 0], [597, 0], [0, 437], [597, 437]]) context.clearRect(x, y, 3, 3);
  for (const [x, y, stepX, stepY] of [[0, 0, 1, 1], [599, 0, -1, 1], [0, 439, 1, -1], [599, 439, -1, -1]]) {
    for (let i = 0; i < 4; i++) fill(BLACK, x + (3 - i) * stepX, y + i * stepY, 1, 1);
  }
  dither(context, WIDTH, HEIGHT, 12, 128);
}

// Weather over the story picture.

let flakes = [];
const FLAKE_COUNT = { snow: 52, rain: 70, petals: 18, none: 0 };

export function startWeather() {
  flakes = Array.from({ length: FLAKE_COUNT[settings.weather] ?? 0 }, () => ({
    x: Math.random() * weatherCanvas.width,
    y: Math.random() * weatherCanvas.height,
    size: 0.4 + Math.random(),
    angle: Math.random() * 7,
  }));
}

function drawWeather() {
  const { width, height } = weatherCanvas;
  const paint = (colour, x, y, w, h) => {
    weatherContext.fillStyle = colour;
    weatherContext.fillRect(Math.floor(x), Math.floor(y), w, h);
  };
  weatherContext.clearRect(0, 0, width, height);
  const ground = height - (isTall() ? 128 : 122); // The top of the text box.
  for (const flake of flakes) {
    flake.angle += 0.05;
    if (settings.weather === "rain") {
      flake.y += 15 * flake.size;
      paint("#dce8ff99", flake.x, flake.y, 1, Math.floor(11 * flake.size));
    } else if (settings.weather === "snow") {
      flake.y += 1.4 * flake.size;
      flake.x += Math.sin(flake.angle) * 0.7;
      const size = flake.size > 1.1 ? 2 : 1;
      paint("#fff", flake.x, flake.y, size, size);
    } else {
      flake.y += 1.3 * flake.size;
      flake.x -= 1.3;
      const isFlat = Math.sin(flake.angle) > 0;
      paint("#ffc4d8", flake.x, flake.y, isFlat ? 3 : 2, 2);
      paint("#f08cb0", Math.floor(flake.x) + (isFlat ? 2 : 0), Math.floor(flake.y) + 1, 1, isFlat ? 1 : 2);
    }
    if (flake.y > ground) {
      flake.y = -8;
      flake.x = Math.random() * width;
    }
    if (flake.x < -8) flake.x = width + 5;
  }
}

// Sound bars under the menu.

const peaks = Array(16).fill(0);
const levels = new Uint8Array(128);

function drawBars() {
  barsContext.fillStyle = "#040818";
  barsContext.fillRect(0, 0, 92, 90);
  drawSongTime();
  const analyser = audioAnalyser();
  if (!analyser) return;
  analyser.getByteFrequencyData(levels);
  for (let column = 0; column < 16; column++) {
    const x = 6 + column * 5;
    const level = Math.min(16, Math.round(levels[1 + Math.round(column ** 1.35)] / 255 * 19));
    peaks[column] = Math.max(level, peaks[column] - 0.35);
    for (let row = 0; row < 16; row++) {
      const lit = row > 12 ? "#ff7aa8" : row > 8 ? "#ffe27a" : "#5fc8ff";
      barsContext.fillStyle = row < level ? lit : "#0c1a44";
      barsContext.fillRect(x, 81 - row * 5, 4, 4);
    }
    barsContext.fillStyle = "#fff";
    barsContext.fillRect(x, 83 - Math.round(peaks[column]) * 5, 4, 1);
  }
}

// Start-up: lights circling in front of the glass.

function drawStart(time) {
  const { width, height } = $("start-glass");
  drawGlass(startContext, width, height, time * 2.2);
  for (let i = 0; i < 8; i++) {
    const angle = time / 800 + i * 0.785;
    const x = width / 2 + Math.cos(angle) * Math.min(190, width * 0.4);
    const y = height * 0.46 + Math.sin(angle * 1.5 + i) * 46;
    const light = startContext.createRadialGradient(x, y, 0, x, y, 20);
    light.addColorStop(0, "#fff");
    light.addColorStop(0.2, i % 2 ? "#6fb0ffaa" : "#c79bffaa");
    light.addColorStop(1, "#1030a000");
    startContext.fillStyle = light;
    startContext.fillRect(x - 20, y - 20, 40, 40);
  }
  dither(startContext, width, height, 20);
}

let skipGlass = false;

function drawFrame() {
  const time = performance.now();
  const start = $("start");
  if (!start.hidden) {
    if (start.classList.contains("on") && !start.classList.contains("off")) drawStart(time);
  }
  if (!$("reader").hidden) {
    skipGlass = !skipGlass;
    if (!skipGlass && settings.readerBackground !== "blank") drawReaderGlass(time);
  } else if (!$("player").hidden) {
    drawBars();
    if (state.screen === "story") {
      drawWeather();
    } else {
      skipGlass = !skipGlass;
      if (!skipGlass) {
        const { width, height } = $("glass");
        const isTitle = state.screen === "title";
        drawGlass(glassContext, width, height, isTitle ? time : time / 2, { bright: true, strength: isTitle ? 1 : 0.38 });
        dither(glassContext, width, height, 20);
      }
    }
  }
}

export function startMoving() {
  if (!document.hidden) drawFrame();
  if (calm) {
    // One still picture is enough, but the song's clock keeps running.
    setInterval(() => !document.hidden && drawSongTime(), 500);
  } else {
    setTimeout(() => requestAnimationFrame(startMoving), FRAME_TIME);
  }
}

// Behind the pages of the reader: glass blocks drifting slowly, or only the still blue fog.

const readerContext = readableContext($("reader-glass"));

/** Fits the reader's background to the window and shows the chosen kind. */
export function drawReaderBackground() {
  $("reader-background").textContent = settings.readerBackground === "blank" ? "BG: BLANK" : "BG: ANIMATED";
  resize($("reader-glass"), Math.ceil(innerWidth / state.scale), Math.ceil(innerHeight / state.scale));
  drawReaderGlass(performance.now());
}

export function changeReaderBackground() {
  settings.readerBackground = settings.readerBackground === "blank" ? "animated" : "blank";
  savePreferences();
  drawReaderBackground();
}

function drawReaderGlass(time) {
  const { width, height } = $("reader-glass");
  const hasBlocks = settings.readerBackground !== "blank";
  drawGlass(readerContext, width, height, 23000 + (hasBlocks ? time / 2 : 0), { strength: 0.6, hasBlocks });
  readerContext.fillStyle = "#02061f88";
  readerContext.fillRect(0, 0, width, height);
  dither(readerContext, width, height, 14);
}
