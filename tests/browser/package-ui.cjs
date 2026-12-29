'use strict';
const { chromium } = require('playwright');
const { spawn, execFileSync } = require('node:child_process');
const { createInterface } = require('node:readline');
const assert = require('node:assert/strict');

async function verify(browser, ui) {
  const host = spawn('dotnet', [process.argv[2], '--ui', ui], { windowsHide: true, stdio: ['ignore', 'pipe', 'inherit'] });
  const context = await browser.newContext();
  const page = await context.newPage();
  const errors = [];
  page.on('pageerror', error => errors.push(error.message));
  page.on('console', message => {
    if (message.type() === 'error' && message.text().includes('Content Security Policy')) errors.push(message.text());
  });
  try {
    let origin;
    for await (const line of createInterface({ input: host.stdout })) {
      if (line.startsWith('UI_HOST=')) { origin = line.slice(8); break; }
    }
    assert.ok(origin, 'Package consumer must start the real ' + ui + ' host');
    const base = origin + (ui === 'combined-nonce' ? '/tenant' : '/tenant/docs');
    const url = ui.startsWith('combined') ? base + '/index.html' : base + '/resources/' + ui + '/';
    await page.goto(url);
    await page.locator('[name=userName]').fill('test');
    await page.locator('[name=password]').fill('test');
    await page.locator('button[type=submit]').click();
    await page.waitForURL('**/index.html');
    // Scalar 可能在展开分组菜单前就预取库存文档。
    const inventory = ui === 'scalar'
      ? page.waitForResponse(r => r.url().endsWith('/tenant/openapi/v2.json')) : null;
    const entry = await page.goto(url);
    if (ui.startsWith('combined')) {
      const viewport = page.locator('meta[name="viewport"]');
      assert.equal(await viewport.count(), 1, 'Swagger UI must set exactly one mobile viewport');
      assert.match(await viewport.getAttribute('content'), /width=device-width/);
    }
    if (ui === 'combined-hash' || ui === 'combined-nonce') assert.ok(entry.headers()['content-security-policy']);
    if (ui === 'combined-assets') await assets(page, base);
    else if (ui.startsWith('combined')) await combined(page, base);
    else if (ui === 'knife4j') await knife(page);
    else await scalar(page, inventory);
    const document = origin + '/tenant/openapi/v1.json';
    assert.equal((await context.request.get(document)).status(), 200);
    await page.getByRole('link', { name: '退出文档' }).click();
    await page.getByRole('button', { name: '确认退出' }).click();
    await page.waitForURL('**/login.html');
    assert.equal((await context.request.get(document)).status(), 401);
    if (ui.startsWith('combined')) {
      for (const path of ['/index.html', '/resources/knife4j/index.html', '/resources/scalar/']) {
        const denied = await context.request.get(base + path, { maxRedirects: 0 });
        assert.equal(denied.status(), 302);
      }
    }
    if (ui === 'combined-assets') {
      const denied = await context.request.get(base + '/resources/catalog/billing', { maxRedirects: 0 });
      assert.equal(denied.status(), 302);
    }
    assert.deepEqual(errors, []);
    if (ui === 'combined') {
      // 复用已发布到隔离目录的宿主，视觉测试使用独立浏览器会话。
      execFileSync(process.execPath, [require.resolve('./ui-visual.cjs'), base], { stdio: 'inherit' });
      console.log('PACKAGE_VISUAL_PASS');
    }
    console.log('PACKAGE_UI_PASS ' + ui);
  } finally {
    host.kill();
    await context.close();
  }
}

async function assets(page, base) {
  const title = 'Billing API';
  await page.locator('.topbar select option:checked').filter({ hasText: title }).waitFor({ state: 'attached' });
  assert.equal(await page.locator('.topbar select option').count(), 3);
  await page.getByText('List invoices', { exact: true }).first().waitFor();
  await page.goto(base + '/resources/knife4j/index.html');
  await page.getByText('/tenant/docs/resources/catalog/billing', { exact: true }).first().waitFor();
  await page.goto(base + '/resources/scalar/');
  await page.getByText('List invoices', { exact: true }).first().waitFor();
  assert.equal(await page.getByRole('button', { name: /^Test request/i }).count(), 0);
  assert.equal(await page.getByRole('button', { name: /Open Search/i }).count(), 0);
  assert.equal(await page.title(), 'Demo Portal');
  const init = await page.locator('script:not([src])').allTextContents();
  assert.ok(init.some(script => script.includes('"theme":"purple"')));
  assert.ok(init.every(script => !script.includes('/spec"')));
  await page.locator('.document-selector').getByText(title, { exact: true }).first().click();
  await page.getByText('Order API', { exact: true }).first().click();
  await page.getByText('List orders', { exact: true }).first().waitFor();
  await page.getByRole('link', { name: 'Swagger UI', exact: true }).click();
  await page.locator('.topbar select option:checked').filter({ hasText: 'Order API' }).waitFor({ state: 'attached' });
  await page.getByRole('link', { name: 'Scalar', exact: true }).click();
  await page.getByText('List orders', { exact: true }).first().waitFor();
}

async function combined(page, base) {
  const selector = page.locator('.topbar select');
  await selector.selectOption({ label: 'Inventory API' });
  const switchTo = async (name, path, selected) => {
    await page.getByRole('link', { name, exact: true }).first().click();
    await page.waitForURL(url => url.pathname === new URL(base + path).pathname);
    await selected.getByText('Inventory API', { exact: true }).first().waitFor({ state: 'attached' });
    if (name === 'Knife4j') await page.getByText('/tenant/openapi/v2.json', { exact: true }).first().waitFor();
    else await page.getByText('Save inventory', { exact: true }).first().waitFor();
  };
  const scalar = () => switchTo('Scalar', '/resources/scalar/', page.locator('.document-selector'));
  const knife = () => switchTo('Knife4j', '/resources/knife4j/index.html', page.locator('.knife4j-logo-data'));
  const swagger = async (group = 'Inventory API') => {
    await page.getByRole('link', { name: 'Swagger UI', exact: true }).first().click();
    await page.waitForURL(url => url.pathname === new URL(base + '/index.html').pathname);
    await page.locator('.topbar select option:checked').filter({ hasText: group }).waitFor({ state: 'attached' });
  };
  await scalar();
  await swagger();
  await knife();
  await scalar();
  await knife();
  await swagger();
  await scalar();
  await page.locator('.document-selector').getByText('Inventory API', { exact: true }).first().click();
  await page.getByText('Order API', { exact: true }).first().click();
  await page.getByText('List orders', { exact: true }).first().waitFor();
  await swagger('Order API');
  await page.getByRole('link', { name: 'Scalar', exact: true }).click();
  await page.getByText('List orders', { exact: true }).first().waitFor();
}

async function knife(page) {
  await page.getByText('Orders', { exact: true }).first().click();
  await page.getByText('List orders', { exact: true }).first().click();
  await page.locator('.ant-tabs-tab').filter({ hasText: '调试' }).first().click();
  const send = async status => {
    const response = page.waitForResponse(r => r.url().endsWith('/tenant/api/orders'));
    await page.locator('button.knife4j-api-send').first().click();
    const result = await response;
    assert.equal(result.status(), status);
    assert.equal(result.request().headers().authorization, status === 200 ? 'Bearer ui-test' : undefined);
  };
  await page.getByText('请求头部', { exact: true }).first().click();
  const header = page.locator('tr').filter({ has: page.locator('input[value="Authorization"]') });
  const enabled = header.getByRole('checkbox');
  const value = header.getByPlaceholder('请求头内容');
  // Knife4j 不会发送勾选但留空的必填头，未授权场景需取消勾选。
  await enabled.uncheck();
  await send(401);
  await enabled.check();
  await value.fill('Bearer ui-test');
  await send(200);
  await value.fill('');
  await enabled.uncheck();
  await send(401);
}

async function scalar(page, inventory) {
  await page.getByText('Order API', { exact: true }).first().click();
  await page.getByText('Inventory API', { exact: true }).first().click();
  const spec = await (await inventory).json();
  assert.equal(spec.openapi, '3.1.0');
  const content = spec.paths['/api/inventory'].post.requestBody.content['application/json'];
  await page.getByText('Save inventory', { exact: true }).first().click();
  assert.equal(spec.components.schemas.InventoryWrite.properties.source.oneOf.length, 2);
  assert.equal(spec.components.schemas.InventoryWrite.properties.note.anyOf.length, 2);
  await page.getByText(/array of array of InventoryItem/).first().waitFor();
  await page.getByText(/string \| null/).first().waitFor();
  await page.getByRole('button', { name: /^Test request.*post/is }).first().click();
  const response = page.waitForResponse(r => r.url().endsWith('/tenant/api/inventory') && r.request().method() === 'POST');
  await page.locator('[data-addressbar-action="send"]:visible').first().click();
  const result = await response;
  assert.equal(result.status(), 200);
  const body = result.request().postDataJSON();
  assert.deepEqual(body, content.example);
  assert.equal(body.source.supplierId, 'S1');
  assert.equal(body.label, null);
  assert.equal(body.batches[0][0].sku, 'sample-row');
  assert.deepEqual(await result.json(), body);
}

(async () => {
  const browser = await chromium.launch({ channel: process.env.BROWSER_CHANNEL || undefined });
  try {
    for (const ui of ['combined-assets', 'combined', 'combined-hash', 'combined-nonce', 'knife4j', 'scalar']) await verify(browser, ui);
  } finally { await browser.close(); }
})().catch(error => { console.error(error); process.exitCode = 1; });
