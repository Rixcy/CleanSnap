export const REPO = 'https://github.com/Rixcy/CleanSnap';
export const LATEST = 'https://api.github.com/repos/Rixcy/CleanSnap/releases/latest';

export interface File {
  name: string;
  url: string;
  size: number;
}

export interface Release {
  version: string;
  page: string;
  installer: File;
  portable: File;
  checksums: string;
}

interface GitHubRelease {
  tag_name?: string;
  html_url?: string;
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
  if (!answer.tag_name || !answer.html_url || !installer || !portable || !checksums) return null;
  return {
    version: answer.tag_name.replace(/^v/, ''),
    page: answer.html_url,
    installer,
    portable,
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
export const megabytes = (bytes: number) => `${Math.round(bytes / 1024 / 1024)} MB`;
