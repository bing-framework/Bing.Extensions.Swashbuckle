const fs = require('node:fs');
const path = require('node:path');
const assert = require('node:assert/strict');
const crypto = require('node:crypto');
const playwright = require('playwright');

async function main() {
  const [base, framework, directory, requestedEngine = 'chromium'] = process.argv.slice(2);
  const engines = { chromium: playwright.chromium, firefox: playwright.firefox, webkit: playwright.webkit };
  assert.ok(Object.prototype.hasOwnProperty.call(engines, requestedEngine), 'Browser engine must be chromium, firefox or webkit: ' + requestedEngine);
  const engine = engines[requestedEngine];
  const origin = new URL(base);
  assert.equal(origin.hostname, '127.0.0.1');
  assert.equal(origin.protocol, 'http:');
  assert.equal(origin.pathname, '/');
  assert.ok(['net6.0', 'net10.0'].includes(framework));
  const root = path.resolve(__dirname, '../..');
  const output = fs.realpathSync(directory);
  const relative = path.relative(fs.realpathSync(path.join(root, 'artifacts')), output);
  assert.ok(relative && !relative.startsWith('..') && !path.isAbsolute(relative), 'Evidence must be under artifacts');
  const reportPath = path.join(output, requestedEngine === 'chromium'
    ? `browser-${framework}.json`
    : `browser-${framework}-${requestedEngine}.json`);
  assert.ok(!fs.existsSync(reportPath), 'Existing evidence cannot be overwritten');
  const sha = file => crypto.createHash('sha256').update(fs.readFileSync(file)).digest('hex');
  const files = new Map([
    ['/__sdk/consumer/Program.js', path.join(output, 'browser-compiled/browser/Program.js')],
    ['/__sdk/generated/Client.js', path.join(output, 'browser-compiled/generated/Client.js')],
    ['/__sdk/runtime/numberWire.js', path.join(output, 'browser-compiled/runtime/numberWire.js')]
  ]);
  const report = { status: 'RUNNING', framework, engine: requestedEngine, base: origin.origin, external: [], errors: [], network: [], sources: Object.fromEntries([...files].map(([url, file]) => [url, { path: path.relative(root, file).replaceAll('\\', '/'), sha256: sha(file) }])) };
  let browser;
  try {
    browser = await engine.launch();
    report.browser = browser.version();
    report.playwright = require('playwright/package.json').version;
    assert.equal(report.playwright, '1.62.1');
    const context = await browser.newContext({ serviceWorkers: 'block' });
    await context.route('**/*', async route => {
      const url = new URL(route.request().url());
      if (url.origin !== origin.origin) { report.external.push(url.href); return route.abort(); }
      if (url.pathname === '/__sdk/') return route.fulfill({ contentType: 'text/html', body: '<!doctype html><html><head><meta charset="utf-8"><link rel="icon" href="data:,"></head><body>SDK browser verification</body></html>' });
      const file = files.get(url.pathname);
      if (file) return route.fulfill({ contentType: 'text/javascript', body: fs.readFileSync(file) });
      // API and stats are not fulfilled or mocked: they reach the real Kestrel fixture.
      return route.continue();
    });
    const page = await context.newPage();
    page.on('pageerror', error => report.errors.push(error.message));
    page.on('response', response => { if (new URL(response.url()).pathname.startsWith('/v1/')) report.network.push({ url: response.url(), status: response.status() }); });
    await page.goto(origin.origin + '/__sdk/');
    const plan = JSON.parse(fs.readFileSync(path.join(output, 'number-plan.json'), 'utf8'));
    const work = page.evaluate(async plan => {
      const module = await import('/__sdk/consumer/Program.js');
      return module.run(plan);
    }, plan);
    let timer;
    try { Object.assign(report, await Promise.race([work, new Promise((_, reject) => { timer = setTimeout(() => reject(new Error('Browser SDK timeout after 60s')), 60000); })])); }
    finally { clearTimeout(timer); }
    assert.deepEqual(report.errors, []); assert.deepEqual(report.external, []);
    assert.ok(report.network.length >= 15 && report.network.some(x => x.status === 400), 'Missing real HTTP coverage');
    assert.equal(report.status, 'PASS');
  } catch (error) { report.status = 'FAIL'; report.failure = String(error.stack ?? error); process.exitCode = 1; }
  finally {
    if (browser) await browser.close();
    fs.writeFileSync(reportPath, JSON.stringify(report, null, 2) + '\n', { flag: 'wx' });
  }
  console.log(`SDK_NUMBER_BROWSER_${report.status} ${framework} ${report.passed ?? 0}`);
  if (report.failure) console.error(report.failure);
}
main().catch(error => { console.error(error); process.exitCode = 1; });
