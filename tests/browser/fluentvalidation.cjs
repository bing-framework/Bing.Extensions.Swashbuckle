const { chromium } = require('playwright');
const { spawn } = require('node:child_process');
const { once } = require('node:events');
const net = require('node:net');
const path = require('node:path');
const fs = require('node:fs');
const assert = require('node:assert/strict');

const root = path.resolve(__dirname, '../..');
const framework = process.argv[2] || 'net10.0';
assert.ok(['net6.0', 'net10.0'].includes(framework));
const out = path.join(root, 'artifacts/fluentvalidation/browser', framework);
fs.mkdirSync(out, { recursive: true });

(async () => {
  const listener = net.createServer().listen(0, '127.0.0.1');
  await once(listener, 'listening');
  const base = `http://127.0.0.1:${listener.address().port}`;
  await new Promise(resolve => listener.close(resolve));
  const log = fs.openSync(path.join(out, 'server.log'), 'w');
  const server = spawn('dotnet', [path.join(root, `samples/Bing.Samples.FluentValidation/bin/Release/${framework}/Bing.Samples.FluentValidation.dll`), '--urls', base], {
    cwd: root, windowsHide: true, stdio: ['ignore', log, log]
  });
  fs.closeSync(log);
  const stopped = once(server, 'exit');
  stopped.catch(() => {});
  let browser;
  let page;
  const errors = [];
  const expectedFailures = [];
  try {
    const deadline = Date.now() + 30_000;
    for (;;) {
      if (server.exitCode !== null) throw new Error(`Sample exited: ${server.exitCode}`);
      try { if ((await fetch(base + '/docs/login.html')).ok) break; } catch { }
      if (Date.now() > deadline) throw new Error('Sample startup timed out');
      await new Promise(resolve => setTimeout(resolve, 150));
    }
    browser = await chromium.launch({ channel: process.env.BROWSER_CHANNEL || undefined });
    const context = await browser.newContext({ viewport: { width: 1365, height: 900 } });
    page = await context.newPage();
    page.on('pageerror', error => errors.push(error.message));
    page.on('console', message => {
      if (!['error', 'warning'].includes(message.type())) return;
      if (message.text().includes('400 (Bad Request)') && message.location().url.startsWith(base + '/api/'))
        expectedFailures.push(message.text());
      else errors.push(message.text());
    });
    await page.goto(base + '/docs/index.html');
    assert.equal(page.url(), base + '/docs/login.html');
    await page.locator('[name="userName"]').fill('swagger');
    await page.locator('[name="password"]').fill('swagger-demo');
    await page.locator('button[type="submit"]').click();
    await page.waitForURL('**/docs/index.html');
    await page.locator('.opblock').first().waitFor();
    assert.equal(await page.title(), 'FluentValidation Swagger 示例');
    assert.equal(await page.locator('.opblock').count(), 6);
    assert.equal((await context.request.post(base + '/api/minimal/create', { data: {} })).status(), 401);
    await page.locator('.auth-wrapper button.authorize').click();
    await page.locator('#auth-bearer-value').fill('demo-token');
    await page.locator('.auth-container button.authorize').click();
    await page.locator('.dialog-ux button.btn-done').click();
    const operation = route => page.locator('.opblock').filter({ has: page.locator(`.opblock-summary-path[data-path="${route}"]`) });
    const execute = async (block, route, expected) => {
      const pending = page.waitForResponse(response => response.url() === base + route && response.request().method() !== 'OPTIONS');
      await block.locator('button.execute').click();
      const response = await pending;
      assert.equal(response.status(), expected, await response.text());
      return response.json();
    };
    for (const kind of ['demo', 'minimal']) {
      const route = `/api/${kind}/create`;
      const block = operation(route);
      await block.locator('.opblock-summary').click();
      const examples = block.locator('.opblock-section-request-body .examples-select select');
      await examples.selectOption('maximum-enum');
      await examples.selectOption('default');
      await block.locator('.try-out__btn').click();
      const valid = await execute(block, route, 200);
      assert.equal(valid.name, '示例商品');
      // 两个空格满足 minLength=2，但真实 NotEmpty 仍必须拒绝空白。
      await block.locator('textarea.body-param__text').fill(JSON.stringify({ name: '  ', quantity: 1, price: 1, state: 1 }));
      const invalid = await execute(block, route, 400);
      assert.ok(invalid.errors.Name?.length);
      await page.screenshot({ path: path.join(out, `${kind}-validation.png`) });
      await block.locator('.opblock-summary').click();
      const updateRoute = `/api/${kind}/update`;
      const update = operation(updateRoute);
      await update.locator('.opblock-summary').click();
      await update.locator('.try-out__btn').click();
      await update.locator('textarea.body-param__text').fill(JSON.stringify({ name: 'updated', quantity: 0, price: 0, state: 0 }));
      assert.equal((await execute(update, updateRoute, 200)).quantity, 0);
      await update.locator('.opblock-summary').click();
      const uploadRoute = `/api/${kind}/upload`;
      const upload = operation(uploadRoute);
      await upload.locator('.opblock-summary').click();
      await upload.locator('.try-out__btn').click();
      await upload.locator('input[type="file"]').setInputFiles({ name: 'sample.txt', mimeType: 'text/plain', buffer: Buffer.from('F07') });
      const uploaded = await execute(upload, uploadRoute, 200);
      assert.equal(uploaded.length, 3);
      const invalidUpload = await context.request.post(base + uploadRoute, {
        headers: { Authorization: 'Bearer demo-token' }, multipart: { note: 'x'.repeat(101) }
      });
      assert.equal(invalidUpload.status(), 400);
      assert.ok((await invalidUpload.json()).errors.Note?.length);
      await page.screenshot({ path: path.join(out, `${kind}-upload.png`) });
      await upload.locator('.opblock-summary').click();
    }
    await page.reload();
    await page.waitForFunction(() => window.ui?.getSystem().authSelectors.authorized().get('Bearer')?.get('value') === 'demo-token');
    await page.setViewportSize({ width: 390, height: 844 });
    await page.screenshot({ path: path.join(out, 'mobile.png') });
    await page.locator('button.swagger-logout').click();
    await page.waitForURL('**/docs/login.html');
    assert.deepEqual(errors, []);
    const result = { status: 'PASS', framework, base, browser: 'Playwright Chromium (Browser plugin not available)', controller: true, minimal: true, namedRuleSet: true, validationProblem: true, upload: true, examples: true, loginLogout: true, tokenRestore: true, consoleErrors: errors, expectedValidationFailures: expectedFailures.length, viewports: ['1365x900', '390x844'] };
    fs.writeFileSync(path.join(out, 'result.json'), JSON.stringify(result, null, 2));
    console.log(JSON.stringify(result));
  } catch (error) {
    fs.writeFileSync(path.join(out, 'failure.json'), JSON.stringify({ error: String(error), consoleErrors: errors }, null, 2));
    if (page) {
      await page.screenshot({ path: path.join(out, 'failure.png') }).catch(() => {});
      fs.writeFileSync(path.join(out, 'failure.html'), await page.content());
    }
    throw error;
  } finally {
    if (browser) await browser.close();
    if (server.exitCode === null) server.kill();
    await stopped;
  }
})().catch(error => { console.error(error); process.exitCode = 1; });
