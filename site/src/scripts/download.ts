import { LATEST, megabytes, readRelease } from '../lib/release';

const every = (selector: string) => document.querySelectorAll<HTMLElement>(selector);

/** This copy of the page may be older than the newest release, so ask GitHub when someone reaches for a file. */
async function refresh(): Promise<void> {
  const answer = await fetch(LATEST).catch(() => null);
  const release = answer?.ok && readRelease(await answer.json());
  if (!release) return;
  const files = { installer: release.installer.url, portable: release.portable.url, checksums: release.checksums };
  for (const [name, url] of Object.entries(files)) every(`a[data-download="${name}"]`).forEach((link) => link.setAttribute('href', url));
  for (const name of ['installer', 'portable'] as const) every(`[data-size="${name}"]`).forEach((size) => (size.textContent = megabytes(release[name].size)));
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
