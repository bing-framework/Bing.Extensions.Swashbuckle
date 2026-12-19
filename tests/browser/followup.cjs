'use strict';
const { chromium } = require('playwright');
const { spawn } = require('node:child_process');
const { once } = require('node:events');
const { pathToFileURL } = require('node:url');
const net = require('node:net');
const path = require('node:path');
const fs = require('node:fs');
const assert = require('node:assert/strict');
const root = path.resolve(__dirname, '../..');
const framework = process.env.TEST_FRAMEWORK || 'net10.0';
assert.ok(['net6.0', 'net10.0'].includes(framework), 'Unsupported TEST_FRAMEWORK');
const out = path.resolve(root, process.env.FOLLOWUP_OUTPUT || 'artifacts/fluentvalidation/followup-browser');
fs.mkdirSync(out, { recursive: true });

(async () => {
  const listener = net.createServer().listen(0, '127.0.0.1');
  await once(listener, 'listening');
  const origin = `http://127.0.0.1:${listener.address().port}`;
  const pathBase = process.env.TEST_PATH_BASE === undefined ? '/gateway' : process.env.TEST_PATH_BASE;
  const base = origin + pathBase;
  await new Promise(resolve => listener.close(resolve));
  const log = fs.openSync(path.join(out, 'server.log'), 'w');
  const server = spawn('dotnet', [path.join(root, `samples/Bing.Samples.FluentValidation/bin/Release/${framework}/Bing.Samples.FluentValidation.dll`),
    '--urls', origin, '--path-base', pathBase, '--registered-callbacks', 'true', '--scalar-script', path.join(root, 'eng/scalar/node_modules/@scalar/api-reference/dist/browser/standalone.js')],
    { cwd: root, windowsHide: true, stdio: ['ignore', log, log] });
  fs.closeSync(log);
  const stopped = once(server, 'exit');
  stopped.catch(() => {});
  let browser;
  const errors = [], external = [];
  try {
    const deadline = Date.now() + 30000;
    for (;;) {
      if (server.exitCode !== null) throw new Error('Sample exited early');
      try { if ((await fetch(base + '/docs/login.html', { signal: AbortSignal.timeout(1000) })).ok) break; } catch {}
      if (Date.now() > deadline) throw new Error('Startup timeout');
      await new Promise(resolve => setTimeout(resolve, 150));
    }
    browser = await chromium.launch({ channel: process.env.BROWSER_CHANNEL || undefined });
    const context = await browser.newContext({ viewport: { width: 1365, height: 900 } });
    const page = await context.newPage();
    page.on('pageerror', error => errors.push(error.message));
    page.on('request', request => { if (/^https?:/.test(request.url()) && !request.url().startsWith(base + '/')) external.push(request.url()); });
    await page.goto(base + '/docs/resources/scalar/');
    assert.equal(page.url(), base + '/docs/login.html');
    await page.locator('[name="userName"]').fill('swagger');
    await page.locator('[name="password"]').fill('swagger-demo');
    await page.locator('button[type="submit"]').click();
    await page.waitForURL('**/docs/index.html');
    await page.waitForFunction(() => window.registeredCallbackReady === true);
    assert.equal(await page.locator('.opblock').count(), 6);
    const csp = await context.request.get(base + '/docs/index.html');
    assert.ok(!csp.headers()['content-security-policy'].includes('unsafe-eval'));
    const documentLoaded = page.waitForResponse(response => response.url() === base + '/swagger/v1/swagger.json' && response.status() === 200);
    await page.goto(base + '/docs/resources/scalar/');
    await documentLoaded;
    await page.getByText('FluentValidation 示例 API', { exact: true }).first().waitFor();
    await page.screenshot({ path: path.join(out, 'scalar-desktop.png'), fullPage: false });
    await page.getByText('/api/demo/create', { exact: true }).first().click();
    fs.writeFileSync(path.join(out, 'scalar-document-ui.txt'), await page.locator('body').innerText());
    await page.getByRole('button', { name: /^Test request/i }).first().click();
    fs.writeFileSync(path.join(out, 'scalar-request-ui.txt'), await page.locator('body').innerText());
    const [apiResponse] = await Promise.all([
      page.waitForResponse(response => response.url() === base + '/api/demo/create' && response.request().method() === 'POST'),
      page.getByRole('button', { name: /Send post request to/ }).click()
    ]);
    assert.equal(apiResponse.status(), 401, 'Document login must not grant business API authorization');
    await apiResponse.finished();
    assert.ok([null, 'Bearer'].includes(await apiResponse.request().headerValue('authorization')),
      'An empty Scalar bearer field must not carry a token');
    const token = page.getByPlaceholder('Token', { exact: true });
    await token.fill('demo-token');
    await token.press('Tab');
    const [authorized] = await Promise.all([
      page.waitForResponse(response => response.url() === base + '/api/demo/create' && response.request().method() === 'POST'),
      page.getByRole('button', { name: /Send post request to/ }).click()
    ]);
    assert.equal(authorized.status(), 200);
    await authorized.finished();
    assert.equal(await authorized.request().headerValue('authorization'), 'Bearer demo-token');
    const sent = authorized.request().postDataJSON();
    const received = await authorized.json();
    assert.equal(sent.name, '示例商品');
    assert.deepEqual(received, sent, 'Scalar must send the example and show the actual business response');
    await page.screenshot({ path: path.join(out, 'scalar-authorized.png') });
    await token.fill('');
    await token.press('Tab');
    const [cleared] = await Promise.all([
      page.waitForResponse(response => response.url() === base + '/api/demo/create' && response.request().method() === 'POST'),
      page.getByRole('button', { name: /Send post request to/ }).click()
    ]);
    assert.equal(cleared.status(), 401);
    assert.ok([null, 'Bearer'].includes(await cleared.request().headerValue('authorization')),
      'Clearing the Scalar field must remove the business token');
    assert.equal((await context.request.get(base + '/swagger/v1/swagger.json')).status(), 200,
      'Clearing business authorization must preserve the separate document session');
    fs.writeFileSync(path.join(out, 'scalar-api.json'), JSON.stringify({ pathBase, url: authorized.url(),
      statuses: [apiResponse.status(), authorized.status(), cleared.status()], bearerHeaderVerified: true, request: sent, response: received }, null, 2));
    assert.equal(await page.locator('script[src="scalar.js"]').count(), 1);
    assert.deepEqual(external, [], 'UI must use local assets');
    const offline = await browser.newContext({ offline: true, viewport: { width: 390, height: 844 } });
    const reader = await offline.newPage();
    const offlineRequests = [];
    reader.on('request', request => { if (/^https?:/.test(request.url())) offlineRequests.push(request.url()); });
    reader.on('pageerror', error => errors.push(error.message));
    await reader.goto(pathToFileURL(path.resolve(root, process.env.FOLLOWUP_OFFLINE || 'artifacts/fluentvalidation/openapi/openapi-v1.html')).href);
    await reader.locator('#search').fill('no-matching-operation');
    assert.equal(await reader.locator('article:visible').count(), 0);
    await reader.locator('#search').fill('/api/demo/upload');
    assert.equal(await reader.locator('article:visible').count(), 1);
    assert.equal(await reader.locator('#search-count').innerText(), '1 个接口');
    await reader.locator('#search').fill('');
    assert.equal(await reader.locator('article:visible').count(), 6);
    await reader.locator('#schema-search').fill('no-matching-model');
    assert.equal(await reader.locator('[data-schema]:visible').count(), 0);
    await reader.locator('#schema-search').fill('postalCode');
    assert.ok(await reader.locator('[data-schema]:visible').count() > 0);
    assert.equal(await reader.locator('article:visible').count(), 6, 'Model and operation searches are independent');
    const schemaVisibleBeforeOperationAnchor = await reader.locator('[data-schema]:visible').count();
    await reader.locator('#search').fill('/api/demo/upload');
    const visibleOperationId = await reader.locator('article:visible').first().getAttribute('id');
    const hiddenHref = await reader.evaluate(id =>
      Array.from(document.querySelectorAll('nav a[href^="#operation-"]')).map(link => link.getAttribute('href'))
        .find(href => href.slice(1) !== id), visibleOperationId);
    assert.ok(hiddenHref, 'Operation directory must contain another anchor');
    const hiddenOperationId = hiddenHref.slice(1);
    assert.equal(await reader.locator('#' + hiddenOperationId).isVisible(), false, 'Searched-out operation must be hidden');
    await reader.locator(`nav a[href="${hiddenHref}"]`).click();
    assert.equal(await reader.locator('#search').inputValue(), '');
    assert.equal(await reader.locator('#search-count').innerText(), '6 个接口');
    assert.equal(await reader.locator('#' + hiddenOperationId).isVisible(), true, 'Directory anchor must reveal the operation');
    assert.equal(await reader.evaluate(() => location.hash), '#' + hiddenOperationId);
    const anchored = await reader.evaluate(id => ({ top: document.getElementById(id).getBoundingClientRect().top,
      viewport: innerHeight, scroll: scrollY }), hiddenOperationId);
    assert.ok(anchored.scroll > 0, 'Native anchor must scroll to the operation');
    assert.ok(anchored.top >= -2 && anchored.top < anchored.viewport,
      `Native anchor must position the operation in view (top: ${anchored.top})`);
    assert.equal(await reader.locator('#schema-search').inputValue(), 'postalCode');
    assert.equal(await reader.locator('[data-schema]:visible').count(), schemaVisibleBeforeOperationAnchor,
      'Operation anchor must not change model filtering');
    await reader.locator('#search').fill('/api/demo');
    const filteredOperationCount = await reader.locator('article:visible').count();
    assert.ok(filteredOperationCount > 0 && filteredOperationCount < 6);
    const visibleHref = await reader.evaluate(() =>
      Array.from(document.querySelectorAll('nav a[href^="#operation-"]')).map(link => link.getAttribute('href'))
        .find(href => !document.getElementById(href.slice(1)).hidden));
    await reader.locator(`nav a[href="${visibleHref}"]`).click();
    assert.equal(await reader.locator('#search').inputValue(), '/api/demo', 'Visible target must keep the current filter');
    assert.equal(await reader.locator('#search-count').innerText(), `${filteredOperationCount} 个接口`);
    await reader.locator('#search').fill('');
    assert.equal(await reader.locator('article:visible').count(), 6);
    const modelLink = reader.locator('article a[href^="#schema-"]').first();
    const modelId = decodeURIComponent((await modelLink.getAttribute('href')).slice(1));
    await modelLink.click();
    assert.equal(await reader.locator('#schema-search').inputValue(), '');
    assert.equal(await reader.evaluate(id => document.getElementById(id).open, modelId), true);
    assert.ok(await reader.locator('[data-schema] table').count() > 0);
    await reader.screenshot({ path: path.join(out, 'offline-mobile.png') });
    const overflow = await reader.evaluate(() => Array.from(document.querySelectorAll('*')).filter(item => item.getBoundingClientRect().right > innerWidth).slice(0, 12).map(item => ({ tag: item.tagName, width: item.getBoundingClientRect().width, text: item.textContent.slice(0, 80) })));
    fs.writeFileSync(path.join(out, 'overflow.json'), JSON.stringify(overflow, null, 2));
    assert.equal(await reader.evaluate(() => document.documentElement.scrollWidth > innerWidth), false);
    assert.deepEqual(offlineRequests, []);
    await page.goto(base + '/docs/resources/scalar/');
    await page.getByRole('link', { name: '退出文档', exact: true }).click();
    await page.getByRole('button', { name: '确认退出', exact: true }).click();
    await page.waitForURL('**/docs/login.html');
    assert.equal((await context.request.get(base + '/swagger/v1/swagger.json')).status(), 401);
    assert.equal((await context.request.get(base + '/docs/resources/scalar/scalar.js', { maxRedirects: 0 })).status(), 302);
    assert.deepEqual(errors, []);
    fs.writeFileSync(path.join(out, 'result.json'), JSON.stringify({ status: 'PASS', scalar: true, scalarApiStatuses: [401, 200, 401], pathBase,
      registeredCallbacksWithoutUnsafeEval: true, offlineSearch: true, offlineModelSearchAndLinks: true,
      offlineOperationAnchors: true, errors, external, offlineRequests }, null, 2));
    console.log('FOLLOWUP_BROWSER_PASS');
  } finally {
    if (browser) await browser.close();
    if (server.exitCode === null) server.kill();
    await stopped;
  }
})().catch(error => { console.error(error); process.exitCode = 1; });
