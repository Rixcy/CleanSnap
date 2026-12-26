// The sheep, pixel by pixel. One strip: grazing, chewing, looking up, two steps of a walk, asleep.
import sharp from 'sharp';

const INK = {
  '.': null,
  '#': '#262b3b', // face and legs
  '+': '#3c4359', // face, lit
  o: '#ffffff',
  '-': '#dfeffb',
  '=': '#b9d8f0',
  '%': '#8fbce2',
  e: '#ffffff', // eye
  s: '#1b5733', // shadow on the grass
  t: '#2a7738',
};

/** The same colors by moonlight. */
const NIGHT = { ...INK, '#': '#0d1528', '+': '#16203a', o: '#a9bfe0', '-': '#8aa2cb', '=': '#6b83b0', '%': '#4f6694', s: '#050f20', t: '#08182a' };

const BODY = [
  '..............oooo..oooo..........',
  '...........oooooooooooooooo.......',
  '.........ooooooooooooooooooooo....',
  '........oooooooooooooooooooooooo..',
  '.......ooooooooooooooooooooooooo-.',
  '.......oooooooo-ooooooooo-ooooooo-',
  '.......oooooooo-ooooooooo--ooooo--',
  '........oooooo-oooooooooo-ooooooo-',
  '.......ooo-ooooooo-oooooooo-ooo--=',
  '.......-oo--ooooo--ooooooo--ooo-==',
  '.......--o-=-ooo-=--oooo-=--oo-==.',
  '........--==--o-==--o--==-----==%.',
  '.........-===--===---====---===%..',
  '..........=%====%%======%%====%...',
  '...........%%%%%%%%%%%%%%%%%%%....',
];

const HEAD_UP = [
  '...ooo.......',
  '..ooooo......',
  '##ooooo##....',
  '.#+ooo+#oo...',
  '.#+++++#ooo..',
  '.#e+++##oooo.',
  '.#++++#oooooo',
  '.#+++##oooooo',
  '..####.ooooo.',
  '........ooo..',
];

const HEAD_DOWN = [
  '.......oooo.',
  '......ooooo.',
  '...##ooooo..',
  '..+++#oo##..',
  '..#+++##....',
  '.#e+++#.....',
  '.#++++#.....',
  '.#+++#......',
  '..###.......',
];

const HEAD_ASLEEP = [
  '...ooo.......',
  '..ooooo......',
  '##ooooo##....',
  '.#+ooo+#oo...',
  '.#+++++#ooo..',
  '.##+++##oooo.',
  '.#++++#oooooo',
  '.#+++##ooooo.',
  '..####.ooo...',
];

const STAND = ['##.....##', '##.....##', '##.....##', '##.....##', '##.......'];
const STRIDE = ['##.....##', '##.....##', '.##...##.', '.##...##.', '..#...#..'];
const REACH = ['##.....##', '##.....##', '##.....##', '#.......#', '#.......#'];

function frame(head, headX, headY, front = STAND, hind = front, sink = 0) {
  const width = 40, height = 28;
  const cells = Array.from({ length: height }, () => new Array(width).fill('.'));
  const stamp = (rows, x0, y0) =>
    rows.forEach((row, y) => [...row].forEach((cell, x) => {
      if (cell !== '.' && cells[y0 + y]?.[x0 + x] !== undefined) cells[y0 + y][x0 + x] = cell;
    }));
  for (let y = 23; y < 28; y++) {
    for (let x = 6; x < 38; x++) {
      const d = ((x - 22) / 16) ** 2 + ((y - 25.2) / 2.6) ** 2;
      if (d < 1 && (x + y) % 2 === 0) cells[y][x] = d < 0.5 ? 's' : 't';
    }
  }
  if (front) {
    stamp(front, 13, 20);
    stamp(hind, 24, 20);
  }
  stamp(BODY, 4, 6 + sink);
  stamp(head, headX, headY + sink);
  return cells;
}

export function sheep() {
  const frames = [
    frame(HEAD_DOWN, 2, 14),
    frame(HEAD_DOWN, 2, 15),
    frame(HEAD_UP, 2, 3),
    frame(HEAD_UP, 2, 3, STRIDE, REACH),
    frame(HEAD_UP, 2, 4, REACH, STRIDE),
    frame(HEAD_ASLEEP, 1, 8, null, null, 5),
  ];
  const width = frames[0][0].length, height = frames[0].length;
  const pixels = Buffer.alloc(width * frames.length * height * 4);
  frames.forEach((cells, f) => cells.forEach((row, y) => row.forEach((cell, x) => {
    const color = (f === frames.length - 1 ? NIGHT : INK)[cell];
    if (!color) return;
    const at = (y * width * frames.length + f * width + x) * 4;
    pixels.set([1, 3, 5].map((i) => parseInt(color.slice(i, i + 2), 16)), at);
    pixels[at + 3] = 255;
  })));
  return sharp(pixels, { raw: { width: width * frames.length, height, channels: 4 } });
}
