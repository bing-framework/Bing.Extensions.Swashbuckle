// 双实例会话验收：A 登录后，同一浏览器上下文应能直接使用 B；B 退出后旧 Cookie 在 A/B 均失效。
// 用法：node tests/browser/redis-session.cjs http://127.0.0.1:端口A http://127.0.0.1:端口B
const { chromium } = require('playwright');
const assert = require('node:assert/strict');

const baseA = (process.argv[2] || '').replace(/\/+$/, '');
const baseB = (process.argv[3] || '').replace(/\/+$/, '');
if (!baseA || !baseB || process.argv.length !== 4) {
  console.error('Usage: node tests/browser/redis-session.cjs http://127.0.0.1:PORT_A http://127.0.0.1:PORT_B');
  process.exit(2);
}

const documentA = baseA + '/swagger/Demov1/swagger.json';
const documentB = baseB + '/swagger/Demov1/swagger.json';
const indexA = baseA + '/docs/index.html';
const indexB = baseB + '/docs/index.html';
const loginB = baseB + '/docs/login.html';

let stage = 'launch';
let browser;

async function documentStatus(context, url) {
  const response = await context.request.get(url);
  return response.status();
}

async function assertDocumentStatus(context, url, expected, label) {
  const status = await documentStatus(context, url);
  assert.equal(status, expected, `${label}: expected ${expected}, got ${status}`);
  return status;
}

// 新 context 回放内存中的 Cookie，并检查 A、B 两端文档状态；关闭失败也不能跳过收尾。
async function replayDocuments(cookies, expected, label) {
  const context = await browser.newContext();
  try {
    await context.addCookies(cookies);
    return {
      a: await assertDocumentStatus(context, documentA, expected, `${label} A document`),
      b: await assertDocumentStatus(context, documentB, expected, `${label} B document`)
    };
  } finally {
    await context.close();
  }
}

(async () => {
  browser = await chromium.launch({ channel: process.env.BROWSER_CHANNEL || undefined, headless: true });
  // 只记录类别，不保存或打印 console 文本，避免把凭据带进日志。
  const browserErrors = [];

  // 匿名访问两台宿主的文档都必须被拒绝。
  stage = 'anonymous-documents';
  let anonymous = await browser.newContext();
  try {
    const anonymousA = await assertDocumentStatus(anonymous, documentA, 401, 'anonymous A document');
    const anonymousB = await assertDocumentStatus(anonymous, documentB, 401, 'anonymous B document');
    await anonymous.close();
    anonymous = null;

    stage = 'login-A';
    const context = await browser.newContext({ viewport: { width: 1365, height: 900 } });
    const page = await context.newPage();
    page.on('pageerror', () => browserErrors.push('pageerror'));
    page.on('console', message => {
      if (message.type() === 'error' || message.type() === 'warning') {
        browserErrors.push(`console-${message.type()}`);
      }
    });

    await page.goto(indexA);
    assert.equal(page.url(), baseA + '/docs/login.html', 'A docs should require login');
    await page.locator('[name="userName"]').fill('swagger');
    await page.locator('[name="password"]').fill('swagger-demo');
    await page.locator('button[type="submit"]').click();
    await page.waitForURL(indexA);
    await page.locator('.opblock').first().waitFor();
    assert.equal(new URL(page.url()).pathname, '/docs/index.html', 'A login should reach the UI');

    // 同一 context 的 Cookie 对 B 的文档和 UI 都应有效，不能再被重定向去登录。
    stage = 'shared-cookie-B-document';
    const sharedB = await assertDocumentStatus(context, documentB, 200, 'B document after A login');
    stage = 'shared-cookie-B-ui';
    await page.goto(indexB);
    assert.equal(page.url(), indexB, 'B UI should not redirect to login');
    await page.locator('.opblock').first().waitFor();

    stage = 'save-cookies';
    const savedCookies = await context.cookies();
    assert.ok(savedCookies.some(cookie => cookie.name === 'SWAGGER_AUTH_COOKIE'), 'auth cookie should exist');
    const cookieCount = savedCookies.length;

    // 退出前用保存的 Cookie 新建上下文回放，证明这份 Cookie 本身在 A、B 都可用。
    stage = 'replay-before-logout';
    const replayBeforeLogout = await replayDocuments(savedCookies, 200, 'before logout');

    // 在 B 的真实 UI 退出；共享会话吊销后，保存的旧 Cookie 对 A、B 都应失效。
    stage = 'logout-B';
    await page.locator('button.swagger-logout').click();
    await page.waitForURL(loginB);
    assert.equal(new URL(page.url()).pathname, '/docs/login.html', 'B logout should reach login');

    stage = 'replay-after-logout';
    const replayAfterLogout = await replayDocuments(savedCookies, 401, 'after logout');

    stage = 'browser-errors';
    assert.deepEqual(browserErrors, [], 'unexpected browser errors: ' + browserErrors.join(', '));

    console.log(JSON.stringify({
      result: 'BROWSER_PASS',
      anonymous: { a: anonymousA, b: anonymousB },
      sharedCookie: { bDocumentAfterALogin: sharedB, bUiNoRelogin: true, cookieCount },
      replayBeforeLogout,
      logoutB: true,
      replayAfterLogout,
      browserErrors: browserErrors.length
    }));
  } catch (error) {
    if (anonymous) await anonymous.close().catch(() => {});
    throw error;
  } finally {
    if (browser) await browser.close().catch(() => {});
  }
})().catch(error => {
  console.error(JSON.stringify({ result: 'BROWSER_FAIL', stage, error: error.message }));
  process.exitCode = 1;
});
