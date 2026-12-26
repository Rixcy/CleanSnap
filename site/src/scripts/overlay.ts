import { clamp, crop, pixels, say, type Area, type Capture, type Point } from './capture';
import { Loupe } from './loupe';
import { snapshot, type Shot } from './snapshot';

const HINTS = {
  region: 'Drag to capture  •  Space for window  •  Hold Space to move  •  Shift for square  •  C for hex  •  Esc to cancel',
  window: 'Click a window to capture  •  Space for region  •  Esc to cancel',
  keys: 'Arrow keys resize  •  Space switches to moving  •  Shift for bigger steps  •  Enter to capture  •  Esc to cancel',
  touch: 'Drag to capture',
};

/** How the capture began: with the mouse already down, from a button, or from the keyboard. */
export type Start = { by: 'drag'; at: Point } | { by: 'button' } | { by: 'keys' };

const overlay = document.querySelector<HTMLElement>('[data-capture-overlay]')!;
const cross = overlay.querySelector<HTMLElement>('.cross')!;
const frame = overlay.querySelector<HTMLElement>('.frame')!;
const pill = frame.querySelector<HTMLElement>('.pill')!;
const hint = overlay.querySelector<HTMLElement>('.hint')!;
const help = hint.querySelector<HTMLElement>('span')!;
const loupe = new Loupe(overlay.querySelector<HTMLElement>('.loupe')!);

// After a tap the browser clicks whatever is under the finger, and by then the overlay has gone.
overlay.addEventListener('touchend', (event) => {
  if (!(event.target as Element).closest('[data-cancel]')) event.preventDefault();
});

const put = ({ style }: HTMLElement, area: Area) => {
  style.left = `${area.x}px`;
  style.top = `${area.y}px`;
  style.width = `${area.width}px`;
  style.height = `${area.height}px`;
};

/** The selection's size label goes above it, or below or inside when there is no room. */
export function label(tag: HTMLElement, area: Area, scale: number, width: number, height: number): void {
  const size = pixels(area, scale);
  tag.textContent = `${size.width} × ${size.height}`;
  tag.dataset.side = area.y >= 36 ? 'above' : area.y + area.height + 36 <= height ? 'below' : 'inside';
  tag.style.marginTop = `${tag.dataset.side === 'inside' ? Math.max(0, -area.y) : 0}px`;
  tag.style.translate = `${Math.min(0, width - 6 - area.x - tag.offsetWidth)}px`;
}

function between(from: Point, to: Point, square: boolean, width: number, height: number): Area {
  let dx = to.x - from.x;
  let dy = to.y - from.y;
  if (square) {
    const side = Math.max(Math.abs(dx), Math.abs(dy));
    dx = dx < 0 ? -side : side;
    dy = dy < 0 ? -side : side;
  }
  const [x1, x2] = [from.x, from.x + dx].map((x) => clamp(x, 0, width)).sort((a, b) => a - b);
  const [y1, y2] = [from.y, from.y + dy].map((y) => clamp(y, 0, height)).sort((a, b) => a - b);
  return { x: x1, y: y1, width: x2 - x1, height: y2 - y1 };
}

const windowAt = ({ x, y }: Point) => {
  const below = document.elementsFromPoint(x, y).find((element) => !overlay.contains(element));
  return below?.closest<HTMLElement>('[data-window]') ?? null;
};

/** Freezes the page and lets the visitor choose a piece of it. Resolves to null when they cancel. */
export function select(start: Start): Promise<Capture | null> {
  const root = document.documentElement;
  const shooting = snapshot();
  const { clientWidth: width } = root;
  const height = innerHeight;
  const scale = devicePixelRatio;
  const done = new AbortController();
  const listen = { signal: done.signal };

  let shot: Shot | undefined;
  let cursor: Point = start.by === 'drag' ? start.at : { x: width / 2, y: height / 2 };
  let anchor: Point | null = start.by === 'drag' ? start.at : null;
  let area: Area | null = null;
  let target: HTMLElement | null = null;
  /** The window the mouse went down on. */
  let pressed: HTMLElement | null = null;
  let picking = false;
  let moving = false;
  /** Whether the selection has moved since Space went down. */
  let moved = false;
  let square = false;
  /** Arrow keys resize the selection until the mouse draws another. */
  let keys = start.by === 'keys';
  let finger = root.classList.contains('touch');
  let note = '';
  let drawing = 0;

  if (keys) {
    anchor = { x: width * 0.2, y: height * 0.2 };
    cursor = { x: width * 0.8, y: height * 0.8 };
    area = between(anchor, cursor, false, width, height);
  }

  const draw = () => {
    drawing = 0;
    const visible = area && area.width >= 1 && area.height >= 1 ? area : null;
    frame.hidden = !visible;
    cross.hidden = !!visible || picking || finger;
    overlay.classList.toggle('selecting', !!visible);
    overlay.classList.toggle('picking', picking);
    hint.classList.toggle('faint', !!anchor && !keys);
    help.textContent = picking ? HINTS.window : keys ? HINTS.keys : finger ? HINTS.touch : HINTS.region;
    if (visible) {
      put(frame, visible);
      frame.classList.toggle('tiny', visible.width < 16 || visible.height < 16);
      frame.classList.toggle('small', visible.width < 72 || visible.height < 72);
      label(pill, visible, scale, width, height);
    }
    cross.style.setProperty('--x', `${cursor.x}px`);
    cross.style.setProperty('--y', `${cursor.y}px`);
    loupe.element.hidden = picking || !shot || (finger && !anchor);
    if (!loupe.element.hidden && shot) {
      const size = visible && pixels(visible, scale);
      loupe.look(shot, cursor, note || (size ? `${size.width} × ${size.height} px` : undefined));
      loupe.place(cursor, width, height, finger);
    }
  };
  const redraw = () => {
    drawing ||= requestAnimationFrame(draw);
  };

  const follow = (to: Point) => {
    moved ||= to.x !== cursor.x || to.y !== cursor.y;
    if (picking) {
      target = windowAt(to);
      area = target?.getBoundingClientRect() ?? null;
    } else if (anchor && moving && area) {
      const x = clamp(area.x + to.x - cursor.x, 0, width - area.width);
      const y = clamp(area.y + to.y - cursor.y, 0, height - area.height);
      area = { ...area, x, y };
    } else if (anchor) {
      area = between(anchor, to, square, width, height);
    }
    cursor = to;
    redraw();
  };

  const settle = () => {
    // After a move the far corner stays put and the cursor goes back to resizing.
    moving = false;
    if (!area) return;
    const right = Math.abs(cursor.x - area.x - area.width) < Math.abs(cursor.x - area.x);
    const bottom = Math.abs(cursor.y - area.y - area.height) < Math.abs(cursor.y - area.y);
    anchor = { x: right ? area.x : area.x + area.width, y: bottom ? area.y : area.y + area.height };
    if (keys) cursor = { x: right ? area.x + area.width : area.x, y: bottom ? area.y + area.height : area.y };
  };

  /** Changes between an area and a whole window. A drag that was going on ends. */
  const pick = (on: boolean) => {
    picking = on;
    moving = false;
    anchor = area = target = pressed = null;
    follow(cursor);
  };

  overlay.hidden = false;
  root.classList.add('capturing');
  draw();
  overlay.focus({ preventScroll: true });
  if (keys) say(`${pill.textContent} selected. ${HINTS.keys.replaceAll('  •  ', '. ')}`);

  return new Promise<Capture | null>((resolve, reject) => {
    const close = () => {
      done.abort();
      cancelAnimationFrame(drawing);
      overlay.hidden = true;
      root.classList.remove('capturing');
      if (!moving) return;
      // Space may still be down, and must not go on to scroll the page.
      const up = new AbortController();
      addEventListener('keydown', (event) => event.repeat && event.key === ' ' && event.preventDefault(), { signal: up.signal });
      addEventListener('keyup', () => up.abort(), { signal: up.signal });
    };
    const cancel = () => {
      close();
      shooting.catch(() => {});
      resolve(null);
    };
    /** Takes what is selected, unless it is smaller than 4 pixels. */
    const commit = (): boolean => {
      const chosen = area;
      const alone = picking ? target : null;
      if (!chosen || Math.min(chosen.width, chosen.height) * scale < 4) return false;
      close();
      (alone ? snapshot(alone).then((only) => crop(only)) : shooting.then((all) => crop(all, chosen))).then(resolve, reject);
      return true;
    };

    shooting.then(
      (ready) => {
        shot = ready;
        if (!done.signal.aborted) redraw();
      },
      (error) => {
        if (done.signal.aborted) return;
        close();
        reject(error);
      },
    );

    addEventListener('pointermove', (event) => {
      if (!event.isPrimary || keys) return;
      square = event.shiftKey;
      follow({ x: event.clientX, y: event.clientY });
    }, listen);

    overlay.addEventListener('pointerdown', (event) => {
      if (!event.isPrimary || event.button !== 0 || (event.target as Element).closest('button')) return;
      finger = event.pointerType === 'touch';
      keys = moving = false;
      cursor = { x: event.clientX, y: event.clientY };
      if (picking) {
        follow(cursor);
        pressed = target;
        return;
      }
      anchor = cursor;
      area = null;
      redraw();
    }, listen);

    addEventListener('pointerup', (event) => {
      if (!event.isPrimary || keys || event.button !== 0 || (event.target as Element).closest?.('[data-cancel]')) return;
      follow({ x: event.clientX, y: event.clientY });
      // Letting go of a drag that became a window pick doesn't choose the window.
      const chosen = picking ? pressed && pressed === target : anchor;
      pressed = null;
      if (chosen && !commit()) cancel();
    }, listen);

    addEventListener('pointercancel', (event) => event.isPrimary && cancel(), listen);
    addEventListener('contextmenu', (event) => {
      event.preventDefault();
      cancel();
    }, listen);
    overlay.querySelector('[data-cancel]')!.addEventListener('click', cancel, listen);
    addEventListener('resize', cancel, listen);
    for (const type of ['wheel', 'touchmove']) {
      overlay.addEventListener(type, (event) => event.preventDefault(), { ...listen, passive: false });
    }

    addEventListener('keydown', (event) => {
      if (event.key === 'Shift') {
        square = !keys;
        return follow(cursor);
      }
      // Reload, developer tools and the like still belong to the browser.
      if (event.ctrlKey || event.metaKey || event.altKey || /^F\d/.test(event.key)) return;
      event.preventDefault();
      event.stopPropagation();
      const step = event.shiftKey ? 10 : 1;
      const [dx, dy] = { ArrowLeft: [-step, 0], ArrowRight: [step, 0], ArrowUp: [0, -step], ArrowDown: [0, step] }[event.key] ?? [0, 0];
      if (dx || dy) {
        follow({ x: clamp(cursor.x + dx, 0, width), y: clamp(cursor.y + dy, 0, height) });
      } else if (event.key === 'Escape') {
        cancel();
      } else if (event.key === 'Enter') {
        if (!event.repeat) commit();
      } else if (event.key === ' ' && !event.repeat) {
        if (keys) {
          if (moving) settle();
          else moving = true;
          say(moving ? 'Arrow keys now move the selection.' : 'Arrow keys now resize the selection.');
        } else if (anchor) {
          moving = true;
          moved = false;
        } else {
          pick(!picking);
        }
      } else if (event.key.toLowerCase() === 'c' && shot && !anchor && !picking) {
        const hex = loupe.look(shot, cursor);
        navigator.clipboard.writeText(hex).then(() => {
          note = `Copied ${hex}`;
          redraw();
          setTimeout(() => {
            note = '';
            if (!done.signal.aborted) redraw();
          }, 1200);
        }, () => {});
      }
    }, { ...listen, capture: true });

    addEventListener('keyup', (event) => {
      if (event.key === 'Shift') {
        square = false;
        follow(cursor);
      } else if (event.key === ' ' && moving && !keys) {
        // A tap picks a window instead. After a move, the drag goes on.
        if (moved) settle();
        else pick(true);
      } else if (event.key.startsWith('Arrow') && keys) {
        say(`${pill.textContent}${moving ? ', moved' : ''}`);
      }
    }, listen);
  });
}
