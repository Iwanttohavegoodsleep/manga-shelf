/** Glass blocks drifting through blue fog: the player's own background. */

const CORNERS = [[-1, -1, -1], [1, -1, -1], [1, 1, -1], [-1, 1, -1], [-1, -1, 1], [1, -1, 1], [1, 1, 1], [-1, 1, 1]];
const FACES = [[0, 1, 2, 3], [4, 5, 6, 7], [0, 1, 5, 4], [2, 3, 7, 6], [1, 2, 6, 5], [0, 3, 7, 4]];

// Fixed fractions instead of random numbers, so the blocks are always spread out well.
const blocks = Array.from({ length: 26 }, (_, i) => ({
  x: (i * 0.618 % 1) * 2 - 1,
  y: (i * 0.377 % 1) * 2 - 1,
  depth: 0.4 + (i * 0.271 % 1) * 1.6,
  size: 0.07 + (i * 0.519 % 1) * 0.12,
  angle: i,
  speed: 0.2 + (i * 0.733 % 1) * 0.5,
})).sort((a, b) => b.depth - a.depth);

export function drawGlass(context, width, height, time, { bright = false, strength = 1, hasBlocks = true } = {}) {
  drawFog(context, width, height, time, bright);
  if (hasBlocks) for (const block of blocks) drawBlock(context, width, height, time, block, strength);
}

function drawFog(context, width, height, time, bright) {
  const base = context.createRadialGradient(width / 2, height * 0.45, 0, width / 2, height / 2, width * 0.72);
  base.addColorStop(0, bright ? "#3f6fd0" : "#1c3a94");
  base.addColorStop(0.5, bright ? "#1c3c9a" : "#0a1a58");
  base.addColorStop(1, "#02061f");
  context.fillStyle = base;
  context.fillRect(0, 0, width, height);

  for (let i = 0; i < 5; i++) {
    const x = width * (0.5 + 0.5 * Math.sin(time / 7000 + i * 1.9));
    const y = height * (0.5 + 0.34 * Math.cos(time / 9000 + i * 2.3));
    const cloud = context.createRadialGradient(x, y, 0, x, y, width * 0.34);
    cloud.addColorStop(0, "#8fbaff2e");
    cloud.addColorStop(1, "#8fbaff00");
    context.fillStyle = cloud;
    context.fillRect(0, 0, width, height);
  }
}

function drawBlock(context, width, height, time, block, strength) {
  const turnY = time / 2600 * block.speed + block.angle;
  const turnX = time / 3400 * block.speed + block.angle * 2;
  const [cosY, sinY, cosX, sinX] = [Math.cos(turnY), Math.sin(turnY), Math.cos(turnX), Math.sin(turnX)];
  const centreY = ((block.y + 1 + time / 26000 * block.speed) % 2) - 1;

  const points = CORNERS.map(([cornerX, cornerY, cornerZ]) => {
    const x = cornerX * cosY + cornerZ * sinY;
    const depth = -cornerX * sinY + cornerZ * cosY;
    const y = cornerY * cosX - depth * sinX;
    const z = cornerY * sinX + depth * cosX;
    const perspective = width * 0.42 / (block.depth + z * block.size + 0.25);
    return [
      width / 2 + (block.x * 1.3 + x * block.size) * perspective,
      height / 2 + (-centreY * 1.2 + y * block.size) * perspective,
      z,
    ];
  });

  const fade = strength * Math.min(1, 0.75 / block.depth);
  const depthOf = (face) => face.reduce((sum, corner) => sum + points[corner][2], 0);
  [...FACES].sort((a, b) => depthOf(b) - depthOf(a)).forEach((face, order) => {
    context.beginPath();
    for (const corner of face) context.lineTo(points[corner][0], points[corner][1]);
    context.closePath();
    context.fillStyle = `rgba(${order > 3 ? "190,220,255" : "90,140,240"},${(0.05 + order * 0.035) * fade})`;
    context.fill();
    context.strokeStyle = `rgba(215,235,255,${0.42 * fade})`;
    context.lineWidth = 1;
    context.stroke();
  });
}
