import { clamp, type Point } from './capture';
import type { Shot } from './snapshot';

/** Pixels across the lens. The app shows 17 x 17 of them at about 8x. */
const CELLS = 17;
const GAP = 22;
const EDGE = 10;

export class Loupe {
  private readonly lens: CanvasRenderingContext2D;
  private readonly swatch: HTMLElement;
  private readonly color: HTMLElement;
  private readonly facts: HTMLElement;

  constructor(readonly element: HTMLElement) {
    this.lens = element.querySelector('canvas')!.getContext('2d', { willReadFrequently: true })!;
    [this.swatch, this.color, this.facts] = element.querySelectorAll<HTMLElement>('.swatch, b, span');
  }

  /** Reads the pixels around a point and returns the color under it. */
  look({ canvas, scale }: Shot, { x, y }: Point, note = `X:${Math.round(x * scale)} Y:${Math.round(y * scale)}`): string {
    const left = Math.floor(x * scale) - (CELLS - 1) / 2;
    const top = Math.floor(y * scale) - (CELLS - 1) / 2;
    this.lens.clearRect(0, 0, CELLS, CELLS);
    this.lens.drawImage(canvas, left, top, CELLS, CELLS, 0, 0, CELLS, CELLS);
    const [red, green, blue] = this.lens.getImageData((CELLS - 1) / 2, (CELLS - 1) / 2, 1, 1).data;
    const hex = `#${[red, green, blue].map((part) => part.toString(16).padStart(2, '0')).join('')}`.toUpperCase();
    this.swatch.style.background = hex;
    this.color.textContent = hex;
    this.facts.textContent = note;
    return hex;
  }

  /** Sits beside the cursor and changes sides near an edge. A finger would hide it, so there it goes above. */
  place({ x, y }: Point, width: number, height: number, finger = false): void {
    const { offsetWidth, offsetHeight } = this.element;
    let left = x + GAP;
    let top = y + GAP;
    if (finger) {
      left = x - offsetWidth / 2;
      top = y - offsetHeight - GAP * 2;
      if (top < EDGE) left = x > width / 2 ? x - offsetWidth - GAP * 2 : x + GAP * 2;
    } else {
      if (left + offsetWidth > width - EDGE) left = x - GAP - offsetWidth;
      if (top + offsetHeight > height - EDGE) top = y - GAP - offsetHeight;
    }
    left = clamp(left, EDGE, width - offsetWidth - EDGE);
    top = clamp(top, EDGE, height - offsetHeight - EDGE);
    this.element.style.translate = `${left}px ${top}px`;
  }
}
