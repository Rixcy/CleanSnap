import { calm, claim, clamp, copy, moveFocus, onWheel, save, say, type Capture, type Point } from './capture';
import { carry } from './carry';
import { Pin } from './pins';

export type Corner = 'bottom-left' | 'bottom-right' | 'top-left' | 'top-right';

interface Hooks {
  /** Where the keyboard goes when there is no card for it. */
  home(): HTMLElement;
  /** Called when the last card has gone. */
  empty?(): void;
}

const template = document.querySelector<HTMLTemplateElement>('[data-card-template]')!;

/** The corner of a screen where previews pile up, newest nearest the corner. Pins open on the screen around it. */
export class Stack {
  readonly cards: Card[] = [];
  private corner: Corner = 'bottom-right';
  private floor = 0;

  constructor(
    readonly box: HTMLElement,
    private readonly hooks: Hooks,
  ) {
    new ResizeObserver(() => this.arrange(false)).observe(box);
  }

  get right(): boolean {
    return this.corner.endsWith('right');
  }

  async add(capture: Capture, alt = `Your capture, ${capture.width} by ${capture.height} pixels`): Promise<Card> {
    const element = document.importNode(template.content.firstElementChild!, true) as HTMLElement;
    const picture = element.querySelector('img')!;
    picture.src = capture.url;
    picture.alt = alt;
    await picture.decode();
    const card = new Card(this, capture, element);
    this.box.append(element);
    this.cards.unshift(card);
    const most = this.box.clientHeight < 900 && this.box.clientWidth < 600 ? 2 : 4;
    this.cards.slice(most).forEach((old) => old.close());
    this.arrange();
    card.enter(this.corner.startsWith('top') ? -26 : 26);
    return card;
  }

  /** Takes over a preview that was already in the page. */
  adopt(element: HTMLElement, capture: Capture): void {
    this.cards.push(new Card(this, capture, element));
    this.arrange(false);
  }

  remove(card: Card): void {
    this.cards.splice(this.cards.indexOf(card), 1);
    this.arrange();
    if (!this.cards.length) this.hooks.empty?.();
  }

  /** Finds the keyboard a new place, after the card or pin it was on has closed. */
  refocus(): void {
    if (this.cards[0]) this.cards[0].focus();
    else moveFocus(this.hooks.home());
  }

  move(corner: Corner): void {
    this.corner = corner;
    this.arrange();
  }

  /** Leaves this much room at the bottom right, where the Capture button floats. */
  rise(floor: number): void {
    this.floor = floor;
    this.arrange();
  }

  arrange(animate = true): void {
    const { clientWidth: width, clientHeight: height } = this.box;
    const { margin, start } = this;
    let [side, edge, column] = [margin, start, 0];
    for (const { element, dock } of this.cards) {
      const { offsetWidth: wide, offsetHeight: tall } = element;
      // Another column, so a preview that grows never covers the older ones.
      if (column && edge + tall > height - margin) [side, edge, column] = [side + column + 26, start, 0];
      const inset = Math.min(side, width - wide - margin);
      dock({ x: this.right ? width - wide - inset : inset, y: this.corner.startsWith('top') ? edge : height - edge - tall }, animate);
      column = Math.max(column, wide);
      edge += tall + 26;
    }
  }

  private get margin(): number {
    return this.box.clientWidth < 600 ? 14 : 22;
  }

  /** How far from the top or bottom the first preview sits. */
  private get start(): number {
    return this.margin + (this.corner === 'bottom-right' ? this.floor : 0);
  }

  /** How many times larger a preview can get before it leaves the screen. */
  room({ offsetWidth, offsetHeight }: HTMLElement): number {
    const { clientWidth, clientHeight } = this.box;
    return Math.min((clientWidth - 2 * this.margin) / offsetWidth, (clientHeight - this.start - this.margin) / offsetHeight);
  }
}

export class Card {
  private readonly face: HTMLElement;
  private readonly picture: HTMLElement;
  private readonly flag: HTMLElement;
  private readonly note: HTMLElement;
  private home: Point = { x: 0, y: 0 };
  private pressedAt = -Infinity;
  private scale = 1;
  private noteTimer = 0;
  private closeTimer = 0;

  constructor(
    private readonly stack: Stack,
    readonly capture: Capture,
    readonly element: HTMLElement,
  ) {
    this.face = element.querySelector('.face')!;
    this.picture = element.querySelector('img')!;
    // Small captures are blown up to fill the card, and tall ones stop at 174 pixels.
    this.picture.style.width = `min(100%, calc(${(174 * capture.width) / capture.height}px * var(--scale, 1)))`;
    this.flag = element.querySelector('.flag')!;
    this.note = element.querySelector('.toast')!;
    element.querySelector('.size')!.textContent = `${capture.width} × ${capture.height}`;
    this.face.addEventListener('pointerdown', (event) => this.press(event));
    // The browser would take the keyboard away from the pin that a double-click has just opened.
    this.face.addEventListener('mousedown', (event) => this.element.inert && event.preventDefault());
    this.face.addEventListener('contextmenu', (event) => event.ctrlKey && event.preventDefault());
    onWheel(element, (notches) => this.resize(notches));
    // The picture stays clear until the mouse comes back for the buttons.
    element.addEventListener('pointerleave', () => element.classList.remove('resized'));
    this.face.addEventListener('click', (event) => {
      const button = (event.target as Element).closest<HTMLElement>('[data-do]');
      if (button) void this.act(button.dataset.do!, event.altKey);
    });
  }

  readonly dock = (home: Point, animate: boolean): void => {
    this.home = home;
    this.element.classList.toggle('held', !animate);
    this.at(home);
  };

  enter(offset: number): void {
    if (calm.matches) return;
    const { x, y } = this.home;
    this.element.animate([{ translate: `${x}px ${y + offset}px`, opacity: 0 }, { translate: `${x}px ${y}px`, opacity: 1 }], {
      duration: 220,
      easing: 'cubic-bezier(0.33, 1, 0.68, 1)',
    });
  }

  private resize(notches: number): void {
    if (this.element.inert || this.element.classList.contains('dragging')) return;
    this.scale = clamp(this.scale * Math.min(this.stack.room(this.element), 1.15 ** notches), 0.75, 3);
    this.element.style.setProperty('--scale', String(this.scale));
    this.element.classList.add('resized');
    this.stack.arrange(false);
  }

  toast(text: string): void {
    this.note.textContent = text;
    say(text);
    clearTimeout(this.noteTimer);
    this.noteTimer = window.setTimeout(() => (this.note.textContent = ''), 1600);
  }

  focus(): void {
    this.element.querySelector<HTMLElement>('[data-do="copy"]')!.focus({ preventScroll: true });
  }

  close(slide = false): void {
    if (this.element.inert) return;
    const focused = this.element.contains(document.activeElement);
    const { x, y } = this.home;
    const away = (this.element.offsetWidth + 40) * (this.stack.right ? 1 : -1);
    this.element.inert = true;
    this.stack.remove(this);
    const leaving = this.element.animate(slide ? { translate: `${x + away}px ${y}px`, opacity: 0 } : { opacity: 0 }, {
      duration: calm.matches ? 0 : 160,
      easing: 'ease-in',
      fill: 'forwards',
    });
    leaving.onfinish = () => this.element.remove();
    if (focused) this.stack.refocus();
  }

  private async act(what: string, keep: boolean): Promise<void> {
    if (what === 'copy') {
      try {
        await copy(this.capture);
      } catch {
        return this.toast('Copying is blocked here. Save works.');
      }
      this.toast('Copied to clipboard');
      clearTimeout(this.closeTimer);
      if (!keep) this.closeTimer = window.setTimeout(() => this.close(), 900);
    } else if (what === 'save') {
      save(this.capture);
      this.toast('Saved to your downloads');
    } else if (what === 'folder') {
      this.toast('In the app, this opens the folder');
    } else if (what === 'pin') {
      this.pin();
    } else {
      say(what === 'delete' ? 'Deleted' : 'Dismissed');
      this.close();
    }
  }

  private pin(at?: Point): void {
    if (this.element.inert) return;
    this.close();
    this.open({ at });
  }

  private open(how: { at?: Point; large?: boolean }): void {
    const { box } = this.stack;
    Pin.show(box.parentElement!, this.capture, () => this.stack.refocus(), { from: this.picture.getBoundingClientRect(), ...how });
  }

  /** Drags the file itself. The card stays in its corner until something takes it. */
  private async carry(event: PointerEvent): Promise<void> {
    this.element.classList.add('dragging');
    const end = await carry(this.capture, event);
    this.element.classList.remove('dragging');
    if (end === 'taken') this.close();
    if (end === 'outside') this.toast('In the app, this drops the file there');
    if (end !== 'refused') return;
    // A finger has no Ctrl key, but it can reach the buttons.
    const finger = event.pointerType !== 'mouse';
    if (finger) this.element.classList.add('open');
    this.toast(finger ? 'Tap the pin to keep it here' : 'Hold Ctrl to pin it here');
  }

  private at({ x, y }: Point, opacity = 1): void {
    this.element.style.translate = `${x}px ${y}px`;
    this.element.style.opacity = String(opacity);
  }

  private hint(kind: '' | 'pin' | 'dismiss', text = ''): void {
    this.element.dataset.hint = kind;
    this.flag.textContent = text;
  }

  /** One press can become a flick at the edge, a file for another app, a pin with Ctrl held, or a click. The first 8 pixels decide. */
  private press(down: PointerEvent): void {
    if (this.element.inert || down.button !== 0 || (down.target as Element).closest('button')) return;
    // Copying puts the preview away, but not out of someone's hand.
    clearTimeout(this.closeTimer);
    if (down.timeStamp - this.pressedAt < 320) return this.pin();
    this.pressedAt = down.timeStamp;

    const side = this.stack.right ? 1 : -1;
    const done = new AbortController();
    const listen = { signal: done.signal };
    let last = { x: down.clientX, at: down.timeStamp };
    let speed = 0;
    let dx = 0;
    let dy = 0;
    let drag: 'dismiss' | 'pin' | undefined;

    const release = () => {
      done.abort();
      this.element.classList.remove('held', 'dragging');
      this.hint('');
    };

    addEventListener('pointermove', (event) => {
      if (event.pointerId !== down.pointerId) return;
      dx = event.clientX - down.clientX;
      dy = event.clientY - down.clientY;
      const push = dx * side;
      if (!drag) {
        if (Math.hypot(dx, dy) < 8) return;
        claim(this.face, event, dx, dy);
        this.pressedAt = -Infinity;
        // A Mac has Command where Windows has Ctrl.
        if (event.ctrlKey || event.metaKey) drag = 'pin';
        else if (push > Math.abs(dy) * 0.75) drag = 'dismiss';
        else {
          release();
          return void this.carry(event);
        }
        this.element.classList.add('held', 'dragging');
      }

      const seconds = (event.timeStamp - last.at) / 1000;
      if (seconds > 0.004) {
        speed = ((event.clientX - last.x) / seconds) * side;
        last = { x: event.clientX, at: event.timeStamp };
      }
      if (drag === 'dismiss') {
        const out = Math.max(0, push);
        this.at({ x: this.home.x + out * side, y: this.home.y + dy * 0.2 }, clamp(1 - out / 200, 0.35, 1));
        this.hint('dismiss', out < 44 ? '' : side > 0 ? 'Release to dismiss →' : '← Release to dismiss');
      } else {
        const far = Math.hypot(dx, dy) > 36;
        this.at({ x: this.home.x + dx, y: this.home.y + dy });
        this.hint(far ? 'pin' : '', far ? 'Release to pin here' : '');
      }
    }, listen);

    addEventListener('pointerup', (event) => {
      if (event.pointerId !== down.pointerId) return;
      release();
      const push = dx * side;
      if (!drag) {
        // A finger can't hover, so its tap shows the buttons instead.
        if (event.pointerType !== 'mouse') this.element.classList.toggle('open');
        else if (!this.element.inert) this.open({ large: true });
      } else if (drag === 'dismiss' && (push >= 48 || (push >= 20 && speed >= 380))) {
        say('Dismissed');
        this.close(true);
      } else if (drag === 'pin' && push < 10 && Math.hypot(dx, dy) > 36) {
        this.pin({ x: this.home.x + dx, y: this.home.y + dy });
      } else {
        this.at(this.home);
      }
    }, listen);

    addEventListener('pointercancel', (event) => {
      if (event.pointerId !== down.pointerId) return;
      release();
      this.at(this.home);
    }, listen);
  }
}
