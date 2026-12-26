export const REPO = 'https://github.com/Rixcy/CleanSnap';
export const LATEST = 'https://api.github.com/repos/Rixcy/CleanSnap/releases/latest';

export interface File {
  name: string;
  url: string;
  size: number;
}

export interface Release {
  version: string;
  installer: File;
  portable: File;
  /** Missing when the Mac app wasn't built for this release. The page then leaves the Mac out. */
  mac?: File;
  checksums: string;
}

interface GitHubRelease {
  tag_name?: string;
  assets?: { name: string; browser_download_url: string; size: number }[];
}

/** Turns GitHub's answer into what the page shows, or null when a file the page links to is missing. */
export function readRelease(answer: GitHubRelease): Release | null {
  const find = (pattern: RegExp): File | undefined => {
    const asset = answer.assets?.find(({ name }) => pattern.test(name));
    return asset && { name: asset.name, url: asset.browser_download_url, size: asset.size };
  };
  const installer = find(/^CleanSnap-Setup-.+\.exe$/);
  const portable = find(/-win-x64-portable\.zip$/);
  const checksums = find(/^SHA256SUMS\.txt$/);
  if (!answer.tag_name || !installer || !portable || !checksums) return null;
  return {
    version: answer.tag_name.replace(/^v/, ''),
    installer,
    portable,
    mac: find(/-macos-universal\.zip$/),
    checksums: checksums.url,
  };
}

/** The newest release, or null when GitHub can't say. */
export async function newestRelease(options?: RequestInit): Promise<Release | null> {
  try {
    const answer = await fetch(LATEST, options);
    return answer.ok ? readRelease(await answer.json()) : null;
  } catch {
    return null;
  }
}

/** The size as Windows and GitHub print it. */
export function megabytes(bytes: number): string {
  const size = bytes / 1024 / 1024;
  return `${size < 10 ? size.toFixed(1) : Math.round(size)} MB`;
}
