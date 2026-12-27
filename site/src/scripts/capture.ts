import type { Shot } from './snapshot';

export interface Point {
  x: number;
  y: number;
}

export interface Area extends Point {
  width: number;
  height: number;
}

/** A finished screenshot. Width and height are screen pixels. */
export interface Capture {
  url: string;
  name: string;
  width: number;
  height: number;
  scale: number;
  blob(): Promise<Blob>;
}

export const clamp = (value: number, low: number, high: number) => Math.min(Math.max(value, low), high);

/** Matches for someone who has asked for less motion. */
export const calm = matchMedia('(prefers-reduced-motion: reduce)');

/** The selection in whole screen pixels, so the readout and the saved picture always agree. */
export function pixels(area: Area, scale: number): Area {
  const x = Math.round(area.x * scale);
  const y = Math.round(area.y * scale);
  return { x, y, width: Math.round((area.x + area.width) * scale) - x, height: Math.round((area.y + area.height) * scale) - y };
}

/** CleanSnap's own naming: CleanSnap 2026-12-26 at 01.53.12.png */
export function fileName(now = new Date()): string {
  const two = (value: number) => String(value).padStart(2, '0');
  const date = [now.getFullYear(), two(now.getMonth() + 1), two(now.getDate())].join('-');
  const time = [now.getHours(), now.getMinutes(), now.getSeconds()].map(two).join('.');
  return `CleanSnap ${date} at ${time}.png`;
}

/** Frees a picture once no preview, pin or message holds its capture any more. */
const pictures = new FinalizationRegistry<string>((url) => URL.revokeObjectURL(url));

/** Cuts the selection out of a snapshot. Without an area, keeps all of it. */
export async function crop({ canvas, scale }: Shot, area?: Area): Promise<Capture> {
  const cut = area ? pixels(area, scale) : { x: 0, y: 0, width: canvas.width, height: canvas.height };
  const piece = document.createElement('canvas');
  piece.width = cut.width;
  piece.height = cut.height;
  piece.getContext('2d')!.drawImage(canvas, -cut.x, -cut.y);
  // Chrome's toBlob() and convertToBlob() wait for an idle moment, which can take 7 seconds on a busy computer.
  const blob = await (await fetch(piece.toDataURL())).blob();
  const url = URL.createObjectURL(blob);
  const capture = { url, name: fileName(), width: cut.width, height: cut.height, scale, blob: async () => blob };
  pictures.register(capture, url);
  return capture;
}

/** Rejects when the browser has no clipboard or refuses it. */
export async function copy(capture: Capture): Promise<void> {
  // Safari only accepts a copy that starts inside the click, so it gets the promise.
  await navigator.clipboard.write([new ClipboardItem({ 'image/png': capture.blob() })]);
}

export function save({ url, name }: Capture): void {
  const link = document.createElement('a');
  link.href = url;
  link.download = name;
  link.click();
}

const status = document.querySelector<HTMLElement>('[data-status]')!;

/** Tells screen readers what just happened. */
export function say(text: string): void {
  status.textContent = text;
}

/** Gives the keyboard a new place. The page scrolls there only for someone who is using the keyboard. */
export function moveFocus(element: HTMLElement): void {
  element.focus({ preventScroll: true });
  if (element.matches(':focus-visible')) element.scrollIntoView({ block: 'nearest' });
}

/**
 * Call this with the first move of a drag. Otherwise Chrome takes a quick drag by finger for a scroll, and spends the next
 * tap on stopping it. Where a finger may scroll the page up and down, only a sideways drag is claimed.
 */
export function claim(element: HTMLElement, { pointerType }: PointerEvent, dx: number, dy: number): void {
  if (pointerType !== 'touch' || (getComputedStyle(element).touchAction !== 'none' && Math.abs(dy) > Math.abs(dx))) return;
  const done = new AbortController();
  addEventListener('touchmove', (event) => event.cancelable && event.preventDefault(), { signal: done.signal, passive: false });
  for (const type of ['touchend', 'touchcancel']) addEventListener(type, () => done.abort(), { signal: done.signal });
}

let scrolledAt = 0;
addEventListener('scroll', () => (scrolledAt = performance.now()), { passive: true });

/** Calls back with how far the wheel turned, up being more than 0. Scrolling the page with a still cursor carries on past the element. */
export function onWheel(element: HTMLElement, turn: (notches: number, event: WheelEvent) => void): void {
  let movedAt = 0;
  element.addEventListener('pointermove', (event) => {
    if (event.movementX || event.movementY) movedAt = performance.now();
  });
  element.addEventListener('wheel', (event) => {
    if (movedAt < scrolledAt) return;
    event.preventDefault();
    turn(clamp(-(event.deltaY || event.deltaX) / (event.deltaMode ? 3 : 100), -2, 2), event);
  }, { passive: false });
}
