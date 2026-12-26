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
    assert.equal(result.manifest.failure.operationId, id);
    assert.equal(result.manifest.failure.path, id ? '/other' : '/items');
    assert.equal(result.manifest.failure.method, 'GET');
  }
});

test('SDK failures identify the document, operation and exact inline schema without parsing console output', () => {
  const f = fixture();
  const doc = structuredClone(require('./openapi-Errors31.json'));
  const op = doc.paths['/sdk/errors/{kind}'].get;
  doc.paths = { '/jobs/~current/{kind}': { get: op } };
  op.responses[404].content['application/problem+json'].schema = {
    type: 'object', properties: { 'code/alias~1': false }
  };
  write(f.input, 'Broken', doc);
  const result = generate(f);
  assert.notEqual(result.status, 0);
  assert.deepEqual(result.manifest.failure, {
    stage: 'preflight', document: 'openapi-Broken.json', method: 'GET',
    path: '/jobs/~current/{kind}', operationId: 'CheckDelivery',
    location: '#/paths/~1jobs~1~0current~1{kind}/get/responses/404/content/application~1problem+json/schema/properties/code~1alias~01',
    reason: 'false schema permits no value.'
  });
  assert.match(result.manifest.error, /CheckDelivery/);
  assert.match(result.stderr + result.stdout, /CheckDelivery/);
});

test('NSwag failures report the actual document and cause, and a successful retry clears the failure', () => {
  const f = fixture();
  const op = operation('List');
  op.responses[200].content = { 'application/json': { schema: { $ref: '#/components/schemas/MissingOrder' } } };
  write(f.input, 'Orders', document({ '/orders': { get: op } }));
  write(f.input, 'ZLast', document());
  const result = generate(f);
  assert.notEqual(result.status, 0);
  assert.equal(result.manifest.failure.stage, 'generation');
  assert.equal(result.manifest.failure.document, 'openapi-Orders.json');
  assert.match(result.manifest.failure.reason, /MissingOrder/);
  assert.doesNotMatch(result.manifest.failure.reason, /\n\s*at /);
  write(f.input, 'Orders', document({ '/orders': { get: operation('List') } }));
  const retry = generate(f);
  assert.equal(retry.status, 0, retry.manifest.error);
  assert.equal(retry.manifest.failure, undefined);
});

test('diagnostics point to the original mapping and the declaring allOf fragment', () => {
  const f = fixture();
  const mapped = structuredClone(require('./openapi-Errors31.json'));
  mapped.components.schemas.DeliveryProblem.discriminator.mapping.other = '#/components/schemas/QuotaProblem';
  write(f.input, 'Broken', mapped);
  assert.equal(generate(f).manifest.failure.location, '#/components/schemas/DeliveryProblem/discriminator/mapping');
  const notices = structuredClone(require('./openapi-Dispatch31.json'));
  notices.components.schemas.SmsNotice.allOf[1].properties.Kind = { const: 'email' };
  write(f.input, 'Broken', notices);
  assert.equal(generate(f).manifest.failure.location, '#/components/schemas/SmsNotice/allOf/1/properties/Kind');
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
  const cs = fs.readFileSync(path.join(f.output, 'csharp/Upload.cs'), 'utf8');
  const ts = fs.readFileSync(path.join(f.output, 'typescript/Upload.ts'), 'utf8');
  assert.match(cs, /RequiredUploadAsync\(FileParameter file, string note,/);
  assert.match(ts, /requiredUpload\(file: FileParameter, note: string\)/);
  assert.match(ts, /optionalUpload\(file\?:/);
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

test('an incomplete discriminator mapping fails with model and branch diagnostics', () => {
  const f = fixture();
  const doc = document({ '/items': { get: operation('GetItem') } });
  doc.components = { schemas: {
    Payment: { anyOf: [{ $ref: '#/components/schemas/Card' }, { $ref: '#/components/schemas/Cash' }],
      discriminator: { propertyName: 'kind', mapping: { card: '#/components/schemas/Card' } } },
    Card: { type: 'object', properties: { id: { type: 'string' } } }, Cash: { type: 'object' }
  }};
  write(f.input, 'Billing', doc);
  const result = generate(f);
  assert.notEqual(result.status, 0);
  assert.match(result.manifest.error, /Billing.*Payment.*Cash/);
});

test('referenced multipart keeps required file and optional note without modifying the source', () => {
  const f = fixture();
  const doc = document({ '/files': { post: { ...operation('Send'), requestBody: {
    required: true, content: { 'multipart/form-data': { schema: { $ref: '#/components/schemas/Upload' } } }
  } } } });
  doc.components = { schemas: {
    Upload: { type: 'object', required: ['file'], properties: {
      note: { type: 'string' }, file: { $ref: '#/components/schemas/File' }
    } },
    File: { type: 'string', format: 'binary' }
  }};
  write(f.input, 'Forms', doc);
  const result = generate(f);
  assert.equal(result.status, 0, result.manifest.error);
  assert.deepEqual(JSON.parse(fs.readFileSync(path.join(f.input, 'openapi-Forms.json'))), doc);
  assert.match(fs.readFileSync(path.join(f.output, 'csharp/Forms.cs'), 'utf8'), /SendAsync\(FileParameter file, string\? note = null/);
  assert.match(fs.readFileSync(path.join(f.output, 'typescript/Forms.ts'), 'utf8'), /send\(file: FileParameter, note\?:/);
  doc.components.schemas.Upload.properties.note = { type: 'object' };
  write(f.input, 'Forms', doc);
  const { failure } = generate(f).manifest;
  assert.equal(failure.location, '#/components/schemas/Upload/properties/note');
  assert.equal(failure.operationId, 'Send');
});

test('3.1 keeps union branches, literals and unconstrained JSON without rewriting the input', () => {
  const f = fixture();
  const doc = require('./openapi-Values31.json');
  write(f.input, 'Values31', doc);
  const result = generate(f);
  assert.equal(result.status, 0, result.manifest.error);
  assert.equal(result.manifest.documents[0].operations, 1);
  assert.deepEqual(JSON.parse(fs.readFileSync(path.join(f.input, 'openapi-Values31.json'))), doc);
  const config = JSON.parse(fs.readFileSync(path.join(f.output, 'configuration/Values31.nswag.json')));
  assert.equal(JSON.parse(config.documentGenerator.fromDocument.json).openapi, '3.1.1');
  const ts = fs.readFileSync(path.join(f.output, 'typescript/Values31.ts'), 'utf8');
  assert.match(ts, /number \| string \| null/);
  assert.match(ts, /boolean \| string/);
  assert.match(ts, / = "approved";/);
  assert.match(ts, / = unknown;/);
  assert.match(fs.readFileSync(path.join(f.output, 'csharp/Values31.cs'), 'utf8'), /JsonConverter/);
});

test('3.1 preflight locates unsupported schema nodes before replacing either client', () => {
  const f = fixture();
  for (const language of ['csharp', 'typescript']) {
    fs.mkdirSync(path.join(f.output, language), { recursive: true });
    fs.writeFileSync(path.join(f.output, language, 'previous'), 'keep');
  }
  write(f.input, 'A', document({ '/items': { get: operation('List') } }));
  for (const [schema, reason] of [
    [false, /false/i],
    [{ type: ['object', 'string'] }, /union|type/i],
    [{ const: { a: 1 } }, /const/],
    [{ type: 'string', const: true }, /const/],
    [{ type: ['integer', 'integer'] }, /type/],
    [{ type: 'array', items: false }, /items.*false/i],
    [{ type: 'array', prefixItems: [{ type: 'string' }] }, /prefixItems/],
    [{ oneOf: [{ type: 'integer' }, { type: 'string' }] }, /oneOf/]
  ]) {
    const doc = structuredClone(require('./openapi-Values31.json'));
    doc.components.schemas.SampleValue.properties.value = schema;
    write(f.input, 'Bad', doc);
    const result = generate(f);
    assert.notEqual(result.status, 0, JSON.stringify(schema));
    assert.equal(result.manifest.status, 'FAIL');
    assert.match(result.manifest.error, /openapi-Bad.json.*components.*schemas.*SampleValue.*properties.*value/);
    assert.match(result.manifest.error, reason);
    assert.equal(result.manifest.failure.location, '#/components/schemas/SampleValue/properties/value' + (schema.items === false ? '/items' : ''));
    assert.equal(result.manifest.failure.operationId, undefined);
    assert.deepEqual(result.manifest.documents, []);
    for (const language of ['csharp', 'typescript'])
      assert.equal(fs.readFileSync(path.join(f.output, language, 'previous'), 'utf8'), 'keep');
  }
});

test('3.1 preflight walks response media, parameters and component references, ignoring example data', () => {
  const f = fixture();
  for (const [place, pattern] of [
    [op => op.responses[200].content['application/json'].schema = false, /paths.*sdk.*values.*post.*responses.*200.*schema.*false/i],
    [op => op.responses[200].headers = { Flag: { schema: false } }, /responses.*200.*headers.*Flag.*false/i],
    [op => op.parameters = [{ name: 'filter', in: 'query', schema: { type: ['integer','string'] } }], /parameters.*0.*schema.*(parameter|union)/i],
    [(_, doc) => doc.components.schemas.SampleValue.properties.code = { $ref: '#/components/schemas/Missing' }, /code.*Missing/]
  ]) {
    const doc = structuredClone(require('./openapi-Values31.json'));
    place(doc.paths['/sdk/values'].post, doc);
    write(f.input, 'Location', doc);
    const result = generate(f);
    assert.notEqual(result.status, 0);
    assert.match(result.manifest.error, pattern);
  }
});

test('3.1 accepts discriminator const only when it agrees with the mapping', () => {
  const f = fixture();
  const doc = structuredClone(require('../contract/native31.fixture.json'));
  const card = doc.components.schemas.PaymentCard.properties;
  card.kind = { const: 'not-card' };
  write(f.input, 'Pay', doc);
  assert.match(generate(f).manifest.error, /Payment.*(kind|PaymentCard)/);
  card.kind = false;
  write(f.input, 'Pay', doc);
  assert.match(generate(f).manifest.error, /PaymentCard.*kind.*false/i);
  card.kind = { type: 'string', const: 'card' };
  write(f.input, 'Pay', doc);
  const result = generate(f);
  assert.equal(result.status, 0, result.manifest.error);
  assert.match(fs.readFileSync(path.join(f.output, 'typescript/Pay.ts'), 'utf8'), /PaymentCard & \{ "kind": "card" \}/);
});

test('3.1 named and inline JSON values compile on net6 and net10 and preserve escaped constants', () => {
  const f = fixture();
  const doc = structuredClone(require('./openapi-Values31.json'));
  const op = doc.paths['/sdk/values'].post;
  doc.components.schemas.Choice = { type: ['string', 'integer'] };
  doc.components.schemas.Value = { type: ['integer', 'boolean'] };
  doc.components.schemas.Converter = { const: 'fixed' };
  op.requestBody.content['application/json'].schema = { $ref: '#/components/schemas/Choice' };
  op.responses[200].content['application/json'].schema = { type: ['boolean', 'number'] };
  Object.assign(doc.components.schemas.SampleValue.properties, {
    message: { const: 'quoted "value" {{ Namespace }}' }, count: { const: 0 }, nothing: { const: null }
  });
  write(f.input, 'Other', doc);
  const result = generate(f);
  assert.equal(result.status, 0, result.manifest.error);
  const ts = fs.readFileSync(path.join(f.output, 'typescript/Other.ts'), 'utf8');
  assert.match(ts, /type Choice = string \| number;/);
  assert.match(ts, /type SdkCount = 0;/);
  assert.match(ts, /type SdkNothing = null;/);
  const literal = ts.match(/type SdkMessage = (.*);/)[1];
  assert.equal(JSON.parse(literal), doc.components.schemas.SampleValue.properties.message.const);
  const project = path.join(f.output, 'csharp/Values.csproj');
  fs.writeFileSync(project, '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFrameworks>net6.0;net10.0</TargetFrameworks></PropertyGroup></Project>');
  const build = spawnSync('dotnet', ['build', project, '-clp:ErrorsOnly'], { cwd: root, encoding: 'utf8', windowsHide: true, timeout: 30000 });
  assert.ifError(build.error);
  assert.equal(build.status, 0, build.stdout + build.stderr);
});

test('3.1 allOf keeps inherited fields and inline value types in both generated SDKs', () => {
  const f = fixture();
  const doc = structuredClone(require('./openapi-Notices31.json'));
  doc.components.schemas.FollowUp = { allOf: [
    { type: 'object', properties: { Previous: { $ref: '#/components/schemas/FollowUp' } } },
    { $ref: '#/components/schemas/EmailNotice' }
  ] };
  write(f.input, 'Notices31', doc);
  const result = generate(f);
  assert.equal(result.status, 0, result.manifest.error);
  assert.deepEqual(JSON.parse(fs.readFileSync(path.join(f.input, 'openapi-Notices31.json'))), doc);
  const ts = fs.readFileSync(path.join(f.output, 'typescript/Notices31.ts'), 'utf8');
  assert.match(ts, /interface EmailNotice extends Notice\b/);
  assert.match(ts, /interface SmsNotice extends Notice\b/);
  assert.match(ts, /interface FollowUp extends EmailNotice\b/);
  assert.match(ts, /type SdkReceipt = string \| number \| null;/);
  const project = path.join(f.output, 'csharp/Notices.csproj');
  fs.writeFileSync(project, '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFrameworks>net6.0;net10.0</TargetFrameworks></PropertyGroup></Project>');
  fs.writeFileSync(path.join(f.output, 'csharp/Consume.cs'), `
    using Bing.Generated.Notices31;
    public static class Consumer {
        public static Notice Email(EmailNotice value) => value;
        public static Notice Sms(SmsNotice value) => value;
        public static int Id(Notice value) => value.Id;
        public static Notice Previous(FollowUp value) => value.Previous;
        public static System.Text.Json.JsonElement Receipt(SmsNotice value) => value.Receipt.Value;
    }`);
  const build = spawnSync('dotnet', ['build', project, '-clp:ErrorsOnly'], { cwd: root, encoding: 'utf8', windowsHide: true, timeout: 30000 });
  assert.ifError(build.error);
  assert.equal(build.status, 0, build.stdout + build.stderr);
});

test('3.1 allOf reports the offending schema before generating an invalid inheritance model', () => {
  const f = fixture();
  for (const [change, location] of [
    [s => s.SmsNotice.allOf[1].properties.Receipt = false, /SmsNotice\/allOf\/1\/properties\/Receipt.*false/i],
    [s => s.EmailNotice.allOf[0].$ref = '#/components/schemas/Missing', /EmailNotice\/allOf\/0.*Missing/],
    [s => s.EmailNotice.allOf.push({ $ref: '#/components/schemas/SmsNotice' }), /EmailNotice.*allOf.*(single|one|multiple)/i],
    [s => s.Notice.allOf = [{ $ref: '#/components/schemas/EmailNotice' }], /allOf.*cycl/i],
    [s => s.EmailNotice.properties.Id = { type: 'string' }, /EmailNotice.*Id/],
    [s => s.Notice = { type: 'string' }, /EmailNotice.*allOf.*object/i],
    [s => s.Notice.additionalProperties = false, /EmailNotice.*Notice.*additionalProperties/i],
    [s => s.SmsNotice.allOf[1].additionalProperties = false, /SmsNotice.*additionalProperties/i]
  ]) {
    const doc = structuredClone(require('./openapi-Notices31.json'));
    change(doc.components.schemas);
    write(f.input, 'BadInheritance', doc);
    const result = generate(f);
    assert.notEqual(result.status, 0, String(change));
    assert.equal(result.manifest.status, 'FAIL');
    assert.match(result.manifest.error, location);
    assert.deepEqual(result.manifest.documents, []);
  }
});

function noticeResponse(doc) {
  return doc.paths['/api/notices/{kind}'].get.responses[200].content['application/json'];
}

test('oneOf responses use the mapped allOf base for 3.0 and 3.1 regardless of branch order', () => {
  const f = fixture();
  const v31 = require('./openapi-Dispatch31.json');
  const v30 = structuredClone(v31);
  v30.openapi = '3.0.4';
  Object.assign(v30.components.schemas.NoticeSummary.properties.History, { type: 'array', nullable: true });
  const sms = v30.components.schemas.SmsNotice;
  Object.assign(sms, sms.allOf.pop());
  sms.properties.Kind = { type: 'string', enum: ['sms'], readOnly: true };
  v30.components.schemas.Notice.properties.Kind.readOnly = true;
  noticeResponse(v30).schema.oneOf.reverse();
  const content = v30.paths['/api/notices/{kind}'].get.responses[200].content;
  v30.paths['/api/notices/{kind}'].get.responses[200].content = {
    'text/plain': content['application/json'], ...content, 'text/json': content['application/json']
  };
  write(f.input, 'Demo', v30);
  write(f.input, 'Dispatch31', v31);
  const result = generate(f);
  assert.equal(result.status, 0, result.manifest.error);
  for (const [name, doc] of [['Demo', v30], ['Dispatch31', v31]]) {
    assert.deepEqual(JSON.parse(fs.readFileSync(path.join(f.input, `openapi-${name}.json`))), doc);
    const ts = fs.readFileSync(path.join(f.output, `typescript/${name}.ts`), 'utf8');
    assert.match(ts, /getNotice\(kind: string\): Promise<Notice>/);
  }
  const project = path.join(f.output, 'csharp/Dispatch.csproj');
  fs.writeFileSync(project, '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFrameworks>net6.0;net10.0</TargetFrameworks><OutputType>Exe</OutputType></PropertyGroup></Project>');
  fs.writeFileSync(path.join(f.output, 'csharp/Program.cs'), `
    using System.Text.Json;
    using Bing.Generated.Demo;
    using Dispatch = Bing.Generated.Dispatch31;
    using var http = new System.Net.Http.HttpClient();
    System.Func<string, System.Threading.Tasks.Task<Notice>> get = kind => new ApiClient(http).GetNoticeAsync(kind);
    var email = JsonSerializer.Deserialize<Notice>(@"{""Id"":7,""Subject"":""Hello"",""Kind"":""email""}");
    if (email is not EmailNotice { Id: 7, Subject: "Hello", Kind: "email" }) return 1;
    var sms = JsonSerializer.Deserialize<Dispatch.Notice>(@"{""Kind"":""sms"",""Id"":8,""Number"":""0042""}");
    if (sms is not Dispatch.SmsNotice { Id: 8, Number: "0042", Kind: "sms" }) return 2;
    var json = JsonSerializer.SerializeToElement<Dispatch.Notice>(sms);
    if (System.Linq.Enumerable.Count(json.EnumerateObject(), p => p.Name == "Kind") != 1) return 3;
    var payload = JsonSerializer.Serialize(new { Items = new object[] { email, sms }, TotalCount = 2, Summary = new { Kind = "feed", Latest = sms } });
    var page = JsonSerializer.Deserialize<NoticePage>(payload);
    if (System.Linq.Enumerable.First(page.Items) is not EmailNotice || page.Summary.Latest is not SmsNotice) return 4;
    var page31 = JsonSerializer.Deserialize<Dispatch.NoticePage>(payload);
    if (System.Linq.Enumerable.Last(page31.Items) is not Dispatch.SmsNotice || page31.Summary.Latest is not Dispatch.SmsNotice) return 5;
    var invalid = new Dispatch.EmailNotice { Kind = "sms", Subject = "Hello" };
    try { JsonSerializer.Serialize<Dispatch.Notice>(invalid); return 6; } catch (JsonException) {}
    try { JsonSerializer.Serialize(invalid); return 7; } catch (JsonException) {}
    var created = new EmailNotice { Id = 9, Subject = "Hello" };
    var sent = JsonSerializer.SerializeToElement<Notice>(created);
    if (sent.GetProperty("Kind").GetString() != "email" || sent.GetProperty("Subject").GetString() != "Hello") return 8;
    created.AdditionalProperties["Kind"] = "sms";
    try { JsonSerializer.Serialize<Notice>(created); return 9; } catch (JsonException) {}
    return 0;`);
  const build = spawnSync('dotnet', ['build', project, '-clp:ErrorsOnly'], { cwd: root, encoding: 'utf8', windowsHide: true, timeout: 30000 });
  assert.ifError(build.error);
  assert.equal(build.status, 0, build.stdout + build.stderr);
  for (const tfm of ['net6.0', 'net10.0']) {
    const run = spawnSync('dotnet', [path.join(f.output, 'csharp/bin/Debug', tfm, 'Dispatch.dll')], { encoding: 'utf8', windowsHide: true, timeout: 15000 });
    assert.ifError(run.error);
    assert.equal(run.status, 0, tfm + run.stdout + run.stderr);
  }
});

test('a named oneOf response can provide its own discriminator mapping', () => {
  const f = fixture();
  const doc = structuredClone(require('./openapi-Dispatch31.json'));
  const schemas = doc.components.schemas;
  const response = noticeResponse(doc);
  schemas.NoticeResult = { ...response.schema, discriminator: schemas.Notice.discriminator };
  delete schemas.Notice.discriminator;
  response.schema = { $ref: '#/components/schemas/NoticeResult' };
  write(f.input, 'Named', doc);
  const result = generate(f);
  assert.equal(result.status, 0, result.manifest.error);
  const ts = fs.readFileSync(path.join(f.output, 'typescript/Named.ts'), 'utf8');
  assert.match(ts, /getNotice\(kind: string\): Promise<Notice>/);
  assert.match(ts, /\.then\(readNotice\)/);
  const cs = fs.readFileSync(path.join(f.output, 'csharp/Named.cs'), 'utf8');
  assert.match(cs, /Task<Notice> GetNoticeAsync\(/);
});

function compileTypeScriptClient(f, name) {
  const compile = spawnSync(process.execPath, [path.join(root, 'tests/SdkConsumer.TypeScript/node_modules/typescript/bin/tsc'),
    path.join(f.output, 'typescript', name + '.ts'), '--outDir', path.join(f.folder, 'compiled'),
    '--strict', '--noUnusedLocals', '--target', 'ES2022', '--module', 'commonjs', '--skipLibCheck'], { encoding: 'utf8', windowsHide: true, timeout: 30000 });
  assert.ifError(compile.error);
  assert.equal(compile.status, 0, compile.stdout + compile.stderr);
  return require(path.join(f.folder, 'compiled', name + '.js'));
}

test('Fetch wraps declared text and default JSON errors without wrapping transport failures', async () => {
  const f = fixture();
  write(f.input, 'Errors', document({ '/jobs': { get: { operationId: 'GetJob', responses: {
    204: { description: 'Done' },
    410: { description: 'Gone', content: { 'text/plain': { schema: { type: 'string' } } } },
    default: { description: 'Failure', content: { 'application/json': { schema: {
      type: 'object', properties: { code: { type: 'string' } }
    } } } }
  } } } }));
  const generated = generate(f);
  assert.equal(generated.status, 0, generated.manifest.error);
  const sdk = compileTypeScriptClient(f, 'Errors');
  const get = fetch => new sdk.ApiClient('https://fixture.invalid', { fetch }).getJob();
  for (const [status, type, raw, result] of [
    [410, 'text/plain', 'expired', 'expired'],
    [429, 'application/json; charset=utf-8', '{ "code": "retry" }', { code: 'retry' }],
    [502, 'text/html', '<html>unavailable</html>', undefined]
  ]) {
    await assert.rejects(get(async () => new Response(raw, { status, headers: { 'Content-Type': type } })), error => {
      assert.ok(error instanceof sdk.ApiException);
      assert.equal(error.status, status);
      assert.equal(error.response, raw);
      assert.deepEqual(error.result, result);
      return true;
    });
  }
  const offline = new TypeError('offline');
  await assert.rejects(get(async () => { throw offline; }), error => error === offline);
});

test('collection-only APIs dispatch a shared response and child fields from the explicit base mapping', async () => {
  const f = fixture();
  const doc = structuredClone(require('./openapi-Dispatch31.json'));
  doc.paths = { '/api/notices/batch/{kind}': doc.paths['/api/notices/batch/{kind}'] };
  const responses = doc.paths['/api/notices/batch/{kind}'].get.responses;
  doc.components.responses = { Batch: responses[200] };
  responses[200] = { $ref: '#/components/responses/Batch' };
  doc.components.schemas.EmailNotice.properties.Reply = { $ref: '#/components/schemas/Notice' };
  write(f.input, 'Collection', doc);
  const result = generate(f);
  assert.equal(result.status, 0, result.manifest.error);
  const sdk = compileTypeScriptClient(f, 'Collection');
  const email = { Id: 1, Kind: 'email', Subject: 'hi', Reply: { Id: 2, Kind: 'sms', Number: '003' } };
  const client = new sdk.ApiClient('https://fixture.invalid', { fetch: async () => Response.json([email]) });
  const [item] = await client.getNotices('mixed');
  assert.ok(item instanceof sdk.EmailNotice);
  assert.ok(item.Reply instanceof sdk.SmsNotice);
  assert.equal(item.Reply.Number, '003');
});

test('request-only shared oneOf uses the mapped wire name and validates nested and concrete requests before sending', async () => {
  const f = fixture();
  const doc = structuredClone(require('./openapi-Dispatch31.json'));
  const { Notice, EmailNotice, SmsNotice } = doc.components.schemas;
  const union = noticeResponse(doc).schema;
  union.discriminator = { propertyName: 'message-kind', mapping: {
    'mail.v1': '#/components/schemas/EmailNotice', text: '#/components/schemas/SmsNotice'
  } };
  delete Notice.discriminator;
  Notice.required = ['Id', 'message-kind'];
  Notice.properties = { Id: Notice.properties.Id, 'message-kind': { type: 'string', enum: ['text', 'mail.v1'] } };
  delete EmailNotice.properties.Kind;
  EmailNotice.properties.Reply = { $ref: '#/components/schemas/Notice' };
  delete SmsNotice.allOf[1].properties.Kind;
  SmsNotice.allOf[1].required = ['Number'];
  const body = schema => ({ required: true, content: { 'application/json': { schema } } });
  doc.components.requestBodies = { SendBody: body({ type: 'array', items: union }) };
  doc.paths = {
    '/send': { post: { ...operation('Send'), requestBody: { $ref: '#/components/requestBodies/SendBody' } } },
    '/mail': { post: { ...operation('SendEmail'), requestBody: body({ $ref: '#/components/schemas/EmailNotice' }) } }
  };
  write(f.input, 'Send', doc);
  const result = generate(f);
  assert.equal(result.status, 0, result.manifest.error);
  assert.deepEqual(JSON.parse(fs.readFileSync(path.join(f.input, 'openapi-Send.json'))), doc);
  const sdk = compileTypeScriptClient(f, 'Send');
  const bodies = [];
  const client = new sdk.ApiClient('https://fixture.invalid', { fetch: async (_, init) => {
    bodies.push(JSON.parse(init.body));
    return new Response('', { status: 200 });
  } });
  const mail = Object.assign(new sdk.EmailNotice(), { Id: 7, Subject: 'hi' });
  const sms = { Id: 8, 'message-kind': 'text', Number: '007' };
  await client.send([mail, sms]);
  await client.sendEmail(mail);
  const expected = { Id: 7, 'message-kind': 'mail.v1', Subject: 'hi' };
  assert.deepEqual(bodies, [[expected, sms], expected]);
  assert.throws(() => client.send([{ ...mail, Reply: { ...sms, 'message-kind': 'unknown' } }]), /message-kind/);
  assert.throws(() => client.sendEmail(sms), /message-kind/);
  assert.equal(bodies.length, 2);
  const project = path.join(f.output, 'csharp/Send.csproj');
  fs.writeFileSync(project, '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType></PropertyGroup></Project>');
  fs.writeFileSync(path.join(f.output, 'csharp/Program.cs'), `
    using System.Text.Json;
    using Bing.Generated.Send;
    var mail = new EmailNotice { Id = 7, Subject = "hi", Reply = new SmsNotice { Id = 8, Number = "007" } };
    var json = JsonSerializer.SerializeToElement<Notice>(mail);
    if (json.GetProperty("message-kind").GetString() != "mail.v1") return 1;
    if (json.GetProperty("Reply").GetProperty("message-kind").GetString() != "text") return 2;
    return 0;`);
  const run = spawnSync('dotnet', ['run', '--project', project], { cwd: root, encoding: 'utf8', windowsHide: true, timeout: 30000 });
  assert.ifError(run.error);
  assert.equal(run.status, 0, run.stdout + run.stderr);
});

test('inline oneOf in array items and nested properties dispatches only declared notification fields', async () => {
  const f = fixture();
  const doc = structuredClone(require('./openapi-Dispatch31.json'));
  const media = noticeResponse(doc);
  const union = media.schema;
  media.schema = { type: 'array', items: union };
  doc.components.schemas.NoticeSummary.properties.Latest = union;
  const response = doc.paths['/api/notices/page/{kind}'].get.responses[200];
  response.content['application/json'].schema = {
    type: 'object', properties: {
      payload: { type: 'object', properties: { 'current-notice': union } },
      metadata: { type: 'object', properties: { Kind: { type: 'string' } } }
    }
  };
  write(f.input, 'Inline', doc);
  const result = generate(f);
  assert.equal(result.status, 0, result.manifest.error);
  assert.deepEqual(JSON.parse(fs.readFileSync(path.join(f.input, 'openapi-Inline.json'))), doc);
  const cs = fs.readFileSync(path.join(f.output, 'csharp/Inline.cs'), 'utf8');
  assert.match(cs, /ICollection<Notice>> GetNoticeAsync/);
  assert.match(cs, /Notice\?? CurrentNotice\s*\{/);
  const sdk = compileTypeScriptClient(f, 'Inline');
  const client = data => new sdk.ApiClient('https://fixture.invalid', { fetch: async () => Response.json(data) });
  const email = { Id: 1, Kind: 'email', Subject: 'hello' };
  const list = await client([email]).getNotice('mixed');
  assert.ok(list[0] instanceof sdk.EmailNotice);
  const page = await client({ payload: { 'current-notice': email }, metadata: { Kind: 'email' } }).getNoticePage('mixed');
  assert.ok(page.payload['current-notice'] instanceof sdk.EmailNotice);
  assert.deepEqual(page.metadata, { Kind: 'email' });
  await assert.rejects(client({ payload: { 'current-notice': { Kind: 'push' } } }).getNoticePage('mixed'), /Kind/);
});

test('inherited oneOf rejects ambiguous mappings before replacing existing clients', () => {
  const f = fixture();
  for (const language of ['csharp', 'typescript']) {
    fs.mkdirSync(path.join(f.output, language), { recursive: true });
    fs.writeFileSync(path.join(f.output, language, 'previous'), 'keep');
  }
  for (const [change, reason] of [
    [s => delete s.Notice.discriminator.mapping.sms, /SmsNotice.*mapping|mapping.*SmsNotice/i],
    [s => s.SmsNotice.allOf[1].properties.Kind.const = 'email', /SmsNotice.*Kind/],
    [s => s.SmsNotice.allOf[1].properties.Kind.const = true, /SmsNotice.*Kind/],
    [s => s.EmailNotice.properties.Kind.enum = ['sms'], /EmailNotice.*Kind/],
    [s => s.EmailNotice.properties.Kind.enum = [true], /EmailNotice.*Kind/],
    [s => s.Notice.properties.Kind.enum = ['email', 'push'], /Notice.*Kind/],
    [s => delete s.Notice.properties, /Notice.*discriminator|discriminator.*Notice/i],
    [(s, schema) => {
      schema.discriminator = s.Notice.discriminator;
      delete s.Notice.discriminator;
      s.NoticeResult = structuredClone(schema);
      const mapping = s.NoticeResult.discriminator.mapping;
      mapping.text = mapping.sms;
      delete mapping.sms;
      delete s.SmsNotice.allOf[1].properties.Kind;
    }, /conflicting.*mapping/i],
    [s => s.Notice.discriminator.mapping.push = '#/components/schemas/EmailNotice', /mapping/i],
    [(_, schema) => schema.oneOf[1] = schema.oneOf[0], /duplicate|repeated/i],
    [s => { s.Other = { type: 'object' }; s.EmailNotice.allOf[0].$ref = '#/components/schemas/Other'; }, /common base|same base/i],
    [s => delete s.Notice.discriminator, /discriminator/i],
    [s => s.EmailNotice.properties.Id = { type: 'string' }, /EmailNotice.*Id/]
  ]) {
    const doc = structuredClone(require('./openapi-Dispatch31.json'));
    change(doc.components.schemas, noticeResponse(doc).schema);
    write(f.input, 'Broken', doc);
    const { status, manifest } = generate(f);
    assert.notEqual(status, 0, String(change));
    assert.match(manifest.error, /openapi-Broken.json/);
    assert.match(manifest.error, reason);
    assert.deepEqual(manifest.documents, []);
    for (const language of ['csharp', 'typescript'])
      assert.equal(fs.readFileSync(path.join(f.output, language, 'previous'), 'utf8'), 'keep');
  }
});
