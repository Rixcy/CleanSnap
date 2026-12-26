import { calm, claim, clamp, copy, say, type Capture, type Point } from './capture';
import { carry } from './carry';

const LEAST = 0.2;
const MOST = 8;
/** How much of a pin has to stay on screen. */
const GRIP = 60;

const template = document.querySelector<HTMLTemplateElement>('[data-pin-template]')!;

interface Opening {
  /** The thumbnail it grows out of, in window coordinates. */
  from: DOMRect;
  /** Where it was dropped. Without this it opens in the middle. */
  at?: Point;
  /** For a closer look, a small capture opens at twice the size of its thumbnail. */
  large?: boolean;
}

let front = 1;
let scrolledAt = 0;
addEventListener('scroll', () => (scrolledAt = performance.now()), { passive: true });

/** A capture floating above everything else. It can be moved, zoomed, panned and faded. */
export class Pin extends EventTarget {
  private static readonly all = new Map<Capture, Pin>();
  fade = 1;
  private readonly view: HTMLElement;
  private readonly sheet: HTMLElement;
  private readonly percent: HTMLElement;
  private readonly status: HTMLElement;
  private frame = 1;
  private inner = 1;
  private pan: Point = { x: 0, y: 0 };
  private touches = new Map<number, Point>();
  private pressedAt = -Infinity;
  private statusTimer = 0;
  /** A smaller window must not leave the pin out of reach. */
  private readonly watch = new ResizeObserver(() => this.paint());

  /** Width and height are the size at 100%, in CSS pixels. `refocus` finds the keyboard a new place after closing. */
  constructor(
    readonly box: HTMLElement,
    readonly element: HTMLElement,
    public width: number,
    public height: number,
    private at: Point,
    private readonly refocus: () => void,
    private readonly capture?: Capture,
  ) {
    super();
    this.view = element.querySelector('.view')!;
    this.sheet = element.querySelector('.sheet')!;
    this.percent = element.querySelector('[data-do="reset"]')!;
    this.status = element.querySelector('.status')!;
    this.listen();
    this.paint();
    this.watch.observe(box);
  }

  /** Opens a capture at its real size, or smaller when it would fill the screen. It has one pin at most, which comes forward. */
  static show(box: HTMLElement, capture: Capture, refocus: () => void, { from, at, large }: Opening): void {
    const pinned = Pin.all.get(capture);
    if (pinned && !at) return pinned.focus();
    pinned?.close();

    const element = document.importNode(template.content.firstElementChild!, true) as HTMLElement;
    const picture = new Image();
    picture.src = capture.url;
    picture.alt = `Your pinned capture, ${capture.width} by ${capture.height} pixels`;
    picture.draggable = false;
    element.querySelector('.sheet')!.append(picture);
    box.append(element);

    const width = Math.max(40, capture.width / capture.scale);
    const height = Math.max(40, capture.height / capture.scale);
    const most = large ? Math.max(1, (2 * from.width) / width) : 1;
    const fit = clamp(Math.min(most, (box.clientWidth * 0.72) / width, (box.clientHeight * 0.72) / height), LEAST, MOST);
    const middle = { x: (box.clientWidth - width) / 2, y: (box.clientHeight - height) / 2 };
    const pin = new Pin(box, element, width, height, at ?? middle, refocus, capture);
    Pin.all.set(capture, pin);
    pin.addEventListener('close', () => Pin.all.delete(capture));
    if (at) {
      pin.frame = fit;
      pin.paint();
    } else {
      pin.setZoom(fit);
      pin.grow(from);
    }
    pin.tell(`${Math.round(pin.zoom * 100)}%`);
    pin.focus();
  }

  get zoom(): number {
    return this.frame * this.inner;
  }

  /** The frame grows to 85% of the screen, and past that the picture zooms inside it. */
  setZoom(target: number, inside = false): void {
    target = clamp(target, LEAST, MOST);
    const middle = { x: this.at.x + this.view.offsetWidth / 2, y: this.at.y + this.view.offsetHeight / 2 };
    const largest = inside
      ? this.frame
      : Math.min(Math.max(320, this.box.clientWidth * 0.85) / this.width, Math.max(240, this.box.clientHeight * 0.85) / this.height);
    this.frame = Math.max(LEAST, Math.min(target, largest));
    this.inner = Math.max(1, target / this.frame);
    this.paint();
    this.at = { x: middle.x - this.view.offsetWidth / 2, y: middle.y - this.view.offsetHeight / 2 };
    this.paint();
    this.tell(`${Math.round(this.zoom * 100)}%${this.inner > 1.01 ? '  (drag to pan)' : ''}`);
    this.dispatchEvent(new Event('change'));
  }

  setFade(target: number): void {
    this.fade = clamp(target, 0.2, 1);
    this.paint();
    this.tell(`Opacity ${Math.round(this.fade * 100)}%`);
    this.dispatchEvent(new Event('change'));
  }

  moveTo(at: Point): void {
    this.at = at;
    this.paint();
  }

  /** Back to 100% at a chosen place and opacity, without a status message. */
  reset(at: Point, fade: number): void {
    this.frame = this.inner = 1;
    this.fade = fade;
    this.moveTo(at);
    this.dispatchEvent(new Event('change'));
  }

  close(): void {
    if (!this.element.isConnected) return;
    const focused = this.element.contains(document.activeElement);
    this.watch.disconnect();
    this.element.remove();
    say('Pin closed');
    this.dispatchEvent(new Event('close'));
    if (focused) this.refocus();
  }

  private async copy(): Promise<void> {
    if (!this.capture) return;
    const text = await copy(this.capture).then(() => 'Copied!', () => 'Copying is blocked here');
    this.tell(text);
    say(text);
  }

  private raise(): void {
    this.element.style.zIndex = String(++front);
  }

  private focus(): void {
    this.raise();
    this.element.focus({ preventScroll: true });
  }

  /** Opens from the side its preview is on. */
  private grow(from: DOMRect): void {
    if (calm.matches) return;
    const { x, y, width, height } = this.element.getBoundingClientRect();
    const near = { x: clamp(from.x + from.width / 2 - x, 0, width), y: clamp(from.y + from.height / 2 - y, 0, height) };
    this.element.style.transformOrigin = `${near.x}px ${near.y}px`;
    this.element.animate([{ scale: clamp(from.width / width, 0.1, 1), opacity: 0 }, { opacity: 1, offset: 0.55 }, { scale: 1 }], {
      duration: 220,
      easing: 'cubic-bezier(0.33, 1, 0.68, 1)',
    });
  }

  private tell(text: string): void {
    this.status.textContent = text;
    clearTimeout(this.statusTimer);
    this.statusTimer = window.setTimeout(() => (this.status.textContent = ''), 1200);
  }

  private paint(): void {
    const width = Math.max(116, this.width * this.frame);
    const height = Math.max(66, this.height * this.frame);
    const total = this.zoom;
    const reach = { x: (width * (this.inner - 1)) / 2, y: (height * (this.inner - 1)) / 2 };
    this.pan = { x: clamp(this.pan.x, -reach.x, reach.x), y: clamp(this.pan.y, -reach.y, reach.y) };
    this.at = {
      x: clamp(this.at.x, GRIP - width, this.box.clientWidth - GRIP),
      y: clamp(this.at.y, GRIP - height, this.box.clientHeight - GRIP),
    };
    this.view.style.width = `${width}px`;
    this.view.style.height = `${height}px`;
    this.view.style.opacity = String(this.fade);
    const x = (width - this.width * total) / 2 + this.pan.x;
    const y = (height - this.height * total) / 2 + this.pan.y;
    this.sheet.style.width = `${this.width}px`;
    this.sheet.style.height = `${this.height}px`;
    this.sheet.style.transform = `translate(${x}px, ${y}px) scale(${total})`;
    this.sheet.classList.toggle('crisp', total >= 2.2);
    this.element.classList.toggle('panning', this.inner > 1.01);
    this.element.style.translate = `${this.at.x}px ${this.at.y}px`;
    this.percent.textContent = `${Math.round(total * 100)}%`;
  }

  private listen(): void {
    const { element, view } = this;
    let movedAt = 0;

    element.addEventListener('pointermove', (event) => {
      if (event.movementX || event.movementY) movedAt = performance.now();
    });
    element.addEventListener('wheel', (event) => {
      // Scrolling the page with a still cursor should carry on past a pin.
      if (movedAt < scrolledAt) return;
      event.preventDefault();
      const notches = clamp(-(event.deltaY || event.deltaX) / (event.deltaMode ? 3 : 100), -2, 2);
      if (event.shiftKey) this.setFade(this.fade + notches * 0.08);
      else this.setZoom(this.zoom * 1.15 ** notches, event.ctrlKey);
    }, { passive: false });

    element.addEventListener('pointerdown', (event) => this.press(event));
    element.addEventListener('auxclick', (event) => event.button === 1 && this.close());
    element.addEventListener('mousedown', (event) => event.button === 1 && event.preventDefault());
    view.addEventListener('dragstart', (event) => event.preventDefault());

    element.addEventListener('click', (event) => {
      const what = (event.target as Element).closest<HTMLElement>('[data-do]')?.dataset.do;
      if (what === 'out') this.setZoom(this.zoom / 1.2);
      if (what === 'in') this.setZoom(this.zoom * 1.2);
      if (what === 'reset') this.setZoom(1);
      if (what === 'close') this.close();
      if (what === 'copy') void this.copy();
    });

    element.addEventListener('keydown', (event) => {
      if (event.ctrlKey || event.metaKey) {
        if (event.key.toLowerCase() === 'c') void this.copy();
        return;
      }
      const step = event.shiftKey ? 50 : 10;
      const [dx, dy] = { ArrowLeft: [-step, 0], ArrowRight: [step, 0], ArrowUp: [0, -step], ArrowDown: [0, step] }[event.key] ?? [0, 0];
      if (dx || dy) this.moveTo({ x: this.at.x + dx, y: this.at.y + dy });
      else if (event.key === '+' || event.key === '=') this.setZoom(this.zoom * 1.2);
      else if (event.key === '-') this.setZoom(this.zoom / 1.2);
      else if (event.key === '0') this.setZoom(1);
      else if (event.key === 'Escape') this.close();
      else return;
      event.preventDefault();
    });
  }

  /** Drags the pin, or the picture inside it once that is zoomed. Two fingers pinch. */
  private press(down: PointerEvent): void {
    const { element } = this;
    const button = (down.target as Element).closest<HTMLElement>('[data-do]');
    if (down.button !== 0 || (button && button.dataset.do !== 'carry')) return;
    if (button) {
      claim(element, down, 0, 0);
      return this.capture && void carry(this.capture, down);
    }
    this.raise();
    if (down.timeStamp - this.pressedAt < 300 && !this.touches.size) {
      this.pressedAt = -Infinity;
      return this.setZoom(Math.abs(this.zoom - 1) > 0.05 ? 1 : 2);
    }
    this.pressedAt = down.timeStamp;
    this.touches.set(down.pointerId, { x: down.clientX, y: down.clientY });

    const done = new AbortController();
    const listen = { signal: done.signal };
    const panning = this.inner > 1.01 && !down.altKey;
    let begun = false;

    addEventListener('pointermove', (event) => {
      if (event.pointerId !== down.pointerId) return;
      const now = { x: event.clientX, y: event.clientY };
      const before = this.touches.get(down.pointerId)!;
      if (!begun) claim(element, event, now.x - before.x, now.y - before.y);
      begun = true;
      const other = [...this.touches].find(([id]) => id !== down.pointerId)?.[1];
      if (other) {
        const ratio = Math.hypot(now.x - other.x, now.y - other.y) / Math.max(1, Math.hypot(before.x - other.x, before.y - other.y));
        this.setZoom(this.zoom * ratio);
      } else {
        const moved = panning ? this.pan : this.at;
        const to = { x: moved.x + now.x - before.x, y: moved.y + now.y - before.y };
        if (panning) this.pan = to;
        else this.at = to;
        this.paint();
      }
      this.touches.set(down.pointerId, now);
    }, listen);
    for (const type of ['pointerup', 'pointercancel'] as const) {
      addEventListener(type, (event) => {
        if (event.pointerId !== down.pointerId) return;
        this.touches.delete(down.pointerId);
        done.abort();
      }, listen);
    }
  }
}
