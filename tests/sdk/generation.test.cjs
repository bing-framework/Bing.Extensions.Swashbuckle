const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const { spawnSync } = require('node:child_process');

const root = path.resolve(__dirname, '../..');
const evidence = path.join(root, 'artifacts/sdk/generation-tests');
fs.mkdirSync(evidence, { recursive: true });
function fixture() {
  const folder = fs.mkdtempSync(path.join(evidence, 'case-'));
  const input = path.join(folder, 'input');
  fs.mkdirSync(input);
  return { folder, input, output: path.join(folder, 'output') };
}
function document(paths = {}) { return { openapi: '3.0.1', info: { title: 'SDK regression', version: '1' }, paths }; }
function operation(id) { return { operationId: id, responses: { '200': { description: 'OK' } } }; }
function write(input, name, doc) { fs.writeFileSync(path.join(input, `openapi-${name}.json`), JSON.stringify(doc)); }
function generate(f, ...selection) {
  const result = spawnSync('pwsh', ['-NoProfile', '-File', path.join(root, 'eng/generate-clients.ps1'), '-InputDirectory', f.input, '-OutputDirectory', f.output, ...selection], { cwd: root, encoding: 'utf8', timeout: 60_000, windowsHide: true });
  fs.appendFileSync(path.join(f.folder, 'generation.log'), (result.stdout || '') + (result.stderr || ''));
  assert.ifError(result.error);
  const manifest = JSON.parse(fs.readFileSync(path.join(f.output, 'manifest.json'), 'utf8').replace(/^\uFEFF/, ''));
  return { ...result, manifest };
}

test('missing/duplicate operation IDs fail with document and route diagnostics', () => {
  for (const [id, expected] of [[undefined, '/items'], ['Repeated', 'Repeated']]) {
    const f = fixture();
    write(f.input, 'Bad', document({ '/items': { get: operation(id) }, '/other': { get: operation(id) } }));
    const result = generate(f);
    assert.notEqual(result.status, 0);
    assert.equal(result.manifest.status, 'FAIL');
    assert.match(result.manifest.error, /operationId.*openapi-Bad.json/);
    assert.ok(result.manifest.error.includes(expected));
  }
});

test('code module collisions and missing document selection fail explicitly', () => {
  const f = fixture();
  write(f.input, 'Demo-A', document());
  write(f.input, 'Demo_A', document());
  assert.match(generate(f).manifest.error, /collide/);
  const missing = generate(f, '-DocumentNames', 'Absent');
  assert.notEqual(missing.status, 0);
  assert.match(missing.manifest.error, /not found: Absent/);
});

test('invalid regeneration preserves last source, while successful empty regeneration removes stale clients', () => {
  const f = fixture();
  write(f.input, 'Example', document({ '/items': { get: operation('ListItems') } }));
  assert.equal(generate(f).status, 0);
  const cs = path.join(f.output, 'csharp/Example.cs');
  const previous = fs.readFileSync(cs, 'utf8');
  write(f.input, 'Example', document({ '/items': { get: operation(undefined) } }));
  assert.notEqual(generate(f).status, 0);
  assert.equal(fs.readFileSync(cs, 'utf8'), previous);
  write(f.input, 'Example', document());
  const empty = generate(f);
  assert.equal(empty.status, 0);
  assert.equal(empty.manifest.documents[0].status, 'SKIPPED_EMPTY');
  assert.deepEqual(fs.readdirSync(path.join(f.output, 'csharp')), []);
  assert.deepEqual(fs.readdirSync(path.join(f.output, 'typescript')), []);
});

test('a C# keyword document name still produces compilable code', () => {
  const f = fixture();
  write(f.input, 'class', document({ '/items': { get: operation('ListItems') } }));
  assert.equal(generate(f).status, 0);
  const project = path.join(f.output, 'csharp/Keyword.csproj');
  fs.writeFileSync(project, '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>');
  const build = spawnSync('dotnet', ['build', project, '-clp:ErrorsOnly'], { cwd: root, encoding: 'utf8', windowsHide: true, timeout: 30_000 });
  assert.ifError(build.error);
  assert.equal(build.status, 0, build.stdout + build.stderr);
});

test('generated Fetch client omits optional multipart fields and rejects missing required ones', async () => {
  const f = fixture();
  const form = required => ({
    ...operation(required ? 'RequiredUpload' : 'OptionalUpload'),
    requestBody: { required, content: { 'multipart/form-data': { schema: {
      type: 'object', ...(required ? { required: ['file', 'note'] } : {}),
      properties: { file: { type: 'string', format: 'binary' }, note: { type: 'string' } }
    } } } }
  });
  write(f.input, 'Upload', document({ '/optional': { post: form(false) }, '/required': { post: form(true) } }));
  assert.equal(generate(f).status, 0);
  const compile = spawnSync(process.execPath, [path.join(root, 'tests/SdkConsumer.TypeScript/node_modules/typescript/bin/tsc'), path.join(f.output, 'typescript/Upload.ts'), '--outDir', path.join(f.folder, 'compiled'), '--target', 'ES2022', '--module', 'commonjs', '--skipLibCheck'], { encoding: 'utf8', windowsHide: true, timeout: 30_000 });
  assert.ifError(compile.error);
  assert.equal(compile.status, 0, compile.stdout + compile.stderr);
  const { ApiClient } = require(path.join(f.folder, 'compiled/Upload.js'));
  const bodies = [];
  const client = new ApiClient('https://fixture.invalid', { fetch: async (_, init) => {
    bodies.push(init.body);
    return new Response('', { status: 200 });
  } });
  await client.optionalUpload(undefined, 'note only');
  assert.equal(bodies[0].has('file'), false);
  assert.equal(bodies[0].get('note'), 'note only');
  const file = { data: new Blob(['hello']), fileName: 'test.txt' };
  await client.optionalUpload(file);
  assert.equal(bodies[1].has('note'), false);
  assert.equal(bodies[1].get('file').name, 'test.txt');
  assert.throws(() => client.requiredUpload(undefined, 'note'), /file.*cannot be null/);
  assert.throws(() => client.requiredUpload(file), /note.*cannot be null/);
  assert.equal(bodies.length, 2, 'Missing required fields must not send requests');
  await client.requiredUpload(file, 'required note');
  assert.equal(bodies.length, 3);
});
