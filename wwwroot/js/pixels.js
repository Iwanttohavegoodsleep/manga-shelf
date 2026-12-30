/**
 * Drawing in the style of an old PC: few colours, ordered dithering and hard edges.
 * Everything here is drawn in code, one dot at a time.
 */
import { escapeHtml } from "./dom.js";

const BAYER = [0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5];
const bayerAt = (x, y) => BAYER[(x & 3) + ((y & 3) << 2)];
const SHADOW = "#02062a";

export const makeCanvas = (width, height) =>
  Object.assign(document.createElement("canvas"), { width, height });

/** A context for canvases whose pixels are read back often. */
export const readableContext = (canvas) => canvas.getContext("2d", { willReadFrequently: true });

/** What each brightness becomes at each of the 16 dots of the pattern. Moving pictures need this many times a second. */
const shadeTables = new Map();

function shadesFor(step) {
  if (!shadeTables.has(step)) {
    shadeTables.set(step, Array.from({ length: 16 }, (_, dot) => {
      const nudge = (bayerAt(dot & 3, dot >> 2) / 16 - 0.47) * step;
      return Uint8ClampedArray.from({ length: 256 }, (_, shade) => Math.round((shade + nudge) / step) * step);
    }));
  }
  return shadeTables.get(step);
}

/**
 * Reduces a picture to a few colours with a dot pattern in between.
 * With cutoff, see-through pixels become either solid or empty.
 */
export function dither(context, width, height, step, cutoff) {
  const image = context.getImageData(0, 0, width, height);
  const data = image.data;
  const shades = shadesFor(step);
  for (let y = 0, i = 0; y < height; y++) {
    for (let x = 0; x < width; x++, i += 4) {
      if (cutoff) {
        if (data[i + 3] < cutoff) {
          data[i + 3] = 0;
          continue;
        }
        data[i + 3] = 255;
      }
      const row = shades[(y & 3) * 4 + (x & 3)];
      data[i] = row[data[i]];
      data[i + 1] = row[data[i + 1]];
      data[i + 2] = row[data[i + 2]];
    }
  }
  context.putImageData(image, 0, 0);
}

// Icons, one letter per dot.
const ICONS = {
  star: ["...#...", "...#...", "..###..", "#######", "..###..", "...#...", "...#..."],
  play: ["##.......", "####.....", "######...", "########.", "#########", "########.", "######...", "####.....", "##......."],
  pause: Array(9).fill("###..###"),
  prev: ["##.....##", "##...####", "##.######", "#########", "##.######", "##...####", "##.....##"],
  next: ["##.....##", "####...##", "######.##", "#########", "######.##", "####...##", "##.....##"],
  note: ["...######", "...######", "...#....#", "...#....#", "...#....#", ".###..###", "####.####", "####.####", ".##...##."],
  mute: ["#..######", ".#.######", "..##....#", "...#....#", "...##...#", ".###.####", "####.####", "####.##.#", ".##...##.#"],
  volume: ["....#....", "..###..#.", "#####.#.#", "#####.#.#", "#####.#.#", "..###..#.", "....#...."],
  left: ["....##", "..####", ".#####", "######", ".#####", "..####", "....##"],
  right: ["##....", "####..", "#####.", "######", "#####.", "####..", "##...."],
  up: ["...#...", "..###..", ".#####.", "#######"],
  down: ["#######", ".#####.", "..###..", "...#..."],
  minimise: [".......", ".......", ".......", ".......", ".......", "#######"],
  maximise: ["#######", "#######", "#.....#", "#.....#", "#.....#", "#######"],
  close: ["##..##", ".####.", "..##..", ".####.", "##..##"],
  gem: ["....#....", "...###...", "..#####..", ".#######.", "#########", ".#######.", "..#####..", "...###...", "....#...."],
};

const POINTER = [
  "#", "##", "#*#", "#**#", "#***#", "#****#", "#*****#", "#******#", "#*******#", "#********#", "#*****#####",
  "#**#**#", "#*##**#", "##..#**#", "#...#**#", ".....##",
];

function drawIcon(rows) {
  const canvas = makeCanvas(Math.max(...rows.map((row) => row.length)) + 1, rows.length + 1);
  const context = canvas.getContext("2d");
  for (const [colour, offset] of [[SHADOW, 1], ["#fff", 0]]) {
    context.fillStyle = colour;
    rows.forEach((row, y) =>
      [...row].forEach((dot, x) => dot === "#" && context.fillRect(x + offset, y + offset, 1, 1)));
  }
  return canvas;
}

function drawPowerButton() {
  const canvas = makeCanvas(46, 46);
  const context = canvas.getContext("2d");
  const greys = ["#4a5268", "#3a4156", "#2b3144", "#1e2333"];
  for (let y = 0; y < 46; y++) {
    for (let x = 0; x < 46; x++) {
      const fromCentre = Math.hypot(x - 22.5, y - 22.5);
      const ring = Math.hypot(x - 22.5, y - 23.5);
      const isGap = Math.abs(x - 22.5) < 4.6 && y < 23;
      let colour;
      if (fromCentre < 22.5) {
        const shade = ((x + y) / 23 | 0) + (bayerAt(x, y) > 8 && (x + y) % 23 > 14 ? 1 : 0);
        colour = fromCentre > 21 ? "#5a6480" : fromCentre > 19 ? "#10131d" : greys[Math.min(3, shade)];
      }
      const isSymbol = (ring < 10.5 && ring > 7.5 && !isGap) || (Math.abs(x - 22.5) < 1.6 && y > 9 && y < 23);
      if (isSymbol) colour = "#ff5a5a";
      if (colour) {
        context.fillStyle = colour;
        context.fillRect(x, y, 1, 1);
      }
    }
  }
  return canvas;
}

function drawPointer(fill, outline, size) {
  const canvas = makeCanvas(12 * size, 17 * size);
  const context = canvas.getContext("2d");
  POINTER.forEach((row, y) =>
    [...row].forEach((dot, x) => {
      if (dot === ".") return;
      context.fillStyle = dot === "#" ? outline : fill;
      context.fillRect(x * size, y * size, size, size);
    }));
  return `url(${canvas.toDataURL()}) 0 0,`;
}

/** A strip that fades out in dots, for the choice bars. */
function dottedFade(width, strengthAt, colour) {
  const canvas = makeCanvas(width, 4);
  const context = canvas.getContext("2d");
  context.fillStyle = colour;
  for (let y = 0; y < 4; y++) {
    for (let x = 0; x < width; x++) {
      if (strengthAt(x / width) * 16 > bayerAt(x, y) + 0.5) context.fillRect(x, y, 1, 1);
    }
  }
  return `url(${canvas.toDataURL()})`;
}

/** Draws every icon on the page, plus the pictures the style sheet needs. */
export function drawIcons(scale) {
  document.querySelectorAll("[data-icon]").forEach((element) => {
    const { icon } = element.dataset;
    const canvas = icon === "power" ? drawPowerButton() : drawIcon(ICONS[icon]);
    element.style.backgroundImage = `url(${canvas.toDataURL()})`;
    if (element.closest(".win")) {
      element.style.width = `${canvas.width}px`;
      element.style.height = `${canvas.height}px`;
    }
  });

  const root = document.documentElement.style;
  const fromLeft = (x) => Math.min(1, x * 4.6);
  root.setProperty("--choice", dottedFade(280, fromLeft, "#14257c"));
  root.setProperty("--choice-hover", dottedFade(280, fromLeft, "#c0386c"));
  root.setProperty("--menu-hover", dottedFade(96, (x) => 0.5 - x * 0.62, "#5f86e0"));
  root.setProperty("--scroll-up", `url(${drawIcon(ICONS.up).toDataURL()})`);
  root.setProperty("--scroll-down", `url(${drawIcon(ICONS.down).toDataURL()})`);
  const size = scale >= 2 ? 2 : 1;
  root.setProperty("--cursor", `${drawPointer("#fff", "#101840", size)}auto`);
  root.setProperty("--hand", `${drawPointer("#ffd0e2", "#a51f56", size)}pointer`);
}

// Silver lettering, like the titles on old CD-ROM games.
const SILVER = [
  [0.16, [255, 255, 255]], [0.34, [214, 232, 255]], [0.48, [160, 196, 250]], [0.58, [92, 134, 220]],
  [0.72, [232, 244, 255]], [0.88, [196, 220, 255]], [Infinity, [150, 186, 240]],
];
const OUTLINE = [6, 16, 72];
const lettering = new Map();

/** Text as a pixel picture, shrunk until it fits maxWidth. */
export function silverText(text, size, maxWidth = Infinity) {
  const key = `${text}/${size}/${maxWidth}`;
  if (!lettering.has(key)) lettering.set(key, drawSilverText(text, size, maxWidth));
  return lettering.get(key);
}

/** Lettering drawn before the fonts arrived has to be drawn again. */
export const forgetSilverText = () => lettering.clear();

function drawSilverText(text, size, maxWidth) {
  const capitals = text.toUpperCase();
  const font = () => `900 ${size}px Cinzel, DotGothic16, serif`;
  const ruler = makeCanvas(1, 1).getContext("2d");
  ruler.font = font();
  while (size > 9 && ruler.measureText(capitals).width + 6 > maxWidth) {
    size--;
    ruler.font = font();
  }

  const width = Math.ceil(ruler.measureText(capitals).width) + 6;
  const height = Math.ceil(size * 1.12) + 4;
  const canvas = makeCanvas(width, height);
  const context = readableContext(canvas);
  context.font = font();
  context.fillStyle = "#fff";
  context.fillText(capitals, 2, Math.round(size * 0.9) + 1);

  const letters = context.getImageData(0, 0, width, height);
  const result = context.createImageData(width, height);
  const threshold = size < 20 ? 92 : 120;
  const isInk = (x, y) =>
    x >= 0 && y >= 0 && x < width && y < height && letters.data[(y * width + x) * 4 + 3] > threshold;
  const isEdge = (x, y) =>
    isInk(x - 1, y) || isInk(x + 1, y) || isInk(x, y - 1) || isInk(x, y + 1) || isInk(x - 1, y - 1)
    || isInk(x - 1, y - 2) || isInk(x - 2, y - 2);
  const top = Math.round(size * 0.16);
  const capitalHeight = Math.round(size * 0.74);

  for (let y = 0; y < height; y++) {
    for (let x = 0; x < width; x++) {
      const colour = isInk(x, y)
        ? SILVER.find(([end]) => (y - top) / capitalHeight < end)[1]
        : isEdge(x, y) && OUTLINE;
      if (colour) result.data.set([...colour, 255], (y * width + x) * 4);
    }
  }
  context.putImageData(result, 0, 0);
  return `<img class="px" alt="${escapeHtml(text)}" src="${canvas.toDataURL()}" width="${width}" height="${height}">`;
}

/** Fills an area with a photo, like background-size: cover. Large photos are halved step by step to stay smooth. */
export function drawCover(context, photo, width, height, { x = 50, y = 50, zoom = 1, filter = "none" } = {}) {
  let sourceWidth = photo.naturalWidth;
  let sourceHeight = photo.naturalHeight;
  const factor = zoom * Math.max(width / sourceWidth, height / sourceHeight);
  const drawnWidth = sourceWidth * factor;
  const drawnHeight = sourceHeight * factor;

  let source = photo;
  while (sourceWidth / 2 > drawnWidth) {
    sourceWidth >>= 1;
    sourceHeight >>= 1;
    const half = makeCanvas(sourceWidth, sourceHeight);
    const halfContext = half.getContext("2d");
    halfContext.imageSmoothingQuality = "high";
    halfContext.drawImage(source, 0, 0, sourceWidth, sourceHeight);
    source = half;
  }

  context.imageSmoothingEnabled = true;
  context.imageSmoothingQuality = "high";
  context.filter = filter;
  context.drawImage(source, (width - drawnWidth) * x / 100, (height - drawnHeight) * y / 100, drawnWidth, drawnHeight);
  context.filter = "none";
}

/** Runs the callback when a picture has loaded, or at once if it already has. */
export function whenLoaded(image, callback) {
  if (image.complete) {
    if (image.naturalWidth) callback();
  } else {
    image.addEventListener("load", callback, { once: true });
  }
}
