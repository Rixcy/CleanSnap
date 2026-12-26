// A real screenshot of this page, taken by the page. The DOM is copied into an SVG, the browser
// paints it, and the result lands on a canvas. Nothing is uploaded.

export interface Shot {
  canvas: HTMLCanvasElement;
  /** Screen pixels per CSS pixel. */
  scale: number;
}

const STILL = '*, *::before, *::after { animation: none !important; transition: none !important; }';
const NOT_STYLES = new Set(['offset', 'computedOffset', 'easing', 'composite']);

const files = new Map<string, Promise<string>>();
let styles: Promise<string> | undefined;

async function read(url: string): Promise<string> {
  const answer = await fetch(url);
  if (!answer.ok) throw new Error(`${answer.status} for ${url}`);
  const blob = await answer.blob();
  return new Promise((resolve, reject) => {
    const reader = new FileReader();
    reader.onload = () => resolve(reader.result as string);
    reader.onerror = () => reject(reader.error);
    reader.readAsDataURL(blob);
  });
}

/** Translators and browser extensions add files of their own to a page, and it may not read those. */
const ours = (url: string) => new URL(url, location.href).origin === location.origin;

/** An SVG image may not load anything, so every file it needs goes in as a data: URL. */
function embed(url: string): Promise<string> {
  if (!ours(url)) return Promise.resolve(url);
  if (url.startsWith('blob:')) return read(url);
  let file = files.get(url);
  if (!file) {
    file = read(url);
    files.set(url, file);
    // Forget a failure, so the next capture tries again.
    file.catch(() => files.delete(url));
  }
  return file;
}

async function readStyles(): Promise<string> {
  const sheets = [...document.styleSheets].filter(({ href }) => !href || ours(href));
  const css = sheets.flatMap((sheet) => [...sheet.cssRules].map((rule) => rule.cssText)).join('\n');
  const links = [...new Set(css.match(/url\((?!["']?data:)[^)]+\)/g))];
  const data = await Promise.all(links.map((link) => embed(link.slice(4, -1).replaceAll(/["']/g, ''))));
  return links.reduce((text, link, i) => text.replaceAll(link, `url("${data[i]}")`), css) + STILL;
}

/** Copies what cloneNode leaves behind: pictures, typed values and the current frame of animations. */
function copyBody(view: DOMRect, only?: HTMLElement): { body: HTMLElement; ready: Promise<unknown> } {
  const body = document.body.cloneNode(true) as HTMLElement;
  const copies = [...body.querySelectorAll<HTMLElement>('*')];
  const twins = new Map<Element, HTMLElement>();
  const loading: Promise<unknown>[] = [];

  document.body.querySelectorAll('*').forEach((element, i) => twins.set(element, copies[i]));

  // Every section keeps its measured height, so nothing above the view can push it out of place.
  // The ones out of view are emptied, which also makes this quicker.
  for (const section of document.querySelectorAll('main > *, footer')) {
    const { top, bottom, height } = section.getBoundingClientRect();
    const copy = twins.get(section)!;
    copy.style.height = `${height}px`;
    if (bottom < view.top || top > view.bottom) copy.replaceChildren();
  }

  for (const [element, copy] of twins) {
    if (!body.contains(copy)) continue;
    if (element === only) copy.style.visibility = 'visible';
    if (element instanceof HTMLImageElement && element.currentSrc) {
      copy.removeAttribute('srcset');
      copy.removeAttribute('loading');
      loading.push(embed(element.currentSrc).then((data) => copy.setAttribute('src', data)));
    } else if (element instanceof HTMLInputElement) {
      copy.setAttribute('value', element.value);
      copy.toggleAttribute('checked', element.checked);
    }
  }

  for (const animation of document.getAnimations()) {
    const effect = animation.effect as KeyframeEffect | null;
    const target = effect?.pseudoElement ? null : effect?.target;
    const copy = target && twins.get(target);
    if (!effect || !copy) continue;
    const now = getComputedStyle(target);
    for (const property of new Set(effect.getKeyframes().flatMap(Object.keys))) {
      if (!NOT_STYLES.has(property)) copy.style.setProperty(kebab(property), now.getPropertyValue(kebab(property)));
    }
  }

  body.querySelectorAll('[data-overlay], script, template, noscript').forEach((element) => element.remove());
  return { body, ready: Promise.all(loading) };
}

const kebab = (name: string) => name.replace(/[A-Z]/g, (letter) => `-${letter.toLowerCase()}`);
const escape = (text: string) => text.replaceAll('&', '&amp;').replaceAll('<', '&lt;');

function smallViewportUnit(): number {
  const ruler = document.createElement('div');
  ruler.style.cssText = 'position:fixed;height:100svh;visibility:hidden';
  document.documentElement.append(ruler);
  const height = ruler.offsetHeight;
  ruler.remove();
  return height / 100;
}

/** Photographs what is on screen, or one element on its own even when something covers it. */
export async function snapshot(only?: HTMLElement): Promise<Shot> {
  const root = document.documentElement;
  const view = only?.getBoundingClientRect() ?? new DOMRect(0, 0, root.clientWidth, innerHeight);
  const scale = devicePixelRatio;
  // Browsers drop the fraction of a screen pixel from the scroll position, so the copy does too.
  const top = only ? view.y + scrollY : Math.floor(scrollY * scale) / scale;
  const holder = [
    'position:absolute',
    `width:${root.clientWidth}px`,
    `left:${-view.x}px`,
    `top:${-top}px`,
    `--vh:${smallViewportUnit()}px`,
    only ? 'visibility:hidden' : '',
  ].join(';');

  styles ??= readStyles().catch((error) => {
    styles = undefined;
    throw error;
  });
  const { body, ready } = copyBody(view, only);
  const css = await styles;
  await ready;

  const image = new Image();
  image.src =
    'data:image/svg+xml;charset=utf-8,' +
    encodeURIComponent(
      `<svg xmlns="http://www.w3.org/2000/svg" width="${innerWidth}" height="${Math.max(innerHeight, view.height)}">` +
        `<style>${escape(css)}</style><foreignObject width="100%" height="100%">` +
        `<div xmlns="http://www.w3.org/1999/xhtml" class="${root.className}" style="${holder}">` +
        `${new XMLSerializer().serializeToString(body)}</div></foreignObject></svg>`,
    );
  await image.decode();

  const canvas = document.createElement('canvas');
  canvas.width = Math.round(view.width * scale);
  canvas.height = Math.round(view.height * scale);
  const context = canvas.getContext('2d')!;
  const thumbnail = document.createElement('canvas');
  thumbnail.width = thumbnail.height = 64;
  const small = thumbnail.getContext('2d', { willReadFrequently: true })!;

  // Safari fills in fonts and pictures a few paints late, so paint until two in a row match.
  let before = '';
  for (let tries = 0; tries < 8; tries++) {
    context.clearRect(0, 0, canvas.width, canvas.height);
    if (!only) {
      context.fillStyle = '#fff';
      context.fillRect(0, 0, canvas.width, canvas.height);
    }
    context.drawImage(image, 0, 0, image.width * scale, image.height * scale);
    small.clearRect(0, 0, 64, 64);
    small.drawImage(canvas, 0, 0, 64, 64);
    const now = small.getImageData(0, 0, 64, 64).data.join();
    if (now === before) break;
    before = now;
    await new Promise((resolve) => setTimeout(resolve, 60));
  }
  return { canvas, scale };
}
