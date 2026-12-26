'use strict';
const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');
const { check } = require('../../eng/contract/check.cjs');
const fixture = path.join(__dirname, 'fixtures/base.json');

function run(t, mutate, compare = true) {
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'swagger-contract-'));
  t.after(() => fs.rmSync(dir, { recursive: true, force: true }));
  const doc = JSON.parse(fs.readFileSync(fixture));
  mutate(doc);
  const current = path.join(dir, 'current.json');
  fs.writeFileSync(current, JSON.stringify(doc));
  return check({ current, baseline: compare ? fixture : undefined, output: path.join(dir, 'reports') });
}

test('documentation-only change is compatible; fixture baseline stays immutable', t => {
  const before = fs.readFileSync(fixture, 'utf8');
  const result = run(t, doc => { doc.info.description = 'New documentation'; });
  assert.equal(result.passed, true);
  assert.equal(result.compatibility, 'PASS');
  assert.equal(fs.readFileSync(fixture, 'utf8'), before);
});

for (const [name, mutate] of [
  ['removed operation', doc => { delete doc.paths['/items']; }],
  ['new required request property', doc => { doc.paths['/items'].post.requestBody.content['application/json'].schema.required.push('note'); }],
  ['removed accepted enum value', doc => { doc.paths['/items'].post.requestBody.content['application/json'].schema.properties.state.enum = ['active']; }]
]) {
  test(`blocks ${name}`, t => {
    const result = run(t, mutate);
    assert.equal(result.lint[0].exitCode, 0);
    assert.equal(result.compatibility, 'FAIL');
    assert.equal(result.passed, false);
    assert.notEqual(result.breaking[0].exitCode, 0);
    assert.ok(JSON.parse(fs.readFileSync(result.breaking[0].report)).length > 0);
  });
}

test('lint rejects undefined security schemes and missing operationIds without inventing a baseline', t => {
  const result = run(t, doc => {
    doc.paths['/items'].post.security = [{ MissingScheme: [] }];
    delete doc.paths['/health'].get.operationId;
  }, false);
  assert.equal(result.passed, false);
  assert.equal(result.compatibility, 'NOT_RUN_NO_BASELINE');
  const codes = JSON.parse(fs.readFileSync(result.lint[0].report)).map(item => item.code);
  assert.ok(codes.includes('oas3-operation-security-defined'));
  assert.ok(codes.includes('operation-operationId'));
});

test('directory comparison detects a removed document and lints added documents', t => {
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'swagger-contract-directory-'));
  t.after(() => fs.rmSync(dir, { recursive: true, force: true }));
  const baseline = path.join(dir, 'baseline');
  const current = path.join(dir, 'current');
  fs.mkdirSync(baseline); fs.mkdirSync(current);
  fs.copyFileSync(fixture, path.join(baseline, 'removed.json'));
  fs.copyFileSync(fixture, path.join(current, 'added.json'));
  const result = check({ baseline, current, output: path.join(dir, 'reports') });
  assert.equal(result.compatibility, 'FAIL');
  assert.equal(result.breaking[0].status, 'DOCUMENT_REMOVED');
  assert.equal(result.lint.length, 1);
  assert.equal(result.lint[0].exitCode, 0);
});

test('tool errors fail the gate instead of reporting compatible', t => {
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'swagger-contract-tool-'));
  t.after(() => fs.rmSync(dir, { recursive: true, force: true }));
  assert.throws(() => check({ current: fixture, baseline: fixture, output: dir,
    oasdiff: path.join(dir, 'missing-oasdiff') }), /ENOENT/);
  const report = JSON.parse(fs.readFileSync(path.join(dir, 'summary.json')));
  assert.equal(report.status, 'TOOL_ERROR');
  assert.equal(report.compatibility, 'NOT_COMPLETED');
  assert.equal(report.passed, false);
});

test('missing baseline replaces a stale success report without creating the baseline', t => {
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'swagger-contract-'));
  t.after(() => fs.rmSync(dir, { recursive: true, force: true }));
  const baseline = path.join(dir, 'missing', 'base.json');
  const summary = path.join(dir, 'summary.json');
  fs.writeFileSync(summary, JSON.stringify({ passed: true, compatibility: 'PASS' }));
  assert.throws(() => check({ current: fixture, baseline, output: dir }), /ENOENT/);
  const report = JSON.parse(fs.readFileSync(summary));
  assert.equal(report.passed, false);
  assert.equal(report.compatibility, 'NOT_COMPLETED');
  assert.equal(fs.existsSync(baseline), false);
});
