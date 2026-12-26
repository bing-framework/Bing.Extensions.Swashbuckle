'use strict';
const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const startHost = require('../samples/start-host.cjs');

test('native .NET 10 emits both dialects from the same endpoints', async t => {
  const url = await startHost(t, 'dotnet', ['bin/Release/net10.0/Bing.Samples.OpenApi31.dll'],
    path.resolve('samples/Bing.Samples.OpenApi31'));
  for (const version of ['3.0', '3.1']) {
    const response = await fetch(url + '/openapi/' + version + '.json');
    assert.equal(response.status, 200);
    const doc = await response.json();
    const dir = path.resolve('artifacts/native-openapi', version);
    fs.mkdirSync(dir, { recursive: true });
    fs.writeFileSync(path.join(dir, 'openapi-native.json'), JSON.stringify(doc, null, 2) + '\n');
    await t.test(version, () => {
      assert.equal(doc.openapi.slice(0, 3), version);
      const schemas = doc.components.schemas;
      const model = schemas.Order;
      assert.ok(model.required.includes('id'));
      assert.ok(!model.required.includes('note'));
      const note = model.properties.note;
      if (version === '3.1') {
        assert.deepEqual(note.type.slice().sort(), ['null','string']);
        assert.equal(note.nullable, undefined);
      } else {
        assert.equal(note.type, 'string');
        assert.equal(note.nullable, true);
      }
      const get = doc.paths['/api/orders/{id}'].get;
      assert.equal(get.operationId, 'GetOrder');
      assert.equal(get.deprecated, true);
      assert.equal(get['x-successor-version'], 'v2');
      assert.equal(get['x-sunset'], '2030-01-01T00:00:00Z');
      assert.equal(get['x-version-links'][0].href, 'https://example.test/migrate');
      assert.deepEqual(get.security, [{ Bearer: [] }]);
      assert.equal(doc.components.securitySchemes.Bearer.scheme, 'bearer');
      if (version === '3.1') {
        assert.deepEqual(model.properties.id.examples, [42]);
        assert.deepEqual(doc, require('./native31.fixture.json'));
      } else assert.equal(model.properties.id.example, 42);
      const upload = doc.paths['/api/files'].post.requestBody.content['multipart/form-data'].schema;
      assert.deepEqual(upload.required, ['file']);
      assert.equal(upload.properties.file.$ref, '#/components/schemas/IFormFile');
      assert.equal(schemas.IFormFile.format, 'binary');
      assert.equal(schemas.Payment.discriminator.propertyName, 'kind');
      assert.equal(schemas.Payment.anyOf.length, 2);
      const page = get.responses[200].content['application/json'].schema;
      assert.ok(JSON.stringify(schemas[page.$ref.split('/').pop()]).includes('#/components/schemas/Order'));
    });
  }
  assert.equal((await fetch(url + '/api/orders/42')).status, 401);
  const form = new FormData();
  form.append('file', new Blob(['abc']), 'order.txt');
  const upload = await fetch(url + '/api/files', { method: 'POST', body: form });
  assert.equal(upload.status, 200);
  assert.equal(await upload.json(), 3);
});
