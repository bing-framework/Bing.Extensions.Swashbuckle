'use strict';
const { chromium } = require('playwright');
const path = require('node:path');
const fs = require('node:fs');
const { createHash } = require('node:crypto');
const assert = require('node:assert/strict');
const verifyAuthorizationHelp = require('./authorization-help.cjs');

const rawBase = process.argv[2];
const rawOut = process.argv[3];
const rawMode = process.argv[4] || 'Off';
const groups = process.argv[5] === 'groups';
const oas31 = process.argv[6] === 'oas31';
const modes = { off: 'Off', nonce: 'Nonce', hash: 'Hash' };
const mode = modes[rawMode.toLowerCase()];
assert.ok(rawBase, 'Usage: node knife4j.cjs <base-url> <evidence-dir> [Off|Nonce|Hash]');
assert.ok(rawOut, 'Usage: node knife4j.cjs <base-url> <evidence-dir> [Off|Nonce|Hash]');
assert.ok(mode, `Unsupported CSP mode: ${rawMode}`);
if (oas31) assert.ok(groups, 'oas31 mode requires groups');
const base = rawBase.replace(/\/+$/, '');
const baseUrl = new URL(base);
const origin = baseUrl.origin;
const basePath = baseUrl.pathname.replace(/\/+$/, '');
const tenantPath = basePath.replace(/\/docs$/, '');
const out = path.resolve(rawOut);
fs.mkdirSync(out, { recursive: true });

const docUrl = base + '/resources/knife4j/doc.html';
const loginUrl = base + '/login.html';
const indexUrl = base + '/index.html';
const logoutUrl = base + '/logout';
const swaggerConfigUrl = base + '/resources/knife4j/v3/api-docs/swagger-config';
const openApiUrl = origin + tenantPath + '/openapi/v1.json';
const openApiV2Url = origin + tenantPath + '/openapi/v2.json';
const expectedApiPath = tenantPath + '/api/orders';
const expectedInventoryApiPath = tenantPath + '/api/inventory';

const sameUrl = (actual, expected) => {
  try {
    const a = new URL(actual), b = new URL(expected);
    return a.origin === b.origin && a.pathname === b.pathname;
  } catch { return false; }
};

// 文本必须单行显示（不逐字折行），块级元素文字不能横向溢出自身盒子。
async function assertSingleLine(locator, label) {
  const info = await locator.evaluate(el => {
    const rect = el.getBoundingClientRect();
    const range = document.createRange();
    range.selectNodeContents(el);
    const rects = Array.from(range.getClientRects()).filter(r => r.width > 0 && r.height > 0);
    const lines = new Set(rects.map(r => Math.round(r.top))).size;
    const style = getComputedStyle(el);
    return {
      text: el.textContent.trim(), lines, display: style.display,
      scrollWidth: el.scrollWidth, clientWidth: el.clientWidth,
      width: rect.width, height: rect.height,
      left: rect.left, top: rect.top, right: rect.right, bottom: rect.bottom
    };
  });
  assert.ok(info.width > 0 && info.height > 0, `${label} must be visible`);
  assert.ok(info.lines <= 1,
    `${label} must not wrap character by character (text=${JSON.stringify(info.text)}, lines=${info.lines}, width=${info.width})`);
  if (info.display !== 'inline') {
    assert.ok(info.scrollWidth <= info.clientWidth + 1,
      `${label} text must fit horizontally (text=${JSON.stringify(info.text)}, scrollWidth=${info.scrollWidth}, clientWidth=${info.clientWidth})`);
  }
  return info;
}

(async () => {
  const browser = await chromium.launch({ channel: process.env.BROWSER_CHANNEL || undefined, headless: true });
  const colorScheme = process.env.BING_KNIFE4J_COLOR_SCHEME || 'light';
  const context = await browser.newContext({ viewport: { width: 1440, height: 900 }, colorScheme });
  const violations = [];
  const policies = {};
  let finalHtml = null;
  let styleHashes = null;
  await context.exposeBinding('__recordKnife4jCspViolation', (_, event) => { violations.push(event); });
  await context.addInitScript(() => document.addEventListener('securitypolicyviolation', event => {
    if (event.disposition !== 'enforce') return;
    window.__recordKnife4jCspViolation({
      directive: event.effectiveDirective || event.violatedDirective,
      violatedDirective: event.violatedDirective,
      blockedURI: event.blockedURI,
      sourceFile: event.sourceFile,
      lineNumber: event.lineNumber,
      columnNumber: event.columnNumber,
      sample: event.sample,
      disposition: event.disposition,
      url: location.href
    });
  }));
  const page = await context.newPage();
  const namedExamples = process.argv[7] === 'named';
  if (namedExamples) {
    await page.route(openApiV2Url, async route => {
      const response = await route.fetch();
      const json = await response.json();
      const media = json.paths['/api/inventory'].post.requestBody.content['application/json'];
      media.examples = {
        external: { externalValue: 'https://example.invalid/data.json' },
        supplier: { value: media.example },
        alternate: { value: { ...media.example, sku: 'alternate' } }
      };
      delete media.example;
      await route.fulfill({ response, json });
    });
  }
  const errors = [];
  const consoleMessages = [];
  const external = [];
  const requests = [];
  const responses = [];
  const failedRequests = [];

  page.on('pageerror', error => errors.push(error.message));
  page.on('console', message => {
    if (message.type() === 'error' || message.type() === 'warning')
      consoleMessages.push({ type: message.type(), text: message.text(), url: message.location().url });
  });
  page.on('request', request => {
    const url = request.url();
    requests.push({ method: request.method(), url, resourceType: request.resourceType() });
    if (/^https?:/i.test(url) && new URL(url).origin !== origin) external.push(url);
  });
  page.on('response', response => {
    responses.push({ status: response.status(), url: response.url() });
    const headers = response.headers();
    if ((headers['content-type'] || '').includes('text/html') && headers['content-security-policy'])
      policies[new URL(response.url()).pathname] = headers['content-security-policy'];
  });
  page.on('requestfailed', request => failedRequests.push({
    url: request.url(), method: request.method(), error: request.failure()?.errorText
  }));

  const collectKnife4jStyles = async () => {
    if (styleHashes) return styleHashes;
    if (page.isClosed() || !page.url().startsWith(base + '/resources/knife4j/')) return null;
    const texts = await page.locator('style').evaluateAll(nodes => nodes.map(node => node.textContent || ''));
    styleHashes = texts.map((text, index) => {
      const normalized = text.replace(/\r\n?/g, '\n');
      return {
        index,
        length: Buffer.byteLength(normalized, 'utf8'),
        sha256: 'sha256-' + createHash('sha256').update(normalized, 'utf8').digest('base64')
      };
    });
    return styleHashes;
  };
  const cspDiagnostics = () => ({
    mode, finalHtml,
    policies,
    violations,
    ...(violations.length ? { knife4jStyles: styleHashes } : {})
  });
  const diagnostics = () => ({
    base, docUrl, swaggerConfigUrl, openApiUrl, mode, pageUrl: page.isClosed() ? null : page.url(),
    errors, consoleMessages, external, failedRequests, requests, responses, csp: cspDiagnostics()
  });

  try {
    // 匿名打开受保护文档入口必须进入登录页。
    await page.goto(docUrl);
    await page.waitForURL(url => url.pathname.endsWith('/login.html'));
    assert.equal(page.url(), loginUrl, 'Anonymous document entry must redirect to the login page');
    await page.locator('[name="userName"]').fill('test');
    await page.locator('[name="password"]').fill('test');
    await Promise.all([
      page.waitForURL('**/index.html'),
      page.locator('button[type="submit"]').click()
    ]);

    // 登录成功后重新打开 Knife4j 文档，取得配置与文档 JSON。
    const configResponse = page.waitForResponse(response => sameUrl(response.url(), swaggerConfigUrl));
    const openApiResponse = page.waitForResponse(response => sameUrl(response.url(), openApiUrl));
    const docResponse = await page.goto(docUrl);
    const [config, openApi] = await Promise.all([configResponse, openApiResponse]);
    assert.equal(config.status(), 200, 'swagger-config must return HTTP 200: ' + swaggerConfigUrl);
    assert.equal(openApi.status(), 200, 'OpenAPI document must return HTTP 200: ' + openApiUrl);
    assert.ok(docResponse && docResponse.ok(), 'Final Knife4j HTML must return HTTP 200');
    const docCsp = docResponse.headers()['content-security-policy'] || null;
    finalHtml = { url: docResponse.url(), status: docResponse.status(), csp: docCsp };
    if (mode === 'Off') {
      assert.equal(docCsp, null, 'Off mode must not send a Content-Security-Policy header');
    } else {
      assert.ok(docCsp, `${mode} mode must send Content-Security-Policy on final Knife4j HTML`);
      assert.ok(!/unsafe-inline|unsafe-eval/i.test(docCsp),
        `${mode} mode must not allow unsafe-inline or unsafe-eval: ${docCsp}`);
      if (mode === 'Nonce') assert.match(docCsp, /'nonce-[^']+'/, `Nonce mode must authorize a nonce: ${docCsp}`);
      else assert.ok(!/nonce-/i.test(docCsp), `Hash mode must not use a nonce: ${docCsp}`);
    }

    // 原生 Knife4j 侧栏：Orders 标签 -> List orders -> /api/orders。
    const sidebarScope = 'aside, nav, .ant-layout-sider, .knife4j-sidebar, .ant-menu, .sidebar';
    const sidebarText = async (text) => {
      let locator = page.locator(sidebarScope).getByText(text, { exact: true }).first();
      if (!(await locator.count())) locator = page.getByText(text, { exact: true }).first();
      return locator;
    };
    const ordersTag = await sidebarText('Orders');
    await ordersTag.waitFor({ state: 'visible' });
    const listOrders = await sidebarText('List orders');
    if (!(await listOrders.isVisible().catch(() => false))) await ordersTag.click();
    await listOrders.waitFor({ state: 'visible' });
    await listOrders.click();

    // 接口详情必须显示包含租户前缀的完整路径 /tenant/api/orders。
    const detailPath = page.locator('.knife4j-api-summary-path').first();
    await detailPath.waitFor({ state: 'visible' });
    assert.equal((await detailPath.innerText()).trim(), expectedApiPath,
      'Operation detail must display the exact tenant API path');

    // 原生调试选项卡发送请求，验证实际 GET /tenant/api/orders 200 且响应含 order-1。
    const debugTab = page.locator('.ant-tabs-tab').filter({ hasText: '调试' }).first();
    await debugTab.waitFor({ state: 'visible' });
    await debugTab.click();
    const sendButton = page.locator('button.knife4j-api-send').first();
    await sendButton.waitFor({ state: 'visible' });
    const apiResponsePromise = page.waitForResponse(response => {
      try {
        return response.request().method() === 'GET' &&
          new URL(response.url()).pathname.endsWith('/api/orders');
      } catch { return false; }
    });
    await sendButton.click();
    const apiResponse = await apiResponsePromise;
    const actualApiUrl = new URL(apiResponse.url());
    assert.equal(actualApiUrl.pathname, expectedApiPath,
      'Native debug request must target the tenant API path');
    assert.equal(apiResponse.status(), 200, 'GET /tenant/api/orders must return HTTP 200');
    const apiBody = await apiResponse.text();
    assert.ok(apiBody.includes('order-1'), 'GET /tenant/api/orders response must include order-1');
    await apiResponse.finished();

    // 返回文档选项卡，保持截图展示接口详情。
    const documentTab = page.locator('.ant-tabs-tab').filter({ hasText: '文档' }).first();
    await documentTab.click();
    await detailPath.waitFor({ state: 'visible' });

    // 页面必须提供指向 Swagger UI 与退出文档的可访问链接。
    const swaggerLink = page.getByRole('link', { name: 'Swagger UI', exact: true }).first();
    const logoutLink = page.getByRole('link', { name: '退出文档', exact: true }).first();
    await swaggerLink.waitFor({ state: 'visible' });
    await logoutLink.waitFor({ state: 'visible' });
    assert.equal(await swaggerLink.evaluate(el => el.href), indexUrl, 'Swagger UI link must target /tenant/docs/index.html');
    assert.equal(await logoutLink.evaluate(el => el.href), logoutUrl, 'Logout link must target /tenant/docs/logout');

    // 显示退出文档的导航中提供原生“授权说明”按钮与原生 dialog，只展示静态说明。
    const hostNav = page.locator('#knife4j-host-nav');
    await hostNav.waitFor({ state: 'visible' });
    const authHelpButton = await verifyAuthorizationHelp(page, {
      nav: hostNav, out, operation: /调试/
    });
    const authHelpText = await page.locator('dialog.authorization-help-dialog').first().textContent();
    assert.ok(authHelpText.includes('调试'), '授权说明 must mention 调试');
    assert.ok(!/Test Request/i.test(authHelpText), '授权说明 must not mention Test Request');

    await page.screenshot({ path: path.join(out, 'desktop.png'), fullPage: false });
    await page.setViewportSize({ width: 390, height: 844 });
    await page.waitForTimeout(250);

    // 390px：导航可见且不遮挡；按钮和标签文字单行显示、不逐字折行。
    const mobileViewport = { width: 390, height: 844 };
    const nav = hostNav;
    await nav.waitFor({ state: 'visible' });
    const linkBoxes = [];
    for (const [label, link] of [['Swagger UI', swaggerLink], ['授权说明', authHelpButton], ['退出文档', logoutLink]]) {
      await link.waitFor({ state: 'visible' });
      const box = await assertSingleLine(link, `Mobile nav ${label}`);
      assert.ok(box.left >= -0.5 && box.top >= -0.5 &&
        box.right <= mobileViewport.width + 0.5 && box.bottom <= mobileViewport.height + 0.5,
        `Mobile nav ${label} must stay inside the 390x844 viewport (${JSON.stringify(box)})`);
      const clickable = await link.evaluate(el => {
        const r = el.getBoundingClientRect();
        const hit = document.elementFromPoint(r.left + r.width / 2, r.top + r.height / 2);
        return !!hit && (hit === el || el.contains(hit));
      });
      assert.ok(clickable, `Mobile nav ${label} must not be covered`);
      linkBoxes.push(box);
    }
    for (let left = 0; left < linkBoxes.length; left++) {
      for (let right = left + 1; right < linkBoxes.length; right++) {
        const a = linkBoxes[left], b = linkBoxes[right];
        assert.ok(a.bottom <= b.top + 0.5 || b.bottom <= a.top + 0.5 ||
          a.right <= b.left + 0.5 || b.right <= a.left + 0.5,
          'Mobile nav items must not overlap each other');
      }
    }

    // 390px 调试选项卡：真实切换并点击发送，验证发送按钮宽度与实际请求。
    await debugTab.click();
    const activeSend = page.locator('.api-tab .ant-tabs-tabpane-active button.knife4j-api-send').first();
    await activeSend.waitFor({ state: 'visible' });
    const sendBox = await assertSingleLine(activeSend, 'Mobile 发送 button');
    assert.ok(sendBox.left >= -0.5 && sendBox.right <= mobileViewport.width + 0.5,
      `Mobile 发送 button must stay inside the viewport (${JSON.stringify(sendBox)})`);
    const mobileApiPromise = page.waitForResponse(response => {
      try {
        return response.request().method() === 'GET' &&
          new URL(response.url()).pathname === expectedApiPath;
      } catch { return false; }
    });
    await activeSend.click();
    const mobileApi = await mobileApiPromise;
    assert.equal(mobileApi.status(), 200, 'Mobile GET /tenant/api/orders must return HTTP 200');
    assert.ok((await mobileApi.text()).includes('order-1'), 'Mobile GET /tenant/api/orders response must include order-1');
    await mobileApi.finished();
    await page.waitForTimeout(200);
    const sizeLabel = page.locator('.knife4j-debug-status .key').filter({ hasText: '大小' }).first();
    await sizeLabel.waitFor({ state: 'visible' });
    await assertSingleLine(sizeLabel, 'Mobile 大小 label');
    await page.screenshot({ path: path.join(out, 'mobile-debug.png'), fullPage: false });

    // 回到文档选项卡，只断言当前活动文档面板中的操作按钮与标签。
    await documentTab.click();
    await detailPath.waitFor({ state: 'visible' });
    const activeDocument = page.locator('.api-tab .ant-tabs-tabpane-active .document').first();
    await activeDocument.waitFor({ state: 'visible' });
    const visibleButtons = activeDocument.locator('.knife4j-api-copy-address:visible, .knife4j-api-summary-method:visible');
    assert.ok(await visibleButtons.count() > 0, 'Operation buttons must be visible at 390px');
    for (let index = 0; index < await visibleButtons.count(); index++) {
      const button = visibleButtons.nth(index);
      const box = await assertSingleLine(button, `Mobile button ${index} (${await button.innerText()})`);
      assert.ok(box.left >= -0.5 && box.right <= mobileViewport.width + 0.5,
        `Mobile button must stay inside the viewport (${JSON.stringify(box)})`);
    }

    const requestTypeLabel = activeDocument.locator('.api-basic-title').filter({ hasText: '请求数据类型' }).first();
    await requestTypeLabel.waitFor({ state: 'visible' });
    await assertSingleLine(requestTypeLabel, 'Mobile 请求数据类型 label');

    // 顶部折叠菜单：实际点击展开检查 Orders 可访问，再点击收起。
    const trigger = page.locator('header .trigger').first();
    await trigger.click();
    await page.waitForFunction(() => {
      const sider = document.querySelector('.sider');
      const width = sider.getBoundingClientRect().width;
      const previous = window.__knife4jSiderWidth;
      window.__knife4jSiderWidth = width;
      return !sider.classList.contains('ant-layout-sider-collapsed') && width > 80 && previous === width;
    }, { polling: 50 });
    await ordersTag.waitFor({ state: 'visible' });
    const ordersAccessible = await ordersTag.evaluate(el => {
      const r = el.getBoundingClientRect();
      const hit = document.elementFromPoint(r.left + r.width / 2, r.top + r.height / 2);
      return r.width > 0 && r.height > 0 && r.left >= -0.5 && r.right <= innerWidth + 0.5 &&
        !!hit && (hit === el || el.contains(hit) || el.parentElement.contains(hit));
    });
    assert.ok(ordersAccessible, 'Expanded mobile menu must expose accessible Orders');
    await trigger.waitFor({ state: 'visible' });
    const triggerAccessible = await trigger.evaluate(el => {
      const r = el.getBoundingClientRect();
      return r.width > 0 && r.height > 0 && r.left >= -0.5 && r.right <= innerWidth + 0.5;
    });
    assert.ok(triggerAccessible, 'Expanded mobile menu must keep the collapse trigger visible');
    const expandedDetail = await activeDocument.evaluate(el => {
      const r = el.getBoundingClientRect();
      const style = getComputedStyle(el);
      return {
        visible: style.visibility !== 'hidden' && style.display !== 'none' && r.width > 0 && r.height > 0,
        width: r.width
      };
    });
    assert.ok(!expandedDetail.visible || expandedDetail.width >= 280,
      `Expanded mobile menu must hide background detail or keep readable width (${JSON.stringify(expandedDetail)})`);
    await page.screenshot({ path: path.join(out, 'mobile-menu.png'), fullPage: false, animations: 'disabled' });
    await trigger.click();
    await page.waitForFunction(() => {
      const sider = document.querySelector('.sider');
      const width = sider.getBoundingClientRect().width;
      const previous = window.__knife4jSiderWidth;
      window.__knife4jSiderWidth = width;
      return sider.classList.contains('ant-layout-sider-collapsed') &&
        Math.abs(width - 80) < 0.5 && previous === width;
    }, { polling: 50 });
    await detailPath.waitFor({ state: 'visible' });
    const restoredDetail = await activeDocument.evaluate(el => {
      const r = el.getBoundingClientRect();
      const style = getComputedStyle(el);
      return {
        visible: style.visibility !== 'hidden' && style.display !== 'none' && r.width > 0 && r.height > 0,
        width: r.width
      };
    });
    assert.ok(restoredDetail.visible && restoredDetail.width >= 280,
      `Collapsed mobile menu must restore readable detail (${JSON.stringify(restoredDetail)})`);

    // 文档页可滚动到表尾，最后一张表可见。
    const documentScroller = page.locator('.knife4j-body-content:has(.document)').first();
    const table = activeDocument.locator('.ant-table-body').first();
    const scrollHint = await table.evaluate(el => {
      el.scrollLeft = el.scrollWidth;
      const atEnd = el.scrollLeft > 0 && el.scrollLeft + el.clientWidth >= el.scrollWidth - 1;
      el.scrollLeft = 0;
      return { atEnd, hint: getComputedStyle(el, '::before').content };
    });
    assert.ok(scrollHint.atEnd, 'Mobile table must scroll to its final column');
    assert.match(scrollHint.hint, /横向滑动/);
    const scrollMetrics = await documentScroller.evaluate(el => {
      el.scrollTop = el.scrollHeight;
      return { scrollTop: el.scrollTop, scrollHeight: el.scrollHeight, clientHeight: el.clientHeight };
    });
    assert.ok(scrollMetrics.scrollHeight > scrollMetrics.clientHeight, 'Mobile document must be scrollable to table end');
    assert.ok(scrollMetrics.scrollTop > 0 &&
      scrollMetrics.scrollTop + scrollMetrics.clientHeight >= scrollMetrics.scrollHeight - 2,
      `Mobile document must reach table end scroll (${JSON.stringify(scrollMetrics)})`);
    const lastTable = activeDocument.locator('.ant-table-wrapper').last();
    const lastTableVisible = await lastTable.evaluate(el => {
      const r = el.getBoundingClientRect();
      return r.width > 0 && r.height > 0 && r.top >= 0 && r.bottom <= innerHeight + 0.5;
    });
    assert.ok(lastTableVisible, 'Last table must be visible at the mobile document table end');
    await documentScroller.evaluate(el => { el.scrollTop = 0; });

    await page.screenshot({ path: path.join(out, 'mobile.png'), fullPage: false });
    await page.setViewportSize({ width: 1440, height: 900 });
    await collectKnife4jStyles();

    let multiDoc = null;
    if (groups) {
      const selectDocument = async (name, screenshotName) => {
        const selector = page.locator('.knife4j-logo-data .ant-select .ant-select-selection').first();
        await selector.waitFor({ state: 'visible' });
        await selector.click();
        const option = page.locator('.ant-select-dropdown:not(.ant-select-dropdown-hidden) .ant-select-dropdown-menu-item')
          .filter({ hasText: name }).first();
        await option.waitFor({ state: 'visible' });
        if (screenshotName) {
          await page.waitForTimeout(200);
          await page.screenshot({ path: path.join(out, screenshotName), fullPage: false });
        }
        await option.click();
      };
      const openOperation = async (group, operation) => {
        const groupTag = await sidebarText(group);
        await groupTag.waitFor({ state: 'visible' });
        const operationItem = await sidebarText(operation);
        if (!(await operationItem.isVisible().catch(() => false))) await groupTag.click();
        await operationItem.waitFor({ state: 'visible' });
        await operationItem.click();
      };
      const activeInterfaceTab = () =>
        page.locator('.knife4j-tab .ant-tabs-tabpane-active .api-tab').first();
      const expectDetailPath = async expectedPath => {
        const activeDocumentPane = activeInterfaceTab()
          .locator('.ant-tabs-tabpane-active .document').first();
        const summaryPath = activeDocumentPane.locator('.knife4j-api-summary-path')
          .filter({ hasText: expectedPath }).first();
        await summaryPath.waitFor({ state: 'visible' });
        assert.equal((await summaryPath.innerText()).trim(), expectedPath,
          'Operation detail must display the exact tenant API path ' + expectedPath);
      };
      const debugRequest = async expectedPath => {
        const apiTab = activeInterfaceTab();
        await apiTab.waitFor({ state: 'visible' });
        const debugTabForGroup = apiTab.locator('.ant-tabs-tab').filter({ hasText: '调试' }).first();
        await debugTabForGroup.waitFor({ state: 'visible' });
        await debugTabForGroup.click();
        const send = apiTab.locator('.ant-tabs-tabpane-active button.knife4j-api-send').first();
        await send.waitFor({ state: 'visible' });
        const responsePromise = page.waitForResponse(response => {
          try {
            return response.request().method() === 'GET' &&
              new URL(response.url()).pathname === expectedPath;
          } catch { return false; }
        });
        await send.click();
        const response = await responsePromise;
        const url = new URL(response.url());
        assert.equal(url.pathname, expectedPath,
          'Native debug request must target the tenant API path ' + expectedPath);
        assert.equal(response.status(), 200, 'GET ' + expectedPath + ' must return HTTP 200');
        const body = await response.text();
        await response.finished();
        const documentTabForGroup = apiTab.locator('.ant-tabs-tab').filter({ hasText: '文档' }).first();
        await documentTabForGroup.click();
        await expectDetailPath(expectedPath);
        return { method: 'GET', url: url.href, status: response.status(), body };
      };

      assert.equal((await page.locator('.knife4j-logo-data .ant-select-selection-selected-value').first().innerText()).trim(),
        'Order API', 'Native document dropdown must start on Order API');
      const v2DocumentPromise = page.waitForResponse(response => sameUrl(response.url(), openApiV2Url));
      await selectDocument('Inventory API', 'group-dropdown.png');
      const v2Document = await v2DocumentPromise;
      assert.equal(v2Document.status(), 200, 'Inventory OpenAPI document must return HTTP 200: ' + openApiV2Url);
      let openApiV31 = null;
      let documentedExample;
      if (oas31) {
        const v2Json = await v2Document.json();
        assert.equal(v2Json.openapi, '3.1.0', 'Inventory OpenAPI document must declare openapi 3.1.0');
        const properties = v2Json.components?.schemas?.InventoryItem?.properties;
        assert.ok(properties, 'Inventory OpenAPI document must define InventoryItem properties');
        assert.deepEqual(properties.label?.type, ['string', 'null'],
          'InventoryItem.label.type must be ["string","null"]');
        assert.deepEqual(properties.quantity?.type, ['integer', 'string'],
          'InventoryItem.quantity.type must be ["integer","string"]');
        assert.equal(properties.sku?.type, 'string', 'InventoryItem.sku.type must be string');
        const post = v2Json.paths?.['/api/inventory']?.post;
        assert.ok(post, 'Inventory OpenAPI document must define POST /api/inventory');
        const media = post.requestBody.content['application/json'];
        documentedExample = namedExamples ? media.examples.supplier.value : media.example;
        assert.equal(documentedExample.batches[0]?.[0]?.sku, 'sample-row', 'Supplier example must contain a nested item');
        assert.equal(post.summary, 'Save inventory', 'POST /api/inventory summary must be Save inventory');
        assert.equal(post.operationId, 'saveInventory', 'POST /api/inventory operationId must be saveInventory');
        assert.deepEqual(post.requestBody?.content?.['application/json']?.schema,
          { $ref: '#/components/schemas/InventoryWrite' },
          'POST /api/inventory requestBody must reference InventoryWrite as application/json');
        const schemas = v2Json.components?.schemas;
        const write = schemas?.InventoryWrite?.properties;
        assert.ok(write, 'Inventory OpenAPI document must define InventoryWrite properties');
        assert.equal(write.sku?.type, 'string', 'InventoryWrite.sku.type must be string');
        assert.deepEqual(write.label?.type, ['string', 'null'],
          'InventoryWrite.label.type must be ["string","null"]');
        assert.deepEqual(write.quantity?.type, ['integer', 'string'],
          'InventoryWrite.quantity.type must be ["integer","string"]');
        assert.deepEqual(write.source?.oneOf, [
          { $ref: '#/components/schemas/Warehouse' },
          { $ref: '#/components/schemas/Supplier' }
        ], 'InventoryWrite.source.oneOf must reference Warehouse and Supplier');
        assert.deepEqual(write.note?.anyOf, [{ type: 'string' }, { type: 'null' }],
          'InventoryWrite.note.anyOf must contain string and null');
        assert.deepEqual(write.batches, {
          description: 'InventoryItem[][]',
          type: 'array',
          items: { type: 'array', items: { $ref: '#/components/schemas/InventoryItem' } }
        }, 'InventoryWrite.batches must be a two-dimensional array of InventoryItem');
        assert.ok(schemas?.Warehouse && schemas?.Supplier,
          'Inventory OpenAPI document must define Warehouse and Supplier schemas');
        openApiV31 = {
          openapi: v2Json.openapi,
          inventoryItemProperties: {
            sku: properties.sku?.type,
            label: properties.label?.type,
            quantity: properties.quantity?.type
          },
          saveInventory: {
            summary: post.summary,
            operationId: post.operationId,
            requestBodySchema: post.requestBody?.content?.['application/json']?.schema,
            inventoryWrite: {
              sku: write.sku,
              label: write.label,
              quantity: write.quantity,
              source: write.source,
              note: write.note,
              batches: write.batches
            }
          }
        };
      }
      await openOperation('Inventory', 'List inventory');
      await expectDetailPath(expectedInventoryApiPath);
      const inventoryRequest = await debugRequest(expectedInventoryApiPath);
      assert.ok(inventoryRequest.body.includes('item-1'),
        'GET /tenant/api/inventory response must include item-1');
      if (oas31) {
        assert.deepEqual(JSON.parse(inventoryRequest.body), { sku: 'item-1', label: null, quantity: 7 },
          'GET /tenant/api/inventory response must match InventoryItem');
      }
      await page.screenshot({ path: path.join(out, 'inventory.png'), fullPage: false });

      let inventoryModelRows = null;
      if (oas31) {
        const activeDocumentPane = activeInterfaceTab()
          .locator('.ant-tabs-tabpane-active .document').first();
        await activeDocumentPane.waitFor({ state: 'visible' });
        const fields = ['sku', 'label', 'quantity'];
        const visibleRows = activeDocumentPane.locator('.ant-table-tbody tr:visible');
        const rowDetails = {};
        inventoryModelRows = {};
        for (const field of fields) {
          const matches = visibleRows.filter({
            has: page.locator(`td:first-child:text-is("${field}")`)
          });
          const row = matches.first();
          await row.waitFor({ state: 'visible' });
          assert.equal(await matches.count(), 1,
            `Active inventory document must display exactly one ${field} row`);
          rowDetails[field] = await row.evaluate(el => ({
            text: el.innerText.trim(),
            cells: [...el.querySelectorAll('td')].map(td => td.innerText.trim()),
            headers: [...el.closest('table').querySelectorAll('thead th')].map(th => th.innerText.trim())
          }));
          inventoryModelRows[field] = rowDetails[field].text;
        }
        await page.screenshot({ path: path.join(out, 'inventory-model.png'), fullPage: false });
        const expectedModelColumns = {
          sku: { type: 'string' },
          label: { type: 'string | null', schema: 'string | null' },
          quantity: { type: 'integer | string', schema: 'integer | string' }
        };
        for (const [field, expected] of Object.entries(expectedModelColumns)) {
          const { cells, headers } = rowDetails[field];
          const typeIndex = headers.indexOf('类型');
          const schemaIndex = headers.findIndex(header => header.toLowerCase() === 'schema');
          assert.ok(typeIndex >= 0, `Active inventory document must have a 类型 column (${JSON.stringify(headers)})`);
          assert.ok(schemaIndex >= 0, `Active inventory document must have a schema column (${JSON.stringify(headers)})`);
          assert.equal(cells[typeIndex], expected.type,
            `Inventory ${field} 类型 column must display ${expected.type}`);
          if ('schema' in expected) {
            assert.equal(cells[schemaIndex], expected.schema,
              `Inventory ${field} schema column must display ${expected.schema}`);
          }
        }
      }

      let postModelRows = null;
      let inventoryPostRequest = null;
      if (oas31) {
        // 只检查当前操作的请求参数表。
        await openOperation('Inventory', 'Save inventory');
        await expectDetailPath(expectedInventoryApiPath);
        const activeDocumentPane = activeInterfaceTab()
          .locator('.ant-tabs-tabpane-active .document').first();
        await activeDocumentPane.waitFor({ state: 'visible' });
        assert.ok((await activeDocumentPane.innerText()).includes('application/json'),
          'Save inventory document must display application/json request body');
        const requestTable = activeDocumentPane.locator('.api-title')
          .filter({ hasText: '请求参数' }).first()
          .locator('xpath=following-sibling::*[contains(@class,"ant-table-wrapper")][1]');
        await requestTable.waitFor({ state: 'visible' });
        assert.ok((await requestTable.innerText()).includes('InventoryWrite'),
          'Save inventory document must display InventoryWrite request schema');
        const visibleRows = requestTable.locator('.ant-table-tbody tr.ant-table-row-level-1:visible');
        const fields = ['sku', 'label', 'quantity', 'source', 'note', 'batches'];
        postModelRows = {};
        const postRowDetails = {};
        for (const field of fields) {
          const matches = visibleRows.filter({
            has: page.locator(`td:first-child:text-is("${field}")`)
          });
          const row = matches.first();
          await row.waitFor({ state: 'visible' });
          assert.equal(await matches.count(), 1,
            `Active Save inventory document must display exactly one ${field} request field row`);
          postRowDetails[field] = await row.evaluate(el => ({
            text: el.innerText.trim(),
            cells: [...el.querySelectorAll('td')].map(td => td.innerText.trim()),
            headers: [...el.closest('table').querySelectorAll('thead th')].map(th => th.innerText.trim())
          }));
          postModelRows[field] = postRowDetails[field].text;
        }
        const batches = postRowDetails.batches;
        const schemaIndex = batches.headers.findIndex(header => header.toLowerCase() === 'schema');
        assert.ok(schemaIndex >= 0,
          `Save inventory document must have a schema column (${JSON.stringify(batches.headers)})`);
        assert.ok(batches.cells[schemaIndex].includes('InventoryItem'),
          `Save inventory batches schema must display InventoryItem (${JSON.stringify(batches)})`);
        await page.screenshot({ path: path.join(out, 'post-model.png'), fullPage: false });
        const produces = activeDocumentPane.getByText('响应数据类型', { exact: true });
        assert.equal(await produces.evaluate(el => el.nextSibling.textContent.trim()), 'application/json',
          'Response media type should display without JSON array notation');
        const sample = activeDocumentPane.locator('.ace_editor:visible').first();
        const readExample = editor => editor.evaluate(el => JSON.parse(el.env.editor.getValue()));
        assert.deepEqual(await readExample(sample), documentedExample, 'Request example must match the published JSON');
        assert.match(postModelRows.source, /oneOf.*Warehouse.*Supplier/);
        assert.match(postModelRows.note, /anyOf.*string.*null/);
        assert.match(postModelRows.batches, /InventoryItem\[\]\[\]/);
        // 联合类型应与响应表使用相同分隔符。
        assert.match(postModelRows.label, /string \| null/);
        assert.match(postModelRows.quantity, /integer \| string/);

        const apiTab = activeInterfaceTab();
        const postDebugTab = apiTab.locator('.ant-tabs-tab').filter({ hasText: '调试' }).first();
        await postDebugTab.waitFor({ state: 'visible' });
        await postDebugTab.click();
        const postEditor = apiTab.locator('.ant-tabs-tabpane-active .ace_editor').first();
        await postEditor.waitFor({ state: 'visible' });
        assert.deepEqual(await readExample(postEditor), documentedExample, 'Debug editor must start with the published JSON');
        await page.screenshot({ path: path.join(out, 'post-initial.png') });
        const expectedInput = {
          sku: 'edited',
          label: null,
          quantity: '12',
          source: { warehouseId: 'W1' },
          note: null,
          batches: [[{ sku: 'row', label: null, quantity: 7 }]]
        };
        await postEditor.locator('.ace_content').click();
        await postEditor.locator('.ace_active-line').first().waitFor({ state: 'attached' });
        await page.keyboard.press('Control+A');
        await postEditor.locator('.ace_selection').first().waitFor({ state: 'attached' });
        await page.keyboard.insertText(JSON.stringify(expectedInput));
        await apiTab.locator('.ant-tabs-tab').filter({ hasText: '文档' }).first().click();
        await postDebugTab.click();
        assert.deepEqual(await readExample(postEditor), expectedInput, 'Switching tabs must preserve edited JSON');
        const send = apiTab.locator('.ant-tabs-tabpane-active button.knife4j-api-send').first();
        await send.waitFor({ state: 'visible' });
        const postResponsePromise = page.waitForResponse(response => {
          try {
            return response.request().method() === 'POST' &&
              new URL(response.url()).pathname === expectedInventoryApiPath;
          } catch { return false; }
        });
        await send.click();
        const postResponse = await postResponsePromise;
        const postRequest = postResponse.request();
        assert.equal(new URL(postResponse.url()).pathname, expectedInventoryApiPath,
          'Native debug POST must target the tenant API path');
        assert.ok((postRequest.headers()['content-type'] || '').toLowerCase().includes('application/json'),
          'POST /tenant/api/inventory must send application/json');
        const actualInput = JSON.parse(postRequest.postData() || 'null');
        assert.deepEqual(actualInput, expectedInput,
          'POST /tenant/api/inventory request JSON must match edited input');
        assert.equal(postResponse.status(), 200, 'POST /tenant/api/inventory must return HTTP 200');
        const postResponseBody = JSON.parse(await postResponse.text());
        assert.deepEqual(postResponseBody, expectedInput,
          'POST /tenant/api/inventory response JSON must equal input');
        await postResponse.finished();
        await page.waitForTimeout(200);
        await page.screenshot({ path: path.join(out, 'post-debug.png'), fullPage: false });
        inventoryPostRequest = {
          method: 'POST',
          url: postResponse.url(),
          status: postResponse.status(),
          requestBody: actualInput,
          responseBody: postResponseBody
        };
      }

      await selectDocument('Order API');
      await openOperation('Orders', 'List orders');
      const ordersRequest = await debugRequest(expectedApiPath);
      assert.ok(ordersRequest.body.includes('order-1'),
        'Returning to Order API must access Orders again');
      multiDoc = {
        openApiV2: v2Document.status(),
        inventoryRequest,
        ordersRequest,
        ...(oas31 ? { openApiV31, inventoryModelRows, postModelRows, inventoryPostRequest } : {})
      };
    }

    // 通过页面链接退出，确认退出后文档 JSON 返回 401。
    await page.getByRole('link', { name: '退出文档', exact: true }).first().click();
    await page.getByRole('button', { name: '确认退出', exact: true }).waitFor({ state: 'visible' });
    await Promise.all([
      page.waitForURL(url => url.pathname.endsWith('/login.html')),
      page.getByRole('button', { name: '确认退出', exact: true }).click()
    ]);
    const afterLogout = await context.request.get(openApiUrl);
    assert.equal(afterLogout.status(), 401, 'OpenAPI JSON must return 401 after logout');
    let afterLogoutV2 = null;
    if (groups) {
      afterLogoutV2 = await context.request.get(openApiV2Url);
      assert.equal(afterLogoutV2.status(), 401, 'Inventory OpenAPI JSON must return 401 after logout');
    }

    assert.deepEqual(errors, [], 'Page must not raise exceptions');
    assert.deepEqual(consoleMessages, [], 'Page must not log errors or warnings');
    assert.deepEqual(external, [], 'UI must not perform external HTTP requests');
    assert.deepEqual(failedRequests, [], 'No request may fail to load');
    if (violations.length) await collectKnife4jStyles();
    assert.deepEqual(violations, [], 'Enforced CSP must not be violated: ' + JSON.stringify(violations));

    const statuses = { swaggerConfig: config.status(), openApi: openApi.status(), openApiAfterLogout: afterLogout.status() };
    const screenshots = {
      desktop: 'desktop.png', mobile: 'mobile.png', mobileDebug: 'mobile-debug.png',
      mobileMenu: 'mobile-menu.png', authHelp: 'auth-help.png'
    };
    if (groups) {
      statuses.openApiV2 = multiDoc.openApiV2;
      statuses.openApiV2AfterLogout = afterLogoutV2.status();
      screenshots.inventory = 'inventory.png';
      screenshots.groupDropdown = 'group-dropdown.png';
      if (oas31) {
        screenshots.inventoryModel = 'inventory-model.png';
        screenshots.postModel = 'post-model.png';
        screenshots.postInitial = 'post-initial.png';
        screenshots.postDebug = 'post-debug.png';
      }
    }
    fs.writeFileSync(path.join(out, 'result.json'), JSON.stringify({
      status: 'PASS', mode, colorScheme, loginUrl, docUrl, swaggerConfigUrl, openApiUrl,
      ...(groups ? { openApiV2Url, multiDoc } : {}),
      statuses,
      debugRequest: { method: 'GET', url: actualApiUrl.href, status: apiResponse.status(), body: apiBody },
      screenshots,
      csp: cspDiagnostics(),
      errors, consoleMessages, external, failedRequests
    }, null, 2));
    console.log('KNIFE4J_BROWSER_PASS');
  } catch (error) {
    try { if (violations.length) await collectKnife4jStyles(); } catch {}
    try {
      if (!page.isClosed()) {
        await page.screenshot({ path: path.join(out, 'screenshot.png'), fullPage: false });
        fs.writeFileSync(path.join(out, 'dom.html'), await page.content());
      }
    } catch {}
    try {
      fs.writeFileSync(path.join(out, 'failure.json'), JSON.stringify({
        error: error.stack || String(error), ...diagnostics()
      }, null, 2));
    } catch {}
    throw error;
  } finally {
    await browser.close();
  }
})().catch(error => { console.error(error); process.exitCode = 1; });
