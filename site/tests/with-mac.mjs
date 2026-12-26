// Loaded into a build, this makes the newest release one with a Mac app, whatever GitHub has.
import { release } from './releases.mjs';

const real = globalThis.fetch;
globalThis.fetch = async (url, options) => (String(url).startsWith('https://api.github.com/') ? Response.json(release('2.0.0')) : real(url, options));
