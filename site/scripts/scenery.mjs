// npm run scenery: redraws every picture in src/assets. The output is the same on every run.
import { dissolve, draw } from './meadow.mjs';
import { sheep } from './sheep.mjs';
import sharp from 'sharp';

const tidy = { palette: true, dither: 0, effort: 10, compressionLevel: 9 };
const save = (picture, name) => picture.png(tidy).toFile(new URL(`../src/assets/${name}.png`, import.meta.url).pathname);

const day = await draw('day').png().toBuffer();
const flock = await sheep().png().toBuffer();
const grazing = await sharp(flock).extract({ left: 80, top: 0, width: 40, height: 28 }).toBuffer();

// What the preview card holds: the sheep on its hill, up close.
const spot = await sharp(day).composite([{ input: grazing, left: 845, top: 556 }]).png().toBuffer();
const view = sharp(await sharp(spot).extract({ left: 788, top: 505, width: 160, height: 90 }).toBuffer());

await Promise.all([
  save(sharp(day), 'meadow'),
  save(draw('dusk'), 'dusk'),
  save(draw('night'), 'night'),
  save(sharp(flock), 'sheep'),
  save(dissolve(), 'dissolve'),
  save(view.resize(640, 360, { kernel: 'nearest' }), 'sheep-capture'),
]);
