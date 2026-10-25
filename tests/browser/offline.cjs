'use strict';
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const os = require('node:os');
const { pathToFileURL } = require('node:url');
const { chromium } = require('playwright');

(async () => {
  const input = path.resolve(process.argv[2] || 'artifacts/batch-b/openapi');
  const output = path.resolve(process.argv[3] || path.join(os.tmpdir(), 'bing-swashbuckle-offline-qa'));
  fs.mkdirSync(output, { recursive: true });
  const files = fs.readdirSync(input).filter(name => name.endsWith('.html')).sort();
  assert.equal(files.length, 6, 'All sample groups and versions must be exported');
  const browser = await chromium.launch({ headless: true, ...(process.env.BROWSER_CHANNEL ? { channel: process.env.BROWSER_CHANNEL } : {}) });
  const checks = [];
  try {
    const context = await browser.newContext({ offline: true, viewport: { width: 1365, height: 900 } });
    const page = await context.newPage();
    const errors = [];
    const requests = [];
    page.on('pageerror', error => errors.push(error.message));
    page.on('console', message => { if (['error', 'warning'].includes(message.type())) errors.push(message.text()); });
    page.on('request', request => { if (/^https?:/.test(request.url())) requests.push(request.url()); });
    for (const file of files) {
      const url = pathToFileURL(path.join(input, file)).href;
      await page.goto(url);
      assert.equal(page.url(), url);
      assert.ok((await page.title()).trim());
      assert.ok((await page.locator('main').innerText()).includes('离线只读文档'));
      await page.locator('nav a[href="#complete-document"]').click();
      const details = page.locator('#complete-document details');
      assert.equal(await details.getAttribute('open'), null);
      await details.locator('summary').click();
      assert.notEqual(await details.getAttribute('open'), null);
      assert.ok((await details.locator('pre').innerText()).includes('"openapi"'));
      const operationCount = await page.locator('article').count();
      if (file.startsWith('openapi-Minimal')) assert.ok(operationCount > 0);
      checks.push({ file, title: await page.title(), operationCount, expandedDocument: true });
    }
    await page.goto(pathToFileURL(path.join(input, 'openapi-Minimalv1.html')).href);
    await page.screenshot({ path: path.join(output, 'offline-desktop.png') });
    await page.setViewportSize({ width: 390, height: 844 });
    await page.screenshot({ path: path.join(output, 'offline-mobile.png') });
    assert.equal(await page.evaluate(() => document.documentElement.scrollWidth > window.innerWidth), false, 'Mobile content must not overflow horizontally');
    assert.deepEqual(requests, [], 'Offline HTML must not request network resources');
    assert.deepEqual(errors, [], 'Console must be clean');
    fs.writeFileSync(path.join(output, 'result.json'), JSON.stringify({ checks, errors, requests, offline: true,
      viewports: ['1365x900', '390x844'], browser: process.env.BROWSER_CHANNEL || 'chromium' }, null, 2));
    console.log(`OFFLINE_BROWSER_PASS ${checks.length} documents; ${output}`);
  } finally { await browser.close(); }
})().catch(error => { console.error(error); process.exitCode = 1; });
