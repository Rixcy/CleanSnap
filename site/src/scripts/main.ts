import { say, type Capture } from './capture';
import { Stack } from './cards';
import { downloads } from './download';
import { select, type Start } from './overlay';
import { Pin } from './pins';
import { rest, start } from './rest';
import { cornerStage, pinStage, windowStage } from './stages';

const layer = document.querySelector<HTMLElement>('[data-layer]')!;
const button = document.querySelector<HTMLElement>('[data-hero] [data-capture]')!;
const tray = document.querySelector<HTMLElement>('[data-tray]')!;
const notice = document.querySelector<HTMLElement>('[data-notice]')!;
const touch = document.documentElement.classList.contains('touch');

const live = new Stack(document.querySelector<HTMLElement>('[data-live-cards]')!, {
  pin: (capture, at) => void Pin.show(layer, capture, at, () => live.refocus()),
  // The floating button shows whenever the first one is off screen.
  home: () => (tray.hidden ? button : tray),
});

async function keep(capture: Capture): Promise<void> {
  const card = await live.add(capture);
  say(`Captured ${capture.width} by ${capture.height} pixels. The preview has Copy and Save.`);
  if (touch) setTimeout(() => card.element.classList.add('open'), 900);
}

function fail(error: unknown): void {
  console.error(error);
  notice.textContent = 'The page couldn’t take that picture. Try again, or download the app, which doesn’t need a browser.';
  notice.hidden = false;
  say(notice.textContent);
  setTimeout(() => (notice.hidden = true), 6000);
}

let busy = false;
async function take(how: Start, opener?: HTMLElement): Promise<void> {
  if (busy) return;
  busy = true;
  rest.hide();
  try {
    const capture = await select(how);
    if (capture) {
      rest.finish();
      await keep(capture);
      if (how.by === 'keys') live.cards[0].focus();
    } else {
      rest.restore();
      opener?.focus({ preventScroll: true });
    }
  } catch (error) {
    rest.finish();
    fail(error);
  } finally {
    busy = false;
  }
}

start((at) => void take({ by: 'drag', at }));
for (const opener of [button, tray]) {
  // A click from the keyboard has no detail.
  opener.addEventListener('click', ({ detail }) => void take({ by: detail ? 'button' : 'keys' }, opener));
}
// Holding Enter presses a button once, so it can't run through a capture, its preview and the next one.
addEventListener('keydown', (event) => event.repeat && event.key === 'Enter' && event.preventDefault());

new IntersectionObserver(([entry]) => {
  tray.hidden = entry.isIntersecting;
  live.rise(tray.hidden ? 0 : tray.offsetHeight + 14);
}).observe(button);

cornerStage(live);
pinStage();
windowStage(keep, fail);
downloads();
