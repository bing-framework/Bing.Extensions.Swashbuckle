'use strict';
const assert = require('node:assert/strict');
const { chromium } = require('playwright');

const input = process.argv[2];
if (!input) {
  console.error('usage: node tests/browser/aggregation-discovery.cjs http://127.0.0.1:<port>/gateway');
  process.exit(2);
}
const base = input.replace(/\/+$/, '');
const baseUrl = new URL(base);
assert.equal(baseUrl.hostname, '127.0.0.1', 'Only 127.0.0.1 is allowed');
assert.ok(['http:', 'https:'].includes(baseUrl.protocol), 'Only HTTP(S) is allowed');
const origin = baseUrl.origin;
const openApi31 = process.argv[3] === '3.1';
const yaml31 = process.argv[3] === 'yaml31';
const swagger2 = process.argv[3] === 'swagger2';
const target = path => base + path;
const hasPath = (document, path) => Object.prototype.hasOwnProperty.call(document.paths || {}, path);
const noStore = response => assert.ok((response.cacheControl || '').toLowerCase().includes('no-store'),
  `Expected no-store for ${response.url}, got ${response.cacheControl}`);
const itemSchema = (document, path) =>
  document.paths?.[path]?.get?.responses?.['200']?.content?.['application/json']?.schema;
const assertUnsignedLongMaximum = (body, label) => {
  const token = '18446744073709551615';
  const matches = body.match(new RegExp(`"maximum"\\s*:\\s*${token}(?=\\s*[,}])`, 'g')) || [];
  assert.equal(matches.length, 1,
    `${label} must serialize id.maximum as the unquoted ${token} token exactly once`);
  assert.ok(new RegExp(`"id"\\s*:\\s*\\{[^{}]*"maximum"\\s*:\\s*${token}(?=\\s*[,}])`).test(body),
    `${label} must attach the unquoted ${token} maximum to properties.id`);
};
const assertOpenApi31Merged = (document, body) => {
  assert.match(document.openapi, /^3\.1\./, 'Merged document must use OpenAPI 3.1.x');

  const mergedItemSchema = itemSchema(document, '/shop/items');
  assert.equal(mergedItemSchema?.$ref, '#/components/schemas/orders.Item',
    'Merged /shop/items must reference orders.Item');
  assert.equal(mergedItemSchema?.description, 'item payload',
    'Merged /shop/items schema must keep its description');

  const mergedItem = document.components?.schemas?.['orders.Item'];
  assert.deepEqual(mergedItem?.properties?.id?.type, ['integer', 'null'],
    'Merged orders.Item properties.id.type must allow null');
  assert.equal(mergedItem?.properties?.kind?.const, 'order',
    'Merged orders.Item properties.kind.const must be order');
  assertUnsignedLongMaximum(body, 'Merged document');

  assert.deepEqual(document.paths?.['/shop/items']?.get?.security?.[0]?.['orders.Bearer'], [],
    'Merged /shop/items must expose the orders.Bearer security requirement');
};

(async () => {
  let browser;
  const pageErrors = [];
  const requests = [];
  try {
    browser = await chromium.launch({ headless: true,
      ...(process.env.BROWSER_CHANNEL ? { channel: process.env.BROWSER_CHANNEL } : {}) });
    const page = await (await browser.newContext()).newPage();
    page.on('pageerror', error => pageErrors.push(error.message));
    page.on('request', request => { if (/^https?:/i.test(request.url())) requests.push(request.url()); });

    await page.goto(target('/probe'), { waitUntil: 'domcontentloaded' });
    const get = (path, identity) => page.evaluate(async ({ url, identity }) => {
      const response = await fetch(url, { cache: 'no-store', signal: AbortSignal.timeout(10000),
        headers: identity ? { 'X-Test-Identity': identity } : {} });
      return { url, status: response.status, cacheControl: response.headers.get('cache-control'),
        contentType: response.headers.get('content-type'), body: await response.text() };
    }, { url: target(path), identity });

    const independent = await get('/swagger/aggregation/orders', 'read');
    assert.equal(independent.status, 200, 'Independent document must be readable');
    noStore(independent);
    let independentDocument;
    if (yaml31) {
      assert.equal((independent.contentType || '').split(';')[0].trim().toLowerCase(), 'application/yaml',
        'Independent document must be served as application/yaml');
      assert.ok(independent.body.includes('openapi: 3.1.0'), 'Independent YAML must declare openapi: 3.1.0');
      assert.ok(independent.body.includes('orders-new'), 'Independent YAML title must come from the current document');
      assert.ok(independent.body.includes('/api/items'), 'Independent YAML document must expose /api/items');
      assert.ok(independent.body.includes('18446744073709551615'),
        'Independent YAML document must keep the unsigned long maximum token');
    } else {
      independentDocument = JSON.parse(independent.body);
      assert.equal(independentDocument.info?.title, 'orders-new', 'Independent title must come from the current document');
      assert.ok(hasPath(independentDocument, '/api/items'), 'Independent document must expose /api/items');
    }

    const merged = await get('/swagger/merged.json', 'read');
    assert.equal(merged.status, 200, 'Merged document must be readable');
    noStore(merged);
    const mergedDocument = JSON.parse(merged.body);
    assert.ok(hasPath(mergedDocument, '/shop/items'), 'Merged document must expose /shop/items');
    assert.ok(!hasPath(mergedDocument, '/api/items'), 'Merged document must not leak /api/items');
    assert.equal(mergedDocument.servers?.[0]?.url, 'https://gateway.example.com/', 'Merged document must use the configured gateway server');
    assert.equal(mergedDocument['x-merged-sources']?.orders?.title, 'orders-new', 'Merged sources must report the current title');

    if (openApi31) {
      assert.match(independentDocument.openapi, /^3\.1\./, 'Independent document must use OpenAPI 3.1.x');

      const sourceItemSchema = itemSchema(independentDocument, '/api/items');
      assert.equal(sourceItemSchema?.$ref, '#/components/schemas/Item',
        'Independent /api/items must reference Item');
      assert.equal(sourceItemSchema?.description, 'item payload',
        'Independent /api/items schema must keep its description');

      const sourceItem = independentDocument.components?.schemas?.Item;
      assert.deepEqual(sourceItem?.properties?.id?.type, ['integer', 'null'],
        'Independent Item properties.id.type must allow null');
      assert.equal(sourceItem?.properties?.kind?.const, 'order',
        'Independent Item properties.kind.const must be order');
      assertUnsignedLongMaximum(independent.body, 'Independent document');
      assertOpenApi31Merged(mergedDocument, merged.body);
    } else if (yaml31) {
      assertOpenApi31Merged(mergedDocument, merged.body);
      const mergedItem = mergedDocument.components?.schemas?.['orders.Item'];
      assert.equal(mergedItem?.properties?.code?.example, '0012',
        'Merged orders.Item properties.code.example must be the string 0012');
    } else if (swagger2) {
      assert.equal(independentDocument.swagger, '2.0', 'Independent document must use Swagger 2.0');
      assert.equal(independentDocument.paths?.['/api/items']?.get?.responses?.['200']?.schema?.$ref,
        '#/definitions/Item', 'Independent /api/items must reference #/definitions/Item');
      assert.equal(mergedDocument.openapi, '3.0.3', 'Merged document must use OpenAPI 3.0.3');
      assert.equal(mergedDocument.paths?.['/shop/items']?.get?.responses?.['200']?.content?.['application/json']?.schema?.$ref,
        '#/components/schemas/orders.Item', 'Merged /shop/items must reference orders.Item');
      assert.deepEqual(mergedDocument.paths?.['/shop/items']?.get?.security?.[0]?.['orders.Bearer'], [],
        'Merged /shop/items must expose the orders.Bearer security requirement');
      assertUnsignedLongMaximum(merged.body, 'Merged document');
    }

    const anonymous = await get('/swagger/aggregation/orders', null);
    assert.equal(anonymous.status, 401, 'Warm cache must not bypass authorization');
    const denied = await get('/swagger/merged.json', 'denied');
    assert.equal(denied.status, 403, 'Merged endpoint must enforce the policy');

    const external = requests.filter(url => new URL(url).origin !== origin);
    assert.deepEqual(external, [], 'Browser must not request external resources');
    assert.deepEqual(pageErrors, [], 'Page must not throw');
    console.log(`DISCOVERY_BROWSER_PASS independent=${independent.status} merged=${merged.status} anonymous=${anonymous.status} denied=${denied.status} external=${external.length} pageerrors=${pageErrors.length}${openApi31 ? ' openapi=3.1' : ''}${yaml31 ? ' format=yaml31' : ''}${swagger2 ? ' format=swagger2' : ''}`);
  } finally {
    if (browser) await browser.close();
  }
})().catch(error => { console.error(error); process.exitCode = 1; });
