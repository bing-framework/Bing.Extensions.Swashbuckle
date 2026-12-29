'use strict';
const { chromium } = require('playwright');
const path = require('node:path');
const fs = require('node:fs');
const assert = require('node:assert/strict');
const verifyAuthorizationHelp = require('./authorization-help.cjs');

const rawBase = process.argv[2];
const rawOut = process.argv[3];
const mode = process.argv[4] || 'Off';
assert.ok(rawBase, 'Usage: node scalar-compat.cjs <base-url> <evidence-dir> [Off|Nonce|Hash]');
assert.ok(rawOut, 'Usage: node scalar-compat.cjs <base-url> <evidence-dir> [Off|Nonce|Hash]');
assert.ok(['Off', 'Nonce', 'Hash'].includes(mode), 'Mode must be Off, Nonce or Hash');
const cspEnabled = mode !== 'Off';
const base = rawBase.replace(/\/+$/, '');
const baseUrl = new URL(base);
const origin = baseUrl.origin;
const tenantPath = baseUrl.pathname.replace(/\/docs$/, '');
const out = path.resolve(rawOut);
fs.mkdirSync(out, { recursive: true });

const scalarUrl = base + '/resources/scalar/';
const loginUrl = base + '/login.html';
const indexUrl = base + '/index.html';
const openApiUrl = origin + tenantPath + '/openapi/v1.json';
const apiOrdersUrl = origin + tenantPath + '/api/orders';

async function assertHostNavInViewport(nav, label) {
  await nav.waitFor({ state: 'visible' });
  const state = await nav.evaluate(el => {
    const rect = el.getBoundingClientRect();
    const entries = Array.from(el.querySelectorAll(':scope > a, :scope > button')).map(entry => {
      const entryRect = entry.getBoundingClientRect();
      const x = (entryRect.left + entryRect.right) / 2;
      const y = (entryRect.top + entryRect.bottom) / 2;
      const hit = document.elementFromPoint(x, y);
      return {
        text: entry.textContent.trim(),
        left: entryRect.left, top: entryRect.top, right: entryRect.right, bottom: entryRect.bottom,
        width: entryRect.width, height: entryRect.height,
        clickable: !!hit && (hit === entry || entry.contains(hit)),
        hit: hit ? `${hit.tagName.toLowerCase()}${hit.id ? '#' + hit.id : ''}.${hit.className}` : null
      };
    });
    const mobileHeader = Array.from(document.querySelectorAll('.t-doc__header'))
      .find(header => {
        const headerRect = header.getBoundingClientRect();
        return headerRect.width > 0 && headerRect.height > 0 &&
          getComputedStyle(header).display !== 'none';
      });
    let mobileMenu = null;
    if (mobileHeader) {
      const headerRect = mobileHeader.getBoundingClientRect();
      const toggle = mobileHeader.querySelector('header button');
      const toggleRect = toggle?.getBoundingClientRect();
      const x = toggleRect ? (toggleRect.left + toggleRect.right) / 2 : 0;
      const y = toggleRect ? (toggleRect.top + toggleRect.bottom) / 2 : 0;
      const hit = toggleRect ? document.elementFromPoint(x, y) : null;
      mobileMenu = {
        headerTop: headerRect.top,
        headerBottom: headerRect.bottom,
        toggle: toggleRect && {
          left: toggleRect.left, top: toggleRect.top, right: toggleRect.right, bottom: toggleRect.bottom,
          width: toggleRect.width, height: toggleRect.height,
          clickable: !!hit && (hit === toggle || toggle.contains(hit)),
          hit: hit ? `${hit.tagName.toLowerCase()}${hit.id ? '#' + hit.id : ''}.${hit.className}` : null
        }
      };
    }
    return {
      left: rect.left, top: rect.top, right: rect.right, bottom: rect.bottom,
      width: rect.width, height: rect.height,
      viewportWidth: window.innerWidth, viewportHeight: window.innerHeight,
      scrollY: window.scrollY,
      entries, mobileMenu
    };
  });
  assert.ok(state.width > 0 && state.height > 0, `${label} must be visible (${JSON.stringify(state)})`);
  assert.ok(state.left >= -0.5 && state.top >= -0.5 &&
    state.right <= state.viewportWidth + 0.5 && state.bottom <= state.viewportHeight + 0.5,
    `${label} must be fully inside the viewport (${JSON.stringify(state)})`);
  assert.equal(state.entries.length, 3,
    `${label} must expose Swagger UI, authorization help and logout entries (${JSON.stringify(state.entries)})`);
  for (const entry of state.entries) {
    assert.ok(entry.width > 0 && entry.height > 0,
      `${label} entry "${entry.text}" must be visible (${JSON.stringify(entry)})`);
    assert.ok(entry.clickable,
      `${label} entry "${entry.text}" center must be clickable (${JSON.stringify(entry)})`);
  }
  if (state.mobileMenu) {
    assert.ok(state.mobileMenu.headerTop >= state.bottom - 0.5,
      `${label} Scalar mobile menu must sit below the host nav (${JSON.stringify(state.mobileMenu)})`);
    assert.ok(state.mobileMenu.toggle && state.mobileMenu.toggle.width > 0 && state.mobileMenu.toggle.height > 0,
      `${label} Scalar mobile menu toggle must be visible (${JSON.stringify(state.mobileMenu)})`);
    assert.ok(state.mobileMenu.toggle.clickable,
      `${label} Scalar mobile menu toggle must not be covered (${JSON.stringify(state.mobileMenu)})`);
  }
}

async function assertNoHorizontalOverflow(page, label) {
  const metrics = await page.evaluate(() => ({
    viewportWidth: window.innerWidth,
    documentWidth: document.documentElement.scrollWidth,
    bodyWidth: document.body ? document.body.scrollWidth : 0
  }));
  assert.ok(metrics.documentWidth <= metrics.viewportWidth + 1 && metrics.bodyWidth <= metrics.viewportWidth + 1,
    `${label} must not overflow horizontally (${JSON.stringify(metrics)})`);
}

async function checkTextEnd(locator, label, horizontal = false) {
  if (horizontal) {
    await locator.hover();
    await locator.page().mouse.wheel(500, 0);
    await locator.page().waitForTimeout(150);
  }
  const state = await locator.evaluate(el => {
    const range = document.createRange();
    const text = el.firstChild;
    range.setStart(text, text.length - 1);
    range.setEnd(text, text.length);
    const rect = range.getBoundingClientRect();
    const hit = document.elementFromPoint(rect.x + rect.width / 2, rect.y + rect.height / 2);
    return { text: el.textContent, reachable: el.contains(hit), right: rect.right };
  });
  assert.ok(state.reachable, `${label} end is clipped ${JSON.stringify(state)}`);
  return state;
}

(async () => {
  const browser = await chromium.launch({ channel: process.env.BROWSER_CHANNEL || undefined, headless: true });
  const desktopViewport = { width: 1440, height: 900 };
  const context = await browser.newContext({ viewport: desktopViewport });
  const violations = [];
  await context.exposeBinding('recordCspViolation', (_, event) => violations.push(event));
  await context.addInitScript(() => document.addEventListener('securitypolicyviolation', event => {
    window.recordCspViolation({ directive: event.effectiveDirective, blocked: event.blockedURI,
      source: event.sourceFile, disposition: event.disposition, url: location.href });
  }));
  const page = await context.newPage();
  const errors = [];
  const external = [];
  page.on('pageerror', error => errors.push(error.message));
  page.on('request', request => {
    const url = request.url();
    if (/^https?:/i.test(url) && new URL(url).origin !== origin) external.push(url);
  });

  try {
    await page.goto(scalarUrl);
    assert.equal(page.url(), loginUrl, 'Anonymous Scalar entry must redirect to login');
    await page.locator('[name="userName"]').fill('test');
    await page.locator('[name="password"]').fill('test');
    await Promise.all([
      page.waitForURL('**/index.html'),
      page.locator('button[type="submit"]').click()
    ]);

    if (mode === 'Nonce') {
      // 正常登录先独立验收，再模拟一次预设脚本中断，避免掩盖首次加载异常。
      await page.locator('#swagger-ui .swagger-ui').first().waitFor();
      const preset = base + '/swagger-ui-standalone-preset.js';
      await page.route(preset, route => route.abort('failed'), { times: 1 });
      await page.reload();
      await page.waitForFunction(() => !!window.ui, null, { timeout: 5000 });
      await page.locator('#swagger-ui .swagger-ui').first().waitFor();
      let attempts = 0;
      await page.route(preset, route => { attempts++; return route.abort('failed'); });
      await page.reload();
      await page.getByRole('alert').filter({ hasText: 'Swagger UI' }).waitFor({ timeout: 5000 });
      assert.equal(attempts, 2, 'A persistent failure must stop after one retry');
      await page.unroute(preset);
    }

    const documentLoaded = page.waitForResponse(response =>
      response.url() === openApiUrl && page.url() === scalarUrl);
    const scalarResponse = await page.goto(scalarUrl);
    const documentResponse = await documentLoaded;
    assert.equal(documentResponse.status(), 200, 'OpenAPI document must return HTTP 200: ' + openApiUrl);

    const operation = page.getByText('/api/orders', { exact: true }).first();
    await operation.waitFor({ state: 'visible' });

    const cspHeader = scalarResponse.headers()['content-security-policy'] || null;
    const scriptSrc = cspHeader ? (cspHeader.match(/(?:^|;)\s*script-src\s+([^;]*)/i) || [])[1] || '' : '';
    const pageScripts = await page.locator('script').evaluateAll(nodes => nodes.map(node => ({
      src: node.getAttribute('src'), nonce: node.nonce,
      inline: !node.getAttribute('src') && node.textContent.trim().length > 0
    })));
    const nonceMeta = await page.locator('meta[property="csp-nonce"]').count()
      ? await page.locator('meta[property="csp-nonce"]').getAttribute('content') : null;
    if (!cspEnabled) {
      assert.equal(cspHeader, null, 'Scalar page must not send Content-Security-Policy header when Off');
      assert.ok(pageScripts.some(script => script.inline), 'Off mode must keep the original inline Scalar initialization');
    } else {
      assert.ok(cspHeader, `Scalar page must send Content-Security-Policy header in ${mode} mode`);
      assert.ok(scriptSrc.includes("'self'"), `Scalar script-src must allow self (${cspHeader})`);
      assert.ok(!/'unsafe-(?:inline|eval)'/.test(scriptSrc), `Scalar script-src must stay strict (${cspHeader})`);
      assert.equal(pageScripts.filter(script => script.src === 'scalar.js').length, 1,
        'Scalar page must load scalar.js externally');
      assert.equal(pageScripts.filter(script => script.src === 'scalar-init.js').length, 1,
        'Scalar initialization script must be external under CSP');
      assert.equal(pageScripts.filter(script => script.inline).length, 0,
        'CSP Scalar page must not contain inline scripts');
      assert.equal(await page.locator('#app[data-scalar-config]').count(), 1,
        'CSP Scalar config must be carried as encoded data');
      if (mode === 'Nonce') {
        assert.ok(nonceMeta, 'Nonce mode Scalar page must expose the CSP nonce meta');
        assert.ok(scriptSrc.includes(`'nonce-${nonceMeta}'`), `Scalar CSP header must authorize nonce ${nonceMeta}`);
        assert.equal(pageScripts.filter(script => script.nonce === nonceMeta).length, 2,
          'Both Scalar scripts must carry the page nonce');
      } else {
        assert.equal(nonceMeta, null, 'Hash mode Scalar page must not expose a nonce meta');
        assert.ok(!cspHeader.includes("'nonce-"), 'Hash mode Scalar CSP header must not contain a nonce');
        assert.ok(pageScripts.every(script => !script.nonce), 'Hash mode Scalar scripts must not carry nonces');
      }
    }

    // 显示退出文档的导航中提供原生“授权说明”按钮与原生 dialog，只展示静态说明。
    const nav = page.locator('nav').filter({
      has: page.getByRole('link', { name: '退出文档', exact: true })
    }).first();
    await nav.waitFor({ state: 'visible' });
    const helpButton = await verifyAuthorizationHelp(page, {
      nav, out, operation: /Test request|测试请求|调试/i
    });
    const helpDialog = page.locator('dialog.authorization-help-dialog').first();
    await helpButton.click();
    await helpDialog.waitFor({ state: 'visible' });
    const authorizationHelpText = await helpDialog.innerText();
    assert.ok(authorizationHelpText.includes('Test Request'), '授权说明 must mention Test Request');
    assert.ok(!authorizationHelpText.includes('调试'), '授权说明 must not mention 调试');
    await helpDialog.getByRole('button', { name: '关闭', exact: true }).click();
    await helpDialog.waitFor({ state: 'hidden' });

    await operation.click();
    const testRequest = page.getByRole('button', { name: /^Test request/i }).first();
    await testRequest.waitFor({ state: 'visible' });
    await assertHostNavInViewport(nav, 'Desktop host nav before document.png');
    const searchButton = page.locator('button.bg-sidebar-b-search').first();
    await searchButton.waitFor({ state: 'visible' });
    const searchState = await searchButton.evaluate((el, navEl) => {
      const rect = el.getBoundingClientRect();
      const navRect = navEl.getBoundingClientRect();
      const x = (rect.left + rect.right) / 2;
      const y = (rect.top + rect.bottom) / 2;
      const hit = document.elementFromPoint(x, y);
      return {
        left: rect.left, top: rect.top, right: rect.right, bottom: rect.bottom,
        width: rect.width, height: rect.height,
        navBottom: navRect.bottom,
        clickable: !!hit && (hit === el || el.contains(hit)),
        hit: hit ? `${hit.tagName.toLowerCase()}${hit.id ? '#' + hit.id : ''}.${hit.className}` : null
      };
    }, await nav.elementHandle());
    assert.ok(searchState.clickable,
      `Scalar search button center must be clickable (${JSON.stringify(searchState)})`);
    assert.ok(searchState.top >= searchState.navBottom - 0.5,
      `Scalar search button must sit below the host nav (${JSON.stringify(searchState)})`);
    await page.screenshot({ path: path.join(out, 'document.png'), fullPage: false });
    await page.setViewportSize({ width: 390, height: 844 });
    await page.waitForTimeout(250);
    await assertHostNavInViewport(nav, 'Mobile host nav before document-mobile.png');
    await page.screenshot({ path: path.join(out, 'document-mobile.png'), fullPage: false });

    const mobileHeader = page.locator('.t-doc__header:visible').first();
    await mobileHeader.locator('header button').first().click();
    const mobileMenu = page.locator('.t-doc__header .t-doc__sidebar:visible').first();
    await mobileMenu.waitFor({ state: 'visible' });
    const mobileSearchButton = mobileMenu.locator('button.bg-sidebar-b-search').first();
    await mobileSearchButton.waitFor({ state: 'visible' });
    await mobileSearchButton.click();
    const searchInput = page.locator('[role="search"] input[type="search"]').first();
    await searchInput.waitFor({ state: 'visible' });
    await searchInput.fill('orders');
    const orderResult = page.getByRole('listbox', { name: 'Reference Search Results' })
      .getByRole('option').filter({ hasText: '/api/orders' }).first();
    await orderResult.waitFor({ state: 'visible' });
    const selectedResult = (await orderResult.innerText()).trim();
    await page.waitForTimeout(250);
    await page.screenshot({ path: path.join(out, 'mobile-search.png'), fullPage: false, animations: 'disabled' });
    await orderResult.click();
    await searchInput.waitFor({ state: 'hidden' });
    if (await mobileMenu.isVisible()) {
      await mobileHeader.locator('header button').first().click();
      await mobileMenu.waitFor({ state: 'hidden' });
    }
    await page.getByText('/api/orders', { exact: true }).filter({ visible: true }).first().waitFor({ state: 'visible' });
    await page.getByRole('button', { name: /^Test request/i }).filter({ visible: true }).first().waitFor({ state: 'visible' });
    await page.waitForTimeout(250);
    await page.screenshot({ path: path.join(out, 'mobile-search-detail.png'), fullPage: false });

    await testRequest.click();
    const client = page.locator('.scalar-container.scalar-client--open [role="dialog"]').first();
    await client.waitFor({ state: 'visible' });
    const pathEditor = client.getByTestId('code-input-disabled').getByText('/api/orders');
    await pathEditor.waitFor({ state: 'visible' });
    await page.waitForTimeout(250);
    await assertNoHorizontalOverflow(page, 'Mobile debug dialog');
    await page.screenshot({ path: path.join(out, 'mobile.png'), fullPage: false });

    const pathState = await checkTextEnd(pathEditor, 'Mobile debug path');
    const acceptValue = client.getByTestId('code-input-lite-disabled').getByText(/application\/json/);
    const overlap = await acceptValue.evaluate(el => {
      const info = el.closest('td').querySelector('button[aria-label="More Information"]');
      const text = el.getBoundingClientRect();
      const icon = info.getBoundingClientRect();
      return text.right > icon.left && text.top < icon.bottom && text.bottom > icon.top;
    });
    assert.equal(overlap, false, 'Mobile accept header must leave room for its information button');
    const acceptState = await checkTextEnd(acceptValue, 'Mobile accept header', true);
    assert.ok(acceptState.text.length > 20);

    const sendButton = client.locator('[data-addressbar-action="send"]').filter({ visible: true }).first();
    await sendButton.waitFor({ state: 'visible' });
    await sendButton.scrollIntoViewIfNeeded();
    const sendState = await sendButton.evaluate(el => {
      const rect = el.getBoundingClientRect();
      const x = (rect.left + rect.right) / 2;
      const y = (rect.top + rect.bottom) / 2;
      const hit = document.elementFromPoint(x, y);
      return {
        disabled: el.disabled, width: rect.width, height: rect.height,
        clickable: !!hit && (hit === el || el.contains(hit)),
        hit: hit ? `${hit.tagName.toLowerCase()}${hit.id ? '#' + hit.id : ''}.${hit.className}` : null
      };
    });
    assert.ok(sendState.width > 0 && sendState.height > 0 && !sendState.disabled && sendState.clickable,
      `Mobile send button must be clickable (${JSON.stringify(sendState)})`);

    const apiResponsePromise = page.waitForResponse(response =>
      response.url() === apiOrdersUrl && response.request().method() === 'GET');
    await sendButton.click();
    const apiResponse = await apiResponsePromise;
    assert.equal(apiResponse.status(), 200, 'GET /tenant/api/orders must return HTTP 200');
    const apiBody = await apiResponse.text();
    const expectedOrders = Array.from({ length: 80 }, (_, index) => `order-${index + 1}`);
    assert.deepEqual(JSON.parse(apiBody), expectedOrders,
      'GET /tenant/api/orders must return the order-1 to order-80 array');
    await apiResponse.finished();

    const responseRaw = client.locator('[data-testid="response-body-raw"]').first();
    await responseRaw.waitFor({ state: 'visible' });
    const lastOrder = responseRaw.getByText('"order-80"', { exact: true });
    await lastOrder.scrollIntoViewIfNeeded();
    const responseEnd = await checkTextEnd(lastOrder, 'Mobile response');
    await assertNoHorizontalOverflow(page, 'Mobile debug response');
    await page.waitForTimeout(150);
    await page.screenshot({ path: path.join(out, 'mobile-response-end.png'), fullPage: false });

    await page.setViewportSize(desktopViewport);
    await page.emulateMedia({ colorScheme: 'dark' });
    await page.goto(scalarUrl);
    await page.locator('body.dark-mode').waitFor({ timeout: 5000 });
    await testRequest.click();
    await sendButton.click();
    await responseRaw.getByText('"order-1"', { exact: true }).waitFor({ state: 'visible' });
    await assertNoHorizontalOverflow(page, 'Desktop dark response');
    await page.screenshot({ path: path.join(out, 'desktop.png'), fullPage: false });

    await page.goto(scalarUrl);
    await page.getByRole('link', { name: '退出文档', exact: true }).click();
    await page.getByRole('button', { name: '确认退出', exact: true }).waitFor({ state: 'visible' });
    await Promise.all([
      page.waitForURL(url => url.pathname.endsWith('/login.html')),
      page.getByRole('button', { name: '确认退出', exact: true }).click()
    ]);
    const afterLogout = await context.request.get(openApiUrl);
    assert.equal(afterLogout.status(), 401, 'OpenAPI JSON must return 401 after logout');
    assert.deepEqual(external, [], 'UI must not perform external HTTP requests');
    assert.deepEqual(errors, [], 'Page must not raise exceptions');
    await page.evaluate(() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve))));
    const enforcedViolations = violations.filter(violation => violation.disposition !== 'report');
    const reportOnlyViolations = violations.filter(violation => violation.disposition === 'report');
    assert.deepEqual(enforcedViolations, [], 'Browser must not report enforced CSP violations');

    fs.writeFileSync(path.join(out, 'result.json'), JSON.stringify({
      status: 'PASS', mode, scalarUrl, openApiUrl, apiOrdersUrl,
      statuses: { openApi: documentResponse.status(), apiOrders: apiResponse.status(), openApiAfterLogout: afterLogout.status() },
      csp: { mode, header: cspHeader, scriptSrc, nonceMeta, scripts: pageScripts,
        externalInit: cspEnabled && pageScripts.some(script => script.src === 'scalar-init.js') },
      cspViolations: { enforced: enforcedViolations, reportOnly: reportOnlyViolations },
      mobileSearch: { query: 'orders', selected: selectedResult, detailVisible: true },
      screenshots: { authHelp: 'auth-help.png', desktopDark: 'desktop.png', mobile: 'mobile.png', mobileResponseEnd: 'mobile-response-end.png',
        mobileSearch: 'mobile-search.png', mobileSearchDetail: 'mobile-search-detail.png' },
      mobileDebug: { addressBarEnd: pathState, acceptHeaderEnd: acceptState, sendButton: sendState, responseEnd },
      apiBody, errors, external
    }, null, 2));
    console.log('SCALAR_COMPAT_PASS');
  } catch (error) {
    try {
      if (!page.isClosed()) await page.screenshot({ path: path.join(out, 'screenshot.png'), fullPage: false });
    } catch {}
    try {
      if (!page.isClosed()) fs.writeFileSync(path.join(out, 'dom.html'), await page.content());
    } catch {}
    try {
      fs.writeFileSync(path.join(out, 'failure.json'), JSON.stringify({
        error: error.stack || String(error),
        mode,
        pageUrl: page.isClosed() ? null : page.url(),
        errors, external, violations
      }, null, 2));
    } catch {}
    throw error;
  } finally {
    await browser.close();
  }
})().catch(error => { console.error(error); process.exitCode = 1; });
