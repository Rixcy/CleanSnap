import saved from '../data/release.json';
import { LATEST, readRelease, type Release } from './release';

/** The newest release at build time. The saved copy keeps builds working offline. */
export async function latestRelease(): Promise<Release> {
  try {
    const answer = await fetch(LATEST, { signal: AbortSignal.timeout(5000) });
    return (answer.ok && readRelease(await answer.json())) || saved;
  } catch {
    return saved;
  }
}
