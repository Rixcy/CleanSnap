import type { Capture } from './capture';

/** Ctrl+drag: the capture leaves as a file. Anything marked data-drop can take it. */
export function carry(capture: Capture, { pointerId, clientX, clientY }: PointerEvent): void {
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
  };
  const release = () => {
    done.abort();
    ghost.remove();
    target?.classList.remove('over');
  };

  follow(clientX, clientY);
  addEventListener('pointermove', (event) => event.pointerId === pointerId && follow(event.clientX, event.clientY), listen);
  addEventListener('pointercancel', release, listen);
  addEventListener('pointerup', (event) => {
    if (event.pointerId !== pointerId) return;
    // The page may have scrolled under a still pointer.
    follow(event.clientX, event.clientY);
    release();
    target?.dispatchEvent(new CustomEvent<Capture>('drop-capture', { detail: capture }));
  }, listen);
}
