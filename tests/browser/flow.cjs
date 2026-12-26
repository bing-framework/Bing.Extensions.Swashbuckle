const { chromium } = require('playwright');
const assert = require("node:assert/strict");
const path = require('node:path');
const fs = require('node:fs');
const base = process.argv[2] || "http://127.0.0.1:5187";
const mode = process.argv[3] || "Session";
const out = path.resolve(__dirname, '../../artifacts/browser') + path.sep;
fs.mkdirSync(out, { recursive: true });
(async () => {
 const browser = await chromium.launch({ channel: process.env.BROWSER_CHANNEL || undefined, headless: true });
 let page;
 const errors=[];
 try {
  const context = await browser.newContext({ viewport: { width: 1365, height: 900 } });
  page = await context.newPage();
  const expectedLoginErrors=[];
  let testingInvalidLogin = false;
  page.on('pageerror', e => errors.push(e.message));
  page.on('console', m => {
   if (m.type() !== 'error' && m.type() !== 'warning') return;
   if (testingInvalidLogin && m.type() === 'error' && m.text().includes('401 (Unauthorized)') && m.location().url.startsWith(base + '/docs/login.html'))
    expectedLoginErrors.push(m.text());
   else errors.push(m.text());
  });
  await page.goto(base+"/docs/index.html");
  assert.equal(page.url(),base+"/docs/login.html");
  await page.locator('[name="userName"]').fill('incorrect-user');
  await page.locator('[name="password"]').fill('incorrect-password');
  testingInvalidLogin = true;
  const invalidLogin = page.waitForResponse(r => r.url() === base + '/docs/login.html' && r.request().method() === 'POST');
  await page.locator('button[type="submit"]').click();
  assert.equal((await invalidLogin).status(), 401);
  await page.locator('[role="alert"]').filter({ hasText: '用户名或密码错误' }).waitFor();
  assert.equal(await page.locator('[name="userName"]').inputValue(), 'incorrect-user');
  assert.equal(await page.locator('[name="password"]').inputValue(), '');
  await page.screenshot({ path: out + `swagger-login-error-${mode}.png` });
  testingInvalidLogin = false;
  await page.locator('[name="userName"]').fill("swagger");
  await page.locator('[name="password"]').fill("swagger-demo");
  await page.locator('button[type="submit"]').click();
  await page.waitForURL("**/docs/index.html");
  await page.locator('.opblock').first().waitFor();
  assert.equal(await page.title(), ".NET 10 Swagger 示例");
  await page.waitForFunction(()=>window.swaggerDemoReady===true);
  // 实际示例的每个入口都必须可读取，不能只验收默认 Controller 文档。
  const documentUrls = await page.evaluate(() => window.ui.getConfigs().urls.map(item => item.url));
  const checkedDocuments = [];
  for (const url of documentUrls) {
   const documentResponse = await context.request.get(new URL(url, page.url()).href);
   assert.equal(documentResponse.status(), 200, `Swagger document failed: ${url}`);
   const document = await documentResponse.json();
   if (url.includes('/Minimalv1/')) {
    assert.ok(document.paths['/api/v1/minimal/items/{id}'].get.responses['404']);
    assert.ok(document.paths['/api/v1/minimal/items/{id}'].get.responses['200'].content['application/json'].examples);
    assert.ok(document.paths['/api/v1/minimal/items'].post.requestBody.content['application/json'].examples.disabled);
    assert.equal(document.paths['/api/v1/minimal/upload'].post.responses['200'].content['application/json'].schema.$ref, '#/components/schemas/MinimalUploadResponse');
   }
   if (url.includes('/Minimalv2/')) assert.ok(document.paths['/api/v2/minimal/items/{id}']);
   checkedDocuments.push(url);
  }
  assert.ok(checkedDocuments.some(url => url.includes('/Minimalv1/')));
  assert.ok(checkedDocuments.some(url => url.includes('/Minimalv2/')));
  await page.locator('.auth-wrapper button.authorize').click();
  await page.locator('#auth-bearer-value').fill('demo-bearer');
  await page.locator('.auth-container').filter({has:page.locator('#auth-bearer-value')}).locator('button.authorize').click();
  await page.locator('#api_key_value').fill('demo-query-key');
  await page.locator('.auth-container').filter({has:page.locator('#api_key_value')}).locator('button.authorize').click();
  await page.locator('.dialog-ux button.btn-done').first().click();
  const operation = route => page.locator('.opblock').filter({has:page.locator(`.opblock-summary [data-path="${route}"]`)});
  const echoBlock = operation('/api/v1/demo/echo');
  await echoBlock.locator('.opblock-summary').click();
  await echoBlock.locator('.try-out__btn').click();
  const responsePromise = page.waitForResponse(r=>r.url().includes('/api/v1/demo/echo'));
  await echoBlock.locator('button.execute').click();
  const response = await responsePromise;
  assert.equal(response.status(),200);
  const echo=await response.json();
  assert.equal(echo.authorization,'Bearer demo-bearer');
  assert.equal(echo.apiKey,'demo-query-key');
  assert.equal(echo.customHeader,'custom-interceptor');
  const state = await page.evaluate(()=>({session:Object.keys(sessionStorage),local:Object.keys(localStorage)}));
  const selected = mode==='Session' ? state.session : state.local;
  const other = mode==='Session' ? state.local : state.session;
  assert.equal(selected.filter(k=>k.startsWith('bing.swagger.authorization.v3:')).length,2);
  assert.equal(other.length,0);
  await page.screenshot({path:out+`swagger-try-it-out-${mode}.png`});
  await page.reload();
  await page.waitForFunction(()=>window.ui?.getSystem().authSelectors.authorized().get('Bearer')?.get('value')==='demo-bearer');
  await page.waitForFunction(()=>window.ui?.getSystem().authSelectors.authorized().get('QueryKey')?.get('value')==='demo-query-key');
  // 文档切换不共享同名方案；切回原文档才恢复其凭据。
  const documents = page.locator('.download-url-wrapper select');
  const originalDoc = await documents.inputValue();
  const v2Doc = await documents.locator('option').evaluateAll(options => options.find(option => option.value.includes('/Demov2/')).value);
  await documents.selectOption(v2Doc);
  await operation('/api/v2/demo/echo').waitFor();
  await page.waitForFunction(()=>window.ui.getSystem().authSelectors.authorized().size===0);
  await documents.selectOption(originalDoc);
  await operation('/api/v1/demo/echo').waitFor();
  await page.waitForFunction(()=>window.ui.getSystem().authSelectors.authorized().get('QueryKey')?.get('value')==='demo-query-key');
  // 多示例选择改变真正发送的 JSON，而不只是改变文档展示。
  const createItem = operation('/api/v1/demo/items');
  await createItem.locator('.opblock-summary').click();
  await createItem.locator('.opblock-section-request-body .examples-select select').selectOption('disabled');
  await createItem.locator('.try-out__btn').click();
  const itemPromise = page.waitForResponse(r=>r.url().includes('/api/v1/demo/items') && r.request().method()==='POST');
  await createItem.locator('button.execute').click();
  const itemResponse = await itemPromise;
  assert.equal(itemResponse.status(),200);
  const item = await itemResponse.json();
  assert.equal(item.name,'停用商品');
  assert.equal(item.state,-1);
  await page.screenshot({path:out+`swagger-examples-${mode}.png`});
  await page.locator('.auth-wrapper button.authorize').click();
  await page.locator('.auth-container').filter({hasText:'Bearer'}).locator('button').filter({hasText:'Logout'}).click();
  assert.equal(await page.evaluate(()=>window.ui.getSystem().authSelectors.authorized().get('QueryKey').get('value')),'demo-query-key');
  const oneRemaining = await page.evaluate(mode=>Object.keys(mode==='Session' ? sessionStorage : localStorage),mode);
  assert.equal(oneRemaining.length,1);
  await page.locator('.auth-container').filter({hasText:'QueryKey'}).locator('button').filter({hasText:'Logout'}).click();
  const afterLogout = await page.evaluate(mode=>Object.keys(mode==='Session' ? sessionStorage : localStorage),mode);
  assert.equal(afterLogout.length,0);
  await page.locator('.dialog-ux button.btn-done').first().click();
  // 可选上传允许不选文件，保留 note 表单字段。
  const uploadBlock = operation('/api/v1/demo/upload');
  await uploadBlock.locator('.opblock-summary').click();
  await uploadBlock.locator('.try-out__btn').click();
  const uploadPromise = page.waitForResponse(r=>r.url().includes('/api/v1/demo/upload'));
  await uploadBlock.locator('button.execute').click();
  const upload = await uploadPromise;
  assert.equal(upload.status(),200);
  assert.equal((await upload.json()).length,0);
  // 切到真实 Minimal 文档执行可选上传，验证命名响应 DTO 与实际 HTTP 一致。
  const minimalDoc = checkedDocuments.find(url => url.includes('/Minimalv1/'));
  await documents.selectOption(minimalDoc);
  const minimalUpload = operation('/api/v1/minimal/upload');
  await minimalUpload.locator('.opblock-summary-path__deprecated').waitFor();
  await page.locator('.auth-wrapper button.authorize').click();
  await page.locator('#auth-bearer-value').fill('demo-bearer');
  await page.locator('.auth-container').filter({has:page.locator('#auth-bearer-value')}).locator('button.authorize').click();
  await page.locator('.dialog-ux button.btn-done').first().click();
  await minimalUpload.locator('.opblock-summary').click();
  await minimalUpload.locator('.try-out__btn').click();
  const minimalUploadPromise = page.waitForResponse(r=>r.url().includes('/api/v1/minimal/upload'));
  await minimalUpload.locator('button.execute').click();
  const minimalUploadResponse = await minimalUploadPromise;
  assert.equal(minimalUploadResponse.status(),200);
  assert.equal((await minimalUploadResponse.json()).fileName,null);
  const oauth = await require('./oauth-storage.cjs')(context, base, mode, out);
  await page.setViewportSize({width:390,height:844});
  await page.screenshot({path:out+`swagger-mobile-${mode}.png`});
  const oldCookies=await context.cookies();
  await page.locator('button.swagger-logout').click();
  await page.waitForURL('**/docs/login.html');
  const replay = await browser.newContext();
  await replay.addCookies(oldCookies);
  const denied = await replay.request.get(base+'/swagger/Demov1/swagger.json');
  assert.equal(denied.status(),401);
  await replay.close();
  assert.deepEqual(errors,[]);
  const result = {result:'BROWSER_PASS',mode,echo,item,checkedDocuments,minimalUpload:true,oauth,documentIsolation:true,individualLogout:true,storage:state,logoutReplay:denied.status(),consoleErrors:errors.length,expectedUnauthorizedLogin:expectedLoginErrors.length,viewports:['1365x900','390x844']};
  fs.writeFileSync(out + `result-${mode}.json`, JSON.stringify(result, null, 2));
  console.log(JSON.stringify(result));
 } catch (error) {
  if (page) {
   await page.screenshot({path:out+`failure-${mode}.png`});
   fs.writeFileSync(out+`failure-${mode}.html`, await page.content());
   fs.writeFileSync(out+`failure-${mode}.json`, JSON.stringify({error:error.message,console:errors},null,2));
  }
  throw error;
 } finally {await browser.close();}
})().catch(e=>{console.error(e);process.exitCode=1;});
