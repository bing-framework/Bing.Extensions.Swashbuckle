'use strict';
const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const directory = path.resolve(process.env.BING_OPENAPI_OUTPUT || 'artifacts/openapi');

test('offline sample exports every group and version in all four formats', () => {
  for (const name of ['Demov1', 'Demov2', 'Minimalv1', 'Minimalv2', 'NoGroupv1', 'NoGroupv2']) {
    for (const extension of ['json', 'yaml', 'md', 'html'])
      assert.ok(fs.statSync(path.join(directory, `openapi-${name}.${extension}`)).size > 0);
    const doc = JSON.parse(fs.readFileSync(path.join(directory, `openapi-${name}.json`)));
    assert.ok(doc.openapi.startsWith('3.0.'));
    assert.equal(doc.servers[0].url, 'https://api.example.test');
    if (name.startsWith('Minimal')) assert.ok(Object.keys(doc.paths).some(route => route.includes('/minimal/items')));
  }
});

test('compiled cross-assembly XML and interface inheritdoc appear in the exported contract', () => {
  const doc = JSON.parse(fs.readFileSync(path.join(directory, 'openapi-Demov1.json')));
  const operation = doc.paths['/api/v1/documentation'].post;
  assert.equal(operation.operationId, 'DocumentationDescribe');
  assert.equal(operation.summary, '使用跨程序集接口注释生成操作说明。');
  assert.ok(operation.description.includes('DTO 的说明也由单独的 XML 文件提供'));
  assert.equal(operation.responses['200'].description, '成功返回文档说明。');
  assert.equal(doc.components.schemas.DocumentationRequest.description, '来自独立契约程序集的文档请求。');
  assert.ok(doc.components.schemas.DocumentationRequest.properties.name.description.includes('Contracts.xml'));
});
