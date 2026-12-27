import { calm, crop, fileName, moveFocus, say, type Capture, type Point } from './capture';
import { Stack, type Corner } from './cards';
import { label } from './overlay';
import { Pin } from './pins';
import { snapshot } from './snapshot';

const find = <T extends Element = HTMLElement>(selector: string, within: ParentNode = document) => within.querySelector<T>(selector)!;
const wait = (ms: number) => new Promise((resolve) => setTimeout(resolve, ms));

/** The desktop with a preview in its corner. */
export function cornerStage(live: Stack): void {
  const stage = find('[data-stage]');
  const box = find('[data-stage-cards]', stage);
  const chat = find('[data-chat]', stage);
  const answer = find('[data-answer]', chat);
  const arrow = find('[data-pointer]', stage);
  const first = find('.card', box);
  const picture = find<HTMLImageElement>('img', first);
  const tries = document.querySelectorAll<HTMLElement>('[data-try]');

  const sample: Capture = {
    url: picture.src,
    name: fileName(),
    width: Number(picture.getAttribute('width')),
    height: Number(picture.getAttribute('height')),
    scale: 1,
    blob: async () => (await fetch(picture.src)).blob(),
  };
  const stack = new Stack(box, {
    home: () => tries[0],
    empty: () => setTimeout(() => stack.cards.length || stack.add(sample, picture.alt), 1200),
  });
  stack.adopt(first, sample);

  const corners = find('fieldset');
  const settle = () => {
    const corner = find<HTMLInputElement>(':checked', corners).value as Corner;
    stack.move(corner);
    live.move(corner);
  };
  corners.addEventListener('change', settle);
  // Someone who comes back to the page still has their corner ticked, and Chrome only ticks it after this script has run.
  addEventListener('pageshow', settle);

  let reply = 0;
  /** What the chat shows. Its picture is freed once nothing holds the capture. */
  let dropped: Capture;
  chat.addEventListener('drop-capture', (event) => {
    dropped = (event as CustomEvent<Capture>).detail;
    const image = new Image();
    image.src = dropped.url;
    image.alt = dropped === sample ? picture.alt : 'Your capture';
    answer.replaceChildren(message('You', image));
    clearTimeout(reply);
    reply = window.setTimeout(() => {
      const text = dropped === sample ? 'That’s Brian. He does this.' : 'Nice. Is Brian in it?';
      answer.append(message('Ines', text));
      say(`Ines: ${text}`);
    }, 900);
  });

  // The buttons perform each gesture with a drawn cursor, through the code a real mouse would use.
  const fire = (target: EventTarget, type: string, { x, y }: Point) =>
    target.dispatchEvent(new PointerEvent(type, { bubbles: true, cancelable: true, clientX: x, clientY: y, button: 0, pointerId: 4242, pointerType: 'mouse' }));
  const centerOf = (element: Element): Point => {
    const { x, y, width, height } = element.getBoundingClientRect();
    return { x: x + width / 2, y: y + height / 2 };
  };
  const show = ({ x, y }: Point) => {
    const origin = stage.getBoundingClientRect();
    arrow.style.translate = `${x - origin.x}px ${y - origin.y}px`;
  };
  // The target is looked up at every step, because the page may scroll on the way.
  const glide = (from: Point, target: () => Point, ms: number, step: (at: Point) => void = () => {}) =>
    new Promise<void>((resolve) => {
      const began = performance.now();
      const tick = (now: number) => {
        const to = target();
        const t = calm.matches ? 1 : Math.min(1, Math.max(0, now - began) / ms);
        const eased = t < 0.5 ? 2 * t * t : 1 - (2 - 2 * t) ** 2 / 2;
        const at = { x: from.x + (to.x - from.x) * eased, y: from.y + (to.y - from.y) * eased };
        show(at);
        step(at);
        if (t < 1) requestAnimationFrame(tick);
        else resolve();
      };
      requestAnimationFrame(tick);
    });

  const drag = async (face: Element, from: Point, target: () => Point, ms: number, hold: number) => {
    fire(face, 'pointerdown', from);
    await wait(180);
    await glide(from, target, ms, (at) => fire(window, 'pointermove', at));
    await wait(hold);
    fire(window, 'pointerup', target());
  };

  const perform = async (what: string) => {
    if (!stack.cards.length) await stack.add(sample, picture.alt);
    const { element } = stack.cards[0];
    const face = find('.face', element);
    const center = centerOf(face);
    const rest = { x: center.x + 34, y: center.y + 40 };
    const outside = { x: center.x + (stack.right ? -230 : 230), y: center.y - 90 };
    show(outside);
    arrow.hidden = false;
    await glide(outside, () => rest, 620);
    if (what === 'hover') {
      element.classList.add('open');
      await wait(500);
      const target = centerOf(find('[data-do="copy"]', element));
      await glide(rest, () => ({ x: target.x + 20, y: target.y + 4 }), 480);
      await wait(1500);
      element.classList.remove('open');
    } else if (what === 'flick') {
      await wait(200);
      await drag(face, rest, () => ({ x: rest.x + (stack.right ? 130 : -130), y: rest.y - 6 }), 240, 60);
    } else {
      await wait(400);
      await drag(face, rest, () => centerOf(answer), 1000, 260);
    }
    await wait(500);
    arrow.hidden = true;
  };

  let busy = false;
  tries.forEach((button) =>
    button.addEventListener('click', async () => {
      if (busy) return;
      busy = true;
      tries.forEach((other) => other.setAttribute('aria-disabled', 'true'));
      const { top, bottom } = stage.getBoundingClientRect();
      if (top < -40 || bottom > innerHeight + 40) {
        stage.scrollIntoView({ block: 'center', behavior: calm.matches ? 'instant' : 'smooth' });
        await wait(calm.matches ? 0 : 500);
      }
      await perform(button.dataset.try!);
      tries.forEach((other) => other.removeAttribute('aria-disabled'));
      busy = false;
    }),
  );
}

function message(from: string, content: string | Node): HTMLElement {
  const line = document.createElement('p');
  line.className = 'message';
  const name = document.createElement('b');
  name.textContent = from;
  line.append(name, content);
  return line;
}

/** A design pinned over the page that was built from it. */
export function pinStage(): void {
  const bench = find('[data-bench]');
  const inside = find('.inside', bench);
  const element = find('.pin', bench);
  const [fade, zoom] = [find<HTMLInputElement>('[data-fade]'), find<HTMLInputElement>('[data-zoom]')];
  const border = 1.5;
  const home = () => {
    const [from, to] = [bench.getBoundingClientRect(), inside.getBoundingClientRect()];
    return { x: to.x - from.x - border, y: to.y - from.y - border };
  };

  const pin = new Pin(bench, element, inside.clientWidth, inside.clientHeight, home(), () => moveFocus(fade));
  const reset = () => {
    if (!element.isConnected) bench.append(element);
    pin.width = inside.clientWidth;
    pin.height = inside.clientHeight;
    pin.reset(home(), 0.6);
  };
  pin.addEventListener('change', () => {
    fade.value = String(Math.round(pin.fade * 100));
    zoom.value = String(Math.round(pin.zoom * 100));
    find('[data-fade-now]').textContent = `${fade.value}%`;
    find('[data-zoom-now]').textContent = `${Math.round(pin.zoom * 100)}%`;
  });
  pin.addEventListener('close', () => setTimeout(reset, 1200));
  fade.addEventListener('input', () => pin.setFade(Number(fade.value) / 100));
  zoom.addEventListener('input', () => pin.setZoom(Number(zoom.value) / 100));
  new ResizeObserver(reset).observe(bench);
}

/** Two windows, one half hidden. Either can be captured whole. */
export function windowStage(keep: (capture: Capture) => Promise<void>, fail: (error: unknown) => void): void {
  const desk = find('[data-picker]');
  const frame = find('[data-picked]', desk);
  const pill = find('.pill', frame);
  frame.classList.add('tinted');

  const windowOf = (event: Event) => (event.target as Element).closest<HTMLElement>('.window');
  const point = (at: HTMLElement | null) => {
    frame.hidden = !at;
    if (!at) return;
    const area = { x: at.offsetLeft, y: at.offsetTop, width: at.offsetWidth, height: at.offsetHeight };
    Object.assign(frame.style, { left: `${area.x}px`, top: `${area.y}px`, width: `${area.width}px`, height: `${area.height}px` });
    label(pill, area, devicePixelRatio, desk.clientWidth, desk.clientHeight);
  };
  const pick = (event: MouseEvent) => {
    const target = windowOf(event);
    // The second half of a double-click would take the same picture again.
    if (target && event.detail < 2) snapshot(target).then((shot) => crop(shot)).then(keep).catch(fail);
  };

  desk.addEventListener('pointerover', (event) => event.pointerType !== 'touch' && point(windowOf(event)));
  desk.addEventListener('pointerleave', () => point(null));
  desk.addEventListener('focusin', (event) => (event.target as Element).matches(':focus-visible') && point(windowOf(event)));
  desk.addEventListener('focusout', () => point(null));
  desk.addEventListener('click', pick);
}

/** A marked-up picture that can lose its background and get it back. */
export function editorStage(): void {
  const editor = find('[data-editor]');
  const button = find('[data-cut]');
  button.addEventListener('click', () => {
    const cut = editor.classList.toggle('cutout');
    find('span', button).textContent = cut ? 'Restore the background' : 'Remove the background';
    say(cut ? 'Background removed. The sheep and the marks are left.' : 'Background restored');
  });
}
