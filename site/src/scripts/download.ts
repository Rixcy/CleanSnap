import { megabytes, newestRelease } from '../lib/release';

const every = (selector: string) => document.querySelectorAll<HTMLElement>(selector);

/** This copy of the page may be older than the newest release, so ask GitHub when someone reaches for a file. */
async function refresh(): Promise<void> {
  const release = await newestRelease();
  if (!release) return;
  for (const name of ['installer', 'portable', 'mac'] as const) {
    const file = release[name];
    if (!file) continue;
    every(`a[data-download="${name}"]`).forEach((link) => link.setAttribute('href', file.url));
    every(`[data-size="${name}"]`).forEach((size) => (size.textContent = megabytes(file.size)));
  }
  every('a[data-download="checksums"]').forEach((link) => link.setAttribute('href', release.checksums));
  every('[data-version]').forEach((version) => (version.textContent = release.version));
}

export function downloads(): void {
  let asked: Promise<void> | undefined;
  const ask = () => (asked ??= refresh());
  for (const link of every('[data-download]')) {
    link.addEventListener('pointerenter', ask);
    link.addEventListener('focus', ask);
  }

  // A phone can't run the installer, but it can pass the page on.
  const share = document.querySelector<HTMLButtonElement>('[data-share]')!;
  share.hidden = !navigator.share || !document.documentElement.classList.contains('touch');
  share.addEventListener('click', () => navigator.share({ title: document.title, url: location.href.split('#')[0] }).catch(() => {}));
}
