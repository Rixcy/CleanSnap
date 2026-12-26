// Draws the meadow: a small landscape in a fixed palette, shaded with an ordered dither so there is
// something worth looking at through an 8x loupe. One pixel here is shown as 2 CSS pixels.
import sharp from 'sharp';

const WIDTH = 1280;

const hex = (value) => [1, 3, 5].map((at) => parseInt(value.slice(at, at + 2), 16));
const ramp = (...colors) => colors.map(hex);

/** The same land at three times of day. Words sit over `words`, so clouds and bright stars keep out. */
const SCENES = {
  day: {
    height: 720,
    sky: ramp('#2b84de', '#4599e8', '#69b3f1', '#93cdf7', '#bfe4fb', '#def3fe'),
    cloud: ramp('#8fbce2', '#b9d8f0', '#dfeffb', '#ffffff'),
    far: ramp('#8dbfd8', '#a6d0e2', '#bfe0ec'),
    ridge: ramp('#5f9fa6', '#78b3aa', '#95c7b0', '#b3d9bd'),
    back: ramp('#2f7f50', '#459660', '#62ad66', '#86c56e', '#abda7c'),
    grass: ramp('#1b5733', '#2a7738', '#44983b', '#69b742', '#95d14e', '#c4e768'),
    flowers: ramp('#ffffff', '#ffe45c'),
  },
  dusk: {
    height: 420,
    flat: true,
    words: [300, 745],
    sky: ramp('#2a2a5e', '#4a3676', '#7c4487', '#b65a86', '#e67f74', '#f9ae6c', '#fdd488'),
    cloud: ramp('#6a417f', '#a4557f', '#de7873', '#f8b173'),
    far: ramp('#7d4f86', '#94598a', '#ac668b'),
    ridge: ramp('#4a3a72', '#59437a', '#6b4d80', '#80588a'),
    back: ramp('#26345a', '#2e4160', '#3a5063', '#4b6166', '#64756a'),
    grass: ramp('#101f33', '#16303b', '#1f4440', '#2f5b45', '#4d774b', '#7f9655'),
    flowers: ramp('#f9ae6c', '#fdd488'),
  },
  night: {
    height: 720,
    sky: ramp('#070c1f', '#0b1330', '#101c42', '#172856', '#21376b', '#2f4b80'),
    cloud: ramp('#111c40', '#1a2a55', '#273c6b', '#3a5486'),
    far: ramp('#1b2f5c', '#223963', '#2a446b'),
    ridge: ramp('#13244a', '#182c50', '#1f3657', '#27415f'),
    back: ramp('#0b1d38', '#0f2540', '#142e47', '#1b394e', '#254655'),
    grass: ramp('#050f20', '#08182a', '#0c2333', '#12303b', '#1b3f44', '#2c5550'),
    flowers: ramp('#5f7fa8', '#8fbce2'),
    stars: ramp('#8fbce2', '#ffffff', '#2f4b80'),
    words: [320, 830],
    moon: { x: 846, up: 478, r: 26 },
  },
};

const BAYER = (() => {
  let grid = [[0]];
  while (grid.length < 8) {
    const n = grid.length;
    const next = Array.from({ length: n * 2 }, () => new Array(n * 2));
    for (let y = 0; y < n; y++) {
      for (let x = 0; x < n; x++) {
        const v = grid[y][x] * 4;
        next[y][x] = v;
        next[y][x + n] = v + 2;
        next[y + n][x] = v + 3;
        next[y + n][x + n] = v + 1;
      }
    }
    grid = next;
  }
  return grid.map((row) => row.map((v) => (v + 0.5) / 64));
})();

const clamp = (v, low = 0, high = 1) => Math.min(high, Math.max(low, v));
const mix = (a, b, t) => a + (b - a) * t;
const smooth = (a, b, v) => {
  const t = clamp((v - a) / (b - a));
  return t * t * (3 - 2 * t);
};

function hash(x, y, seed) {
  let h = Math.imul(x, 374761393) ^ Math.imul(y, 668265263) ^ Math.imul(seed, 1274126177);
  h = Math.imul(h ^ (h >>> 13), 1274126177);
  return ((h ^ (h >>> 16)) >>> 0) / 4294967296;
}

function noise(x, y, seed) {
  const x0 = Math.floor(x), y0 = Math.floor(y);
  const fx = x - x0, fy = y - y0;
  const ux = fx * fx * (3 - 2 * fx), uy = fy * fy * (3 - 2 * fy);
  return mix(
    mix(hash(x0, y0, seed), hash(x0 + 1, y0, seed), ux),
    mix(hash(x0, y0 + 1, seed), hash(x0 + 1, y0 + 1, seed), ux),
    uy,
  );
}

function fbm(x, y, seed, octaves = 4) {
  let sum = 0, size = 0.5, total = 0;
  for (let i = 0; i < octaves; i++) {
    sum += noise(x, y, seed + i * 17) * size;
    total += size;
    size *= 0.5;
    x *= 2.03;
    y *= 2.03;
  }
  return sum / total;
}

const TAU = Math.PI * 2;
const wave = (x, period, at) => Math.cos((TAU * (x - at)) / period);

// Heights above the bottom edge.
const hill = (x) => 128 + 58 * wave(x, 1280, 905) + 9 * wave(x, 640, 760) + 2.5 * wave(x, 256, 40);
const back = (x) => 136 + 30 * wave(x, 1280, 250) + 9 * wave(x, 427, 330) + 2 * wave(x, 160, 20);
const ridge = (x) => 128 + 15 * wave(x, 1280, 560) + 13 * fbm(x / 74, 3, 5, 3) + 5 * wave(x, 320, 180);
const far = (x) => 152 + 9 * wave(x, 1280, 760) + 17 * fbm(x / 46, 8, 15, 4) + 4 * wave(x, 427, 60);

// Cumulus as heaped spheres on a flat base: [x, base, scale, seed]
const CLOUDS = [
  [690, 322, 1.0, 3], [1085, 268, 1.25, 11], [215, 292, 0.95, 23], [420, 402, 0.55, 31],
  [900, 430, 0.5, 43], [40, 420, 0.5, 57], [1210, 440, 0.42, 71], [560, 150, 0.8, 83], [1000, 90, 0.7, 97],
].map(([x, base, scale, seed]) => {
  const puffs = [];
  const count = 13;
  for (let i = 0; i < count; i++) {
    const along = (i / (count - 1)) * 2 - 1;
    const heap = Math.pow(1 - along * along, 0.75);
    const r = (13 + 25 * heap * (0.62 + 0.6 * hash(i, 1, seed))) * scale;
    puffs.push({ x: x + along * 104 * scale + (hash(i, 2, seed) - 0.5) * 14 * scale, y: base - r * (0.42 + 0.72 * heap * hash(i, 3, seed)), r });
  }
  return { x, base, scale, seed, puffs, half: 140 * scale, top: base - 96 * scale };
});

function cloudAt(clouds, px, py) {
  let best = null;
  for (const cloud of clouds) {
    if (Math.abs(px - cloud.x) > cloud.half || py < cloud.top - 10 || py > cloud.base + 8) continue;
    const wobbleX = (fbm(px / 15, py / 15, cloud.seed, 3) - 0.5) * 17 * cloud.scale;
    const wobbleY = (fbm(px / 15 + 40, py / 15, cloud.seed + 5, 3) - 0.5) * 17 * cloud.scale;
    for (const puff of cloud.puffs) {
      const dx = (px + wobbleX - puff.x) / puff.r;
      const dy = (py + wobbleY - puff.y) / puff.r;
      const d = dx * dx + dy * dy;
      if (d >= 1) continue;
      const z = Math.sqrt(1 - d);
      const depth = z * puff.r;
      if (best && best.depth > depth) continue;
      const light = clamp(0.36 - dx * 0.34 - dy * 0.62 + z * 0.24);
      const floor = smooth(cloud.base + 5, cloud.base - 34 * cloud.scale, py);
      best = { depth, alpha: smooth(1, 0.78, d) * smooth(cloud.base + 6, cloud.base - 5 * cloud.scale, py), light: light * mix(0.42, 1, floor) };
    }
  }
  return best;
}

const plain = (x) => 74 + 3 * wave(x, 1280, 300) + 1.5 * wave(x, 427, 90);

export function draw(name) {
  const scene = SCENES[name];
  const { height } = scene;
  const crest = scene.flat ? plain : hill;
  const drop = 720 - height;
  const wordy = (x) => scene.words && x > scene.words[0] && x < scene.words[1];
  const clouds = scene.flat ? CLOUDS.filter((cloud) => !wordy(cloud.x)) : CLOUDS;
  const pixels = Buffer.alloc(WIDTH * height * 3);
  for (let y = 0; y < height; y++) {
    const up = height - y;
    for (let x = 0; x < WIDTH; x++) {
      const t = BAYER[y & 7][x & 7];
      const pick = (colors, v) => colors[clamp(Math.floor(v * (colors.length - 1) + t), 0, colors.length - 1)];
      let color;

      const top = crest(x);
      const mid = back(x);
      const low = ridge(x);
      const haze = far(x);
      if (up <= top) {
        // Grass. Depth runs from the crest to the bottom edge; patches stretch with distance.
        const d = (top - up) / top;
        const z = 1 / (0.09 + d);
        const slope = (crest(x + 3) - crest(x - 3)) / 6;
        const patches = fbm((x - 905) * z * 0.0042, z * 1.15, 101, 4);
        const tufts = fbm(x / 3.2, up / (2 + d * 5), 131, 2);
        let v = 0.78 - d * 0.44 + slope * 0.5;
        v += (patches - 0.5) * 0.72;
        v += (tufts - 0.5) * (0.12 + d * 0.42);
        v += smooth(9, 0, top - up) * 0.18;
        color = pick(scene.grass, clamp(v));
        if (d > 0.1 && hash(x, y, 7) > 0.9985 - d * 0.0035 && patches > 0.47) color = scene.flowers[hash(y, x, 9) > 0.42 ? 0 : 1];
      } else if (up <= mid) {
        const d = (mid - up) / 74;
        const patches = fbm(x / 40, (mid - up) / 6, 211, 4);
        color = pick(scene.back, clamp(0.88 - d * 0.62 + (patches - 0.5) * 0.85 + smooth(5, 0, mid - up) * 0.12 + ((back(x + 3) - back(x - 3)) / 6) * 0.8));
      } else if (up <= low) {
        color = pick(scene.ridge, clamp(0.3 + ((low - up) / 44) * 0.7 + (fbm(x / 26, up / 6, 307, 3) - 0.5) * 0.7));
      } else if (up <= haze) {
        color = pick(scene.far, clamp(0.12 + ((haze - up) / 40) * 0.9 + (fbm(x / 22, up / 8, 331, 3) - 0.5) * 0.5));
      } else {
        const horizon = clamp((up - 150) / (height - 290));
        const wisps = smooth(0.52, 0.8, fbm(x / 210 + 9, (y + drop) / 34, 401, 5)) * (scene.stars ? 0.12 : 0.3) * smooth(0, 0.35, horizon);
        color = pick(scene.sky, clamp(0.98 - Math.pow(horizon, 0.72) * 0.98 + wisps));
        if (scene.stars && horizon > 0.12 && hash(x, y, 13) > 0.9987) color = scene.stars[wordy(x) ? 2 : hash(y, x, 17) > 0.72 ? 1 : 0];
        if (scene.moon) {
          const away = Math.hypot(x - scene.moon.x, up - scene.moon.up);
          const bite = Math.hypot(x - scene.moon.x - 11, up - scene.moon.up - 7);
          if (away < scene.moon.r && bite > scene.moon.r - 3) color = hex(fbm(x / 7, y / 7, 21, 3) > 0.56 ? '#dfeffb' : '#ffffff');
        }
        const cloud = cloudAt(clouds, x, y + drop);
        if (cloud && cloud.alpha > t) color = pick(scene.cloud, clamp(cloud.light * 1.12));
      }
      pixels.set(color, (y * WIDTH + x) * 3);
    }
  }
  return sharp(pixels, { raw: { width: WIDTH, height, channels: 3 } });
}

/** An 8px-wide mask that breaks a picture's edge into dither, solid at the bottom. */
export function dissolve(height = 40) {
  const pixels = Buffer.alloc(8 * height * 4);
  for (let y = 0; y < height; y++) {
    for (let x = 0; x < 8; x++) if ((y + 0.5) / height > BAYER[y & 7][x]) pixels[(y * 8 + x) * 4 + 3] = 255;
  }
  return sharp(pixels, { raw: { width: 8, height, channels: 4 } });
}
