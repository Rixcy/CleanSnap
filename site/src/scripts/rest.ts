import type { Point } from './capture';
import { Loupe } from './loupe';
import { label } from './overlay';
import { snapshot, type Shot } from './snapshot';

// The capture that is already in progress when the page opens, drawn around the headline.
// It leaves when the visitor scrolls, presses Escape or takes a capture of their own.

const hero = document.querySelector<HTMLElement>('[data-hero]')!;
const frame = hero.querySelector<HTMLElement>('[data-frame]')!;
const pill = frame.querySelector<HTMLElement>('.pill')!;
const loupe = new Loupe(hero.querySelector<HTMLElement>('[data-rest] .loupe')!);

let shot: Shot | undefined;
let mouse: Point | null = null;
let over = false;
let timer = 0;
let drawing = 0;

const near = () => scrollY < 60;

function draw(): void {
  drawing = 0;
  const box = hero.getBoundingClientRect();
  const edge = frame.getBoundingClientRect();
  const area = { x: edge.x - box.x, y: edge.y - box.y, width: edge.width, height: edge.height };
  label(pill, area, devicePixelRatio, box.width, box.height);
  const point = mouse ?? { x: area.x + area.width, y: area.y + area.height };
  loupe.element.hidden = !shot;
  if (shot) {
    loupe.look(shot, point, mouse ? undefined : `${pill.textContent} px`);
    loupe.place(point, box.width, innerHeight);
  }
  if (frame.getAnimations().some((animation) => animation.playState === 'running')) redraw();
}

function redraw(): void {
  drawing ||= requestAnimationFrame(draw);
}

/** The loupe reads real pixels, so it needs a fresh picture whenever the layout changes. */
async function photograph(): Promise<void> {
  if (!loupe.element.parentElement!.getClientRects().length) return;
  shot = await snapshot().catch(() => undefined);
  redraw();
}

function retake(): void {
  shot = undefined;
  redraw();
  clearTimeout(timer);
  timer = window.setTimeout(() => rest.framed && void photograph(), 200);
}

export const rest = {
  get framed(): boolean {
    return 'framed' in hero.dataset;
  },
  hide(): void {
    delete hero.dataset.framed;
  },
  /** Puts the resting capture back, unless the visitor has moved on. */
  restore(): void {
    if (over || !near()) return;
    hero.dataset.framed = '';
    redraw();
  },
  finish(): void {
    over = true;
    this.hide();
  },
};

export function start(begin: (at: Point) => void): void {
  hero.addEventListener('pointermove', ({ pointerType, clientX, clientY }) => {
    if (pointerType === 'touch' || !rest.framed) return;
    const box = hero.getBoundingClientRect();
    mouse = { x: clientX - box.x, y: clientY - box.y };
    redraw();
  });
  hero.addEventListener('pointerleave', () => {
    mouse = null;
    if (rest.framed) redraw();
  });
  hero.addEventListener('pointerdown', (event) => {
    if (event.pointerType === 'touch' || event.button !== 0 || (event.target as Element).closest('a, button')) return;
    begin({ x: event.clientX, y: event.clientY });
  });
  addEventListener('keydown', ({ key }) => key === 'Escape' && rest.framed && rest.finish());
  addEventListener('scroll', () => (near() ? rest.framed || rest.restore() : rest.hide()), { passive: true });
  addEventListener('resize', retake);

  redraw();
  void document.fonts.ready.then(() => photograph());
}
