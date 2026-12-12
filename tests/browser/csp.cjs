'use strict';
const { chromium } = require('playwright');
const { spawn } = require('node:child_process');
const { once } = require('node:events');
const net = require('node:net');
const path = require('node:path');
const fs = require('node:fs');
const assert = require('node:assert/strict');
const root = path.resolve(__dirname, '../..');
const framework = process.env.TEST_FRAMEWORK || 'net10.0';
assert.ok(['net6.0', 'net10.0'].includes(framework), 'Unsupported TEST_FRAMEWORK');
const mode = process.env.CSP_MODE || 'nonce';
assert.ok(['nonce', 'hash'].includes(mode));
const out = path.resolve(root, process.env.CSP_OUTPUT || `artifacts/csp-20261202/browser-${mode}`);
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
    '--urls', origin, '--path-base', pathBase, '--csp', mode, '--registered-callbacks', 'true', '--scalar-script', path.join(root, 'eng/scalar/node_modules/@scalar/api-reference/dist/browser/standalone.js')],
    { cwd: root, windowsHide: true, stdio: ['ignore', log, log] });
  fs.closeSync(log);
  const stopped = once(server, 'exit');
  stopped.catch(() => {});
  let browser;
  const errors = [], external = [], violations = [], policies = {};
  let probing = false, documentProbing = false;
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
    await context.exposeBinding('recordCspViolation', (_, event) => {
      const documentProbe = new URL(event.url).searchParams.has('csp-document-probe');
      violations.push({ ...event, probe: probing || documentProbe, probeKind: documentProbe ? 'document' : probing ? 'policy' : 'normal' });
    });
    await context.addInitScript(() => document.addEventListener('securitypolicyviolation', event => {
      window.recordCspViolation({ directive: event.effectiveDirective, blocked: event.blockedURI,
        source: event.sourceFile, disposition: event.disposition, url: location.href });
    }));
    const page = await context.newPage();
    // 恶意文档单独导航；事件按发生页面标记，避免异步报告混入正常流程。
    async function checkDocumentInjection(url, swagger) {
      documentProbing = true;
      await page.goto(url + '?csp-document-probe=true');
      await page.getByText('CSP document probe', { exact: true }).first().waitFor();
      await page.evaluate(() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve))));
      assert.equal(await page.evaluate(() => window.documentInjection), undefined);
      assert.equal(await page.locator('[onerror]').count(), 0);
      documentProbing = false;
      await page.goto(url);
      if (swagger) await page.waitForFunction(() => window.registeredCallbackReady === true);
      else await page.getByText('/api/demo/create', { exact: true }).first().waitFor();
    }
    assert.equal((await context.request.get(base + '/swagger/resources/?name=csp-initializer.js', { maxRedirects: 0 })).status(), 302);
    context.on('response', response => {
      if ((response.headers()['content-type'] || '').includes('text/html') && response.headers()['content-security-policy'])
        policies[new URL(response.url()).pathname] = response.headers()['content-security-policy'];
    });
    await page.route('**/swagger/v1/swagger.json', async route => {
      const response = await route.fetch();
      const data = await response.json();
      if (documentProbing)
        data.info.description = '<script>window.documentInjection=true</script><img src=x onerror="window.documentInjection=true">CSP document probe';
      await route.fulfill({ response, json: data });
    });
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
    fs.writeFileSync(path.join(out, 'swagger-styles.json'), JSON.stringify(await page.locator('style').evaluateAll(nodes => nodes.map(node => ({ nonce: node.nonce, content: node.textContent }))), null, 2));
    const csp = await context.request.get(base + '/docs/index.html');
    const swaggerPolicy = csp.headers()['content-security-policy'];
    assert.ok(!swaggerPolicy.includes('unsafe-eval'));
    assert.ok(!swaggerPolicy.includes('unsafe-inline'));
    assert.ok(swaggerPolicy.includes("connect-src 'self'"));
    assert.equal(csp.headers()['cache-control'], 'no-store');
    assert.equal(await page.evaluate(() => window.documentInjection), undefined);
    assert.equal(await page.locator('[onerror]').count(), 0);
    await page.locator('.auth-wrapper button.authorize').click();
    await page.locator('#auth-bearer-value').fill('demo-token');
    await page.locator('.auth-container button.authorize').click();
    await page.locator('.dialog-ux button.btn-done').click();
    const block = page.locator('.opblock').filter({ has: page.locator('.opblock-summary-path[data-path="/api/demo/create"]') });
    await block.locator('.opblock-summary').click();
    await block.locator('.try-out__btn').click();
    const businessResponse = page.waitForResponse(response => response.url() === base + '/api/demo/create' && response.request().method() === 'POST');
    await block.locator('button.execute').click();
    assert.equal((await businessResponse).status(), 200);
    await page.reload();
    await page.waitForFunction(() => window.ui?.getSystem().authSelectors.authorized().get('Bearer')?.get('value') === 'demo-token');
    await page.screenshot({ path: path.join(out, 'swagger-desktop.png') });
    await page.setViewportSize({ width: 390, height: 844 });
    await page.screenshot({ path: path.join(out, 'swagger-mobile.png') });
    await page.setViewportSize({ width: 1365, height: 900 });
    // 使用真实弹窗和生产回调文件验证 OAuth 回调没有内联脚本依赖。
    const popupPromise = page.waitForEvent('popup');
    await page.evaluate(() => {
      window.swaggerUIRedirectOauth2 = {
        state: 'csp-state', redirectUrl: location.origin + location.pathname,
        auth: { name: 'OAuthProbe', schema: { get: () => 'implicit' } },
        callback: value => { window.oauthProbe = { token: value.token.access_token, valid: value.isValid }; },
        errCb: value => { window.oauthError = value; }
      };
      window.open(new URL('oauth2-redirect.html#access_token=csp-token&state=csp-state&token_type=bearer', location.href).href);
    });
    const popup = await popupPromise;
    await page.waitForFunction(() => window.oauthProbe?.token === 'csp-token');
    assert.equal(await page.evaluate(() => window.oauthProbe.valid), true);
    if (!popup.isClosed()) await popup.close();
    // 正常数据与恶意文档分开验收，不将攻击被拒绝误判为正常功能的 CSP 回归。
    assert.deepEqual(violations, [], 'Normal Swagger/login/OAuth flows must not violate CSP');
    await checkDocumentInjection(base + '/docs/index.html', true);
    // 受控反例必须被 CSP 拒绝，同时记录具体 directive。
    probing = true;
    await page.evaluate(async () => {
      const script = document.createElement('script'); script.textContent = 'window.inlineExecuted=true'; document.body.append(script);
      const style = document.createElement('style'); style.textContent = '.csp-forbidden-probe { color: rgb(17, 34, 51); }'; document.head.append(style);
      const probe = document.createElement('p'); probe.className = 'csp-forbidden-probe'; document.body.append(probe);
      window.forbiddenStyleApplied = getComputedStyle(probe).color === 'rgb(17, 34, 51)';
      try { await fetch('https://csp-blocked.invalid/probe'); } catch (_) {}
    });
    await page.waitForFunction(() => window.inlineExecuted === undefined);
    const probeDeadline = Date.now() + 5000;
    while (violations.filter(value => value.probeKind === 'policy').length < 3 && Date.now() < probeDeadline)
      await new Promise(resolve => setTimeout(resolve, 50));
    assert.ok(violations.some(value => value.probeKind === 'policy' && value.directive === 'script-src-elem'));
    assert.ok(violations.some(value => value.probeKind === 'policy' && value.directive === 'connect-src'));
    assert.ok(violations.some(value => value.probeKind === 'policy' && value.directive === 'style-src-elem'));
    assert.equal(await page.evaluate(() => window.forbiddenStyleApplied), false);
    probing = false;
    await page.locator('button.swagger-logout').click();
    await page.waitForURL('**/docs/logout');
    await page.getByRole('button', { name: '确认退出', exact: true }).click();
    await page.waitForURL('**/docs/login.html');
    assert.equal((await context.request.get(base + '/swagger/v1/swagger.json')).status(), 401);
    await page.locator('[name="userName"]').fill('swagger');
    await page.locator('[name="password"]').fill('swagger-demo');
    await page.locator('button[type="submit"]').click();
    await page.waitForURL('**/docs/index.html');
    await page.waitForFunction(() => window.registeredCallbackReady === true);
    const documentLoaded = page.waitForResponse(response => response.url() === base + '/swagger/v1/swagger.json' && response.status() === 200);
    await page.goto(base + '/docs/resources/scalar/');
    await documentLoaded;
    await page.getByText('/api/demo/create', { exact: true }).first().waitFor();
    await page.screenshot({ path: path.join(out, 'scalar-desktop.png'), fullPage: false });
    await page.getByText('/api/demo/create', { exact: true }).first().click();
    fs.writeFileSync(path.join(out, 'scalar-document-ui.txt'), await page.locator('body').innerText());
    await page.getByRole('button', { name: /^Test request/i }).first().click();
    await page.locator('.cm-editor').first().waitFor();
    const bodyEditor = page.locator('.cm-content[contenteditable="true"]').first();
    const editedBody = JSON.parse(await bodyEditor.innerText());
    editedBody.name = '示例商品 CSP 编辑';
    await bodyEditor.fill(JSON.stringify(editedBody, null, 2));
    assert.equal(await page.evaluate(() => window.documentInjection), undefined);
    assert.equal(await page.locator('[onerror]').count(), 0);
    const scalarPolicy = policies[pathBase + '/docs/resources/scalar/'];
    assert.ok(scalarPolicy.includes("style-src-elem 'self' 'unsafe-inline'"));
    assert.ok(scalarPolicy.includes("style-src-attr 'unsafe-inline'"));
    assert.ok(!scalarPolicy.match(/script-src[^;]*unsafe-/));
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
    assert.equal(sent.name, '示例商品 CSP 编辑');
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
    assert.deepEqual(external.filter(url => url !== 'https://csp-blocked.invalid/probe'), [], 'UI must use local assets');
    await checkDocumentInjection(base + '/docs/resources/scalar/', false);
    await page.goto(base + '/docs/resources/scalar/');
    await page.getByRole('link', { name: '退出文档', exact: true }).click();
    await page.getByRole('button', { name: '确认退出', exact: true }).click();
    await page.waitForURL('**/docs/login.html');
    assert.equal((await context.request.get(base + '/swagger/v1/swagger.json')).status(), 401);
    for (const asset of ['scalar.js', 'scalar-init.js'])
      assert.equal((await context.request.get(base + '/docs/resources/scalar/' + asset, { maxRedirects: 0 })).status(), 302);
    assert.equal((await context.request.get(base + '/swagger/resources/?name=csp-initializer.js', { maxRedirects: 0 })).status(), 302);
    await page.setViewportSize({ width: 390, height: 844 });
    await page.screenshot({ path: path.join(out, 'login-mobile.png') });
    assert.deepEqual(violations.filter(value => !value.probe), [], 'Normal flows must not violate CSP');
    assert.ok(violations.filter(value => value.probeKind === 'document').every(value =>
      ['script-src-attr', 'script-src-elem'].includes(value.directive) && value.blocked === 'inline'),
      'Document probes may only cause the expected inline-script rejection');
    assert.deepEqual(errors, []);
    fs.writeFileSync(path.join(out, 'result.json'), JSON.stringify({ status: 'PASS', mode, pathBase,
      scalarApiStatuses: [401, 200, 401], swaggerTokenRestore: true, swaggerLogout: true, scalarBodyEdited: true, oauthPopup: true,
      legacyResourceAliasProtected: true,
      browser: { channel: process.env.BROWSER_CHANNEL || 'chromium', version: browser.version() },
      documentInjectionRejected: { swagger: true, scalar: true },
      normalViolations: violations.filter(value => !value.probe), rejectedProbes: violations.filter(value => value.probeKind === 'policy'),
      documentAttackEvents: violations.filter(value => value.probeKind === 'document'),
      errors, external, policies }, null, 2));
    console.log('CSP_BROWSER_PASS ' + mode);
  } catch (error) {
    fs.writeFileSync(path.join(out, 'failure.json'), JSON.stringify({ error: String(error), errors, external, violations, policies }, null, 2));
    throw error;
  } finally {
    if (browser) await browser.close();
    if (server.exitCode === null) server.kill();
    await stopped;
  }
})().catch(error => { console.error(error); process.exitCode = 1; });
