import saved from '../data/release.json';
import { newestRelease, type Release } from './release';

/** The newest release at build time. The saved copy keeps builds working offline. */
export async function latestRelease(): Promise<Release> {
  return (await newestRelease({ signal: AbortSignal.timeout(5000) })) ?? saved;
}
