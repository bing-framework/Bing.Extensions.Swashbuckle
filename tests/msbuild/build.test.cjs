'use strict';
const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const { spawnSync } = require('node:child_process');

const root = path.resolve(__dirname, '../..');
const sample = path.join(root, 'samples/Bing.Samples.Api_v10');
const targets = path.join(root, 'eng/Bing.OpenApi.targets');
const tsc = path.join(root, 'tests/SdkConsumer.TypeScript/node_modules/typescript/bin/tsc');
fs.mkdirSync(path.join(root, 'artifacts'), { recursive: true });
const dir = fs.mkdtempSync(path.join(root, 'artifacts/build consumer '));
const api = path.join(dir, 'api output');
const consumer = path.join(dir, 'Consumer.csproj');
fs.writeFileSync(consumer, `<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><TargetFramework>net10.0</TargetFramework><EnableDefaultCompileItems>false</EnableDefaultCompileItems></PropertyGroup>
  <ItemGroup><Compile Include="clients/sdk/csharp/*.cs" /></ItemGroup>
  <Import Project="${targets}" />
</Project>`);

function run(cmd, args, success = true) {
  const result = spawnSync(cmd, args, { cwd: dir, encoding: 'utf8', timeout: 120000 });
  assert.ifError(result.error);
  assert.equal(result.status === 0, success, result.stdout + result.stderr);
}
function build(project, options, success) {
  run('dotnet', ['build', project, '-c', 'Release', '-v:q',
    ...Object.entries(options).map(([k, v]) => '-p:BingOpenApi' + k + '=' + v)], success);
}
const read = file => JSON.parse(fs.readFileSync(path.join(dir, file), 'utf8'));
const input = { OnBuild: true, InputDirectory: 'api output/openapi', Check: true, GenerateClients: true };

test('SDK scripts listed in the MSBuild guide work outside the repository', () => {
  const guide = fs.readFileSync(path.join(root, 'docs/msbuild.md'), 'utf8');
  const sdk = path.join(dir, 'documented sdk');
  fs.mkdirSync(sdk);
  for (const [, file] of guide.matchAll(/`(ConvertTo-Sdk\w*\.ps1)`/g))
    fs.copyFileSync(path.join(root, 'eng/sdk', file), path.join(sdk, file));
  fs.copyFileSync(path.join(root, 'tests/sdk/openapi-Dispatch31.json'), path.join(sdk, 'notices.json'));
  run('pwsh', ['-NoProfile', '-Command', `
    $ErrorActionPreference = 'Stop'
    Set-Location 'documented sdk'
    . ./ConvertTo-SdkInput.ps1
    $doc = Get-Content ./notices.json -Raw | ConvertFrom-Json -AsHashtable
    $projection = ConvertTo-SdkInput $doc 'notices.json'
    if (!$projection.Dispatch.Notice) { throw 'Missing notification mapping' }
  `]);
});

test('MSBuild renders a read-only 3.1 directory with spaces and does not require SDK generation', () => {
  const source = path.join(dir, 'existing contracts');
  fs.mkdirSync(source);
  const json = fs.readFileSync(path.join(root, 'tests/contract/native31.fixture.json'), 'utf8');
  fs.writeFileSync(path.join(source, 'orders.json'), json);
  const options = { OnBuild: true, InputDirectory: 'existing contracts', OutputDirectory: 'local delivery' };
  build(consumer, options);
  assert.ok(!fs.existsSync(path.join(dir, 'local delivery/offline')));
  build(consumer, { ...options, Check: true, RenderOffline: true, OfflinePreset: 'Reading' });
  const out = path.join(dir, 'local delivery/offline');
  for (const ext of ['html', 'md']) {
    const text = fs.readFileSync(path.join(out, 'orders.' + ext), 'utf8');
    assert.match(text, /判别字段：kind/);
    assert.doesNotMatch(text, /完整文档与模型定义/);
  }
  assert.equal(fs.readFileSync(path.join(source, 'orders.json'), 'utf8'), json);
  assert.deepEqual(fs.readdirSync(source), ['orders.json']);
  assert.ok(!fs.existsSync(path.join(dir, 'local delivery/sdk')));
  assert.equal(read('local delivery/reports/summary.json').compatibility, 'NOT_RUN_NO_BASELINE');
});

test('bad input fails before replacing any previous offline output', () => {
  const source = path.join(dir, 'mixed');
  fs.mkdirSync(source);
  fs.writeFileSync(path.join(source, 'a.json'), '{"openapi":"3.0.4","info":{"title":"A","version":"1"},"paths":{}}');
  fs.writeFileSync(path.join(source, 'b.json'), '{"openapi":"3.9.0","info":{"title":"B","version":"1"},"paths":{}}');
  const out = path.join(dir, 'keep/offline');
  fs.mkdirSync(out, { recursive: true });
  fs.writeFileSync(path.join(out, 'a.html'), 'previous');
  build(consumer, { OnBuild: true, InputDirectory: 'mixed', OutputDirectory: 'keep', RenderOffline: true }, false);
  assert.equal(fs.readFileSync(path.join(out, 'a.html'), 'utf8'), 'previous');
  assert.deepEqual(fs.readdirSync(out), ['a.html']);
});

test('MSBuild generates 3.1 clients and propagates unsupported schema diagnostics', () => {
  const source = path.join(dir, 'value contracts');
  fs.mkdirSync(source);
  const doc = structuredClone(require('../sdk/openapi-Values31.json'));
  const file = path.join(source, 'Values31.json');
  fs.writeFileSync(file, JSON.stringify(doc));
  const options = { OnBuild: true, InputDirectory: 'value contracts', OutputDirectory: 'value delivery', GenerateClients: true };
  build(consumer, options);
  const report = 'value delivery/sdk/manifest.json';
  assert.equal(read(report).status, 'PASS');
  const module = path.join(dir, 'value delivery/sdk/typescript/Values31.ts');
  const generated = fs.readFileSync(module, 'utf8');
  assert.match(generated, /number \| string \| null/);
  doc.components.schemas.SampleValue.properties.value = false;
  fs.writeFileSync(file, JSON.stringify(doc));
  build(consumer, options, false);
  assert.match(read(report).error, /Values31.*properties.*value.*false/i);
  assert.deepEqual(read(report).failure, {
    stage: 'preflight', document: 'Values31.json',
    location: '#/components/schemas/SampleValue/properties/value',
    reason: 'false schema permits no value.'
  });
  assert.equal(fs.readFileSync(module, 'utf8'), generated);
});

test('sample import is opt-in and exports fresh documents without downstream tools', () => {
  build(sample, { OutputDirectory: api });
  assert.ok(!fs.existsSync(api));
  build(sample, { OnBuild: true, OutputDirectory: api });
  assert.ok(read('api output/openapi/openapi-Demov1.json').openapi);
  assert.deepEqual(fs.readdirSync(api), ['openapi']);
});

test('independent consumer checks existing documents and compiles both SDKs', () => {
  build(consumer, { ...input, OutputDirectory: 'clients' });
  const report = read('clients/reports/summary.json');
  assert.equal(report.status, 'PASS');
  assert.equal(report.compatibility, 'NOT_RUN_NO_BASELINE');
  assert.equal(read('clients/sdk/manifest.json').status, 'PASS');
  assert.ok(fs.existsSync(path.join(dir, 'clients/sdk/csharp/Demov1.cs')));
  build(consumer, {});
  const files = fs.readdirSync(path.join(dir, 'clients/sdk/typescript')).filter(f => f.endsWith('.ts'));
  assert.ok(files.includes('Demov1.ts'));
  run(process.execPath, [tsc, '--strict', '--noEmit', '--target', 'ES2022', '--skipLibCheck',
    ...files.map(f => 'clients/sdk/typescript/' + f)]);
});

test('failed lint prevents generation', () => {
  fs.mkdirSync(path.join(dir, 'bad'));
  fs.writeFileSync(path.join(dir, 'bad/bad.json'), '{"openapi":"3.0.1","paths":{}}');
  build(consumer, { ...input, InputDirectory: 'bad', OutputDirectory: 'failed' }, false);
  assert.equal(read('failed/reports/summary.json').status, 'FAIL');
  assert.ok(!fs.existsSync(path.join(dir, 'failed/sdk')));
});

test('explicit missing baseline fails instead of falling back to lint only', () => {
  build(consumer, { ...input, Check: false, Baseline: 'missing baseline', OutputDirectory: 'missing' }, false);
  assert.equal(read('missing/reports/summary.json').status, 'TOOL_ERROR');
  assert.ok(!fs.existsSync(path.join(dir, 'missing/sdk')));
});

test('successful process without exported JSON cannot reuse an old document', () => {
  const empty = path.join(dir, 'Empty.csproj');
  fs.writeFileSync(empty, `<Project Sdk="Microsoft.NET.Sdk">
    <PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType><EnableDefaultCompileItems>false</EnableDefaultCompileItems></PropertyGroup>
    <ItemGroup><Compile Include="Empty.cs" /></ItemGroup>
    <Import Project="${targets}" />
  </Project>`);
  fs.writeFileSync(path.join(dir, 'Empty.cs'), 'return 0;');
  const output = path.join(dir, 'obj/Release/net10.0/bing-openapi/openapi');
  fs.mkdirSync(output, { recursive: true });
  fs.writeFileSync(path.join(output, 'openapi-old.json'), '{}');
  build(empty, { OnBuild: true }, false);
  assert.ok(!fs.existsSync(path.join(output, 'openapi-old.json')));
});
