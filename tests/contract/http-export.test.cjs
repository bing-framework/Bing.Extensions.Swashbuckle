'use strict';
const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const startHost = require('../samples/start-host.cjs');
const { contract } = require('../../eng/contract/parity.cjs');

const root = process.env.CONTRACT_ROOT || 'artifacts';
const groups = ['Demov1', 'Demov2', 'Minimalv1', 'Minimalv2', 'NoGroupv1', 'NoGroupv2'];

async function login(address) {
  const url = address + '/docs/login.html';
  const challenge = await fetch(url);
  const token = (await challenge.text()).match(/<input(?=[^>]*name="__RequestVerificationToken")[^>]*value="([^"]+)"/);
  assert.ok(token, 'missing login form token');
  const cookies = response => response.headers.getSetCookie().map(value => value.split(';')[0]).join('; ');
  const response = await fetch(url, {
    method: 'POST', redirect: 'manual', headers: { cookie: cookies(challenge) },
    body: new URLSearchParams({ userName: 'swagger', password: 'swagger-demo', __RequestVerificationToken: token[1] })
  });
  assert.equal(response.status, 302);
  return cookies(response);
}

// JSON 中超出安全范围的整数不能先被舍入后再比较。
function parse(text) {
  return JSON.parse(text, (_, value, context) =>
    typeof value === 'number' && !Number.isSafeInteger(value) && /^-?\d+$/.test(context.source)
      ? BigInt(context.source) : value);
}

for (const format of ['openapi','swagger2']) test(format + ' HTTP matches export', async t => {
  const cwd = path.resolve('samples/Bing.Samples.Api_v10');
  const address = await startHost(t, 'dotnet', ['bin/Release/net10.0/Bing.Samples.Api_v10.dll',
    '--export-swagger2', String(format === 'swagger2')], cwd);
  const cookie = await login(address);
  const directory = path.join(root, format);
  const output = path.join(root, 'contract-online', format);
  fs.mkdirSync(output, { recursive: true });
  assert.deepEqual(fs.readdirSync(directory).filter(f => f.endsWith('.json')).sort(),
    groups.map(group => 'openapi-' + group + '.json'));
  for (const group of groups) await t.test(group, async () => {
    const file = 'openapi-' + group + '.json';
    const response = await fetch(address + '/swagger/' + group + '/swagger.json', { headers: { cookie } });
    assert.equal(response.status, 200);
    const text = await response.text();
    const online = parse(text);
    fs.writeFileSync(path.join(output, file), text);
    assert.equal(Object.keys(online.paths).length === 0, group.startsWith('NoGroup'), group);
    const offline = parse(fs.readFileSync(path.join(directory, file), 'utf8'));
    if (group.startsWith('Minimal')) {
      const v1 = group === 'Minimalv1';
      const operation = online.paths[`/api/v${v1 ? 1 : 2}/minimal/items/{id}`].get;
      assert.equal(!!operation.deprecated, v1);
      assert.equal(operation['x-sunset'], v1 ? '2030-01-01T00:00:00Z' : undefined);
      assert.equal(operation['x-successor-version'], v1 ? 'v2' : undefined);
      assert.equal(operation['x-version-links']?.[0].href, v1 ? 'https://api.example.test/migrate/v2' : undefined);
    }
    assert.deepEqual(contract(online), contract(offline));
  });
});
