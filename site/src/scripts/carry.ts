import { calm, type Capture } from './capture';

/** How a drag ended: something took the file, nothing did, it was let go outside the browser, or the browser took over to scroll. */
type End = 'taken' | 'refused' | 'outside' | 'stopped';

/** Drags the capture as a file. Anything marked data-drop can take it. */
export function carry(capture: Capture, { pointerId, clientX, clientY, isTrusted }: PointerEvent): Promise<End> {
  const { dataset } = document.documentElement;
  const ghost = document.createElement('div');
  ghost.className = 'ghost';
  ghost.dataset.overlay = '';
  const picture = new Image();
  picture.src = capture.url;
  picture.alt = '';
  ghost.append(picture);
  document.body.append(ghost);

  const done = new AbortController();
  const listen = { signal: done.signal };
  let target: Element | null = null;

  const follow = (x: number, y: number) => {
    ghost.style.translate = `${x}px ${y}px`;
    const next = document.elementsFromPoint(x, y).find((element) => element.closest('[data-drop]'))?.closest('[data-drop]') ?? null;
    if (next !== target) {
      target?.classList.remove('over');
      next?.classList.add('over');
      target = next;
    }
    // The demo draws a cursor of its own.
    if (isTrusted) dataset.carry = target ? 'copy' : 'no-drop';
  };

  return new Promise((resolve) => {
    const release = (end: End) => {
      done.abort();
      target?.classList.remove('over');
      delete dataset.carry;
      // A file that nothing took goes back to where it was picked up.
      const back = { translate: `${clientX}px ${clientY}px`, opacity: 0 };
      if (end === 'taken') ghost.remove();
      else ghost.animate(back, { duration: calm.matches ? 0 : 220, easing: 'ease-in-out' }).onfinish = () => ghost.remove();
      resolve(end);
    };

    follow(clientX, clientY);
    addEventListener('pointermove', ({ pointerId: id, clientX: x, clientY: y, buttons }) => {
      if (id !== pointerId) return;
      // The button can come up outside the browser without a word about it.
      if (isTrusted && !buttons) release('outside');
      else follow(x, y);
    }, listen);
    addEventListener('pointercancel', (event) => event.pointerId === pointerId && release('stopped'), listen);
    addEventListener('pointerup', ({ pointerId: id, clientX: x, clientY: y }) => {
      if (id !== pointerId) return;
      // The page may have scrolled under a still pointer.
      follow(x, y);
      target?.dispatchEvent(new CustomEvent<Capture>('drop-capture', { detail: capture }));
      release(target ? 'taken' : x < 0 || y < 0 || x > innerWidth || y > innerHeight ? 'outside' : 'refused');
    }, listen);
  });
}
