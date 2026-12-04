// Renders the README pictures from the HTML sources next to this file with the locally installed Google Chrome:
//   npm i playwright-core && node docs/src/render.mjs
import { chromium } from 'playwright-core';
import { fileURLToPath } from 'node:url';
import path from 'node:path';

const here = path.dirname(fileURLToPath(import.meta.url));
const jobs = [
  ['cover.html', '../cover.png', 1280, 640, 1],
  ['pipeline.html', '../img/pipeline.png', 1440, 900, 2],
  ['statuses.html', '../img/statuses.png', 1440, 900, 2],
  ['knowledge.html', '../img/knowledge.png', 1440, 900, 2],
  ['window.html', '../img/window.png', 1440, 780, 2],
  ['group-sheet.html', '../img/group-sheet.png', 1440, 900, 2],
];
const browser = await chromium.launch({ channel: 'chrome' });
for (const [src, out, w, h, scale] of jobs) {
  const page = await browser.newPage({ viewport: { width: w, height: h }, deviceScaleFactor: scale });
  await page.goto('file://' + path.join(here, src));
  await page.waitForTimeout(300);
  await (await page.$('#frame')).screenshot({ path: path.join(here, out) });
  await page.close();
  console.log(out);
}
await browser.close();
