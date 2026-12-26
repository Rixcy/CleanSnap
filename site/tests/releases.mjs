/** What GitHub says about a release that has every file, the Mac app included. */
export function release(version) {
  const file = (name, size) => ({ name, size, browser_download_url: `https://github.com/Rixcy/CleanSnap/releases/download/v${version}/${name}` });
  return {
    tag_name: `v${version}`,
    assets: [
      file(`CleanSnap-${version}-macos-universal.zip`, 2.3 * 1024 ** 2),
      file(`CleanSnap-${version}-win-x64-portable.zip`, 90 * 1024 ** 2),
      file(`CleanSnap-Setup-${version}.exe`, 80 * 1024 ** 2),
      file('SHA256SUMS.txt', 290),
    ],
  };
}
