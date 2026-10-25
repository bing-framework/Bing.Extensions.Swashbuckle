const assert = require('node:assert/strict');

// 使用示例实际交付的 Swagger UI/存储脚本，仅模拟文档和 OAuth token 服务。
module.exports = async function verifyOAuthStorage(context, base, mode, out) {
 const page = await context.newPage();
 const errors = [];
 page.on('pageerror', error => errors.push(error.message));
 page.on('console', message => {
  if (message.type() === 'error' || message.type() === 'warning') errors.push(message.text());
 });
 let tokenRequests = 0;
 let holdNextToken = false;
 let pendingTokenRequest = null;
 const prefix = '/__oauth-storage__';
 const schema = { type: 'oauth2', flows: { clientCredentials: { tokenUrl: base + prefix + '/token', scopes: { read: 'Read' } } } };
 const makeSpec = version => ({ openapi: '3.0.1', info: { title: 'OAuth storage regression', version },
  servers: [{ url: base }], components: { securitySchemes: { OAuth: schema, Bearer: { type: 'http', scheme: 'bearer' } } },
  paths: { [prefix + '/echo']: { get: { security: [{ OAuth: ['read'] }], responses: { 200: { description: 'OK' } } } } }
 });
 try {
  await page.route(base + prefix + '/**', async route => {
   const pathname = new URL(route.request().url()).pathname;
   if (pathname.endsWith('.json')) return route.fulfill({ json: makeSpec(pathname.includes('v2') ? '2' : '1') });
   if (pathname.endsWith('/token')) {
    assert.equal(route.request().headers()['x-oauth-probe'], 'preserved');
    tokenRequests++;
    if (holdNextToken) {
     holdNextToken = false;
     pendingTokenRequest = route;
     return;
    }
    return route.fulfill({ json: { access_token: 'oauth-' + tokenRequests, token_type: 'bearer' } });
   }
   if (pathname.endsWith('/echo')) return route.fulfill({ json: { authorization: route.request().headers().authorization } });
   return route.fulfill({ contentType: 'text/html; charset=utf-8', body: `<!doctype html><meta charset="UTF-8"><title>OAuth storage regression</title>
    <link rel="stylesheet" href="/docs/swagger-ui.css"><div id="swagger-ui"></div>
    <script src="/docs/swagger-ui-bundle.js"></script><script src="/docs/resources?name=authorization-storage.js"></script>
    <script>
     const config = { dom_id: '#swagger-ui', url: '${prefix}/v1.json', validatorUrl: null,
      token_storage_cache_type: '${mode}', token_storage_security_definitions: ['OAuth', 'Bearer'],
      plugins: [SwaggerUIBundle.plugins.DownloadUrl],
      requestInterceptor: async request => { request.headers['X-OAuth-Probe'] = 'preserved'; return request; },
      onComplete: async () => { window.ready = true; return 'callback-result'; }
     };
     BingSwaggerAuthorization(config, window);
     config.plugins.push(function () {
      return { statePlugins: { auth: { wrapActions: {
       authorizeOauth2: original => function () {
        const finish = value => { window.__oauthActionCompletions = (window.__oauthActionCompletions || 0) + 1; return value; };
        const fail = error => { window.__oauthActionCompletions = (window.__oauthActionCompletions || 0) + 1; throw error; };
        const result = original.apply(this, arguments);
        return result && typeof result.then === 'function' ? result.then(finish, fail) : finish(result);
       }
      }}}};
     });
     window.ui = SwaggerUIBundle(config);
    </script>` });
  });
  await page.goto(base + prefix + '/index.html');
  await page.waitForFunction(() => window.ready && window.ui.getSystem().authSelectors.definitionsToAuthorize().size > 0);
  assert.equal(await page.title(), 'OAuth storage regression');
  assert.equal(await page.locator('.opblock').count(), 1);
  async function authorizeOAuth() {
   await page.evaluate(() => {
    const system = window.ui.getSystem();
    const definition = system.authSelectors.definitionsToAuthorize().find(item => item.has('OAuth')).get('OAuth');
    system.authActions.authorizeApplication({ name: 'OAuth', schema: definition, scopes: ['read'], clientId: 'demo', clientSecret: 'test-only' });
   });
  }
  async function waitForPendingToken() {
   const deadline = Date.now() + 10000;
   while (!pendingTokenRequest) {
    if (Date.now() > deadline) throw new Error('missing delayed OAuth token request');
    await new Promise(resolve => setTimeout(resolve, 20));
   }
   const request = pendingTokenRequest;
   pendingTokenRequest = null;
   return request;
  }
  async function storedOAuthRecord() {
   return page.evaluate(mode => {
    const store = mode === 'Session' ? sessionStorage : localStorage;
    const activeDocument = new URL(window.ui.getSystem().specSelectors.url(), window.location.href).href;
    const uiPath = window.location.pathname.replace(/index\.html$/, '');
    const key = 'bing.swagger.authorization.v3:' + JSON.stringify([uiPath, activeDocument, 'OAuth']);
    const raw = store.getItem(key);
    return raw ? { key, record: JSON.parse(raw) } : null;
   }, mode);
  }
  async function managedOAuthRecords() {
   return page.evaluate(mode => {
    const store = mode === 'Session' ? sessionStorage : localStorage;
    return Object.keys(store)
     .filter(key => key.startsWith('bing.swagger.authorization.v3:') && key.includes('__oauth-storage__') && key.endsWith(',\"OAuth\"]'))
     .map(key => ({ key, record: JSON.parse(store.getItem(key)) }));
   }, mode);
  }
  function assertNoRawCredentials(records) {
   const forbidden = /^(clientsecret|client_secret|password|passwd)$/i;
   function check(value) {
    if (!value || typeof value !== 'object') return;
    for (const [key, child] of Object.entries(value)) {
     assert.equal(forbidden.test(key), false, 'persistent authorization contains raw credential field ' + key);
     check(child);
    }
   }
   records.forEach(check);
  }
  async function authorizeBearer() {
   await page.evaluate(() => {
    const system = window.ui.getSystem();
    system.authActions.authorize({ Bearer: { name: 'Bearer', schema: system.specSelectors.securityDefinitions().get('Bearer'), value: 'ordinary' } });
   });
  }
  async function switchDocument(version) {
   await page.evaluate(url => {
    const system = window.ui.getSystem();
    system.specActions.updateUrl(url);
    system.specActions.download(url);
   }, prefix + '/v' + version + '.json');
   await page.waitForFunction(version => window.ui.getSystem().specSelectors.specJson().getIn(['info', 'version']) === version, version);
  }
  await authorizeOAuth();
  await page.waitForFunction(() => window.ui.getSystem().authSelectors.authorized().getIn(['OAuth', 'token', 'access_token']) === 'oauth-1');
  assert.ok(await page.evaluate(mode => Object.keys(mode === 'Session' ? sessionStorage : localStorage).some(key => key.includes('__oauth-storage__') && key.includes('OAuth')), mode));
  let savedOAuth = await storedOAuthRecord();
  assert.ok(savedOAuth);
  assert.equal(savedOAuth.record.auth.token.access_token, 'oauth-1');
  assertNoRawCredentials([savedOAuth.record]);
  await page.evaluate(mode => {
   const store = mode === 'Session' ? sessionStorage : localStorage;
   const activeDocument = new URL(window.ui.getSystem().specSelectors.url(), window.location.href).href;
   const uiPath = window.location.pathname.replace(/index\.html$/, '');
   const key = 'bing.swagger.authorization.v3:' + JSON.stringify([uiPath, activeDocument, 'OAuth']);
   const record = JSON.parse(store.getItem(key));
   record.auth.clientSecret = 'legacy-test-secret';
   record.auth.password = 'legacy-test-password';
   store.setItem(key, JSON.stringify(record));
  }, mode);
  await page.reload();
  await page.waitForFunction(() => window.ui?.getSystem().authSelectors.authorized().getIn(['OAuth', 'token', 'access_token']) === 'oauth-1');
  assert.equal(await page.evaluate(() => window.ui.getSystem().authSelectors.authorized().getIn(['OAuth', 'schema', 'flow'])), 'clientCredentials');
  savedOAuth = await storedOAuthRecord();
  assert.ok(savedOAuth);
  assert.equal(savedOAuth.record.auth.token.access_token, 'oauth-1');
  assertNoRawCredentials((await managedOAuthRecords()).map(item => item.record));
  const operation = page.locator('.opblock');
  await operation.locator('.opblock-summary').click();
  await operation.locator('.try-out__btn').click();
  const echoed = page.waitForResponse(response => response.url().endsWith(prefix + '/echo'));
  await operation.locator('button.execute').click();
  assert.equal((await (await echoed).json()).authorization, 'Bearer oauth-1');
  await switchDocument('2');
  assert.equal(await page.evaluate(() => window.ui.getSystem().authSelectors.authorized().has('OAuth')), false);
  await authorizeOAuth();
  await page.waitForFunction(() => window.ui.getSystem().authSelectors.authorized().getIn(['OAuth', 'token', 'access_token']) === 'oauth-2');
  await switchDocument('1');
  await page.waitForFunction(() => window.ui.getSystem().authSelectors.authorized().getIn(['OAuth', 'token', 'access_token']) === 'oauth-1');
  await authorizeBearer();
  await page.evaluate(() => window.ui.getSystem().authActions.logout(['OAuth']));
  assert.equal(await page.evaluate(() => window.ui.getSystem().authSelectors.authorized().getIn(['Bearer', 'value'])), 'ordinary');
  await page.reload();
  await page.waitForFunction(() => window.ready);
  assert.equal(await page.evaluate(() => window.ui.getSystem().authSelectors.authorized().has('OAuth')), false);
  await switchDocument('2');
  await page.waitForFunction(() => window.ui.getSystem().authSelectors.authorized().getIn(['OAuth', 'token', 'access_token']) === 'oauth-2');
  await authorizeBearer();
  holdNextToken = true;
  const oauthActionCompletions = await page.evaluate(() => window.__oauthActionCompletions || 0);
  await page.evaluate(() => {
   const system = window.ui.getSystem();
   const definition = system.authSelectors.definitionsToAuthorize().find(item => item.has('OAuth')).get('OAuth');
   system.authActions.authorizeApplication({ name: 'OAuth', schema: definition, scopes: ['read'], clientId: 'demo', clientSecret: 'test-only' });
  });
  const lateTokenRequest = await waitForPendingToken();
  const delayedTokenResponse = page.waitForResponse(response => response.url().endsWith(prefix + '/token'));
  await page.evaluate(() => window.ui.getSystem().authActions.logout(['OAuth']));
  assert.equal(await page.evaluate(() => window.ui.getSystem().authSelectors.authorized().has('OAuth')), false);
  assert.equal((await storedOAuthRecord()), null);
  assert.equal(await page.evaluate(() => window.ui.getSystem().authSelectors.authorized().getIn(['Bearer', 'value'])), 'ordinary');
  await lateTokenRequest.fulfill({ json: { access_token: 'oauth-late', token_type: 'bearer' } });
  await delayedTokenResponse;
  await page.waitForFunction(previous => (window.__oauthActionCompletions || 0) > previous, oauthActionCompletions);
  assert.equal(await page.evaluate(() => window.ui.getSystem().authSelectors.authorized().has('OAuth')), false);
  assert.equal((await storedOAuthRecord()), null);
  assert.equal(await page.evaluate(() => window.ui.getSystem().authSelectors.authorized().getIn(['Bearer', 'value'])), 'ordinary');
  await authorizeOAuth();
  await page.waitForFunction(() => window.ui.getSystem().authSelectors.authorized().getIn(['OAuth', 'token', 'access_token']) === 'oauth-4');
  assert.equal(await page.evaluate(() => window.ui.getSystem().authSelectors.authorized().getIn(['Bearer', 'value'])), 'ordinary');
  assert.deepEqual(errors, []);
  await page.screenshot({ path: out + 'swagger-oauth-' + mode + '.png' });
  assert.equal(tokenRequests, 4);
  return { result: 'OAUTH_PASS', mode, tokenRequests, refresh: true, requestHeader: 'Bearer oauth-1', documentIsolation: true, individualLogout: true, lateLogout: true, noPersistedRawCredentials: true, consoleErrors: errors.length };
 } catch (error) {
  await page.screenshot({ path: out + 'failure-oauth-' + mode + '.png' });
  error.message += '\nOAuth page errors: ' + JSON.stringify(errors) + '\nState: ' + JSON.stringify(await page.evaluate(() => ({
   ready: window.ready, bundle: typeof SwaggerUIBundle, storage: typeof BingSwaggerAuthorization,
   spec: window.ui?.getSystem().specSelectors.specJson().toJS(), errors: window.ui?.getSystem().errSelectors.allErrors().toJS()
  })));
  throw error;
 } finally { await page.close(); }
};
