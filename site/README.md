![The words “Go on, screenshot this.” selected in CleanSnap, over a green hill with one sheep on it.](public/og.png)

# The CleanSnap website

The landing page for [CleanSnap](../README.md). CleanSnap’s capture runs on the page, so visitors can drag a box, then copy, save or pin what they caught before they download anything.

```bash
npm install
npm run dev
```

Open <http://localhost:4321> and drag a box around something. You need Node 22.23.4 or newer.

## How it takes a screenshot

A web page can’t see the screen. [`snapshot.ts`](src/scripts/snapshot.ts) copies the page into an SVG image, has the browser paint it, and cuts the selection out of the result. Nothing is uploaded.

The other scripts follow the app, with the same keys, distances and sizes:

| Script | In the app |
| --- | --- |
| [`overlay.ts`](src/scripts/overlay.ts) | Choosing an area or a window |
| [`cards.ts`](src/scripts/cards.ts) | Previews in the corner |
| [`pins.ts`](src/scripts/pins.ts) | Pins that stay on top |

The demo buttons, like “Flick it at the edge”, are in [`stages.ts`](src/scripts/stages.ts). They move a drawn cursor and send the same events a mouse would.

## Commands

| Command | What it does |
| --- | --- |
| `npm test` | Builds the site, with and without the Mac app, and tests it in a browser. Run `npx playwright install chromium` once first |
| `npm run check` | Checks the types |
| `npm run scenery` | Redraws the hills, the sheep and everything else in `src/assets` |
| `npm run artwork` | Redraws the icons and share image in `public`, plus the Windows and Mac icons and Settings header in `../Assets` |

## Publishing

The site is set up for [Cloudflare Workers](https://developers.cloudflare.com/workers/static-assets/). Log in once with `npx wrangler login`, then give the public address:

```bash
SITE_URL=https://example.com npm run deploy
```

In PowerShell, set the address first with `$env:SITE_URL = "https://example.com"`.

A new CleanSnap release needs no deploy, because the page asks GitHub for the newest files when someone reaches for a download button. The first release with the Mac app is the exception. Deploy again after that one, since the page only mentions the Mac when the release it was built with has the app.
