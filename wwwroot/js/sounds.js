/** Button sounds, all made here with Web Audio. No recordings. */
import { settings } from "./state.js";

let audio;
let effects; // Everything the buttons play goes through here.
let echoes;
let master;
let analyser;
let lastHover = 0;

/** Browsers only allow sound after a click, so this runs when the power button is pressed. */
export function startAudio() {
  if (audio) return;
  audio = new AudioContext();
  master = audio.createGain();
  analyser = audio.createAnalyser();
  analyser.fftSize = 256;
  analyser.smoothingTimeConstant = 0.72;
  master.connect(audio.createDynamicsCompressor()).connect(audio.destination);
  master.connect(analyser);

  effects = audio.createGain();
  effects.connect(master);
  const length = audio.sampleRate * 2.2;
  const room = audio.createBuffer(2, length, audio.sampleRate);
  for (let channel = 0; channel < 2; channel++) {
    const samples = room.getChannelData(channel);
    for (let i = 0; i < length; i++) samples[i] = (Math.random() * 2 - 1) * (1 - i / length) ** 3.2;
  }
  const reverb = audio.createConvolver();
  reverb.buffer = room;
  echoes = audio.createGain();
  echoes.gain.value = 0.5;
  echoes.connect(reverb).connect(effects);
  applyVolume();
}

export const audioContext = () => audio;
export const audioOutput = () => master;
export const audioAnalyser = () => analyser;

export function applyVolume() {
  if (!audio) return;
  master.gain.value = settings.volume / 100;
  effects.gain.value = settings.soundVolume / 100;
}

/** One bell or tone. glass adds the glassy edge, slide bends the pitch, dull softens it. */
export function note(frequency, {
  at = 0, length = 0.4, volume = 0.2, type = "sine", glass = 0, ratio = 3.01, slide = 1, echo = 0.5, dull = 0,
  attack = 0.004,
} = {}) {
  if (!audio) return;
  const start = audio.currentTime + at;
  const tone = audio.createOscillator();
  tone.type = type;
  tone.frequency.setValueAtTime(frequency, start);
  if (slide !== 1) tone.frequency.exponentialRampToValueAtTime(frequency * slide, start + length * 0.6);

  if (glass) {
    const shimmer = audio.createOscillator();
    const amount = audio.createGain();
    shimmer.frequency.value = frequency * ratio;
    amount.gain.setValueAtTime(frequency * glass, start);
    amount.gain.exponentialRampToValueAtTime(1, start + length * 0.5);
    shimmer.connect(amount).connect(tone.frequency);
    shimmer.start(start);
    shimmer.stop(start + length);
  }

  let end = tone;
  if (dull) {
    const filter = audio.createBiquadFilter();
    filter.type = "lowpass";
    filter.frequency.setValueAtTime(dull, start);
    filter.frequency.exponentialRampToValueAtTime(dull / 3, start + length);
    end = tone.connect(filter);
  }

  const envelope = audio.createGain();
  envelope.gain.setValueAtTime(0, start);
  envelope.gain.linearRampToValueAtTime(volume, start + attack);
  envelope.gain.exponentialRampToValueAtTime(0.0001, start + length);
  end.connect(envelope);
  send(envelope, echo);
  tone.start(start);
  tone.stop(start + length + 0.05);
}

/** A breath of air, for page turns. */
export function air({ at = 0, length = 0.25, volume = 0.12, from = 900, to = 4200, echo = 0.4 } = {}) {
  if (!audio) return;
  const start = audio.currentTime + at;
  const noise = audio.createBuffer(1, audio.sampleRate * length, audio.sampleRate);
  const samples = noise.getChannelData(0);
  for (let i = 0; i < samples.length; i++) samples[i] = Math.random() * 2 - 1;
  const source = audio.createBufferSource();
  source.buffer = noise;

  const filter = audio.createBiquadFilter();
  filter.type = "bandpass";
  filter.Q.value = 1.4;
  filter.frequency.setValueAtTime(from, start);
  filter.frequency.exponentialRampToValueAtTime(to, start + length);

  const envelope = audio.createGain();
  envelope.gain.setValueAtTime(0, start);
  envelope.gain.linearRampToValueAtTime(volume, start + length * 0.25);
  envelope.gain.linearRampToValueAtTime(0, start + length);
  source.connect(filter).connect(envelope);
  send(envelope, echo);
  source.start(start);
}

function send(node, echo) {
  node.connect(effects);
  const amount = audio.createGain();
  amount.gain.value = echo;
  node.connect(amount).connect(echoes);
}

function swell(root, glass) {
  [1, 1.5, 2, 2.52, 3].forEach((step, i) =>
    note(root * step, { at: i * 0.07, length: 2.6, volume: 0.075, attack: 0.5, echo: 0.9, dull: 2600 }));
  [4, 5.04, 6, 8].forEach((step, i) =>
    note(root * step, { at: 0.45 + i * 0.13, length: 1.3, volume: 0.07, glass, echo: 1 }));
  air({ length: 1.3, volume: 0.05, from: 300, to: 5200, echo: 0.8 });
}

const KITS = {
  glass: {
    hover: () => note(2093, { length: 0.13, volume: 0.055, glass: 0.5 }),
    ok() {
      note(1318.5, { length: 0.5, volume: 0.13, glass: 1.1, echo: 0.7 });
      note(1975.5, { at: 0.07, length: 0.75, volume: 0.13, glass: 0.8, echo: 0.9 });
    },
    back() {
      note(1318.5, { length: 0.3, volume: 0.1, glass: 0.7 });
      note(880, { at: 0.07, length: 0.5, volume: 0.11, glass: 0.7, echo: 0.7 });
    },
    page() {
      air({ length: 0.2, volume: 0.13 });
      note(2637, { at: 0.09, length: 0.25, volume: 0.03, glass: 0.4 });
    },
    error() {
      note(311, { length: 0.16, volume: 0.15, glass: 1.4, ratio: 1.41 });
      note(294, { at: 0.13, length: 0.32, volume: 0.15, glass: 1.4, ratio: 1.41 });
    },
    start: () => swell(196, 0.9),
  },
  deep: {
    hover: () => note(523, { length: 0.11, volume: 0.12, type: "triangle", slide: 0.72, dull: 1800, echo: 0.7 }),
    ok() {
      note(110, { length: 0.4, volume: 0.3, slide: 0.6, echo: 0.4 });
      note(587, { length: 0.6, volume: 0.13, type: "triangle", dull: 3200, echo: 1 });
      note(880, { at: 0.05, length: 0.9, volume: 0.085, glass: 0.35, echo: 1 });
    },
    back() {
      note(587, { length: 0.35, volume: 0.13, type: "triangle", slide: 0.5, dull: 2000, echo: 0.9 });
      note(98, { length: 0.3, volume: 0.22, slide: 0.7 });
    },
    page() {
      air({ length: 0.32, volume: 0.16, from: 2600, to: 500, echo: 0.8 });
      note(147, { length: 0.2, volume: 0.14, slide: 0.7 });
    },
    error() {
      note(139, { length: 0.4, volume: 0.22, type: "triangle", dull: 900 });
      note(147, { length: 0.4, volume: 0.18, type: "triangle", dull: 900 });
    },
    start() {
      note(55, { length: 2.6, volume: 0.28, attack: 0.3, echo: 0.7 });
      swell(146.8, 0.4);
    },
  },
  pop: {
    hover: () => note(1174, { length: 0.06, volume: 0.08, slide: 1.25, echo: 0.15 }),
    ok() {
      note(784, { length: 0.09, volume: 0.15, type: "triangle", slide: 1.2, echo: 0.2 });
      note(1174, { at: 0.075, length: 0.1, volume: 0.15, type: "triangle", echo: 0.2 });
      note(1568, { at: 0.15, length: 0.28, volume: 0.15, type: "triangle", echo: 0.4 });
    },
    back() {
      note(1174, { length: 0.09, volume: 0.14, type: "triangle", echo: 0.2 });
      note(784, { at: 0.075, length: 0.2, volume: 0.14, type: "triangle", slide: 0.85, echo: 0.3 });
    },
    page() {
      air({ length: 0.1, volume: 0.14, from: 1800, to: 5200, echo: 0.1 });
      note(1568, { at: 0.04, length: 0.07, volume: 0.06 });
    },
    error: () => [0, 0.1].forEach((at) =>
      note(233, { at, length: 0.09, volume: 0.09, type: "square", dull: 1400, echo: 0.1 })),
    start: () => [523, 659, 784, 1046, 1318].forEach((frequency, i) =>
      note(frequency, { at: i * 0.09, length: 0.5, volume: 0.12, type: "triangle", echo: 0.7 })),
  },
};

export const SOUND_KITS = [["glass", "Glass"], ["deep", "Deep"], ["pop", "Pop"]];

/** Plays "hover", "ok", "back", "page", "error" or "start" in the chosen style. */
export function play(name) {
  if (audio?.state === "running") KITS[settings.soundKit][name]();
}

/** Hover sounds, spaced out so sweeping the mouse over a list doesn't rattle. */
export function playHover() {
  const now = performance.now();
  if (now - lastHover > 45) {
    lastHover = now;
    play("hover");
  }
}

/** The low swell of the power-on animation. */
export function playPowerOn() {
  note(48, { length: 3, volume: 0.34, attack: 0.05, slide: 0.7, echo: 0.6 });
  air({ length: 2.6, volume: 0.07, from: 200, to: 2600, echo: 1 });
}

export function playPageTurn() {
  air({ length: 0.2, volume: 0.1, from: 1400, to: 5200, echo: 0.15 });
  air({ at: 0.13, length: 0.13, volume: 0.06, from: 3200, to: 900, echo: 0.1 });
}

export function playChapterDone() {
  [659, 784, 988, 1319, 1568].forEach((frequency, i) =>
    note(frequency, { at: 0.12 + i * 0.09, length: 1.1, volume: 0.07, glass: 0.4, ratio: 4, echo: 1 }));
}
