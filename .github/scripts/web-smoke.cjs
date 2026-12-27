// Opens the published web version in Chrome, plays a turn, reloads the page and checks the game was kept.
// Usage: node web-smoke.cjs <wwwroot folder>
const http = require('http');
const fs = require('fs');
const path = require('path');
const { chromium } = require('playwright-core');

const root = path.resolve(process.argv[2]);
const types = { '.html': 'text/html', '.js': 'text/javascript', '.css': 'text/css', '.wasm': 'application/wasm', '.png': 'image/png' };
const server = http.createServer((request, response) => {
  const file = path.join(root, new URL(request.url, 'http://localhost').pathname.replace(/\/$/, '/index.html'));
  if (!file.startsWith(root) || !fs.existsSync(file)) { response.writeHead(404).end(); return; }
  response.writeHead(200, { 'Content-Type': types[path.extname(file)] ?? 'application/octet-stream' });
  fs.createReadStream(file).pipe(response);
});

async function reply(page, before) {
  const spoken = page.locator('#spoken');
  for (let i = 0; i < 600; i++) {
    const text = await spoken.textContent();
    if (text && text !== before) return text;
    await page.waitForTimeout(100);
  }
  throw new Error('The game said nothing for a minute.');
}

(async () => {
  await new Promise((ready) => server.listen(0, '127.0.0.1', ready));
  const browser = await chromium.launch(process.env.CHROME ? { executablePath: process.env.CHROME } : { channel: 'chrome' });
  const page = await browser.newPage({ viewport: { width: 412, height: 860 } });
  const errors = [];
  page.on('pageerror', (error) => errors.push(String(error)));
  await page.goto(`http://127.0.0.1:${server.address().port}/`);

  const opening = await reply(page, '');
  await page.waitForTimeout(2000); // The splash stays a moment.
  await page.mouse.click(120, 830);
  await page.keyboard.type('wait');
  await page.keyboard.press('Enter');
  console.log('A turn:', (await reply(page, opening)).slice(0, 80));

  await page.waitForTimeout(3000); // The game is kept a moment after each turn.
  await page.reload();
  const resumed = await reply(page, '');
  if (!resumed.includes('You pick up where you left off.')) throw new Error(`The reload started afresh: ${resumed.slice(0, 200)}`);
  if (errors.length) throw new Error(errors.join('\n'));
  console.log('The web version plays, and keeps the game across a reload.');
  await browser.close();
  server.close();
})().catch((error) => { console.error(`::error::${error.message}`); process.exit(1); });
